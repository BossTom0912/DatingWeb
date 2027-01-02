import { FormEvent, useEffect, useRef, useState } from 'react';
import { Eye, EyeOff, KeyRound, Loader2, Lock, ShieldAlert, X } from 'lucide-react';
import { authApi } from '../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../api/adapters';
import { sessionManager } from '../api/sessionManager';

export interface ChangePasswordModalProps {
  isOpen: boolean;
  onClose: () => void;
  onPasswordChanged: () => Promise<void> | void;
  isDemoMode?: boolean;
}

export default function ChangePasswordModal({
  isOpen,
  onClose,
  onPasswordChanged,
  isDemoMode = false,
}: ChangePasswordModalProps) {
  const [currentPassword, setCurrentPassword] = useState('');
  const [newPassword, setNewPassword] = useState('');
  const [confirmPassword, setConfirmPassword] = useState('');
  const [showCurrent, setShowCurrent] = useState(false);
  const [showNew, setShowNew] = useState(false);
  const [showConfirm, setShowConfirm] = useState(false);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const inFlightRef = useRef(false);
  const currentInputRef = useRef<HTMLInputElement | null>(null);

  const effectiveDemoMode = isDemoMode || sessionManager.isDemoModeActive();

  useEffect(() => {
    if (!isOpen) {
      setCurrentPassword('');
      setNewPassword('');
      setConfirmPassword('');
      setShowCurrent(false);
      setShowNew(false);
      setShowConfirm(false);
      setError(null);
      setIsSubmitting(false);
      inFlightRef.current = false;
      return;
    }

    setCurrentPassword('');
    setNewPassword('');
    setConfirmPassword('');
    setShowCurrent(false);
    setShowNew(false);
    setShowConfirm(false);
    setError(null);

    if (!effectiveDemoMode) {
      const focusTimer = window.setTimeout(() => {
        currentInputRef.current?.focus();
      }, 40);
      return () => window.clearTimeout(focusTimer);
    }
    return undefined;
  }, [isOpen, effectiveDemoMode]);

  useEffect(() => {
    if (!isOpen) return undefined;

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !inFlightRef.current && !isSubmitting) {
        event.preventDefault();
        onClose();
      }
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [isOpen, isSubmitting, onClose]);

  if (!isOpen) return null;

  const handleSafeClose = () => {
    if (inFlightRef.current || isSubmitting) return;
    onClose();
  };

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    if (inFlightRef.current || isSubmitting) return;

    if (effectiveDemoMode) {
      setError(
        'Bạn đang ở Chế độ xem thử (Demo) không gắn với tài khoản thật nên tính năng đổi mật khẩu được vô hiệu hóa.',
      );
      return;
    }

    if (!currentPassword || !currentPassword.trim()) {
      setError('Vui lòng nhập mật khẩu hiện tại.');
      return;
    }

    if (!newPassword || !newPassword.trim()) {
      setError('Mật khẩu mới không được để trống hoặc chỉ chứa khoảng trắng.');
      return;
    }

    if (newPassword.length < 8) {
      setError('Mật khẩu mới phải có ít nhất 8 ký tự.');
      return;
    }

    if (newPassword.length > 128) {
      setError('Mật khẩu mới không được vượt quá 128 ký tự.');
      return;
    }

    if (newPassword === currentPassword) {
      setError('Mật khẩu mới phải khác với mật khẩu hiện tại.');
      return;
    }

    if (newPassword !== confirmPassword) {
      setError('Xác nhận mật khẩu mới chưa khớp.');
      return;
    }

    inFlightRef.current = true;
    setIsSubmitting(true);
    setError(null);
    sessionManager.beginPasswordChange();
    let succeeded = false;

    try {
      await authApi.changePassword({
        currentPassword,
        newPassword,
      });
      succeeded = true;
      setCurrentPassword('');
      setNewPassword('');
      setConfirmPassword('');
      await onPasswordChanged();
    } catch (err) {
      if (!isAbortError(err) || sessionManager.getAuthSession()) {
        setError(formatApiErrorMessage(err, 'Không thể đổi mật khẩu. Vui lòng thử lại.'));
      }
    } finally {
      sessionManager.endPasswordChange(succeeded);
      inFlightRef.current = false;
      setIsSubmitting(false);
    }
  };

  return (
    <div
      className="fixed inset-0 z-[60] flex items-center justify-center bg-black/45 p-4 backdrop-blur-xs font-body"
      onClick={handleSafeClose}
    >
      <section
        role="dialog"
        aria-modal="true"
        aria-labelledby="change-password-modal-title"
        className="w-full max-w-md rounded-3xl border border-[#e7e2df] bg-white p-6 shadow-2xl text-stone-900"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-start justify-between gap-3">
          <div className="flex items-center gap-3">
            <div className="flex h-10 w-10 items-center justify-center rounded-2xl bg-[#78555e]/10 text-[#78555e] shrink-0">
              <KeyRound className="h-5 w-5" />
            </div>
            <div>
              <h2 id="change-password-modal-title" className="font-headline text-xl font-bold text-[#78555e]">
                Đổi mật khẩu bảo mật
              </h2>
              <p className="mt-0.5 text-xs text-stone-500">
                Cập nhật mật khẩu mới cho tài khoản của bạn.
              </p>
            </div>
          </div>
          <button
            type="button"
            disabled={isSubmitting}
            onClick={handleSafeClose}
            aria-label="Đóng hộp thoại đổi mật khẩu"
            className="rounded-full p-1.5 text-stone-400 hover:bg-stone-100 hover:text-stone-700 disabled:opacity-40 disabled:cursor-not-allowed cursor-pointer"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        {effectiveDemoMode ? (
          <div className="mt-5 space-y-4">
            <div className="rounded-2xl border border-amber-200 bg-amber-50 p-4 text-xs leading-relaxed text-amber-900 flex items-start gap-2.5">
              <ShieldAlert className="h-4 w-4 text-amber-600 shrink-0 mt-0.5" />
              <p>
                Bạn đang trải nghiệm <strong>Chế độ xem thử (Demo)</strong> không gắn với tài khoản máy chủ nên tính
                năng đổi mật khẩu được vô hiệu hóa. Hãy đăng ký hoặc đăng nhập tài khoản thật để quản lý bảo mật.
              </p>
            </div>
            <div className="flex justify-end">
              <button
                type="button"
                onClick={handleSafeClose}
                className="rounded-full bg-[#78555e] px-5 py-2.5 text-xs font-bold text-white hover:opacity-95 cursor-pointer"
              >
                Đã hiểu
              </button>
            </div>
          </div>
        ) : (
          <form onSubmit={handleSubmit} className="mt-5 space-y-4" noValidate>
            <div>
              <label htmlFor="change-pwd-current" className="mb-1.5 block text-xs font-bold text-stone-700">
                Mật khẩu hiện tại
              </label>
              <div className="relative">
                <Lock className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-stone-400" />
                <input
                  id="change-pwd-current"
                  ref={currentInputRef}
                  type={showCurrent ? 'text' : 'password'}
                  autoComplete="current-password"
                  maxLength={128}
                  disabled={isSubmitting}
                  value={currentPassword}
                  onChange={(e) => {
                    setCurrentPassword(e.target.value);
                    if (error) setError(null);
                  }}
                  placeholder="Nhập mật khẩu đang dùng"
                  className="w-full rounded-2xl border border-[#d8d0cc] bg-white py-2.5 pl-10 pr-11 text-sm text-stone-900 outline-none transition focus:border-[#78555e] focus:ring-2 focus:ring-[#78555e]/15 disabled:bg-stone-50"
                />
                <button
                  type="button"
                  disabled={isSubmitting}
                  onClick={() => setShowCurrent((v) => !v)}
                  aria-label={showCurrent ? 'Ẩn mật khẩu hiện tại' : 'Hiện mật khẩu hiện tại'}
                  className="absolute right-3 top-1/2 -translate-y-1/2 rounded-full p-1 text-stone-400 hover:text-[#78555e] cursor-pointer"
                >
                  {showCurrent ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
                </button>
              </div>
            </div>

            <div>
              <label htmlFor="change-pwd-new" className="mb-1.5 block text-xs font-bold text-stone-700">
                Mật khẩu mới
              </label>
              <div className="relative">
                <Lock className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-stone-400" />
                <input
                  id="change-pwd-new"
                  type={showNew ? 'text' : 'password'}
                  autoComplete="new-password"
                  maxLength={128}
                  disabled={isSubmitting}
                  value={newPassword}
                  onChange={(e) => {
                    setNewPassword(e.target.value);
                    if (error) setError(null);
                  }}
                  placeholder="Tối thiểu 8 ký tự, khác mật khẩu hiện tại"
                  className="w-full rounded-2xl border border-[#d8d0cc] bg-white py-2.5 pl-10 pr-11 text-sm text-stone-900 outline-none transition focus:border-[#78555e] focus:ring-2 focus:ring-[#78555e]/15 disabled:bg-stone-50"
                />
                <button
                  type="button"
                  disabled={isSubmitting}
                  onClick={() => setShowNew((v) => !v)}
                  aria-label={showNew ? 'Ẩn mật khẩu mới' : 'Hiện mật khẩu mới'}
                  className="absolute right-3 top-1/2 -translate-y-1/2 rounded-full p-1 text-stone-400 hover:text-[#78555e] cursor-pointer"
                >
                  {showNew ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
                </button>
              </div>
            </div>

            <div>
              <label htmlFor="change-pwd-confirm" className="mb-1.5 block text-xs font-bold text-stone-700">
                Xác nhận mật khẩu mới
              </label>
              <div className="relative">
                <Lock className="pointer-events-none absolute left-3.5 top-1/2 h-4 w-4 -translate-y-1/2 text-stone-400" />
                <input
                  id="change-pwd-confirm"
                  type={showConfirm ? 'text' : 'password'}
                  autoComplete="new-password"
                  maxLength={128}
                  disabled={isSubmitting}
                  value={confirmPassword}
                  onChange={(e) => {
                    setConfirmPassword(e.target.value);
                    if (error) setError(null);
                  }}
                  placeholder="Nhập lại mật khẩu mới"
                  className="w-full rounded-2xl border border-[#d8d0cc] bg-white py-2.5 pl-10 pr-11 text-sm text-stone-900 outline-none transition focus:border-[#78555e] focus:ring-2 focus:ring-[#78555e]/15 disabled:bg-stone-50"
                />
                <button
                  type="button"
                  disabled={isSubmitting}
                  onClick={() => setShowConfirm((v) => !v)}
                  aria-label={showConfirm ? 'Ẩn xác nhận mật khẩu mới' : 'Hiện xác nhận mật khẩu mới'}
                  className="absolute right-3 top-1/2 -translate-y-1/2 rounded-full p-1 text-stone-400 hover:text-[#78555e] cursor-pointer"
                >
                  {showConfirm ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
                </button>
              </div>
            </div>

            <p className="rounded-xl bg-[#faf9f7] border border-[#e7e2df] px-3.5 py-2.5 text-[11px] leading-relaxed text-stone-600">
              Sau khi đổi mật khẩu thành công, toàn bộ phiên đang đăng nhập trên các thiết bị sẽ được đăng xuất để bảo
              vệ tài khoản của bạn.
            </p>

            {error && (
              <p
                role="alert"
                className="rounded-xl bg-rose-50 border border-rose-200 px-3.5 py-2.5 text-xs font-semibold text-rose-800"
              >
                {error}
              </p>
            )}

            <div className="flex items-center justify-end gap-2.5 pt-1">
              <button
                type="button"
                disabled={isSubmitting}
                onClick={handleSafeClose}
                className="rounded-full border border-[#d8d0cc] bg-white px-4 py-2.5 text-xs font-bold text-stone-600 hover:text-stone-900 disabled:opacity-50 disabled:cursor-not-allowed cursor-pointer"
              >
                Hủy
              </button>
              <button
                type="submit"
                disabled={isSubmitting}
                className="inline-flex items-center justify-center gap-2 rounded-full bg-[#78555e] px-5 py-2.5 text-xs font-bold text-white shadow-sm hover:opacity-95 disabled:opacity-60 disabled:cursor-not-allowed cursor-pointer"
              >
                {isSubmitting ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <KeyRound className="h-3.5 w-3.5" />}
                <span>{isSubmitting ? 'Đang cập nhật...' : 'Xác nhận đổi mật khẩu'}</span>
              </button>
            </div>
          </form>
        )}
      </section>
    </div>
  );
}
