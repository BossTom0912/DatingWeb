import { spawn, execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

const FE_DIR = path.resolve(__dirname, '..', '..');
const REPO_ROOT = path.resolve(FE_DIR, '..', '..', '..');
const BE_DIR = path.join(REPO_ROOT, 'src', 'BE');
const BE_API_CSPROJ = path.join(BE_DIR, 'src', 'DatingWeb.Api', 'DatingWeb.Api.csproj');
const BE_MIGRATOR_CSPROJ = path.join(BE_DIR, 'src', 'DatingWeb.Migrator', 'DatingWeb.Migrator.csproj');
const DB_SCRIPTS_PATH = path.join(BE_DIR, 'docs', 'DB');

function getFreePort() {
  return new Promise((resolve, reject) => {
    const srv = net.createServer();
    srv.unref();
    srv.on('error', reject);
    srv.listen(0, '127.0.0.1', () => {
      const addr = srv.address();
      const port = typeof addr === 'object' && addr ? addr.port : 0;
      srv.close((err) => (err ? reject(err) : resolve(port)));
    });
  });
}

function parseSqlTarget(connStr) {
  const parts = new Map();
  for (const seg of connStr.split(';')) {
    const trimmed = seg.trim();
    if (!trimmed) continue;
    const eqIdx = trimmed.indexOf('=');
    if (eqIdx <= 0) continue;
    parts.set(trimmed.slice(0, eqIdx).trim().toLowerCase(), trimmed.slice(eqIdx + 1).trim());
  }
  const server = parts.get('server') || parts.get('data source') || 'localhost';
  const userId = parts.get('user id') || parts.get('uid');
  const password = parts.get('password') || parts.get('pwd');
  const trustedRaw = (parts.get('trusted_connection') || parts.get('integrated security') || '').toLowerCase();
  const trusted = trustedRaw === 'true' || trustedRaw === 'sspi' || trustedRaw === 'yes' || !userId;
  return { server, trusted, userId, password };
}

function buildDbConnectionString(masterConnStr, dbName) {
  const parts = masterConnStr
    .split(';')
    .map((s) => s.trim())
    .filter((s) => s && !/^database=/i.test(s) && !/^initial catalog=/i.test(s));
  parts.push(`Database=${dbName}`);
  return `${parts.join(';')};`;
}

function dropIsolatedDatabase(masterConnStr, dbName) {
  if (!/^DatingWeb_Test_E2E_[0-9a-f]{8,}$/i.test(dbName)) {
    throw new Error(`Refusing to drop non-isolated database "${dbName}".`);
  }
  const target = parseSqlTarget(masterConnStr);
  const args = ['-S', target.server, '-d', 'master', '-b', '-C'];
  if (target.trusted) args.push('-E');
  else args.push('-U', target.userId || '', '-P', target.password || '');
  args.push(
    '-Q',
    `IF DB_ID(N'${dbName}') IS NOT NULL BEGIN ALTER DATABASE [${dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [${dbName}]; END`,
  );
  execFileSync('sqlcmd', args, { stdio: 'inherit' });
}

async function waitForHttp(url, timeoutMs = 45_000, expectedStatus = null) {
  const start = Date.now();
  while (Date.now() - start < timeoutMs) {
    try {
      const res = await fetch(url);
      if (expectedStatus === null ? res.status > 0 : res.status === expectedStatus) {
        return res;
      }
    } catch {
      // retry
    }
    await new Promise((r) => setTimeout(r, 300));
  }
  throw new Error(`Timed out waiting for ${url}`);
}

/**
 * Starts an in-memory plain SMTP sink + HTTP query server to capture OTP emails
 * dispatched by SmtpEmailSender without touching external mail servers.
 */
function startLocalSmtpCaptureServer() {
  const latestOtpByEmail = new Map();

  const smtpServer = net.createServer((socket) => {
    let buffer = '';
    let inData = false;
    let dataLines = [];
    let rcptEmails = [];

    socket.on('error', () => {
      // Ignore ECONNRESET/EPIPE when SmtpClient closes pooled sockets abruptly
    });

    socket.write('220 localhost ESMTP Aura-E2E-Sink\r\n');

    socket.on('data', (chunk) => {
      buffer += chunk.toString('utf8');
      while (true) {
        const idx = buffer.indexOf('\n');
        if (idx === -1) break;
        const rawLine = buffer.slice(0, idx).replace(/\r$/, '');
        buffer = buffer.slice(idx + 1);

        if (inData) {
          if (rawLine === '.') {
            inData = false;
            const rawMessage = dataLines.join('\n');
            const sepIdx = rawMessage.indexOf('\n\n');
            const rawHeaders = sepIdx >= 0 ? rawMessage.slice(0, sepIdx) : '';
            const rawBody = sepIdx >= 0 ? rawMessage.slice(sepIdx + 2) : rawMessage;
            let decodedText = rawBody.replace(/=\r?\n/g, '');
            if (/Content-Transfer-Encoding:\s*base64/i.test(rawHeaders)) {
              try {
                decodedText = Buffer.from(rawBody.replace(/\s+/g, ''), 'base64').toString('utf8');
              } catch {
                // ignore decode failure
              }
            }
            const codeMatch =
              decodedText.match(/:\s*(\d{6})\b/) || decodedText.match(/\b(\d{6})\b/);
            if (codeMatch) {
              for (const rcpt of rcptEmails) {
                latestOtpByEmail.set(rcpt.toLowerCase(), codeMatch[1]);
              }
            }
            dataLines = [];
            socket.write('250 2.0.0 OK queued\r\n');
          } else {
            dataLines.push(rawLine.startsWith('..') ? rawLine.slice(1) : rawLine);
          }
          continue;
        }

        const upper = rawLine.toUpperCase();
        if (upper.startsWith('EHLO') || upper.startsWith('HELO')) {
          socket.write('250-localhost\r\n250 8BITMIME\r\n');
        } else if (upper.startsWith('MAIL FROM:')) {
          rcptEmails = [];
          socket.write('250 2.1.0 OK\r\n');
        } else if (upper.startsWith('RCPT TO:')) {
          const match = rawLine.match(/<([^>]+)>/);
          if (match) rcptEmails.push(match[1].trim());
          socket.write('250 2.1.5 OK\r\n');
        } else if (upper === 'DATA') {
          inData = true;
          dataLines = [];
          socket.write('354 End data with <CR><LF>.<CR><LF>\r\n');
        } else if (upper === 'RSET') {
          rcptEmails = [];
          socket.write('250 2.0.0 OK\r\n');
        } else if (upper === 'QUIT') {
          socket.write('221 2.0.0 Bye\r\n');
          socket.end();
        } else {
          socket.write('250 2.0.0 OK\r\n');
        }
      }
    });
  });

  const inboxHttpServer = http.createServer((req, res) => {
    const url = new URL(req.url || '/', 'http://127.0.0.1');
    if (url.pathname === '/otp' && req.method === 'GET') {
      const email = (url.searchParams.get('email') || '').trim().toLowerCase();
      res.writeHead(200, { 'Content-Type': 'application/json' });
      res.end(JSON.stringify({ code: latestOtpByEmail.get(email) ?? null }));
      return;
    }
    res.writeHead(404);
    res.end();
  });

  return { smtpServer, inboxHttpServer };
}

function killProcessTree(proc) {
  if (!proc || proc.killed || !proc.pid) return;
  try {
    if (process.platform === 'win32') {
      execFileSync('taskkill', ['/PID', String(proc.pid), '/T', '/F'], { stdio: 'ignore' });
    } else {
      proc.kill('SIGKILL');
    }
  } catch {
    // ignore already-exited process
  }
}

async function main() {
  const masterConn =
    process.env.E2E_MASTER_SQL_CONNECTION_STRING ||
    process.env.TEST_SQL_CONNECTION_STRING ||
    'Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False';

  const dbName = `DatingWeb_Test_E2E_${crypto.randomBytes(6).toString('hex')}`;
  const isolatedDbConn = buildDbConnectionString(masterConn, dbName);
  const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'datingweb-e2e-'));
  const uploadsDir = path.join(tempRoot, 'uploads');
  const dpKeysDir = path.join(tempRoot, 'dpkeys');
  fs.mkdirSync(uploadsDir, { recursive: true });
  fs.mkdirSync(dpKeysDir, { recursive: true });

  const children = [];
  const { smtpServer, inboxHttpServer } = startLocalSmtpCaptureServer();
  let exitCode = 1;

  try {
    const [apiPort, fePort, smtpPort, inboxPort] = await Promise.all([
      getFreePort(),
      getFreePort(),
      getFreePort(),
      getFreePort(),
    ]);

    await new Promise((resolve) => smtpServer.listen(smtpPort, '127.0.0.1', resolve));
    await new Promise((resolve) => inboxHttpServer.listen(inboxPort, '127.0.0.1', resolve));

    console.log(`[e2e-isolated] Creating & migrating isolated SQL DB: ${dbName}`);
    execFileSync(
      'dotnet',
      [
        'run',
        '--project',
        BE_MIGRATOR_CSPROJ,
        '--',
        '--mode',
        'apply',
        '--scripts-path',
        DB_SCRIPTS_PATH,
        '--create-db-if-missing',
      ],
      {
        cwd: BE_DIR,
        env: {
          ...process.env,
          ConnectionStrings__DefaultConnection: isolatedDbConn,
        },
        stdio: 'inherit',
      },
    );

    const apiUrl = `http://127.0.0.1:${apiPort}`;
    const feUrl = `http://127.0.0.1:${fePort}`;
    const inboxUrl = `http://127.0.0.1:${inboxPort}`;
    const jwtSigningKey = crypto.randomBytes(48).toString('base64');

    console.log(`[e2e-isolated] Starting DatingWeb.Api on ${apiUrl} (ASPNETCORE_ENVIRONMENT=E2E)`);
    const apiProc = spawn(
      'dotnet',
      ['run', '--project', BE_API_CSPROJ, '--no-launch-profile'],
      {
        cwd: path.dirname(BE_API_CSPROJ),
        env: {
          ...process.env,
          ASPNETCORE_ENVIRONMENT: 'E2E',
          ASPNETCORE_URLS: apiUrl,
          ConnectionStrings__DefaultConnection: isolatedDbConn,
          Jwt__Issuer: 'DatingWeb.E2E',
          Jwt__Audience: 'DatingWeb.E2E.Client',
          Jwt__SigningKey: jwtSigningKey,
          EmailVerification__SmtpHost: '127.0.0.1',
          EmailVerification__SmtpPort: String(smtpPort),
          EmailVerification__UseSsl: 'false',
          EmailVerification__SmtpUserName: 'e2e-sink',
          EmailVerification__SmtpPassword: 'e2e-sink-password',
          EmailVerification__SenderEmail: 'noreply@aura.test',
          EmailVerification__SenderName: 'Aura of Intimacy E2E',
          Cors__AllowedOrigins__0: feUrl,
          Cors__AllowedOrigins__1: `http://localhost:${fePort}`,
          FileStorage__Provider: 'Local',
          FileStorage__LocalRootPath: uploadsDir,
          DataProtection__KeysPath: dpKeysDir,
          DataProtection__ApplicationName: 'DatingWeb.E2E',
          ReverseProxy__Enabled: 'false',
          RateLimiting__AuthLogin__PermitLimit: '200',
          RateLimiting__AuthOtp__PermitLimit: '200',
          RateLimiting__AuraLookup__PermitLimit: '200',
          RateLimiting__FileUpload__PermitLimit: '200',
        },
        stdio: ['ignore', 'ignore', 'pipe'],
      },
    );
    children.push(apiProc);
    apiProc.stderr.on('data', (d) => process.stderr.write(d));

    await waitForHttp(`${apiUrl}/api/health/ready`, 60_000, 200);

    console.log(`[e2e-isolated] Starting Vite FE on ${feUrl}`);
    const viteBin = path.join(FE_DIR, 'node_modules', 'vite', 'bin', 'vite.js');
    const viteProc = spawn(
      process.execPath,
      [viteBin, '--port', String(fePort), '--host', '127.0.0.1', '--strictPort'],
      {
        cwd: FE_DIR,
        env: {
          ...process.env,
          VITE_API_BASE_URL: apiUrl,
          DISABLE_HMR: 'true',
        },
        stdio: ['ignore', 'ignore', 'pipe'],
      },
    );
    children.push(viteProc);
    viteProc.stderr.on('data', (d) => process.stderr.write(d));
    await waitForHttp(feUrl, 30_000, 200);

    const extraArgs = process.argv.slice(2);
    console.log(`[e2e-isolated] Running Playwright tests against ${feUrl} -> ${apiUrl}`);
    const pwBin = path.join(FE_DIR, 'node_modules', '@playwright', 'test', 'cli.js');
    exitCode = await new Promise((resolve) => {
      const pwProc = spawn(process.execPath, [pwBin, 'test', ...extraArgs], {
        cwd: FE_DIR,
        env: {
          ...process.env,
          E2E_BASE_URL: feUrl,
          E2E_API_URL: apiUrl,
          E2E_SQL_CONNECTION_STRING: isolatedDbConn,
          E2E_SMTP_INBOX_URL: inboxUrl,
        },
        stdio: 'inherit',
      });
      pwProc.on('exit', (code) => resolve(code ?? 1));
    });
  } finally {
    for (const proc of children) {
      killProcessTree(proc);
    }
    smtpServer.close();
    inboxHttpServer.close();

    try {
      console.log(`[e2e-isolated] Dropping isolated SQL DB: ${dbName}`);
      dropIsolatedDatabase(masterConn, dbName);
    } catch (err) {
      console.error(`[e2e-isolated] Failed to drop ${dbName}:`, err);
    }

    try {
      fs.rmSync(tempRoot, { recursive: true, force: true });
    } catch {
      // ignore temp cleanup errors
    }
  }

  process.exit(exitCode);
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
