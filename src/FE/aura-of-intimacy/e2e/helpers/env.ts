import crypto from 'node:crypto';

export type E2eRole = 'USER' | 'USER_A' | 'USER_B' | 'MANAGER' | 'ADMIN';

export interface E2eCredentials {
  login: string;
  password: string;
}

const LOCAL_DEV_FE_PORTS = new Set(['3000', '3001', '4173', '5173']);

export function getE2eBaseUrl(): string {
  return (process.env.E2E_BASE_URL || 'http://localhost:3000').replace(/\/$/, '');
}

export function getE2eApiUrl(): string {
  if (process.env.E2E_API_URL && process.env.E2E_API_URL.trim()) {
    return process.env.E2E_API_URL.trim().replace(/\/$/, '');
  }

  const baseUrl = getE2eBaseUrl();
  try {
    const parsed = new URL(baseUrl);
    if (
      (parsed.hostname === 'localhost' || parsed.hostname === '127.0.0.1') &&
      LOCAL_DEV_FE_PORTS.has(parsed.port)
    ) {
      return 'http://localhost:5229';
    }
  } catch {
    // Fall back to baseUrl below
  }

  return baseUrl;
}

export function getE2eSqlConnectionString(): string | null {
  const value = process.env.E2E_SQL_CONNECTION_STRING?.trim();
  return value ? value : null;
}

export function getE2eSmtpInboxUrl(): string | null {
  const value = process.env.E2E_SMTP_INBOX_URL?.trim();
  return value ? value.replace(/\/$/, '') : null;
}

function readPair(loginKeys: string[], passwordKeys: string[]): E2eCredentials | null {
  const login = loginKeys.map((k) => process.env[k]?.trim()).find(Boolean);
  const password = passwordKeys.map((k) => process.env[k]).find((v) => Boolean(v && v.length > 0));
  if (login && password) {
    return { login, password };
  }
  return null;
}

export function getEnvCredentials(role: E2eRole): E2eCredentials | null {
  switch (role) {
    case 'USER_A':
      return readPair(
        ['E2E_USER_A_LOGIN', 'DATINGWEB_E2E_USER_ONE_LOGIN'],
        ['E2E_USER_A_PASSWORD', 'DATINGWEB_E2E_USER_ONE_PASSWORD'],
      );
    case 'USER_B':
      return readPair(
        ['E2E_USER_B_LOGIN', 'DATINGWEB_E2E_USER_TWO_LOGIN'],
        ['E2E_USER_B_PASSWORD', 'DATINGWEB_E2E_USER_TWO_PASSWORD'],
      );
    case 'USER':
      return (
        readPair(['E2E_USER_LOGIN'], ['E2E_USER_PASSWORD']) ??
        readPair(
          ['E2E_USER_A_LOGIN', 'DATINGWEB_E2E_USER_ONE_LOGIN'],
          ['E2E_USER_A_PASSWORD', 'DATINGWEB_E2E_USER_ONE_PASSWORD'],
        )
      );
    case 'MANAGER':
      return readPair(['E2E_MANAGER_LOGIN'], ['E2E_MANAGER_PASSWORD']);
    case 'ADMIN':
      return readPair(['E2E_ADMIN_LOGIN'], ['E2E_ADMIN_PASSWORD']);
  }
}

export function formatMissingCredentialsMessage(role: E2eRole): string {
  const envHints: Record<E2eRole, string> = {
    USER: 'E2E_USER_LOGIN + E2E_USER_PASSWORD (or E2E_USER_A_LOGIN + E2E_USER_A_PASSWORD)',
    USER_A: 'E2E_USER_A_LOGIN + E2E_USER_A_PASSWORD (or DATINGWEB_E2E_USER_ONE_LOGIN + DATINGWEB_E2E_USER_ONE_PASSWORD)',
    USER_B: 'E2E_USER_B_LOGIN + E2E_USER_B_PASSWORD (or DATINGWEB_E2E_USER_TWO_LOGIN + DATINGWEB_E2E_USER_TWO_PASSWORD)',
    MANAGER: 'E2E_MANAGER_LOGIN + E2E_MANAGER_PASSWORD',
    ADMIN: 'E2E_ADMIN_LOGIN + E2E_ADMIN_PASSWORD',
  };
  return (
    `Missing credentials for role "${role}". Provide ${envHints[role]}, ` +
    `set E2E_SQL_CONNECTION_STRING for disposable test seeding, or run "npm run test:e2e:isolated".`
  );
}

export function generateEphemeralPassword(): string {
  return `E2e!${crypto.randomBytes(10).toString('base64url')}9aA`;
}
