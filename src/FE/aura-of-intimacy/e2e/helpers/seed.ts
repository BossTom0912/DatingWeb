import { execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import {
  E2eRole,
  formatMissingCredentialsMessage,
  generateEphemeralPassword,
  getE2eSqlConnectionString,
  getEnvCredentials,
} from './env';
import { apiGetAuthMe, apiGetProfile, apiLogin } from './api';

export interface TestAccount {
  id: string;
  login: string;
  email: string;
  userName: string;
  password: string;
  displayName: string;
  auraId: string;
  roles: string[];
  isDisposable: boolean;
  cleanup: () => Promise<void>;
}

interface SqlTarget {
  server: string;
  database: string;
  trusted: boolean;
  userId?: string;
  password?: string;
}

/**
 * Produces an ASP.NET Core Identity v3 password hash (PBKDF2-HMAC-SHA512, 100,000 iterations)
 * compatible with Microsoft.AspNetCore.Identity.PasswordHasher<User>.
 */
export function hashAspNetIdentityV3Password(password: string): string {
  const iterCount = 100_000;
  const saltSize = 16;
  const subkeySize = 32;
  const prf = 2; // KeyDerivationPrf.HMACSHA512

  const salt = crypto.randomBytes(saltSize);
  const subkey = crypto.pbkdf2Sync(password, salt, iterCount, subkeySize, 'sha512');

  const output = Buffer.alloc(13 + saltSize + subkeySize);
  output[0] = 0x01;
  output.writeUInt32BE(prf, 1);
  output.writeUInt32BE(iterCount, 5);
  output.writeUInt32BE(saltSize, 9);
  salt.copy(output, 13);
  subkey.copy(output, 13 + saltSize);

  return output.toString('base64');
}

function parseSqlConnectionString(connStr: string): SqlTarget {
  const parts = new Map<string, string>();
  for (const segment of connStr.split(';')) {
    const trimmed = segment.trim();
    if (!trimmed) continue;
    const eqIndex = trimmed.indexOf('=');
    if (eqIndex <= 0) continue;
    const key = trimmed.slice(0, eqIndex).trim().toLowerCase();
    const val = trimmed.slice(eqIndex + 1).trim();
    parts.set(key, val);
  }

  const server = parts.get('server') || parts.get('data source') || 'localhost';
  const database = parts.get('database') || parts.get('initial catalog') || '';
  const userId = parts.get('user id') || parts.get('uid');
  const password = parts.get('password') || parts.get('pwd');
  const trustedRaw = (parts.get('trusted_connection') || parts.get('integrated security') || '').toLowerCase();
  const trusted = trustedRaw === 'true' || trustedRaw === 'sspi' || trustedRaw === 'yes' || !userId;

  if (!database) {
    throw new Error('E2E_SQL_CONNECTION_STRING must specify Database / Initial Catalog.');
  }
  if (/^datingwebdb$/i.test(database) && process.env.E2E_ALLOW_DEV_DB !== 'true') {
    throw new Error(
      `Refusing to seed directly into "${database}". Use an isolated test database (or set E2E_ALLOW_DEV_DB=true explicitly).`,
    );
  }

  return { server, database, trusted, userId, password };
}

function runSqlcmd(connStr: string, query: string): string {
  const target = parseSqlConnectionString(connStr);
  const args = ['-S', target.server, '-d', target.database, '-b', '-C', '-I'];
  if (target.trusted) {
    args.push('-E');
  } else {
    args.push('-U', target.userId || '', '-P', target.password || '');
  }

  try {
    return execFileSync('sqlcmd', args, {
      encoding: 'utf8',
      input: `SET ANSI_NULLS ON;\nSET QUOTED_IDENTIFIER ON;\n${query}\nGO\n`,
      stdio: ['pipe', 'pipe', 'pipe'],
    });
  } catch (err: unknown) {
    const execErr = err as { message?: string; stdout?: string; stderr?: string };
    const details = [execErr.stdout, execErr.stderr].filter(Boolean).join('\n').trim();
    throw new Error(`sqlcmd failed: ${details || execErr.message || String(err)}`);
  }
}

function sqlLiteral(value: string): string {
  return `N'${value.replace(/'/g, "''")}'`;
}

function normalizeRoleCode(role: E2eRole): 'USER' | 'MANAGER' | 'ADMIN' {
  if (role === 'MANAGER') return 'MANAGER';
  if (role === 'ADMIN') return 'ADMIN';
  return 'USER';
}

export interface CreateDisposableUserOptions {
  roleCode?: 'USER' | 'MANAGER' | 'ADMIN';
  extraRoles?: Array<'USER' | 'MANAGER' | 'ADMIN'>;
  displayName?: string;
}

export async function createDisposableUser(
  options: CreateDisposableUserOptions = {},
): Promise<TestAccount> {
  const connStr = getE2eSqlConnectionString();
  if (!connStr) {
    throw new Error('E2E_SQL_CONNECTION_STRING is required to create disposable test users.');
  }

  const roleCode = options.roleCode ?? 'USER';
  const roleCodes = Array.from(new Set([roleCode, ...(options.extraRoles ?? [])]));
  const userId = crypto.randomUUID();
  const shortHex = crypto.randomBytes(4).toString('hex');
  const prefix = `e2e_${roleCode.toLowerCase()}_${shortHex}`;
  const email = `${prefix}@aura.test`;
  const userName = prefix;
  const displayName = options.displayName ?? `E2E ${roleCode} ${shortHex.toUpperCase()}`;
  const auraId = `AURA-${crypto.randomBytes(3).toString('hex').toUpperCase()}`;
  const password = generateEphemeralPassword();
  const passwordHash = hashAspNetIdentityV3Password(password);
  const securityStamp = crypto.randomBytes(16).toString('hex');

  const roleInserts = roleCodes
    .map(
      (rc) => `
INSERT INTO app.UserRoles (UserId, RoleId, AssignedAt)
SELECT ${sqlLiteral(userId)}, r.Id, SYSUTCDATETIME()
FROM app.Roles r
WHERE r.Code = ${sqlLiteral(rc)};`,
    )
    .join('\n');

  const sql = `
SET NOCOUNT ON;
BEGIN TRY
  BEGIN TRANSACTION;

  INSERT INTO app.Users (
    Id, Email, NormalizedEmail, UserName, NormalizedUserName,
    PasswordHash, SecurityStamp, EmailConfirmed, Status, CreatedAt, IsDeleted
  )
  VALUES (
    ${sqlLiteral(userId)},
    ${sqlLiteral(email)},
    ${sqlLiteral(email.toUpperCase())},
    ${sqlLiteral(userName)},
    ${sqlLiteral(userName.toUpperCase())},
    ${sqlLiteral(passwordHash)},
    ${sqlLiteral(securityStamp)},
    1,
    1,
    SYSUTCDATETIME(),
    0
  );

  INSERT INTO app.UserProfiles (Id, UserId, DisplayName, AuraId, CreatedAt)
  VALUES (
    NEWID(),
    ${sqlLiteral(userId)},
    ${sqlLiteral(displayName)},
    ${sqlLiteral(auraId)},
    SYSUTCDATETIME()
  );

  INSERT INTO app.NotificationSettings (
    Id, UserId, EnableAnniversaryReminder, EnableDatePlanReminder, EnablePiggyBankReminder
  )
  VALUES (
    NEWID(),
    ${sqlLiteral(userId)},
    1,
    1,
    1
  );

  ${roleInserts}

  COMMIT TRANSACTION;
END TRY
BEGIN CATCH
  IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
  THROW;
END CATCH;
`;

  runSqlcmd(connStr, sql);

  return {
    id: userId,
    login: email,
    email,
    userName,
    password,
    displayName,
    auraId,
    roles: roleCodes,
    isDisposable: true,
    cleanup: async () => cleanupDisposableUser(userId),
  };
}

export async function cleanupDisposableUser(userId: string): Promise<void> {
  const connStr = getE2eSqlConnectionString();
  if (!connStr) return;

  const idLit = sqlLiteral(userId);
  const sql = `
SET NOCOUNT ON;
IF EXISTS (SELECT 1 FROM app.Users WHERE Id = ${idLit})
BEGIN
  DELETE FROM app.RefreshTokens WHERE UserId = ${idLit};
  DELETE FROM app.PasswordResetTokens WHERE UserId = ${idLit};
  DELETE FROM app.CoupleInvitations WHERE SenderUserId = ${idLit} OR ReceiverUserId = ${idLit};
  DELETE FROM app.Notifications WHERE UserId = ${idLit};

  UPDATE cm
  SET Status = 2, LeftAt = SYSUTCDATETIME()
  FROM app.CoupleMembers cm
  WHERE cm.UserId = ${idLit} AND cm.Status = 1;

  UPDATE app.Users
  SET Status = 3,
      IsDeleted = 1,
      DeletedAt = SYSUTCDATETIME(),
      SecurityStamp = REPLACE(CONVERT(NVARCHAR(36), NEWID()), '-', ''),
      UpdatedAt = SYSUTCDATETIME()
  WHERE Id = ${idLit};
END
`;

  try {
    runSqlcmd(connStr, sql);
  } catch {
    // Best-effort cleanup for disposable E2E rows
  }
}

export interface AcquireTestAccountOptions {
  preferEnv?: boolean;
  displayName?: string;
}

export async function acquireTestAccount(
  role: E2eRole,
  options: AcquireTestAccountOptions = {},
): Promise<TestAccount> {
  const connStr = getE2eSqlConnectionString();
  const envCreds = getEnvCredentials(role);

  if (connStr && (!options.preferEnv || !envCreds)) {
    return createDisposableUser({
      roleCode: normalizeRoleCode(role),
      displayName: options.displayName,
    });
  }

  if (!envCreds) {
    throw new Error(formatMissingCredentialsMessage(role));
  }

  const tokens = await apiLogin(envCreds.login, envCreds.password);
  const authMe = await apiGetAuthMe(tokens.accessToken);
  const canUseUser = authMe.permissions.includes('CanUseUserApp');
  const profile = canUseUser ? await apiGetProfile(tokens.accessToken) : null;

  return {
    id: tokens.user.id,
    login: envCreds.login,
    email: tokens.user.email,
    userName: tokens.user.userName ?? envCreds.login,
    password: envCreds.password,
    displayName: profile?.displayName ?? tokens.user.displayName ?? tokens.user.userName ?? envCreds.login,
    auraId: profile?.auraId ?? '',
    roles: authMe.roles,
    isDisposable: false,
    cleanup: async () => {
      // Pre-existing env-var accounts are never deleted
    },
  };
}
