import { describe, expect, it } from 'vitest';
import { getActiveActivityId, type TimelineActivityTiming } from './DatePlannerScreen';

const ZONE = 'Asia/Ho_Chi_Minh'; // UTC+7, no DST
const PLAN_DATE = '2026-06-15';

function vnMs(timeHHmmss: string): number {
  return Date.parse(`${PLAN_DATE}T${timeHHmmss}+07:00`);
}

describe('getActiveActivityId', () => {
  it('highlights a single activity without endTime during the 2-hour fallback window', () => {
    const activities: TimelineActivityTiming[] = [{ id: 'demo-act-1', startTime: '18:30' }];

    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('18:30:00'))).toBe('demo-act-1');
    expect(getActiveActivityId(activities, '15/06/2026', ZONE, 'Planned', vnMs('20:29:59'))).toBe('demo-act-1');
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('20:30:00'))).toBeNull();
  });

  it('highlights the last activity without endTime in a multi-activity plan', () => {
    const activities: TimelineActivityTiming[] = [
      { id: 'act-1', startTime: '17:00', endTime: '18:00' },
      { id: 'act-2', startTime: '19:00' },
    ];

    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('19:45:00'))).toBe('act-2');
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('21:00:00'))).toBeNull();
  });

  it('caps a middle activity without endTime at nextStartMs when nextStartMs is within 2 hours', () => {
    const activities: TimelineActivityTiming[] = [
      { id: 'act-1', startTime: '18:00' },
      { id: 'act-2', startTime: '19:00' },
    ];

    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('18:59:59'))).toBe('act-1');
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('19:00:00'))).toBe('act-2');
  });

  it('matches explicit endTime inclusively and stops right after endTime', () => {
    const activities: TimelineActivityTiming[] = [
      { id: 'act-1', startTime: '18:00', endTime: '18:45' },
      { id: 'act-2', startTime: '19:00', endTime: '20:30' },
    ];

    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('18:45:00'))).toBe('act-1');
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('18:45:01'))).toBeNull();
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('19:30:00'))).toBe('act-2');
  });

  it('falls back to the 2-hour window when the next activity is unsorted (nextStartMs <= current.startMs)', () => {
    const activities: TimelineActivityTiming[] = [
      { id: 'act-later', startTime: '20:00' },
      { id: 'act-earlier', startTime: '18:00' },
    ];

    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('20:30:00'))).toBe('act-later');
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('21:59:59'))).toBe('act-later');
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('22:00:00'))).toBeNull();
  });

  it('returns null for out-of-window timestamps, empty/invalid inputs, or non-Planned statuses', () => {
    const activities: TimelineActivityTiming[] = [{ id: 'act-1', startTime: '18:00' }];

    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('17:59:59'))).toBeNull();
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Planned', vnMs('20:00:00'))).toBeNull();
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Done', vnMs('18:30:00'))).toBeNull();
    expect(getActiveActivityId(activities, PLAN_DATE, ZONE, 'Draft', vnMs('18:30:00'))).toBeNull();
    expect(getActiveActivityId([], PLAN_DATE, ZONE, 'Planned', vnMs('18:30:00'))).toBeNull();
    expect(getActiveActivityId(activities, '', ZONE, 'Planned', vnMs('18:30:00'))).toBeNull();
  });
});
