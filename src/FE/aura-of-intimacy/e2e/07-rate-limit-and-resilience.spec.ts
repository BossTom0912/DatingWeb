import { expect, test } from '@playwright/test';
import {
  enterUserDashboard,
  gotoLanding,
  loginViaUi,
  openUserNavTab,
} from './helpers/auth';
import { acquireTestAccount } from './helpers/seed';

/**
 * Isolated E2E backend sets RateLimiting PermitLimit=200 to prevent false 429s across test suites.
 * These tests authenticate against the real backend (never mocking production auth), then apply a
 * controlled route intercept ONLY for the targeted 429 response (`/api/users/by-aura/**`) and
 * lazy chunk network-abort cases.
 */
test.describe('07 - Rate Limit (429) & Chunk Resilience', () => {
  test('displays friendly Vietnamese wait-seconds error on HTTP 429 (COMMON_RATE_LIMITED + Retry-After) without crashing', async ({
    page,
  }) => {
    const user = await acquireTestAccount('USER');
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      await gotoLanding(page);
      await loginViaUi(page, user.login, user.password);

      const auraLookupInput = page.getByPlaceholder('Ví dụ: AURA-8829');
      await expect(auraLookupInput).toBeVisible({ timeout: 15_000 });

      await page.route('**/api/users/by-aura/**', async (route) => {
        if (route.request().method() === 'OPTIONS') {
          await route.fulfill({
            status: 204,
            headers: {
              'Access-Control-Allow-Origin': '*',
              'Access-Control-Allow-Methods': 'GET, OPTIONS',
              'Access-Control-Allow-Headers': 'Authorization, Content-Type',
            },
          });
          return;
        }

        await route.fulfill({
          status: 429,
          headers: {
            'Content-Type': 'application/json',
            'Retry-After': '42',
            'Access-Control-Allow-Origin': '*',
            'Access-Control-Expose-Headers': 'Retry-After',
          },
          body: JSON.stringify({
            success: false,
            message: 'Too many requests',
            data: null,
            errors: [
              {
                code: 'COMMON_RATE_LIMITED',
                message: 'Rate limit exceeded',
                details: null,
              },
            ],
          }),
        });
      });

      await auraLookupInput.fill('AURA-429TEST');
      await page.getByRole('button', { name: 'Tìm', exact: true }).click();

      await expect(
        page.getByText('Bạn thao tác quá nhanh. Vui lòng đợi 42 giây rồi thử lại nhé.'),
      ).toBeVisible({ timeout: 10_000 });

      // App stays mounted and interactive (no white-screen crash)
      await expect(page.locator('#root')).toBeVisible();
      await expect(page.getByRole('button', { name: 'Tìm', exact: true })).toBeEnabled();

      await page.unroute('**/api/users/by-aura/**');
      expect(pageErrors).toEqual([]);
    } finally {
      await user.cleanup();
    }
  });

  test('ChunkErrorBoundary renders safe fallback UI with reload button when lazy chunk import fails', async ({
    page,
  }) => {
    const user = await acquireTestAccount('USER');
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    const chunkPattern = /MemoryMapScreen/i;

    try {
      await gotoLanding(page);
      await loginViaUi(page, user.login, user.password);
      await enterUserDashboard(page);

      // Abort only the lazy MemoryMapScreen chunk (dev .tsx or prod .js) to simulate network failure
      await page.route(chunkPattern, (route) => route.abort('failed'));

      await openUserNavTab(page, 'map');

      const alert = page.getByRole('alert');
      await expect(alert).toBeVisible({ timeout: 15_000 });
      await expect(alert.getByRole('heading', { name: 'Không thể tải Bản đồ Kỷ niệm' })).toBeVisible();
      await expect(
        alert.getByText(/Kết nối mạng có thể đang bị gián đoạn hoặc ứng dụng vừa được cập nhật phiên bản mới/),
      ).toBeVisible();

      const reloadBtn = alert.getByRole('button', { name: 'Tải lại trang' });
      const retryBtn = alert.getByRole('button', { name: 'Thử lại' });
      await expect(reloadBtn).toBeVisible();
      await expect(reloadBtn).toBeEnabled();
      await expect(retryBtn).toBeVisible();

      // Switching to another tab still works cleanly without white-screen crash
      await openUserNavTab(page, 'food');
      await expect(page.getByRole('heading', { name: /Vòng Quay Ẩm Thực|Hôm nay ăn gì/i })).toBeVisible({
        timeout: 15_000,
      });

      // Return to failed tab, restore network, and verify reload button recovers the app cleanly
      await openUserNavTab(page, 'map');
      await expect(page.getByRole('alert')).toBeVisible({ timeout: 15_000 });

      await page.unroute(chunkPattern);
      await page.getByRole('alert').getByRole('button', { name: 'Tải lại trang' }).click();

      await expect(page.locator('#app-sidebar')).toBeVisible({ timeout: 15_000 });
      expect(pageErrors).toEqual([]);
    } finally {
      await user.cleanup();
    }
  });
});
