import { expect, Page } from '@playwright/test';

export type UserNavTab =
  | 'dashboard'
  | 'map'
  | 'food'
  | 'planner'
  | 'piggy'
  | 'support';

export async function gotoLanding(page: Page): Promise<void> {
  await page.goto('/');
  await page.locator('#root').waitFor({ state: 'visible' });
}

export async function loginViaUi(page: Page, login: string, password: string): Promise<void> {
  const loginInput = page.getByPlaceholder('Nhập tên hoặc Gmail');
  if (!(await loginInput.isVisible())) {
    const loginTab = page.getByRole('button', { name: 'Đăng Nhập', exact: true }).first();
    await expect(loginTab).toBeVisible({ timeout: 15_000 });
    await loginTab.click();
  }

  await expect(loginInput).toBeVisible();
  await loginInput.fill(login);

  const passwordInput = page.getByPlaceholder('Mật khẩu bảo mật');
  await passwordInput.fill(password);

  await page.locator('form button[type="submit"]').filter({ hasText: 'Đăng Nhập' }).click();
}

export async function enterUserDashboard(page: Page): Promise<void> {
  const pairedBtn = page.getByRole('button', { name: /Vào Dashboard của Chúng Mình/i });
  const soloBtn = page.getByRole('button', { name: /Tiến vào Dashboard \(Chờ ghép đôi\)/i });

  await Promise.race([
    pairedBtn.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
    soloBtn.waitFor({ state: 'visible', timeout: 15_000 }).catch(() => undefined),
  ]);

  if (await pairedBtn.isVisible()) {
    await pairedBtn.click();
  } else {
    await soloBtn.click();
  }

  await expect(page.locator('#app-sidebar')).toBeVisible();
}

export async function enterGuestDemoMode(page: Page): Promise<void> {
  const demoBtn = page.getByRole('button', { name: /Vào thử Dashboard \(Chế độ xem\)/i });
  await expect(demoBtn).toBeVisible();
  await demoBtn.click();
  await expect(page.getByText('Chế độ xem thử (Demo)')).toBeVisible();
}

export async function openUserNavTab(page: Page, tab: UserNavTab): Promise<void> {
  await page.locator(`#nav-${tab}`).click();
}

export async function openUserProfile(page: Page): Promise<void> {
  await page.locator('#btn-sidebar-profile').click();
  await expect(page.getByRole('heading', { name: 'Hồ sơ cá nhân' })).toBeVisible();
}

export async function returnToPairingFromApp(page: Page): Promise<void> {
  await page.locator('#btn-sidebar-pairing').click();
}
