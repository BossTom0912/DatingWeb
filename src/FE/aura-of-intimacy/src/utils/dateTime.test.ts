import { describe, expect, it } from 'vitest';
import { formatDateOnlyDisplay } from './dateTime';

describe('formatDateOnlyDisplay', () => {
  it('returns em dash for empty, null, undefined, or whitespace inputs', () => {
    expect(formatDateOnlyDisplay('')).toBe('—');
    expect(formatDateOnlyDisplay('   ')).toBe('—');
    expect(formatDateOnlyDisplay(null)).toBe('—');
    expect(formatDateOnlyDisplay(undefined)).toBe('—');
  });

  it('returns em dash for sentinel 0001-01-01 dates and out-of-range ISO dates', () => {
    expect(formatDateOnlyDisplay('0001-01-01')).toBe('—');
    expect(formatDateOnlyDisplay('0001-01-01T00:00:00Z')).toBe('—');
    expect(formatDateOnlyDisplay('2026-13-45')).toBe('—');
  });

  it('formats YYYY-MM-DD and ISO timestamps into DD/MM/YYYY without timezone day shifts', () => {
    expect(formatDateOnlyDisplay('2026-05-02')).toBe('02/05/2026');
    expect(formatDateOnlyDisplay('2026-12-31T23:59:59Z')).toBe('31/12/2026');
    expect(formatDateOnlyDisplay('2026-01-01 00:00:00')).toBe('01/01/2026');
  });

  it('preserves already-formatted DD/MM/YYYY strings without US MM/DD/YYYY swapping', () => {
    expect(formatDateOnlyDisplay('02/05/2026')).toBe('02/05/2026');
    expect(formatDateOnlyDisplay(' 01/12/2027 ')).toBe('01/12/2027');
  });

  it('returns the trimmed input unchanged for unparseable invalid date strings', () => {
    expect(formatDateOnlyDisplay('not-a-date')).toBe('not-a-date');
    expect(formatDateOnlyDisplay('  chưa xác định  ')).toBe('chưa xác định');
  });
});
