import { expect, Page, test } from '@playwright/test';
import {
  enterGuestDemoMode,
  enterUserDashboard,
  gotoLanding,
  loginViaUi,
  openUserNavTab,
  openUserProfile,
} from './helpers/auth';
import { acquireTestAccount } from './helpers/seed';

async function assertZeroHorizontalOverflow(
  page: Page,
  label: string,
  tolerancePx = 0,
): Promise<void> {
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
    `Horizontal overflow on ${label} (documentElement: ${metrics.docScrollWidth}px > ${metrics.docClientWidth + tolerancePx}px)`,
  ).toBeLessThanOrEqual(metrics.docClientWidth + tolerancePx);
  expect(
    metrics.bodyScrollWidth,
    `Horizontal overflow on ${label} (body: ${metrics.bodyScrollWidth}px > ${metrics.bodyClientWidth + tolerancePx}px)`,
  ).toBeLessThanOrEqual(metrics.bodyClientWidth + tolerancePx);
}

async function assertBottomNavDoesNotObscureContent(
  page: Page,
  label: string,
  options?: { requireInteractiveControls?: boolean },
): Promise<void> {
  const bottomNav = page.locator('nav.fixed.bottom-0');
  await expect(bottomNav).toBeVisible();

  const layoutCheck = await page.evaluate(() => {
    const nav = document.querySelector('nav.fixed.bottom-0');
    const scroller = document.querySelector('main div.overflow-y-auto');
    if (!nav || !scroller) {
      return {
        ok: false,
        reason: 'Missing bottom nav or scroll container',
        interactiveCount: 0,
        lowestBottom: 0,
        navTop: 0,
        lowestLabel: '',
      };
    }

    scroller.scrollTop = scroller.scrollHeight;
    const navRect = nav.getBoundingClientRect();
    const interactiveSelectors = 'button:not([disabled]), a[href], input:not([type="hidden"]), select, textarea';
    const elements = Array.from(scroller.querySelectorAll<HTMLElement>(interactiveSelectors));

    let interactiveCount = 0;
    let lowestBottom = 0;
    let lowestLabel = '';
    for (const el of elements) {
      const style = window.getComputedStyle(el);
      if (style.display === 'none' || style.visibility === 'hidden') continue;
      const rect = el.getBoundingClientRect();
      if (rect.width <= 0 || rect.height <= 0) continue;
      interactiveCount += 1;
      if (rect.bottom > lowestBottom) {
        lowestBottom = rect.bottom;
        lowestLabel = (el.textContent || el.getAttribute('aria-label') || el.tagName).trim().slice(0, 40);
      }
    }

    return {
      ok: lowestBottom <= navRect.top + 1,
      interactiveCount,
      lowestBottom: Math.round(lowestBottom),
      navTop: Math.round(navRect.top),
      lowestLabel,
    };
  });

  if (options?.requireInteractiveControls) {
    expect(
      layoutCheck.interactiveCount,
      `Expected interactive controls inside scroll container on ${label}, found 0`,
    ).toBeGreaterThan(0);
  }

  expect(
    layoutCheck.ok,
    `Bottom nav obscured interactive element "${layoutCheck.lowestLabel}" on ${label} (lowestBottom=${layoutCheck.lowestBottom}px > navTop=${layoutCheck.navTop}px)`,
  ).toBe(true);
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

  test('Tablet (768x1024) viewport has zero horizontal overflow and bottom nav does not obscure interactive elements', async ({
    browser,
  }) => {
    const user = await acquireTestAccount('USER');
    const tabletContext = await browser.newContext({ viewport: { width: 768, height: 1024 } });
    const tabletPage = await tabletContext.newPage();
    const pageErrors: string[] = [];
    tabletPage.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      await gotoLanding(tabletPage);
      await assertZeroHorizontalOverflow(tabletPage, 'Tablet Landing (Connect)', 1);

      // Exercise Guest Demo tabs at 768x1024 so Dashboard/Map/Food/Plan/Piggy render full interactive controls
      await enterGuestDemoMode(tabletPage);
      await expect(tabletPage.getByRole('heading', { name: /Xin chào,/i })).toBeVisible({ timeout: 15_000 });
      const demoBottomNav = tabletPage.locator('nav.fixed.bottom-0');
      await expect(demoBottomNav).toBeVisible({ timeout: 15_000 });
      await expect(tabletPage.locator('#app-sidebar')).toBeHidden();
      await assertZeroHorizontalOverflow(tabletPage, 'Tablet Guest Demo Dashboard', 1);
      await assertBottomNavDoesNotObscureContent(tabletPage, 'Tablet Guest Demo Dashboard', {
        requireInteractiveControls: true,
      });

      const demoTabs: Array<{ label: 'Map' | 'Food' | 'Plan' | 'Piggy'; heading: RegExp | string }> = [
        { label: 'Map', heading: 'Bản đồ Kỷ niệm' },
        { label: 'Food', heading: 'Vòng Quay Ẩm Thực' },
        { label: 'Plan', heading: 'Kế Hoạch Hẹn Hò' },
        { label: 'Piggy', heading: /Heo Đất Chung \(Demo\)/i },
      ];
      for (const tab of demoTabs) {
        await demoBottomNav.getByRole('button', { name: tab.label, exact: true }).click();
        await expect(
          tabletPage.getByRole('heading', {
            name: tab.heading,
            ...(typeof tab.heading === 'string' ? { exact: true } : {}),
          }),
        ).toBeVisible({ timeout: 15_000 });
        await assertZeroHorizontalOverflow(tabletPage, `Tablet Guest Demo ${tab.label}`, 1);
        await assertBottomNavDoesNotObscureContent(tabletPage, `Tablet Guest Demo ${tab.label}`, {
          requireInteractiveControls: true,
        });
      }

      // Return from Guest Demo to Landing via mobile drawer
      await tabletPage.locator('header button').first().click();
      await tabletPage.getByRole('button', { name: 'Quay lại Trang ghép' }).click();
      await expect(tabletPage.getByRole('button', { name: 'Đăng Nhập', exact: true })).toBeVisible({
        timeout: 15_000,
      });

      await tabletPage.getByRole('button', { name: 'Đăng Nhập', exact: true }).click();
      await assertZeroHorizontalOverflow(tabletPage, 'Tablet Landing (Login)', 1);

      await tabletPage.getByRole('button', { name: 'Đăng Ký', exact: true }).click();
      await assertZeroHorizontalOverflow(tabletPage, 'Tablet Landing (Register)', 1);

      await loginViaUi(tabletPage, user.login, user.password);

      const pairedBtn = tabletPage.getByRole('button', { name: /Vào Dashboard của Chúng Mình/i });
      const soloBtn = tabletPage.getByRole('button', { name: /Tiến vào Dashboard \(Chờ ghép đôi\)/i });
      await Promise.race([
        pairedBtn.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
        soloBtn.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
      ]);
      if (await pairedBtn.isVisible()) {
        await pairedBtn.click();
      } else {
        await soloBtn.click();
      }

      const bottomNav = tabletPage.locator('nav.fixed.bottom-0');
      await expect(bottomNav).toBeVisible({ timeout: 15_000 });
      await expect(tabletPage.getByRole('heading', { name: /Xin chào,/i })).toBeVisible({ timeout: 15_000 });
      await expect(tabletPage.locator('#app-sidebar')).toBeHidden();
      await assertZeroHorizontalOverflow(tabletPage, 'Tablet Dashboard', 1);
      await assertBottomNavDoesNotObscureContent(tabletPage, 'Tablet Dashboard', {
        requireInteractiveControls: true,
      });

      for (const tabLabel of ['Map', 'Food', 'Plan', 'Piggy'] as const) {
        await bottomNav.getByRole('button', { name: tabLabel, exact: true }).click();
        await assertZeroHorizontalOverflow(tabletPage, `Tablet ${tabLabel}`, 1);
        await assertBottomNavDoesNotObscureContent(tabletPage, `Tablet ${tabLabel}`);
      }

      // Open drawer -> Support & Profile
      await tabletPage.locator('header button').first().click();
      await tabletPage.getByRole('button', { name: 'Hỗ trợ & Báo cáo' }).click();
      await expect(tabletPage.getByRole('heading', { name: 'Hỗ trợ & Báo cáo' })).toBeVisible({
        timeout: 15_000,
      });
      await assertZeroHorizontalOverflow(tabletPage, 'Tablet Support', 1);
      await assertBottomNavDoesNotObscureContent(tabletPage, 'Tablet Support', {
        requireInteractiveControls: true,
      });

      await tabletPage.locator('header button').first().click();
      await tabletPage.getByRole('button', { name: 'Chỉnh sửa hồ sơ cá nhân' }).click();
      await expect(tabletPage.getByRole('heading', { name: 'Hồ sơ cá nhân' })).toBeVisible({
        timeout: 15_000,
      });
      await assertZeroHorizontalOverflow(tabletPage, 'Tablet Profile', 1);
      await assertBottomNavDoesNotObscureContent(tabletPage, 'Tablet Profile', {
        requireInteractiveControls: true,
      });

      expect(pageErrors).toEqual([]);
    } finally {
      await tabletContext.close();
      await user.cleanup();
    }
  });

  test('Guest Demo and Landing never load vendor-signalr eagerly', async ({
    page,
  }) => {
    const requestedUrls: string[] = [];
    const pageErrors: string[] = [];

    page.on('request', (req) => requestedUrls.push(req.url()));
    page.on('pageerror', (err) => pageErrors.push(err.message));

    await gotoLanding(page);
    await expect(page.getByRole('button', { name: /Vào thử Dashboard \(Chế độ xem\)/i })).toBeVisible({
      timeout: 15_000,
    });

    await enterGuestDemoMode(page);
    await openUserNavTab(page, 'map');
    await expect(page.getByRole('heading', { name: 'Bản đồ Kỷ niệm' })).toBeVisible({ timeout: 15_000 });
    await openUserNavTab(page, 'food');
    await expect(page.getByRole('heading', { name: 'Vòng Quay Ẩm Thực' })).toBeVisible({ timeout: 15_000 });
    await openUserNavTab(page, 'planner');
    await expect(page.getByRole('heading', { name: 'Kế Hoạch Hẹn Hò', exact: true })).toBeVisible({
      timeout: 15_000,
    });
    await openUserNavTab(page, 'piggy');
    await expect(page.getByRole('heading', { name: /Heo Đất Chung \(Demo\)/i })).toBeVisible({
      timeout: 15_000,
    });

    const perfResourceUrls = await page.evaluate(() =>
      performance.getEntriesByType('resource').map((entry) => entry.name),
    );
    const allUrls = Array.from(new Set([...requestedUrls, ...perfResourceUrls]));

    const loadedGuestChunks = allUrls.filter((u) =>
      /(LandingScreen|DashboardScreen|MemoryMapScreen|FoodRouletteScreen|PiggyBankScreen)/i.test(u),
    );
    expect(loadedGuestChunks.length).toBeGreaterThan(0);

    const signalrRequests = allUrls.filter((u) =>
      /(vendor-signalr|@microsoft_signalr|@microsoft\/signalr)/i.test(u),
    );
    expect(signalrRequests, `Unexpected SignalR requests in Guest Demo/Landing: ${signalrRequests.join(', ')}`).toEqual([]);
    expect(pageErrors).toEqual([]);
  });
});
