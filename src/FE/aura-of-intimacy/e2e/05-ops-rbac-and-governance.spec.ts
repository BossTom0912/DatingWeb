import crypto from 'node:crypto';
import fs from 'node:fs';
import { expect, Page, test } from '@playwright/test';
import {
  apiChangePassword,
  apiCreateMemory,
  apiCreateReport,
  apiCreateSupportTicket,
  apiFetch,
  apiGetCurrentCouple,
  apiLogin,
  apiPairUsers,
} from './helpers/api';
import { enterUserDashboard, gotoLanding, loginViaUi } from './helpers/auth';
import { generateEphemeralPassword } from './helpers/env';
import { acquireTestAccount } from './helpers/seed';

async function enterOpsWorkspace(page: Page, workspace: 'manager' | 'admin'): Promise<void> {
  const launcherLabel = workspace === 'admin' ? /Admin Console/i : /Manager Console/i;
  const headingText =
    workspace === 'admin' ? 'Trung tâm Quản trị Hệ thống' : 'Tổng quan Vận hành & Kiểm duyệt';

  const launcherBtn = page.getByRole('button', { name: launcherLabel }).first();
  const consoleHeading = page.getByRole('heading', { name: headingText });

  await Promise.race([
    launcherBtn.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
    consoleHeading.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
  ]);

  if (await launcherBtn.isVisible()) {
    await launcherBtn.click();
  }

  await expect(consoleHeading).toBeVisible({ timeout: 15_000 });
}

