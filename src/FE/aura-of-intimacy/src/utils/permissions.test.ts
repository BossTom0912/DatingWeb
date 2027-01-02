import { afterEach, describe, expect, it } from 'vitest';
import type { CurrentUserResponse } from '../api/types';
import {
  PERMISSIONS,
  canAccessAdminConsole,
  canAccessManagerConsole,
  parseWorkspaceHash,
  resolveDefaultWorkspace,
} from './permissions';

function makeUser(permissions: string[], roles: string[] = ['USER']): CurrentUserResponse {
  return {
    id: 'user-id-1',
    email: 'tester@aura.test',
    userName: 'tester',
    roles,
    permissions,
  };
}

describe('permissions utilities', () => {
  afterEach(() => {
    window.history.replaceState(null, '', '/');
  });

  describe('parseWorkspaceHash', () => {
    it('returns null for empty or unknown root hashes', () => {
      window.location.hash = '';
      expect(parseWorkspaceHash()).toBeNull();

      window.location.hash = '#/';
      expect(parseWorkspaceHash()).toBeNull();

      window.location.hash = '#/unknown/tab';
      expect(parseWorkspaceHash()).toBeNull();
    });

    it('parses app, manager, and admin hashes with optional subTab', () => {
      window.location.hash = '#/app';
      expect(parseWorkspaceHash()).toEqual({ workspace: 'app', subTab: undefined });

      window.location.hash = '#/app/piggy';
      expect(parseWorkspaceHash()).toEqual({ workspace: 'app', subTab: 'piggy' });

      window.location.hash = '#/manager/reports';
      expect(parseWorkspaceHash()).toEqual({ workspace: 'manager', subTab: 'reports' });

      window.location.hash = '#/admin/users';
      expect(parseWorkspaceHash()).toEqual({ workspace: 'admin', subTab: 'users' });

      window.location.hash = '#/admin/khong-ton-tai';
      expect(parseWorkspaceHash()).toEqual({ workspace: 'admin', subTab: 'khong-ton-tai' });
    });
  });

  describe('canAccessAdminConsole & canAccessManagerConsole', () => {
    it('returns false for null, undefined, or regular user permissions', () => {
      expect(canAccessAdminConsole(null)).toBe(false);
      expect(canAccessAdminConsole(undefined)).toBe(false);
      expect(canAccessManagerConsole(null)).toBe(false);
      expect(canAccessManagerConsole(undefined)).toBe(false);

      const regularUser = makeUser([PERMISSIONS.CanUseUserApp, PERMISSIONS.CanManageOwnMemories]);
      expect(canAccessAdminConsole(regularUser)).toBe(false);
      expect(canAccessManagerConsole(regularUser)).toBe(false);
    });

    it('grants AdminConsole access for any admin governance permission', () => {
      for (const perm of [
        PERMISSIONS.CanManageUsers,
        PERMISSIONS.CanManageRoles,
        PERMISSIONS.CanManageSystemSettings,
        PERMISSIONS.CanViewAuditLogs,
      ]) {
        expect(canAccessAdminConsole(makeUser([perm], ['ADMIN']))).toBe(true);
        expect(canAccessManagerConsole(makeUser([perm], ['ADMIN']))).toBe(false);
      }
    });

    it('grants ManagerConsole access for any manager operations permission', () => {
      for (const perm of [
        PERMISSIONS.CanViewManagerDashboard,
        PERMISSIONS.CanManageReports,
        PERMISSIONS.CanManageSupportTickets,
        PERMISSIONS.CanManageContentTemplates,
      ]) {
        expect(canAccessManagerConsole(makeUser([perm], ['MANAGER']))).toBe(true);
        expect(canAccessAdminConsole(makeUser([perm], ['MANAGER']))).toBe(false);
      }
    });
  });

  describe('resolveDefaultWorkspace', () => {
    it('defaults to app when user is null or regular USER regardless of unauthorized hash', () => {
      window.location.hash = '#/admin/users';
      expect(resolveDefaultWorkspace(null)).toBe('app');

      const regularUser = makeUser([PERMISSIONS.CanUseUserApp]);
      expect(resolveDefaultWorkspace(regularUser)).toBe('app');

      window.location.hash = '#/manager/reports';
      expect(resolveDefaultWorkspace(regularUser)).toBe('app');
    });

    it('honors authorized deep-link hashes for ADMIN and MANAGER', () => {
      const adminWithUserApp = makeUser(
        [PERMISSIONS.CanUseUserApp, PERMISSIONS.CanManageUsers, PERMISSIONS.CanManageRoles],
        ['USER', 'ADMIN'],
      );
      window.location.hash = '#/admin/roles';
      expect(resolveDefaultWorkspace(adminWithUserApp)).toBe('admin');

      window.location.hash = '#/app/map';
      expect(resolveDefaultWorkspace(adminWithUserApp)).toBe('app');

      window.location.hash = '#/manager/reports';
      expect(resolveDefaultWorkspace(adminWithUserApp)).toBe('app');

      const managerWithUserApp = makeUser(
        [PERMISSIONS.CanUseUserApp, PERMISSIONS.CanManageReports],
        ['USER', 'MANAGER'],
      );
      window.location.hash = '#/manager/reports';
      expect(resolveDefaultWorkspace(managerWithUserApp)).toBe('manager');
    });

    it('falls back to ops console when ops user lacks CanUseUserApp and hash is absent', () => {
      window.location.hash = '';
      const adminOnly = makeUser([PERMISSIONS.CanManageUsers], ['ADMIN']);
      expect(resolveDefaultWorkspace(adminOnly)).toBe('admin');

      const managerOnly = makeUser([PERMISSIONS.CanViewManagerDashboard], ['MANAGER']);
      expect(resolveDefaultWorkspace(managerOnly)).toBe('manager');

      const dualUserAdmin = makeUser(
        [PERMISSIONS.CanUseUserApp, PERMISSIONS.CanManageUsers],
        ['USER', 'ADMIN'],
      );
      expect(resolveDefaultWorkspace(dualUserAdmin)).toBe('app');
    });
  });
});
