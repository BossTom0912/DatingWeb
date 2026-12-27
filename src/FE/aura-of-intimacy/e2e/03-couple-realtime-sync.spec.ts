import crypto from 'node:crypto';
import { expect, test } from '@playwright/test';
import { apiDisconnectCouple, apiGetCurrentCouple, apiLogin } from './helpers/api';
import { acquireTestAccount } from './helpers/seed';
import { enterUserDashboard, gotoLanding, loginViaUi, openUserNavTab } from './helpers/auth';

test.describe('03 - Couple Realtime Sync (2 BrowserContexts)', () => {
  test('pairs via Aura ID and syncs DatePlan / PiggyBank realtime + Memory / Food without F5 reload', async ({
    browser,
  }) => {
    const tag = crypto.randomBytes(3).toString('hex').toUpperCase();
    const userA = await acquireTestAccount('USER_A', { displayName: `UserA ${tag}` });
    const userB = await acquireTestAccount('USER_B', { displayName: `UserB ${tag}` });

    // If running against shared pre-existing env accounts that happen to be connected, disconnect cleanly first
    if (!userA.isDisposable || !userB.isDisposable) {
      const [tokA, tokB] = await Promise.all([
        apiLogin(userA.login, userA.password),
        apiLogin(userB.login, userB.password),
      ]);
      const coupleA = await apiGetCurrentCouple(tokA.accessToken);
      if (coupleA) {
        await apiDisconnectCouple(tokA.accessToken, tokB.accessToken, 'Pre-test cleanup for pairing E2E');
      }
    }

    const contextA = await browser.newContext();
    const contextB = await browser.newContext();
    const pageA = await contextA.newPage();
    const pageB = await contextB.newPage();

    const pageErrorsA: string[] = [];
    const pageErrorsB: string[] = [];
    pageA.on('pageerror', (err) => pageErrorsA.push(err.message));
    pageB.on('pageerror', (err) => pageErrorsB.push(err.message));

    try {
      // 1. Login User A & User B in two completely independent BrowserContexts
      await gotoLanding(pageA);
      await loginViaUi(pageA, userA.login, userA.password);
      await expect(pageA.getByText('Mã Ghép Đôi của bạn')).toBeVisible({ timeout: 15_000 });

      await gotoLanding(pageB);
      await loginViaUi(pageB, userB.login, userB.password);
      await expect(pageB.getByText('Mã Ghép Đôi của bạn')).toBeVisible({ timeout: 15_000 });

      // Read User B's Aura ID directly from UI
      const auraIdB = (
        await pageB.locator('p').filter({ hasText: /^AURA-/ }).first().innerText()
      ).trim();
      expect(auraIdB).toMatch(/^AURA-/);

      // 2. User A looks up User B by Aura ID and sends invitation
      await pageA.getByPlaceholder('Ví dụ: AURA-8829').fill(auraIdB);
      await pageA.getByRole('button', { name: 'Tìm', exact: true }).click();
      await expect(pageA.getByText(auraIdB)).toBeVisible();

      await pageA.getByRole('button', { name: 'Gửi lời mời' }).click();
      await expect(pageA.getByText(/Lời mời đã được gửi/)).toBeVisible();

      // User B receives invitation realtime via SignalR (no F5 reload) and accepts it
      const acceptBtnB = pageB.getByRole('button', { name: 'Đồng ý', exact: true }).first();
      await expect(acceptBtnB).toBeVisible({ timeout: 15_000 });
      await acceptBtnB.click();

      await expect(pageB.getByRole('heading', { name: 'Ngày bắt đầu câu chuyện' })).toBeVisible();
      await pageB.getByRole('button', { name: 'Xác nhận ghép đôi' }).click();

      // Verify both User B and User A transition to connected couple state without F5 reload
      await expect(pageB.getByText('Không gian của hai bạn đang hoạt động')).toBeVisible({
        timeout: 15_000,
      });
      await expect(pageA.getByText('Không gian của hai bạn đang hoạt động')).toBeVisible({
        timeout: 15_000,
      });

      await enterUserDashboard(pageA);
      await enterUserDashboard(pageB);

      // 3. DatePlan realtime sync via SignalR (DatePlanChanged) with zero clicks / zero F5 on User B
      const planTitle = `Hẹn Hò Hoàng Hôn ${tag}`;
      await openUserNavTab(pageB, 'planner');
      await expect(pageB.getByRole('heading', { name: 'Kế Hoạch Hẹn Hò', exact: true })).toBeVisible();

      await openUserNavTab(pageA, 'planner');
      await pageA.locator('#btn-empty-create-date-plan, #btn-create-date-plan').first().click();
      await pageA.getByPlaceholder('Ví dụ: Picnic hoàng hôn cuối tuần').fill(planTitle);
      await pageA.getByRole('button', { name: 'Tạo kế hoạch', exact: true }).click();
      await expect(pageA.getByRole('heading', { name: planTitle })).toBeVisible({ timeout: 15_000 });

      // User B automatically receives DatePlanChanged over SignalR without reloading
      await expect(pageB.getByRole('heading', { name: planTitle })).toBeVisible({ timeout: 15_000 });

      // 4. PiggyBank realtime sync via SignalR (PiggyBankChanged) with zero clicks / zero F5 on User B
      const goalName = `Quỹ Du Lịch ${tag}`;
      const txNote = `Góp quỹ lần đầu ${tag}`;
      await openUserNavTab(pageB, 'piggy');
      await expect(pageB.getByRole('heading', { name: 'Sổ Tiết Kiệm Heo Đất' })).toBeVisible();

      await openUserNavTab(pageA, 'piggy');
      await pageA.getByRole('button', { name: /Tạo mục tiêu/i }).first().click();
      await pageA.getByPlaceholder('Ví dụ: Quỹ du lịch Đà Lạt').fill(goalName);
      await pageA.getByPlaceholder('20000000').fill('5000000');
      await pageA.getByRole('button', { name: 'Tạo mục tiêu', exact: true }).click();
      await expect(pageA.getByRole('heading', { name: goalName })).toBeVisible({ timeout: 15_000 });

      // User B automatically receives PiggyBankChanged over SignalR for the new goal
      await expect(pageB.getByRole('heading', { name: goalName })).toBeVisible({ timeout: 15_000 });

      // User A records a Contribution transaction -> User B sees updated balance & ledger realtime
      await pageA.getByPlaceholder('Ví dụ: 500000').fill('500000');
      await pageA.getByPlaceholder('Lời nhắn gửi vào heo đất...').fill(txNote);
      await pageA.getByRole('button', { name: 'Ghi nhận vào sổ quỹ' }).click();
      await expect(pageA.getByText('500.000 VND').first()).toBeVisible({ timeout: 15_000 });

      await expect(pageB.getByText('500.000 VND').first()).toBeVisible({ timeout: 15_000 });
      await expect(pageB.getByText(`"${txNote}"`)).toBeVisible({ timeout: 15_000 });

      // 5. Memory Map & Food Roulette: User A creates -> User B navigates in-app without F5 reload
      // (Note: BE MemoryService & FoodService do not push SignalR on CRUD in v1.0; SPA tab switch fetches fresh server state with zero F5 reload.)
      const memoryTitle = `Kỷ niệm Cầu Vàng ${tag}`;
      await openUserNavTab(pageA, 'map');
      await pageA.getByRole('button', { name: 'Thêm địa điểm kỷ niệm mới' }).click();
      await pageA.getByPlaceholder('Ví dụ: Đỉnh Langbiang').fill(memoryTitle);
      await pageA.getByPlaceholder('Ví dụ: Lâm Đồng').fill('Đà Nẵng');
      await pageA.getByRole('button', { name: 'Lưu kỷ niệm ngay' }).click();
      await expect(pageA.getByRole('heading', { name: memoryTitle })).toBeVisible({ timeout: 15_000 });

      await openUserNavTab(pageB, 'map');
      await expect(pageB.getByRole('heading', { name: memoryTitle })).toBeVisible({ timeout: 15_000 });

      const foodName = `Lẩu Bò ${tag}`;
      await openUserNavTab(pageA, 'food');
      await pageA.getByRole('button', { name: 'Thêm món' }).first().click();
      await pageA.getByPlaceholder('Tên món ăn (Ví dụ: Gà Rán)').fill(foodName);
      await pageA.locator('form button[type="submit"]').filter({ hasText: /^Thêm$/ }).click();
      await expect(pageA.getByText(foodName)).toBeVisible({ timeout: 15_000 });

      await openUserNavTab(pageB, 'food');
      await expect(pageB.getByText(foodName)).toBeVisible({ timeout: 15_000 });

      expect(pageErrorsA).toEqual([]);
      expect(pageErrorsB).toEqual([]);
    } finally {
      await contextA.close();
      await contextB.close();
      await userA.cleanup();
      await userB.cleanup();
    }
  });
});