test.describe('05 - Ops RBAC & Governance (USER / MANAGER / ADMIN)', () => {
  test('regular USER navigating directly to #/admin and #/manager is blocked (UI + BE 403)', async ({
    page,
  }) => {
    const user = await acquireTestAccount('USER');
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      const tokens = await apiLogin(user.login, user.password);

      // Backend RBAC check: regular USER gets 403 on Manager & Admin endpoints
      const [adminApiRes, managerApiRes] = await Promise.all([
        apiFetch('/api/admin/overview', { token: tokens.accessToken, allowStatuses: [403] }),
        apiFetch('/api/manager/dashboard', { token: tokens.accessToken, allowStatuses: [403] }),
      ]);
      expect(adminApiRes.status).toBe(403);
      expect(managerApiRes.status).toBe(403);

      await gotoLanding(page);
      await loginViaUi(page, user.login, user.password);
      await enterUserDashboard(page);

      // Sidebar must not expose ops console switchers for regular USER
      await expect(page.locator('#app-sidebar').getByRole('button', { name: 'Admin', exact: true })).toHaveCount(0);
      await expect(page.locator('#app-sidebar').getByRole('button', { name: 'Manager', exact: true })).toHaveCount(0);

      // Direct navigation to #/admin must stay in User App and never render AdminConsole
      await page.goto('/#/admin');
      await expect(page.locator('#app-sidebar')).toBeVisible({ timeout: 15_000 });
      await expect(page.getByText('Admin Governance')).toHaveCount(0);
      await expect(page.getByRole('heading', { name: 'Trung tâm Quản trị Hệ thống' })).toHaveCount(0);

      // Direct navigation to #/manager must stay in User App and never render ManagerConsole
      await page.goto('/#/manager');
      await expect(page.locator('#app-sidebar')).toBeVisible({ timeout: 15_000 });
      await expect(page.getByText('Manager Operations')).toHaveCount(0);
      await expect(page.getByRole('heading', { name: 'Tổng quan Vận hành & Kiểm duyệt' })).toHaveCount(0);

      expect(pageErrors).toEqual([]);
    } finally {
      await user.cleanup();
    }
  });

  test('MANAGER enters ManagerConsole and handles a Report and a Support Ticket end-to-end', async ({
    page,
  }) => {
    const tag = crypto.randomBytes(3).toString('hex').toUpperCase();
    const userA = await acquireTestAccount('USER_A', { displayName: `Reporter ${tag}` });
    const userB = await acquireTestAccount('USER_B', { displayName: `Partner ${tag}` });
    const manager = await acquireTestAccount('MANAGER', { displayName: `OpsManager ${tag}` });

    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      const [tokA, tokB] = await Promise.all([
        apiLogin(userA.login, userA.password),
        apiLogin(userB.login, userB.password),
      ]);

      const activeCouple = await apiGetCurrentCouple(tokA.accessToken);
      if (!activeCouple) {
        await apiPairUsers(tokA.accessToken, tokB.accessToken, userB.auraId);
      }

      // Seed a real Memory + Report + Support Ticket via User A
      const memoryTitle = `Kỷ niệm bị báo cáo ${tag}`;
      const reportDescription = `Nội dung cần kiểm duyệt E2E ${tag}`;
      const ticketSubject = `Yêu cầu hỗ trợ E2E ${tag}`;
      const ticketMessage = `Xin hỗ trợ xử lý sự cố kỹ thuật ${tag}`;

      const memory = await apiCreateMemory(tokA.accessToken, {
        title: memoryTitle,
        locationName: 'Hà Nội',
        memoryDate: '2026-02-14',
        type: 'Visited',
        visibility: 'CoupleOnly',
        note: 'Nội dung kiểm thử hàng đợi Manager',
      });

      await apiCreateReport(tokA.accessToken, {
        targetType: 'Memory',
        targetId: memory.id,
        reasonCode: 'INAPPROPRIATE',
        description: reportDescription,
      });

      await apiCreateSupportTicket(tokA.accessToken, {
        subject: ticketSubject,
        message: ticketMessage,
        priority: 'High',
      });

      // Login as MANAGER and enter ManagerConsole
      await gotoLanding(page);
      await loginViaUi(page, manager.login, manager.password);
      await enterOpsWorkspace(page, 'manager');

      await expect(page.getByText('Manager Operations')).toBeVisible();
      await expect(page.getByText('Báo cáo chờ xử lý')).toBeVisible();
      await expect(page.getByText('Yêu cầu hỗ trợ đang mở')).toBeVisible();

      // 1. Handle Report in ManagerReportsQueueView
      await page.getByRole('button', { name: 'Kiểm duyệt Báo cáo' }).click();
      await expect(page).toHaveURL(/#\/manager\/reports$/);

      const reportSearch = page.getByPlaceholder('Tìm mã lý do, email...');
      await expect(reportSearch).toBeVisible({ timeout: 15_000 });
      await reportSearch.fill(userA.email);
      await reportSearch.press('Enter');

      const reportQueueItem = page.locator('button').filter({ hasText: memoryTitle }).first();
      await expect(reportQueueItem).toBeVisible({ timeout: 15_000 });
      await reportQueueItem.click();

      await expect(page.getByText(reportDescription)).toBeVisible({ timeout: 15_000 });

      await page.getByRole('button', { name: 'Nhận xử lý' }).click();
      await expect(page.getByText('Đã nhận xử lý báo cáo.')).toBeVisible({ timeout: 15_000 });

      const internalNote = `Ghi chú nội bộ Manager ${tag}`;
      const noteInput = page.getByPlaceholder('Viết ghi chú nội bộ cho team...');
      await noteInput.fill(internalNote);
      await noteInput.press('Enter');
      await expect(page.getByText('Đã thêm ghi chú nội bộ.')).toBeVisible({ timeout: 15_000 });
      await expect(page.getByText(internalNote)).toBeVisible();

      await page
        .getByPlaceholder(/Ghi chú kết quả/)
        .fill(`Đã kiểm tra và xử lý hoàn tất báo cáo ${tag}`);
      await page.getByRole('button', { name: 'Lưu trạng thái báo cáo' }).click();
      await expect(page.getByText('Đã chuyển trạng thái báo cáo sang Resolved.')).toBeVisible({
        timeout: 15_000,
      });

      // 2. Handle Support Ticket in ManagerSupportTicketsView
      await page.getByRole('button', { name: 'Hỗ trợ (Tickets)' }).click();
      await expect(page).toHaveURL(/#\/manager\/tickets$/);

      const ticketSearch = page.getByPlaceholder('Tìm tiêu đề, email...');
      await expect(ticketSearch).toBeVisible({ timeout: 15_000 });
      await ticketSearch.fill(ticketSubject);
      await ticketSearch.press('Enter');

      const ticketQueueItem = page.locator('button').filter({ hasText: ticketSubject }).first();
      await expect(ticketQueueItem).toBeVisible({ timeout: 15_000 });
      await ticketQueueItem.click();

      await expect(page.getByText(ticketMessage)).toBeVisible({ timeout: 15_000 });

      await page.getByRole('button', { name: 'Nhận xử lý' }).click();
      await expect(page.getByText('Đã nhận xử lý ticket.')).toBeVisible({ timeout: 15_000 });

      const staffReply = `Đội ngũ Aura đã kiểm tra và hỗ trợ xong yêu cầu ${tag}.`;
      await page.getByPlaceholder('Nhập phản hồi gửi tới người dùng...').fill(staffReply);
      await page.getByRole('button', { name: 'Gửi', exact: true }).click();
      await expect(page.getByText('Đã gửi phản hồi cho người dùng.')).toBeVisible({ timeout: 15_000 });
      await expect(page.getByText(staffReply)).toBeVisible();

      // Transition ticket status to Resolved (select the detail status dropdown, not the list filter)
      const statusSelect = page
        .locator('select')
        .filter({ has: page.locator('option[value="Resolved"]') })
        .filter({ hasNot: page.locator('option[value=""]') })
        .first();
      await statusSelect.selectOption('Resolved');
      await expect(page.getByText('Đã cập nhật thông tin ticket.')).toBeVisible({ timeout: 15_000 });

      expect(pageErrors).toEqual([]);
    } finally {
      await userA.cleanup();
      await userB.cleanup();
      await manager.cleanup();
    }
  });

  test('ADMIN enters AdminConsole overview, verifies self-lock guard, exports Audit Logs CSV, and changes password from OpsShell', async ({
    page,
  }) => {
    const tag = crypto.randomBytes(3).toString('hex').toUpperCase();
    const admin = await acquireTestAccount('ADMIN', { displayName: `SysAdmin ${tag}` });
    const originalPassword = admin.password;
    const newPassword = generateEphemeralPassword();
    let passwordChanged = false;

    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      await gotoLanding(page);
      await loginViaUi(page, admin.login, originalPassword);
      await enterOpsWorkspace(page, 'admin');

      // 1. Verify Admin Overview renders KPIs
      await expect(page.getByText('Admin Governance')).toBeVisible();
      await expect(page.getByText('Tổng người dùng')).toBeVisible();
      await expect(page.getByText('Nhật ký Audit (24 giờ qua)')).toBeVisible();

      // 2. Verify ADMIN cannot lock or soft-delete themselves (UI disabled + BE 409 ADMIN_SELF_ACTION_BLOCKED)
      await page.getByRole('button', { name: 'Quản lý Người dùng' }).click();
      await expect(page).toHaveURL(/#\/admin\/users$/);

      const userSearch = page.getByPlaceholder('Email, username, tên, Aura ID...');
      await expect(userSearch).toBeVisible({ timeout: 15_000 });
      await userSearch.fill(admin.email);
      await userSearch.press('Enter');

      const selfRow = page.locator('tbody tr').filter({ hasText: admin.email }).first();
      await expect(selfRow).toBeVisible({ timeout: 15_000 });
      await selfRow.click();

      await expect(page.getByRole('heading', { name: 'Hồ sơ quản trị người dùng' })).toBeVisible({
        timeout: 15_000,
      });

      const lockSelfBtn = page.getByRole('button', { name: 'Khóa tài khoản' });
      await expect(lockSelfBtn).toBeVisible();
      await expect(lockSelfBtn).toBeDisabled();
      await expect(lockSelfBtn).toHaveAttribute('title', 'Không thể tự khóa tài khoản của chính mình');

      const deleteSelfBtn = page.getByRole('button', { name: 'Xóa mềm (Soft Delete)' });
      await expect(deleteSelfBtn).toBeVisible();
      await expect(deleteSelfBtn).toBeDisabled();
      await expect(deleteSelfBtn).toHaveAttribute('title', 'Không thể tự xóa tài khoản của chính mình');

      // Backend defense-in-depth check: direct lock API against self returns 409
      const adminTokens = await apiLogin(admin.login, originalPassword);
      const selfLockApiRes = await apiFetch(`/api/admin/users/${admin.id}/lock`, {
        method: 'POST',
        token: adminTokens.accessToken,
        body: { reason: 'E2E self lock must be blocked' },
        allowStatuses: [409],
      });
      expect(selfLockApiRes.status).toBe(409);

      // Close slide-over drawer
      await page.locator('div.fixed.inset-0.z-50').click({ position: { x: 10, y: 10 } });
      await expect(page.getByRole('heading', { name: 'Hồ sơ quản trị người dùng' })).toHaveCount(0);

      // 3. Export Audit Logs CSV and verify real download + CSV content
      await page.getByRole('button', { name: 'Nhật ký Audit' }).click();
      await expect(page).toHaveURL(/#\/admin\/audit$/);
      await expect(page.locator('table tbody tr').first()).toBeVisible({ timeout: 15_000 });

      const exportResponsePromise = page.waitForResponse(
        (res) =>
          res.request().method() === 'GET' &&
          res.url().includes('/api/admin/audit-logs/export') &&
          res.url().includes('format=csv'),
      );
      const downloadPromise = page.waitForEvent('download');

      await page.getByRole('button', { name: 'CSV', exact: true }).click();

      const [exportRes, download] = await Promise.all([exportResponsePromise, downloadPromise]);
      expect(exportRes.status()).toBe(200);
      expect(exportRes.headers()['content-type'] ?? '').toMatch(/text\/csv/i);
      expect(download.suggestedFilename()).toMatch(/^audit-logs-\d{4}-\d{2}-\d{2}\.csv$/);

      const downloadedPath = await download.path();
      expect(downloadedPath).toBeTruthy();
      const csvContent = fs.readFileSync(downloadedPath!, 'utf8');
      const csvLines = csvContent
        .split(/\r?\n/)
        .map((line) => line.trim())
        .filter((line) => line.length > 0);
      expect(csvLines.length).toBeGreaterThanOrEqual(2);
      expect(csvLines[0]).toMatch(/action/i);
      expect(csvLines[0]).toMatch(/entity/i);

      // 4. Change password from OpsShell top header
      await page.locator('header').getByRole('button', { name: 'Đổi mật khẩu' }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog).toBeVisible();
      await expect(dialog.getByRole('heading', { name: 'Đổi mật khẩu bảo mật' })).toBeVisible();

      await dialog.locator('#change-pwd-current').fill(originalPassword);
      await dialog.locator('#change-pwd-new').fill(newPassword);
      await dialog.locator('#change-pwd-confirm').fill(newPassword);
      await dialog.getByRole('button', { name: 'Xác nhận đổi mật khẩu' }).click();

      passwordChanged = true;

      // Redirected back to Login with security notice, cleared hash, and cleared auth storage
      await expect(
        page.getByText('Đổi mật khẩu thành công. Vì lý do bảo mật, vui lòng đăng nhập lại bằng mật khẩu mới.'),
      ).toBeVisible({ timeout: 15_000 });
      expect(page.url()).not.toContain('#/admin');
      const storedAfterChange = await page.evaluate(() => localStorage.getItem('aura_auth_session_v1'));
      expect(storedAfterChange).toBeNull();

      // Old password must fail; new password must succeed and enter AdminConsole again
      await loginViaUi(page, admin.login, originalPassword);
      await expect(page.locator('p.bg-error-container')).toBeVisible({ timeout: 10_000 });

      await loginViaUi(page, admin.login, newPassword);
      await enterOpsWorkspace(page, 'admin');
      await expect(page.getByRole('heading', { name: 'Trung tâm Quản trị Hệ thống' })).toBeVisible();

      expect(pageErrors).toEqual([]);
    } finally {
      if (passwordChanged && !admin.isDisposable) {
        try {
          const freshTokens = await apiLogin(admin.login, newPassword);
          await apiChangePassword(freshTokens.accessToken, newPassword, originalPassword);
        } catch {
          // Best-effort restore for shared env admin account
        }
      }
      await admin.cleanup();
    }
  });

  test('regular USER cold-loading /#/admin, /#/admin/users, and /#/manager/reports is blocked without loading ops chunks and normalizes hash to #/app/...', async ({
    page,
  }) => {
    const user = await acquireTestAccount('USER');
    const pageErrors: string[] = [];
    const coldLoadRequests: string[] = [];

    page.on('pageerror', (err) => pageErrors.push(err.message));
    page.on('request', (req) => coldLoadRequests.push(req.url()));

    try {
      await gotoLanding(page);
      await loginViaUi(page, user.login, user.password);
      await enterUserDashboard(page);

      for (const blockedHash of ['/#/admin', '/#/admin/users', '/#/manager/reports'] as const) {
        await page.goto('about:blank');
        coldLoadRequests.length = 0;

        await page.goto(blockedHash);
        await expect(page.locator('#app-sidebar')).toBeVisible({ timeout: 15_000 });
        await expect(page).toHaveURL(/#\/app\/dashboard$/i, { timeout: 15_000 });

        await expect(page.getByText('Admin Governance')).toHaveCount(0);
        await expect(page.getByRole('heading', { name: 'Trung tâm Quản trị Hệ thống' })).toHaveCount(0);
        await expect(page.getByText('Manager Operations')).toHaveCount(0);
        await expect(page.getByRole('heading', { name: 'Tổng quan Vận hành & Kiểm duyệt' })).toHaveCount(0);

        const perfUrls = await page.evaluate(() =>
          performance.getEntriesByType('resource').map((entry) => entry.name),
        );
        const allUrls = Array.from(new Set([...coldLoadRequests, ...perfUrls]));

        const loadedUserChunks = allUrls.filter((u) => /(DashboardScreen|Sidebar|LandingScreen)/i.test(u));
        expect(loadedUserChunks.length).toBeGreaterThan(0);

        const opsChunkRequests = allUrls.filter((u) =>
          /(AdminConsole|\/components\/admin\/|ManagerConsole|\/components\/manager\/)/i.test(u),
        );
        expect(opsChunkRequests, `Unexpected ops chunk requests on ${blockedHash}`).toEqual([]);
      }

      expect(pageErrors).toEqual([]);
    } finally {
      await user.cleanup();
    }
  });

  test('ADMIN deep-link hash navigation (#/admin/users, #/admin/roles) syncs UI and invalid #/admin/khong-ton-tai normalizes back to valid tab', async ({
    page,
  }) => {
    const tag = crypto.randomBytes(3).toString('hex').toUpperCase();
    const admin = await acquireTestAccount('ADMIN', { displayName: `HashAdmin ${tag}` });
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      await gotoLanding(page);
      await loginViaUi(page, admin.login, admin.password);
      await enterOpsWorkspace(page, 'admin');

      await page.goto('/#/admin/users');
      await expect(page).toHaveURL(/#\/admin\/users$/);
      await expect(page.getByPlaceholder('Email, username, tên, Aura ID...')).toBeVisible({
        timeout: 15_000,
      });

      await page.goto('/#/admin/roles');
      await expect(page).toHaveURL(/#\/admin\/roles$/);
      await expect(
        page.getByRole('heading', { name: 'Ma trận Phân quyền RBAC (Roles × Permissions)' }),
      ).toBeVisible({ timeout: 15_000 });

      // Invalid sub-tab hash during active session normalizes back to current valid tab without UI drift
      await page.goto('/#/admin/khong-ton-tai');
      await expect(page).toHaveURL(/#\/admin\/roles$/, { timeout: 15_000 });
      await expect(
        page.getByRole('heading', { name: 'Ma trận Phân quyền RBAC (Roles × Permissions)' }),
      ).toBeVisible();

      // Cold-loading an invalid sub-tab hash also normalizes to a valid default tab (#/admin/overview)
      await page.goto('about:blank');
      await page.goto('/#/admin/khong-ton-tai');
      await expect(page.getByRole('heading', { name: 'Trung tâm Quản trị Hệ thống' })).toBeVisible({
        timeout: 15_000,
      });
      await expect(page).toHaveURL(/#\/admin\/overview$/, { timeout: 15_000 });
      await expect(page.getByText('Tổng người dùng')).toBeVisible({ timeout: 15_000 });

      expect(pageErrors).toEqual([]);
    } finally {
      await admin.cleanup();
    }
  });
});
