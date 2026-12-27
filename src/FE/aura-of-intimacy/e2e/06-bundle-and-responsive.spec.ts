import { expect, Page, test } from '@playwright/test';
import {
  enterUserDashboard,
  gotoLanding,
  loginViaUi,
  openUserNavTab,
  openUserProfile,
} from './helpers/auth';
import { acquireTestAccount } from './helpers/seed';

async function assertZeroHorizontalOverflow(page: Page, label: string): Promise<void> {
  // Let layout/transitions settle briefly before measuring scrollWidth vs clientWidth
  await page.waitForTimeout(150);
  const metrics = await page.evaluate(() => ({
    docScrollWidth: document.documentElement.scrollWidth,
    docClientWidth: document.documentElement.clientWidth,
    bodyScrollWidth: document.body.scrollWidth,
    bodyClientWidth: document.body.clientWidth,
    innerWidth: window.innerWidth,
  }));

  expect(
    metrics.docScrollWidth,
    `Horizontal overflow on ${label} (documentElement: ${metrics.docScrollWidth}px > ${metrics.docClientWidth}px)`,
  ).toBeLessThanOrEqual(metrics.docClientWidth);
  expect(
    metrics.bodyScrollWidth,
    `Horizontal overflow on ${label} (body: ${metrics.bodyScrollWidth}px > ${metrics.bodyClientWidth}px)`,
  ).toBeLessThanOrEqual(metrics.bodyClientWidth);
}

