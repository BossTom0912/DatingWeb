import crypto from 'node:crypto';
import { expect, test } from '@playwright/test';
import {
  apiCreateDatePlan,
  apiCreateMemory,
  apiCreatePiggyGoal,
  apiCreatePiggyTransaction,
  apiDisconnectCouple,
  apiFetch,
  apiGetCurrentCouple,
  apiLogin,
  apiPairUsers,
} from './helpers/api';
import { gotoLanding, loginViaUi, openUserNavTab } from './helpers/auth';
import { acquireTestAccount } from './helpers/seed';

test.describe('04 - Piggy Bank 409 Concurrency & Couple History Read-Only Guards', () => {
  test('handles real 409 PIGGY_GOAL_CONCURRENCY_CONFLICT by reloading latest state and requiring manual confirm', async ({
    browser,
  }) => {
    const tag = crypto.randomBytes(3).toString('hex').toUpperCase();
    const userA = await acquireTestAccount('USER_A', { displayName: `PiggyA ${tag}` });
    const userB = await acquireTestAccount('USER_B', { displayName: `PiggyB ${tag}` });

    const contextA = await browser.newContext();
    const pageA = await contextA.newPage();
    const pageErrors: string[] = [];
    pageA.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      const [tokA, tokB] = await Promise.all([
        apiLogin(userA.login, userA.password),
        apiLogin(userB.login, userB.password),
      ]);

      const existingCouple = await apiGetCurrentCouple(tokA.accessToken);
      if (existingCouple) {
        await apiDisconnectCouple(tokA.accessToken, tokB.accessToken, 'Pre-test reset for 409 PiggyBank E2E');
      }
      await apiPairUsers(tokA.accessToken, tokB.accessToken, userB.auraId);

      const goalName = `Quỹ 409 Conflict ${tag}`;
      const goal = await apiCreatePiggyGoal(tokA.accessToken, {
        name: goalName,
        targetAmount: 10_000_000,
        currencyCode: 'VND',
        targetDate: null,
      });

      // Block SignalR on User A's context only so User A keeps the initial rowVersion (V1)
      // when User B commits concurrently, deterministically reproducing a real concurrent stale write.
      await pageA.route('**/hubs/couple-sync**', (route) => route.abort());

      await gotoLanding(pageA);
      await loginViaUi(pageA, userA.login, userA.password);
      // User A is already paired; wait for the paired CTA so we never race the transient pre-overview solo button
      await pageA.getByRole('button', { name: /Vào Dashboard của Chúng Mình/i }).click();
      await expect(pageA.locator('#app-sidebar')).toBeVisible({ timeout: 15_000 });
      await openUserNavTab(pageA, 'piggy');

      await expect(pageA.getByRole('heading', { name: goalName })).toBeVisible({ timeout: 15_000 });
      await expect(pageA.getByText('0 VND').first()).toBeVisible();

      // User B commits a real transaction on the backend, advancing SQL Server ROWVERSION (V1 -> V2)
      const partnerNote = `Góp đồng thời từ đối tác ${tag}`;
      await apiCreatePiggyTransaction(tokB.accessToken, goal.id, {
        amount: 1_000_000,
        type: 'Contribution',
        adjustmentDirection: null,
        note: partnerNote,
        expectedRowVersion: goal.rowVersion,
      });

      // Track transaction POST count to verify FE NEVER auto-retries silently after 409
      let txPostCount = 0;
      pageA.on('request', (req) => {
        if (req.method() === 'POST' && req.url().includes(`/api/piggy-bank/goals/${goal.id}/transactions`)) {
          txPostCount += 1;
        }
      });

      const userANote = `Góp sau xung đột ${tag}`;
      await pageA.getByPlaceholder('Ví dụ: 500000').fill('250000');
      await pageA.getByPlaceholder('Lời nhắn gửi vào heo đất...').fill(userANote);

      const conflictResponsePromise = pageA.waitForResponse(
        (res) =>
          res.request().method() === 'POST' &&
          res.url().includes(`/api/piggy-bank/goals/${goal.id}/transactions`),
      );
      await pageA.getByRole('button', { name: 'Ghi nhận vào sổ quỹ' }).click();

      const conflictRes = await conflictResponsePromise;
      expect(conflictRes.status()).toBe(409);
      const conflictBody = (await conflictRes.json()) as {
        success: boolean;
        errors?: Array<{ code?: string }>;
      };
      expect(conflictBody.success).toBe(false);
      expect(conflictBody.errors?.[0]?.code).toBe('PIGGY_GOAL_CONCURRENCY_CONFLICT');

      // FE reloads latest server balance (1.000.000 VND) and shows explicit manual confirmation alert
      const alertBox = pageA.getByRole('alert');
      await expect(alertBox).toBeVisible({ timeout: 15_000 });
      await expect(alertBox).toContainText('PIGGY_GOAL_CONCURRENCY_CONFLICT');
      await expect(alertBox).toContainText('1.000.000 VND');

      const confirmBtn = pageA.locator('#btn-confirm-piggy-conflict');
      await expect(confirmBtn).toBeVisible();

      // Verify zero silent auto-retry happened (still exactly 1 POST) and balance is 1.000.000 VND
      await pageA.waitForTimeout(400);
      expect(txPostCount).toBe(1);
      await expect(pageA.getByText(`"${partnerNote}"`)).toBeVisible();
      await expect(pageA.getByText(`"${userANote}"`)).toHaveCount(0);

      // User A explicitly confirms applying transaction against the freshly loaded rowVersion (V2)
      const confirmResponsePromise = pageA.waitForResponse(
        (res) =>
          res.request().method() === 'POST' &&
          res.url().includes(`/api/piggy-bank/goals/${goal.id}/transactions`),
      );
      await confirmBtn.click();

      const confirmRes = await confirmResponsePromise;
      expect(confirmRes.status()).toBe(201);
      expect(txPostCount).toBe(2);

      await expect(alertBox).toHaveCount(0);
      await expect(pageA.getByText('1.250.000 VND').first()).toBeVisible({ timeout: 15_000 });
      await expect(pageA.getByText(`"${userANote}"`)).toBeVisible();
      await expect(pageA.getByText(`"${partnerNote}"`)).toBeVisible();

      expect(pageErrors).toEqual([]);
    } finally {
      await contextA.close();
      await userA.cleanup();
      await userB.cleanup();
    }
  });

  test('past Couple History view (read-only) locks every write action across all modules and backend API', async ({
    browser,
  }) => {
    const tag = crypto.randomBytes(3).toString('hex').toUpperCase();
    const userA = await acquireTestAccount('USER_A', { displayName: `HistA ${tag}` });
    const userB = await acquireTestAccount('USER_B', { displayName: `HistB ${tag}` });

    const contextA = await browser.newContext();
    const pageA = await contextA.newPage();
    const pageErrors: string[] = [];
    pageA.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      const [tokA, tokB] = await Promise.all([
        apiLogin(userA.login, userA.password),
        apiLogin(userB.login, userB.password),
      ]);

      const existingCouple = await apiGetCurrentCouple(tokA.accessToken);
      if (existingCouple) {
        await apiDisconnectCouple(tokA.accessToken, tokB.accessToken, 'Pre-test reset for History E2E');
      }
      await apiPairUsers(tokA.accessToken, tokB.accessToken, userB.auraId);

      // Seed historical records across Memory, Food, DatePlan (+ checklist), and PiggyBank before disconnecting
      const memoryTitle = `Kỷ niệm Quá Khứ ${tag}`;
      const foodName = `Bún Bò Quá Khứ ${tag}`;
      const planTitle = `Hẹn Hò Quá Khứ ${tag}`;
      const checklistTitle = `Mang áo khoác ${tag}`;
      const goalName = `Quỹ Quá Khứ ${tag}`;

      const memory = await apiCreateMemory(tokA.accessToken, {
        title: memoryTitle,
        locationName: 'Đà Lạt',
        memoryDate: '2026-01-15',
        type: 'Visited',
        visibility: 'CoupleOnly',
        note: 'Kỷ niệm lịch sử chỉ đọc',
      });

      await apiFetch('/api/food-items', {
        method: 'POST',
        token: tokA.accessToken,
        body: { name: foodName, color: '#FFD1DC' },
      });

      const datePlan = await apiCreateDatePlan(tokA.accessToken, {
        title: planTitle,
        description: 'Kế hoạch cũ dùng để kiểm tra chỉ đọc',
        plannedAt: new Date(Date.now() + 86_400_000).toISOString(),
        locationName: 'Hồ Xuân Hương',
        status: 'Planned',
      });
      await apiFetch(`/api/date-plans/${datePlan.id}/checklist-items`, {
        method: 'POST',
        token: tokA.accessToken,
        body: { title: checklistTitle },
      });

      const piggyGoal = await apiCreatePiggyGoal(tokA.accessToken, {
        name: goalName,
        targetAmount: 2_000_000,
        currencyCode: 'VND',
        targetDate: null,
      });
      await apiCreatePiggyTransaction(tokA.accessToken, piggyGoal.id, {
        amount: 300_000,
        type: 'Contribution',
        adjustmentDirection: null,
        note: `Góp trước khi chia tay ${tag}`,
        expectedRowVersion: piggyGoal.rowVersion,
      });

      // Disconnect the couple so it transitions into read-only Couple History
      await apiDisconnectCouple(tokA.accessToken, tokB.accessToken, 'E2E couple history read-only check');

      // 1. User A logs in and enters the historical couple from LandingScreen
      await gotoLanding(pageA);
      await loginViaUi(pageA, userA.login, userA.password);

      await expect(pageA.getByText(/Lịch sử cặp đôi trước đây/)).toBeVisible({ timeout: 15_000 });
      await pageA.getByRole('button', { name: 'Xem lịch sử' }).first().click();

      // Context bar + Sidebar read-only indicators
      await expect(pageA.getByText(/Chế độ Lịch sử \(Chỉ đọc\)/)).toBeVisible({ timeout: 15_000 });
      await expect(pageA.locator('#couple-history-selector')).toBeVisible();
      await expect(pageA.locator('#btn-sidebar-add-memory')).toBeDisabled();

      // 2. Dashboard read-only guards
      await expect(pageA.getByText('Đang xem lại kỷ niệm cặp đôi đã kết thúc (Chế độ chỉ đọc)')).toBeVisible();
      await expect(pageA.getByRole('button', { name: /Tải ảnh nền|Đổi ảnh nền/ })).toHaveCount(0);
      await expect(pageA.getByText('Thêm ảnh kỷ niệm')).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: 'Xem Sổ Heo Đất (Chỉ đọc)' })).toBeVisible();

      // 3. Memory Map read-only guards
      await openUserNavTab(pageA, 'map');
      await expect(pageA.getByRole('heading', { name: memoryTitle })).toBeVisible({ timeout: 15_000 });
      await expect(pageA.getByRole('button', { name: 'Chế độ chỉ đọc (Lịch sử)' })).toBeDisabled();

      // Open memory detail overlay and ensure Edit/Delete are absent and Favorite is disabled
      await pageA.getByRole('heading', { name: memoryTitle }).first().click();
      await expect(pageA.getByRole('button', { name: 'Đóng' })).toBeVisible();
      await expect(pageA.getByRole('button', { name: 'Sửa', exact: true })).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: 'Xóa', exact: true })).toHaveCount(0);
      await expect(pageA.locator('button[title="Chế độ chỉ đọc"]')).toBeDisabled();

      // 4. Food Roulette read-only guards
      await openUserNavTab(pageA, 'food');
      await expect(pageA.getByText(foodName)).toBeVisible({ timeout: 15_000 });
      await expect(pageA.getByRole('button', { name: 'Chỉ đọc (Lịch sử)' })).toBeDisabled();
      await expect(pageA.getByRole('button', { name: /Thêm món/ })).toHaveCount(0);
      await expect(pageA.getByPlaceholder('Ghi chú lượt quay (tùy chọn)...')).toHaveCount(0);
      await expect(pageA.locator('button[title="Sửa món"]')).toHaveCount(0);
      await expect(pageA.locator('button[title="Xóa khỏi vòng quay"]')).toHaveCount(0);

      // 5. Date Planner read-only guards
      await openUserNavTab(pageA, 'planner');
      await expect(pageA.getByRole('heading', { name: planTitle })).toBeVisible({ timeout: 15_000 });
      await expect(pageA.locator('#btn-create-date-plan')).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: /Chỉnh sửa kế hoạch/ })).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: /Chuyển →/ })).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: /Thêm hoạt động/ })).toHaveCount(0);
      await expect(pageA.getByPlaceholder('Thêm mục chuẩn bị...')).toHaveCount(0);

      const checklistLabel = pageA.locator('label', { hasText: checklistTitle });
      await expect(checklistLabel).toBeVisible();
      await expect(checklistLabel.locator('input[type="checkbox"]')).toBeDisabled();

      await expect(
        pageA.getByText('Kế hoạch đã lưu trữ / lịch sử ở chế độ chỉ đọc nên không thể viết hoặc sửa nhật ký.'),
      ).toBeVisible();
      await expect(pageA.getByRole('button', { name: 'Lưu khoảnh khắc ngọt ngào' })).toHaveCount(0);

      // 6. Piggy Bank read-only guards
      await openUserNavTab(pageA, 'piggy');
      await expect(pageA.getByRole('heading', { name: goalName })).toBeVisible({ timeout: 15_000 });
      await expect(pageA.locator('#btn-create-piggy-goal')).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: /Sửa mục tiêu/ })).toHaveCount(0);
      await expect(pageA.getByRole('button', { name: /Lưu trữ/ })).toHaveCount(0);
      await expect(pageA.getByText('Đang xem chế độ chỉ đọc — không thể ghi giao dịch.')).toBeVisible();
      await expect(pageA.getByRole('button', { name: 'Ghi nhận vào sổ quỹ' })).toHaveCount(0);

      // 7. Backend defense-in-depth: direct API write calls on disconnected historical resources are rejected (409)
      const memWriteRes = await apiFetch(`/api/memories/${memory.id}`, {
        method: 'PUT',
        token: tokA.accessToken,
        body: {
          title: 'Attempted overwrite',
          locationName: 'Đà Lạt',
          memoryDate: '2026-01-15',
          type: 'Visited',
          visibility: 'CoupleOnly',
        },
        allowStatuses: [409],
      });
      expect(memWriteRes.status).toBe(409);

      const piggyWriteRes = await apiFetch(`/api/piggy-bank/goals/${piggyGoal.id}/transactions`, {
        method: 'POST',
        token: tokA.accessToken,
        idempotencyKey: crypto.randomUUID(),
        body: {
          amount: 100_000,
          type: 'Contribution',
          adjustmentDirection: null,
          note: 'Blocked write',
          expectedRowVersion: piggyGoal.rowVersion,
        },
        allowStatuses: [409],
      });
      expect(piggyWriteRes.status).toBe(409);

      expect(pageErrors).toEqual([]);
    } finally {
      await contextA.close();
      await userA.cleanup();
      await userB.cleanup();
    }
  });
});
