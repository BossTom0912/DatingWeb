import { expect, test } from '@playwright/test';
import { apiChangePassword, apiFetchLatestOtpFromSink, apiLogin } from './helpers/api';
import { generateEphemeralPassword, getE2eSmtpInboxUrl } from './helpers/env';
import { acquireTestAccount } from './helpers/seed';
import { enterUserDashboard, gotoLanding, loginViaUi, openUserProfile } from './helpers/auth';

test.describe('02 - Auth & Password Lifecycle', () => {
  test('Login -> Change password -> redirect to Login -> old password fails -> new password succeeds', async ({
    page,
  }) => {
    const account = await acquireTestAccount('USER', { displayName: 'E2E Auth Lifecycle User' });
    let activePassword = account.password;
    const newPassword = generateEphemeralPassword();
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => pageErrors.push(err.message));

    try {
      await gotoLanding(page);
      await loginViaUi(page, account.login, account.password);
      await enterUserDashboard(page);
      await openUserProfile(page);

      // Open ChangePasswordModal & verify Escape closes when idle
      await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();
      await expect(page.locator('#change-password-modal-title')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(page.locator('#change-password-modal-title')).toBeHidden();

      // Reopen ChangePasswordModal & verify client-side validation + wrong current password
      await page.getByRole('button', { name: 'Đổi mật khẩu' }).click();
      await expect(page.locator('#change-password-modal-title')).toBeVisible();

      const submitBtn = page.getByRole('button', { name: 'Xác nhận đổi mật khẩu' });

      // Client-side: same as current password
      await page.locator('#change-pwd-current').fill(account.password);
      await page.locator('#change-pwd-new').fill(account.password);
      await page.locator('#change-pwd-confirm').fill(account.password);
      await submitBtn.click();
      await expect(page.getByText('Mật khẩu mới phải khác với mật khẩu hiện tại.')).toBeVisible();

      // Client-side: whitespace-only new password
      await page.locator('#change-pwd-new').fill('        ');
      await page.locator('#change-pwd-confirm').fill('        ');
      await submitBtn.click();
      await expect(
        page.getByText('Mật khẩu mới không được để trống hoặc chỉ chứa khoảng trắng.'),
      ).toBeVisible();

      // Client-side: < 8 chars
      await page.locator('#change-pwd-new').fill('Short7!');
      await page.locator('#change-pwd-confirm').fill('Short7!');
      await submitBtn.click();
      await expect(page.getByText('Mật khẩu mới phải có ít nhất 8 ký tự.')).toBeVisible();

      // Client-side: confirmation mismatch
      await page.locator('#change-pwd-new').fill(newPassword);
      await page.locator('#change-pwd-confirm').fill(`${newPassword}X`);
      await submitBtn.click();
      await expect(page.getByText('Xác nhận mật khẩu mới chưa khớp.')).toBeVisible();

      // Server-side: wrong current password
      await page.locator('#change-pwd-current').fill(`WrongCurrent!${Date.now()}`);
      await page.locator('#change-pwd-new').fill(newPassword);
      await page.locator('#change-pwd-confirm').fill(newPassword);
      await submitBtn.click();
      await expect(
        page.getByText('Mật khẩu hiện tại chưa chính xác. Vui lòng kiểm tra và nhập lại.'),
      ).toBeVisible();

      // Valid password change -> triggers redirect back to Login with exact security notice
      await page.locator('#change-pwd-current').fill(account.password);
      await page.locator('#change-pwd-new').fill(newPassword);
      await page.locator('#change-pwd-confirm').fill(newPassword);
      await submitBtn.click();

      await expect(
        page.getByText(
          'Đổi mật khẩu thành công. Vì lý do bảo mật, vui lòng đăng nhập lại bằng mật khẩu mới.',
        ),
      ).toBeVisible({ timeout: 15_000 });
      activePassword = newPassword;

      const postChangeStorage = await page.evaluate(() => ({
        authSession: localStorage.getItem('aura_auth_session_v1'),
        uiEntered: sessionStorage.getItem('aura_ui_entered'),
      }));
      expect(postChangeStorage.authSession).toBeNull();
      expect(postChangeStorage.uiEntered).toBeNull();

      // Login input should be prefilled with user's email/username
      const loginInput = page.getByPlaceholder('Nhập tên hoặc Gmail');
      await expect(loginInput).toHaveValue(account.email || account.login);

      // Login with OLD password must fail
      await loginViaUi(page, account.login, account.password);
      await expect(page.getByText(/AUTH_INVALID_CREDENTIALS/i)).toBeVisible({ timeout: 10_000 });

      // Login with NEW password must succeed
      await loginViaUi(page, account.login, newPassword);
      await enterUserDashboard(page);
      await expect(page.locator('#app-sidebar')).toBeVisible();

      expect(pageErrors).toEqual([]);
    } finally {
      if (!account.isDisposable && activePassword !== account.password) {
        try {
          const tokens = await apiLogin(account.login, activePassword);
          await apiChangePassword(tokens.accessToken, activePassword, account.password);
        } catch {
          // Best-effort restore for shared env account
        }
      }
      await account.cleanup();
    }
  });

  test('Forgot Password UI, input validation, and reset flow', async ({ page }) => {
    const account = await acquireTestAccount('USER', { displayName: 'E2E Forgot Password User' });
    let activePassword = account.password;
    const forgotRequests: string[] = [];
    const resetRequests: string[] = [];
    const pageErrors: string[] = [];

    page.on('pageerror', (err) => pageErrors.push(err.message));
    page.on('request', (req) => {
      if (req.url().includes('/api/auth/forgot-password')) forgotRequests.push(req.url());
      if (req.url().includes('/api/auth/reset-password')) resetRequests.push(req.url());
    });

    try {
      await gotoLanding(page);
      await page.getByRole('button', { name: 'Đăng Nhập', exact: true }).click();

      // Prefill email from Login form into Forgot Password screen
      await page.getByPlaceholder('Nhập tên hoặc Gmail').fill(account.email);
      await page.getByRole('button', { name: 'Quên mật khẩu?' }).click();

      await expect(page.getByRole('heading', { name: 'Quên mật khẩu' })).toBeVisible();
      const forgotEmailInput = page.locator('#forgot-password-email');
      await expect(forgotEmailInput).toHaveValue(account.email);

      const sendOtpBtn = page.getByRole('button', { name: 'Gửi mã xác nhận' });

      // Client-side validation: empty email (0 API calls)
      await forgotEmailInput.fill('');
      await sendOtpBtn.click();
      await expect(page.getByText('Vui lòng nhập email tài khoản của bạn.')).toBeVisible();

      // Client-side validation: invalid email format (0 API calls)
      await forgotEmailInput.fill('invalid-email-format');
      await sendOtpBtn.click();
      await expect(page.getByText('Email chưa đúng định dạng.')).toBeVisible();
      expect(forgotRequests).toHaveLength(0);

      // Verify back-to-login button works and returns cleanly
      await page.getByRole('button', { name: 'Quay lại đăng nhập' }).click();
      await expect(page.locator('form button[type="submit"]').filter({ hasText: 'Đăng Nhập' })).toBeVisible();
      await page.getByRole('button', { name: 'Quên mật khẩu?' }).click();

      // Submit valid email
      await forgotEmailInput.fill(account.email);
      const dispatchResponsePromise = page.waitForResponse((res) =>
        res.url().includes('/api/auth/forgot-password'),
      );
      await sendOtpBtn.click();
      const dispatchResponse = await dispatchResponsePromise;

      if (dispatchResponse.status() === 503) {
        // External environment without SMTP configured: FE must surface clean error notice without crash
        await expect(
          page.getByText(/AUTH_EMAIL_SMTP_NOT_CONFIGURED|AUTH_EMAIL_DELIVERY_UNAVAILABLE/i),
        ).toBeVisible();
        expect(pageErrors).toEqual([]);
        return;
      }

      expect(dispatchResponse.status()).toBe(200);
      await expect(page.getByRole('heading', { name: 'Đặt lại mật khẩu mới' })).toBeVisible();
      await expect(page.getByText(/Nếu email hợp lệ và tài khoản đang hoạt động/)).toBeVisible();

      // Cooldown button should be disabled right after dispatch
      const resendBtn = page.getByRole('button', { name: /Gửi lại mã/ });
      await expect(resendBtn).toBeDisabled();
      await expect(resendBtn).toHaveText(/Gửi lại mã sau \d+s/);

      // OTP paste sanitization: strips non-digits and caps at 6 chars
      const otpInput = page.locator('#reset-password-otp');
      await otpInput.evaluate((el) => {
        const dt = new DataTransfer();
        dt.setData('text', '  12a3-4b5699  ');
        el.dispatchEvent(new ClipboardEvent('paste', { bubbles: true, cancelable: true, clipboardData: dt }));
      });
      await expect(otpInput).toHaveValue('123456');

      // Reset password client-side validations (0 API calls)
      const resetSubmitBtn = page.getByRole('button', { name: 'Xác nhận đặt lại mật khẩu' });
      const newResetPwd = generateEphemeralPassword();

      // 1) Incomplete OTP
      await otpInput.fill('12');
      await resetSubmitBtn.click();
      await expect(page.getByText('Vui lòng nhập đủ 6 chữ số mã xác nhận.')).toBeVisible();

      // 2) Whitespace-only password
      await otpInput.fill('123456');
      await page.locator('#reset-new-password').fill('        ');
      await page.locator('#reset-confirm-password').fill('        ');
      await resetSubmitBtn.click();
      await expect(
        page.getByText('Mật khẩu mới không được để trống hoặc chỉ chứa khoảng trắng.'),
      ).toBeVisible();

      // 3) < 8 characters
      await page.locator('#reset-new-password').fill('Short7!');
      await page.locator('#reset-confirm-password').fill('Short7!');
      await resetSubmitBtn.click();
      await expect(page.getByText('Mật khẩu mới phải có ít nhất 8 ký tự.')).toBeVisible();

      // 4) Confirmation mismatch
      await page.locator('#reset-new-password').fill(newResetPwd);
      await page.locator('#reset-confirm-password').fill(`${newResetPwd}Z`);
      await resetSubmitBtn.click();
      await expect(page.getByText('Xác nhận mật khẩu mới chưa khớp.')).toBeVisible();

      // 5) Show/hide password toggle
      await page.getByRole('button', { name: 'Hiện mật khẩu mới', exact: true }).click();
      await expect(page.locator('#reset-new-password')).toHaveAttribute('type', 'text');
      await page.getByRole('button', { name: 'Ẩn mật khẩu mới', exact: true }).click();
      await expect(page.locator('#reset-new-password')).toHaveAttribute('type', 'password');

      expect(resetRequests).toHaveLength(0);

      // If local E2E SMTP sink is active, complete the real OTP password reset & re-login!
      if (getE2eSmtpInboxUrl()) {
        const realOtp = await apiFetchLatestOtpFromSink(account.email);
        expect(realOtp).toMatch(/^\d{6}$/);

        await otpInput.fill(realOtp!);
        await page.locator('#reset-new-password').fill(newResetPwd);
        await page.locator('#reset-confirm-password').fill(newResetPwd);
        await resetSubmitBtn.click();

        await expect(page.getByText(/Đặt lại mật khẩu thành công/)).toBeVisible({ timeout: 15_000 });
        activePassword = newResetPwd;

        await loginViaUi(page, account.login, account.password);
        await expect(page.getByText(/AUTH_INVALID_CREDENTIALS/i)).toBeVisible();

        await loginViaUi(page, account.login, newResetPwd);
        await enterUserDashboard(page);
      }

      expect(pageErrors).toEqual([]);
    } finally {
      if (!account.isDisposable && activePassword !== account.password) {
        try {
          const tokens = await apiLogin(account.login, activePassword);
          await apiChangePassword(tokens.accessToken, activePassword, account.password);
        } catch {
          // Best-effort restore for shared env account
        }
      }
      await account.cleanup();
    }
  });
});