test.describe('06 - Bundle Isolation & Responsive Viewports', () => {
  test('regular USER session never loads the AdminConsole chunk across all tabs and #/admin redirect', async ({
    page,
  }) => {
    const user = await acquireTestAccount('USER');
    const requestedUrls: string[] = [];
    const pageErrors: string[] = [];

    page.on('request', (req) => requestedUrls.push(req.url()));
    page.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      await gotoLanding(page);
      await loginViaUi(page, user.login, user.password);
      await enterUserDashboard(page);

      // Exercise every lazy-loaded USER tab + Profile
      await openUserNavTab(page, 'map');
      await expect(page.getByRole('heading', { name: /Bản Đồ Kỷ Niệm|Bản đồ Kỷ niệm/i })).toBeVisible({
        timeout: 15_000,
      });

      await openUserNavTab(page, 'food');
      await expect(page.getByRole('heading', { name: /Hôm nay ăn gì|Vòng Quay Ẩm Thực/i })).toBeVisible({
        timeout: 15_000,
      });

      await openUserNavTab(page, 'planner');
      await expect(page.getByRole('heading', { name: 'Kế Hoạch Hẹn Hò' })).toBeVisible({ timeout: 15_000 });

      await openUserNavTab(page, 'piggy');
      await expect(page.getByRole('heading', { name: 'Sổ Tiết Kiệm Heo Đất' })).toBeVisible({
        timeout: 15_000,
      });

      await openUserNavTab(page, 'support');
      await expect(page.getByRole('heading', { name: 'Hỗ trợ & Báo cáo' })).toBeVisible({ timeout: 15_000 });

      await openUserProfile(page);

      // Also attempt navigating directly to #/admin — regular USER must still never fetch AdminConsole
      await page.goto('/#/admin');
      await expect(page.locator('#app-sidebar')).toBeVisible({ timeout: 15_000 });

      const perfResourceUrls = await page.evaluate(() =>
        performance.getEntriesByType('resource').map((entry) => entry.name),
      );
      const allUrls = Array.from(new Set([...requestedUrls, ...perfResourceUrls]));

      // Confirm our network capture saw real lazy FE chunks (non-vacuous check; works in both Vite dev & prod build)
      const loadedUserChunks = allUrls.filter((u) =>
        /(DashboardScreen|PiggyBankScreen|MemoryMapScreen|PersonalProfileScreen)/i.test(u),
      );
      expect(loadedUserChunks.length).toBeGreaterThan(0);

      // Assert AdminConsole (and admin subviews) were NEVER requested
      const adminChunkRequests = allUrls.filter((u) =>
        /(AdminConsole|\/components\/admin\/)/i.test(u),
      );
      expect(adminChunkRequests, `Unexpected AdminConsole requests: ${adminChunkRequests.join(', ')}`).toEqual([]);

      // Also verify ManagerConsole was never loaded for regular USER
      const managerChunkRequests = allUrls.filter((u) =>
        /(ManagerConsole|\/components\/manager\/)/i.test(u),
      );
      expect(managerChunkRequests, `Unexpected ManagerConsole requests: ${managerChunkRequests.join(', ')}`).toEqual([]);

      expect(pageErrors).toEqual([]);
    } finally {
      await user.cleanup();
    }
  });

  test('Mobile (390x844) and Desktop (1440x900) viewports have zero horizontal overflow across screens', async ({
    browser,
  }) => {
    const user = await acquireTestAccount('USER');

    const mobileContext = await browser.newContext({ viewport: { width: 390, height: 844 } });
    const desktopContext = await browser.newContext({ viewport: { width: 1440, height: 900 } });
    const mobilePage = await mobileContext.newPage();
    const desktopPage = await desktopContext.newPage();

    const pageErrors: string[] = [];
    mobilePage.on('pageerror', (err) => pageErrors.push(`mobile: ${err.message}`));
    desktopPage.on('pageerror', (err) => pageErrors.push(`desktop: ${err.message}`));

    try {
      // --- 1. MOBILE (390x844) ---
      await gotoLanding(mobilePage);
      await assertZeroHorizontalOverflow(mobilePage, 'Mobile Landing (Connect)');

      await mobilePage.getByRole('button', { name: 'Đăng Nhập', exact: true }).click();
      await assertZeroHorizontalOverflow(mobilePage, 'Mobile Landing (Login)');

      await mobilePage.getByRole('button', { name: 'Đăng Ký', exact: true }).click();
      await assertZeroHorizontalOverflow(mobilePage, 'Mobile Landing (Register)');

      await loginViaUi(mobilePage, user.login, user.password);

      // Enter Dashboard on Mobile (desktop #app-sidebar is hidden; mobile bottom nav is visible)
      const mobilePairedBtn = mobilePage.getByRole('button', { name: /Vào Dashboard của Chúng Mình/i });
      const mobileSoloBtn = mobilePage.getByRole('button', { name: /Tiến vào Dashboard \(Chờ ghép đôi\)/i });
      await Promise.race([
        mobilePairedBtn.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
        mobileSoloBtn.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
      ]);
      if (await mobilePairedBtn.isVisible()) {
        await mobilePairedBtn.click();
      } else {
        await mobileSoloBtn.click();
      }

      const mobileBottomNav = mobilePage.locator('nav.fixed.bottom-0');
      await expect(mobileBottomNav).toBeVisible({ timeout: 15_000 });
      await expect(mobilePage.locator('#app-sidebar')).toBeHidden();
      await assertZeroHorizontalOverflow(mobilePage, 'Mobile Dashboard');

      for (const tabLabel of ['Map', 'Food', 'Plan', 'Piggy'] as const) {
        await mobileBottomNav.getByRole('button', { name: tabLabel, exact: true }).click();
        await assertZeroHorizontalOverflow(mobilePage, `Mobile ${tabLabel}`);
      }

      // Open mobile drawer -> Support & Profile
      await mobilePage.locator('header button').first().click();
      await mobilePage.getByRole('button', { name: 'Hỗ trợ & Báo cáo' }).click();
      await expect(mobilePage.getByRole('heading', { name: 'Hỗ trợ & Báo cáo' })).toBeVisible({ timeout: 15_000 });
      await assertZeroHorizontalOverflow(mobilePage, 'Mobile Support');

      await mobilePage.locator('header button').first().click();
      await mobilePage.getByRole('button', { name: 'Chỉnh sửa hồ sơ cá nhân' }).click();
      await expect(mobilePage.getByRole('heading', { name: 'Hồ sơ cá nhân' })).toBeVisible({ timeout: 15_000 });
      await assertZeroHorizontalOverflow(mobilePage, 'Mobile Profile');

      // --- 2. DESKTOP (1440x900) ---
      await gotoLanding(desktopPage);
      await assertZeroHorizontalOverflow(desktopPage, 'Desktop Landing (Connect)');

      await loginViaUi(desktopPage, user.login, user.password);
      await enterUserDashboard(desktopPage);
      await expect(desktopPage.locator('#app-sidebar')).toBeVisible();
      await assertZeroHorizontalOverflow(desktopPage, 'Desktop Dashboard');

      for (const tab of ['map', 'food', 'planner', 'piggy', 'support'] as const) {
        await openUserNavTab(desktopPage, tab);
        await assertZeroHorizontalOverflow(desktopPage, `Desktop ${tab}`);
      }

      await openUserProfile(desktopPage);
      await assertZeroHorizontalOverflow(desktopPage, 'Desktop Profile');

      expect(pageErrors).toEqual([]);
    } finally {
      await mobileContext.close();
      await desktopContext.close();
      await user.cleanup();
    }
  });
});
