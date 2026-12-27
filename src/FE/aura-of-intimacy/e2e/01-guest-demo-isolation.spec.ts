import { expect, test } from '@playwright/test';
import { getE2eApiUrl } from './helpers/env';
import { enterGuestDemoMode, gotoLanding, openUserNavTab, openUserProfile } from './helpers/auth';

test.describe('01 - Guest Demo Mode Isolation', () => {
  test('exercises all 4 core features in Xem thử (Demo) mode with 0 /api/* or /hubs/* requests', async ({
    page,
  }) => {
    const apiBaseUrl = getE2eApiUrl();
    const apiOrHubRequests: Array<{ method: string; url: string }> = [];
    const pageErrors: string[] = [];

    page.on('request', (request) => {
      const reqUrl = request.url();
      let pathname = '';
      try {
        pathname = new URL(reqUrl).pathname;
      } catch {
        // ignore unparseable URLs
      }

      const isApiPath = /^\/api(\/|$)/i.test(pathname);
      const isHubPath = /^\/hubs(\/|$)/i.test(pathname);
      const isApiOriginCall =
        apiBaseUrl &&
        reqUrl.startsWith(apiBaseUrl) &&
        (isApiPath || isHubPath || !/\.(js|css|svg|png|jpg|jpeg|webp|woff2?|ico)(\?|$)/i.test(pathname));

      if (isApiPath || isHubPath || isApiOriginCall) {
        apiOrHubRequests.push({ method: request.method(), url: reqUrl });
      }
    });

    page.on('pageerror', (err) => {
      pageErrors.push(err.message);
    });

    await gotoLanding(page);
    await enterGuestDemoMode(page);

    // Verify Demo state flags in localStorage and Dashboard demo content
    const demoFlags = await page.evaluate(() => ({
      demoMode: localStorage.getItem('aura_demo_mode_v1'),
      authSession: localStorage.getItem('aura_auth_session_v1'),
    }));
    expect(demoFlags.demoMode).toBe('true');
    expect(demoFlags.authSession).toBeNull();
    await expect(page.getByText('Xin chào, Minh & Thảo')).toBeVisible();

    // 1. Memory Map feature
    await openUserNavTab(page, 'map');
    await expect(page.getByRole('heading', { name: 'Bản đồ Kỷ niệm' })).toBeVisible();
    await page.getByRole('button', { name: 'Thêm địa điểm kỷ niệm mới' }).click();
    await expect(page.getByRole('heading', { name: /Lưu Kỷ Niệm Mới/i })).toBeVisible();

    await page.getByPlaceholder('Ví dụ: Đỉnh Langbiang').fill('Hồ Xuân Hương Demo');
    await page.getByPlaceholder('Ví dụ: Lâm Đồng').fill('Đà Lạt');
    await page.getByRole('button', { name: 'Lưu kỷ niệm ngay' }).click();

    const memoryCardHeading = page.getByRole('heading', { name: 'Hồ Xuân Hương Demo' });
    await expect(memoryCardHeading).toBeVisible();
    await memoryCardHeading.click();
    await expect(page.getByRole('button', { name: 'Đóng' })).toBeVisible();
    await expect(page.getByText('Đà Lạt').first()).toBeVisible();

    // 2. Food Roulette feature
    await openUserNavTab(page, 'food');
    await expect(page.getByRole('heading', { name: 'Vòng Quay Ẩm Thực' })).toBeVisible();

    await page.getByRole('button', { name: 'Thêm món' }).first().click();
    await page.getByPlaceholder('Tên món ăn (Ví dụ: Gà Rán)').fill('Bánh Tráng Nướng');
    await page.locator('form button[type="submit"]').filter({ hasText: /^Thêm$/ }).click();
    await expect(page.getByText('Bánh Tráng Nướng')).toBeVisible();

    await page.getByRole('button', { name: 'Quay ngay' }).click();
    await expect(page.getByRole('heading', { name: 'Chốt rồi nhé!' })).toBeVisible({ timeout: 10_000 });
    await page.getByRole('button', { name: /Tuyệt vời, đi thôi/i }).click();
    await expect(page.getByText('Lần cuối ăn gì?')).toBeVisible();
    await expect(page.getByText('Bánh Tráng Nướng').first()).toBeVisible();

    // 3. Date Planner feature
    await openUserNavTab(page, 'planner');
    await expect(page.getByRole('heading', { name: 'Kế Hoạch Hẹn Hò', exact: true })).toBeVisible();

    await page.getByRole('button', { name: /Tạo kế hoạch hẹn hò mẫu \(Demo\)/i }).click();
    await expect(page.getByRole('heading', { name: 'Dạo phố & Ăn tối lãng mạn' })).toBeVisible();

    const checklist1 = page.getByLabel('Mang theo máy ảnh phim');
    const checklist2 = page.getByLabel('Đặt bàn trước 18:00');
    await checklist1.check();
    await expect(page.getByText('50%')).toBeVisible();
    await checklist2.check();
    await expect(page.getByText('100%')).toBeVisible();

    await page.getByPlaceholder('Cảm xúc của bạn...').fill('Buổi tối đi dạo thật vui!');
    await page.getByRole('button', { name: 'Lưu khoảnh khắc ngọt ngào' }).click();
    await expect(page.getByText('"Buổi tối đi dạo thật vui!"')).toBeVisible();

    // 4. Piggy Bank feature
    await openUserNavTab(page, 'piggy');
    await expect(page.getByRole('heading', { name: /Heo Đất Chung \(Demo\)/i })).toBeVisible();

    await page.getByPlaceholder('Số tiền...').fill('250000');
    await page.getByPlaceholder('Ghi chú...').fill('Quỹ kem bơ Đà Lạt');
    await page.getByRole('button', { name: 'Ghi nhận Demo' }).click();

    await expect(page.getByText(/Quỹ kem bơ Đà Lạt/)).toBeVisible();
    await expect(page.getByText('+250.000đ')).toBeVisible();

    // Verify Profile security control stays disabled in Demo mode
    await openUserProfile(page);
    await expect(page.getByRole('heading', { name: 'Bảo mật tài khoản' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Đổi mật khẩu' })).toBeDisabled();

    // Verify demo state is isolated under aura_demo_state_v1 only
    const persistedDemoState = await page.evaluate(() => localStorage.getItem('aura_demo_state_v1'));
    expect(persistedDemoState).toContain('Hồ Xuân Hương Demo');
    expect(persistedDemoState).toContain('Bánh Tráng Nướng');
    expect(persistedDemoState).toContain('Buổi tối đi dạo thật vui!');

    expect(pageErrors).toEqual([]);
    expect(apiOrHubRequests).toEqual([]);
  });
});
