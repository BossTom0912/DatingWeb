/**
 * Generate a standard RFC 4122 UUID v4 for Idempotency-Key headers.
 */
export function generateUuidV4(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }

  const bytes = new Uint8Array(16);
  if (typeof crypto !== 'undefined' && typeof crypto.getRandomValues === 'function') {
    crypto.getRandomValues(bytes);
  } else {
    for (let i = 0; i < 16; i += 1) {
      bytes[i] = Math.floor(Math.random() * 256);
    }
  }

  bytes[6] = (bytes[6] & 0x0f) | 0x40; // version 4
  bytes[8] = (bytes[8] & 0x3f) | 0x80; // variant RFC 4122

  const hex = Array.from(bytes, (b) => b.toString(16).padStart(2, '0'));
  return `${hex.slice(0, 4).join('')}-${hex.slice(4, 6).join('')}-${hex.slice(6, 8).join('')}-${hex.slice(8, 10).join('')}-${hex.slice(10, 16).join('')}`;
}

/**
 * Stable canonical JSON serializer so idempotency fingerprints match identical user payloads.
 */
export function canonicalizePayload(value: unknown): string {
  if (value === null || typeof value !== 'object') {
    return JSON.stringify(value);
  }

  if (Array.isArray(value)) {
    return `[${value.map((item) => canonicalizePayload(item)).join(',')}]`;
  }

  const record = value as Record<string, unknown>;
  const sortedKeys = Object.keys(record)
    .filter((k) => record[k] !== undefined)
    .sort();
  const entries = sortedKeys.map((k) => `${JSON.stringify(k)}:${canonicalizePayload(record[k])}`);
  return `{${entries.join(',')}}`;
}

export interface PendingIdempotentAttempt<TPayload> {
  idempotencyKey: string;
  fingerprint: string;
  payload: TPayload;
  targetResourceId?: string;
}

/**
 * Reuse an existing pending Idempotency-Key if the operation target & canonical payload match;
 * otherwise mint a new UUID v4. Never auto-rotate a key when retrying an ambiguous request!
 */
export function resolveIdempotentAttempt<TPayload>(
  existing: PendingIdempotentAttempt<TPayload> | null,
  payload: TPayload,
  targetResourceId?: string,
): PendingIdempotentAttempt<TPayload> {
  const fingerprint = canonicalizePayload(payload);
  if (
    existing &&
    existing.fingerprint === fingerprint &&
    existing.targetResourceId === targetResourceId
  ) {
    return existing;
  }

  return {
    idempotencyKey: generateUuidV4(),
    fingerprint,
    payload,
    targetResourceId,
  };
}
