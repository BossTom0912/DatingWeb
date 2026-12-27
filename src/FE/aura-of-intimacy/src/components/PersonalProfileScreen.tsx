import { ChangeEvent, FormEvent, useEffect, useRef, useState } from 'react';
import {
  ArrowLeft,
  Camera,
  Check,
  Heart,
  KeyRound,
  Loader2,
  LogOut,
  RefreshCw,
  ShieldCheck,
  Upload,
  UserRound,
} from 'lucide-react';
import { Couple } from '../types';
import { filesApi, profileApi } from '../api/endpoints';
import {
  DEFAULT_USER_AVATAR_FALLBACK,
  formatApiErrorMessage,
  isAbortError,
} from '../api/adapters';
import { sessionManager } from '../api/sessionManager';
import { CurrentProfileResponse } from '../api/types';
import { getLocalDateOnlyToday } from '../utils/dateTime';
import AuthImage from './AuthImage';
import ChangePasswordModal from './ChangePasswordModal';

interface PersonalProfileScreenProps {
  couple: Couple;
  setCouple: (couple: Couple) => void;
  setActiveTab: (tab: string) => void;
  isDemoMode: boolean;
  contextGeneration: number;
  profile: CurrentProfileResponse | null;
  onProfileUpdated: (updated: CurrentProfileResponse) => void;
  onPasswordChanged: () => Promise<void> | void;
  onLogout: () => Promise<void> | void;
  onLogoutAll: () => Promise<void> | void;
}

export default function PersonalProfileScreen({
  couple,
  setCouple,
  setActiveTab,
  isDemoMode,
  contextGeneration,
  profile,
  onProfileUpdated,
  onPasswordChanged,
  onLogout,
  onLogoutAll,
}: PersonalProfileScreenProps) {
  const [name, setName] = useState(profile?.displayName ?? couple.name1);
  const [bio, setBio] = useState(profile?.bio ?? '');
  const [birthDate, setBirthDate] = useState(profile?.birthDate ?? '');
  const [gender, setGender] = useState<string>(
    profile?.gender !== null && profile?.gender !== undefined ? String(profile.gender) : '',
  );
  const [avatarFileId, setAvatarFileId] = useState<string | null>(profile?.avatarFileId ?? null);
  const [avatarUrl, setAvatarUrl] = useState<string>(profile?.avatarUrl ?? couple.avatar1 ?? '');
  const [auraId, setAuraId] = useState<string>(profile?.auraId ?? couple.id1);

  const [isUploading, setIsUploading] = useState(false);
  const [isSaving, setIsSaving] = useState(false);
  const [isRegenerating, setIsRegenerating] = useState(false);
  const [isSaved, setIsSaved] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [isChangePasswordOpen, setIsChangePasswordOpen] = useState(false);

  const isDirtyRef = useRef(false);
  const lastIdentityKeyRef = useRef<string | null>(null);
  const today = getLocalDateOnlyToday();

  const markDirty = () => {
    isDirtyRef.current = true;
    setIsSaved(false);
  };

  useEffect(() => {
    setIsSaved(false);
    setError(null);
    setIsChangePasswordOpen(false);
  }, [contextGeneration, profile?.id, isDemoMode]);

  useEffect(() => {
    setAuraId(profile?.auraId ?? couple.id1);

    const identityKey = `${contextGeneration}::${profile?.id ?? 'none'}::${isDemoMode}`;
    const identityChanged = lastIdentityKeyRef.current !== identityKey;
    if (identityChanged) {
      lastIdentityKeyRef.current = identityKey;
      isDirtyRef.current = false;
    }

    if (identityChanged || !isDirtyRef.current) {
      setName(profile?.displayName ?? couple.name1);
      setBio(profile?.bio ?? '');
      setBirthDate(profile?.birthDate ?? '');
      setGender(profile?.gender !== null && profile?.gender !== undefined ? String(profile.gender) : '');
      setAvatarFileId(profile?.avatarFileId ?? null);
      setAvatarUrl(profile?.avatarUrl ?? couple.avatar1 ?? '');
    }
  }, [profile, couple.name1, couple.avatar1, couple.id1, contextGeneration, isDemoMode]);

  const handleAvatarFileSelect = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file || isDemoMode) return;

    const gen = sessionManager.getGeneration();
    setIsUploading(true);
    setError(null);
    setIsSaved(false);
    try {
      const uploaded = await filesApi.upload(file, 'Avatar');
      if (gen !== sessionManager.getGeneration()) return;
      isDirtyRef.current = true;
      setAvatarFileId(uploaded.id);
      setAvatarUrl(`/api/files/${uploaded.id}/content`);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tải ảnh đại diện lên máy chủ.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsUploading(false);
      }
    }
  };

  const handleSubmit = async (event: FormEvent) => {
    event.preventDefault();
    const cleanName = name.trim();
    if (!cleanName) {
      setError('Tên hiển thị không được để trống.');
      return;
    }

    const cleanBirthDate = birthDate.trim();
    if (!isDemoMode && cleanBirthDate && cleanBirthDate > today) {
      setError('Ngày sinh không thể ở tương lai.');
      return;
    }

    if (isDemoMode) {
      isDirtyRef.current = false;
      setCouple({
        ...couple,
        name1: cleanName,
        avatar1: avatarUrl.trim() || couple.avatar1,
        profileCompleted: true,
      });
      setIsSaved(true);
      setError(null);
      return;
    }

    const gen = sessionManager.getGeneration();
    setIsSaving(true);
    setError(null);
    setIsSaved(false);
    try {
      const updated = await profileApi.updateProfile({
        displayName: cleanName,
        bio: bio.trim() ? bio.trim() : null,
        birthDate: cleanBirthDate || null,
        avatarFileId: avatarFileId || null,
        gender: gender !== '' ? Number(gender) : null,
      });
      if (gen !== sessionManager.getGeneration()) return;
      isDirtyRef.current = false;
      setName(updated.displayName);
      setBio(updated.bio ?? '');
      setBirthDate(updated.birthDate ?? '');
      setGender(updated.gender !== null && updated.gender !== undefined ? String(updated.gender) : '');
      setAvatarFileId(updated.avatarFileId ?? null);
      setAvatarUrl(updated.avatarUrl ?? '');
      onProfileUpdated(updated);
      setIsSaved(true);
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể lưu hồ sơ cá nhân.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsSaving(false);
      }
    }
  };

  const handleRegenerateAuraId = async () => {
    if (isDemoMode) return;
    const gen = sessionManager.getGeneration();
    setIsRegenerating(true);
    setError(null);
    setIsSaved(false);
    try {
      const res = await profileApi.regenerateAuraId();
      if (gen !== sessionManager.getGeneration()) return;
      setAuraId(res.auraId);
      if (profile) {
        onProfileUpdated({ ...profile, auraId: res.auraId });
      }
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tạo lại Aura ID.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsRegenerating(false);
      }
    }
  };

  return (
    <div className="mx-auto max-w-3xl py-6 space-y-6">
      <button
        type="button"
        onClick={() => setActiveTab('dashboard')}
        className="inline-flex items-center gap-2 font-body text-sm font-bold text-primary hover:underline cursor-pointer"
      >
        <ArrowLeft className="h-4 w-4" /> Quay lại Dashboard
      </button>

      <section className="overflow-hidden rounded-3xl border border-primary-container/50 bg-white shadow-md">
        <div className="bg-gradient-to-r from-primary-container/60 to-secondary-container/50 px-6 py-8 md:px-10">
          <div className="flex items-center gap-3 text-primary">
            <UserRound className="h-7 w-7" />
            <div>
              <h2 className="font-headline text-3xl font-bold">Hồ sơ cá nhân</h2>
              <p className="mt-1 font-body text-sm text-on-surface-variant">
                Đây là hình ảnh bạn sẽ mang theo khi kết nối với một Aura khác.
              </p>
            </div>
          </div>
        </div>

        <form onSubmit={handleSubmit} className="space-y-6 p-6 md:p-10">
          <div className="flex flex-col items-center gap-5 sm:flex-row sm:items-start">
            <AuthImage
              src={avatarUrl}
              fallbackSrc={isDemoMode ? DEFAULT_USER_AVATAR_FALLBACK : undefined}
              alt={name || 'Ảnh đại diện'}
              className="h-24 w-24 rounded-full border-4 border-white object-cover shadow-lg shrink-0"
              contextKey={`profile-${contextGeneration}`}
            />

            {isDemoMode ? (
              <div className="w-full">
                <label className="mb-2 flex items-center gap-2 font-body text-sm font-bold text-secondary">
                  <Camera className="h-4 w-4" /> Link ảnh đại diện (Demo)
                </label>
                <input
                  type="url"
                  value={avatarUrl}
                  onChange={(event) => {
                    setAvatarUrl(event.target.value);
                    markDirty();
                  }}
                  placeholder="https://..."
                  className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                />
              </div>
            ) : (
              <div className="w-full space-y-2">
                <label className="flex items-center gap-2 font-body text-sm font-bold text-secondary">
                  <Camera className="h-4 w-4" /> Ảnh đại diện riêng tư
                </label>
                <p className="text-xs text-on-surface-variant">
                  Hỗ trợ JPG, PNG, WebP (tối đa 3 MB). Ảnh được tải riêng tư qua máy chủ, không lưu localStorage.
                </p>
                <div className="flex flex-wrap items-center gap-2">
                  <label className="inline-flex items-center gap-2 rounded-full border border-primary/30 bg-primary-container/25 px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/50 cursor-pointer">
                    {isUploading ? <Loader2 className="h-4 w-4 animate-spin" /> : <Upload className="h-4 w-4" />}
                    <span>{isUploading ? 'Đang tải ảnh...' : 'Chọn ảnh mới'}</span>
                    <input
                      type="file"
                      accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp"
                      className="hidden"
                      disabled={isUploading}
                      onChange={handleAvatarFileSelect}
                    />
                  </label>
                  {avatarFileId && (
                    <button
                      type="button"
                      onClick={() => {
                        setAvatarFileId(null);
                        setAvatarUrl('');
                        markDirty();
                      }}
                      className="rounded-full border border-outline-variant px-3 py-2 text-xs font-semibold text-on-surface-variant hover:text-error cursor-pointer"
                    >
                      Gỡ ảnh
                    </button>
                  )}
                </div>
              </div>
            )}
          </div>

          <div className="grid gap-4 sm:grid-cols-2">
            <div>
              <label className="mb-2 block font-body text-sm font-bold text-secondary">Tên hiển thị</label>
              <input
                value={name}
                maxLength={120}
                onChange={(event) => {
                  setName(event.target.value);
                  markDirty();
                }}
                placeholder="Tên của bạn"
                className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
              />
            </div>

            {!isDemoMode && (
              <div>
                <label className="mb-2 block font-body text-sm font-bold text-secondary">Ngày sinh (YYYY-MM-DD)</label>
                <input
                  type="date"
                  max={today}
                  value={birthDate}
                  onChange={(event) => {
                    setBirthDate(event.target.value);
                    markDirty();
                  }}
                  className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                />
              </div>
            )}
          </div>

          {!isDemoMode && (
            <div className="grid gap-4 sm:grid-cols-2">
              <div>
                <label className="mb-2 block font-body text-sm font-bold text-secondary">Giới thiệu bản thân</label>
                <textarea
                  rows={3}
                  maxLength={500}
                  value={bio}
                  onChange={(event) => {
                    setBio(event.target.value);
                    markDirty();
                  }}
                  placeholder="Vài dòng chia sẻ về bạn..."
                  className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                />
              </div>

              <div>
                <label className="mb-2 block font-body text-sm font-bold text-secondary">Giới tính</label>
                <select
                  value={gender}
                  onChange={(event) => {
                    setGender(event.target.value);
                    markDirty();
                  }}
                  className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15"
                >
                  <option value="">Chưa chọn</option>
                  <option value="1">Nam</option>
                  <option value="2">Nữ</option>
                  <option value="3">Khác</option>
                </select>
              </div>
            </div>
          )}

          <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl bg-surface-container-low p-4">
            <div>
              <p className="font-body text-xs font-bold uppercase tracking-wider text-secondary">Aura ID của bạn</p>
              <p className="mt-1 font-headline text-lg font-bold text-primary">{auraId}</p>
            </div>
            {!isDemoMode && (
              <button
                type="button"
                disabled={isRegenerating}
                onClick={() => void handleRegenerateAuraId()}
                className="inline-flex items-center gap-1.5 rounded-full border border-outline-variant bg-white px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/30 disabled:opacity-50 cursor-pointer"
              >
                <RefreshCw className={`h-3.5 w-3.5 ${isRegenerating ? 'animate-spin' : ''}`} />
                Tạo lại Aura ID
              </button>
            )}
          </div>

          {error && (
            <p className="rounded-xl bg-error-container px-4 py-3 font-body text-xs font-semibold text-on-error-container">
              {error}
            </p>
          )}
          {isSaved && (
            <p className="flex items-center gap-2 rounded-xl bg-primary-container px-4 py-3 font-body text-sm font-semibold text-on-primary-container">
              <Check className="h-4 w-4" /> Đã lưu hồ sơ cá nhân của bạn.
            </p>
          )}

          <button
            type="submit"
            disabled={isSaving || isUploading}
            className="flex w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 font-body text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90 disabled:opacity-60 cursor-pointer"
          >
            <Heart className="h-4 w-4" />
            {isSaving ? 'Đang lưu...' : 'Lưu thay đổi'}
          </button>
        </form>
      </section>

      <section className="rounded-3xl border border-outline-variant/30 bg-white p-6 shadow-sm flex flex-col sm:flex-row gap-4 justify-between sm:items-center">
        <div className="space-y-1">
          <div className="flex items-center gap-2 text-primary">
            <ShieldCheck className="h-4 w-4 shrink-0" />
            <h3 className="font-headline text-base font-bold">Bảo mật tài khoản</h3>
          </div>
          {isDemoMode ? (
            <p className="font-body text-xs leading-relaxed text-amber-800 bg-amber-50 border border-amber-200 rounded-xl px-3 py-2">
              Bạn đang trải nghiệm <strong>Chế độ xem thử (Demo)</strong> không gắn với tài khoản thật nên tính năng đổi
              mật khẩu được vô hiệu hóa. Hãy đăng ký hoặc đăng nhập để thiết lập mật khẩu bảo mật.
            </p>
          ) : (
            <p className="font-body text-xs text-on-surface-variant">
              Cập nhật mật khẩu bảo mật định kỳ. Sau khi đổi mật khẩu, tất cả thiết bị đang đăng nhập sẽ cần đăng nhập
              lại.
            </p>
          )}
        </div>
        <button
          type="button"
          disabled={isDemoMode}
          onClick={() => {
            if (isDemoMode) return;
            setIsChangePasswordOpen(true);
          }}
          className="inline-flex items-center justify-center gap-1.5 rounded-full border border-primary/35 bg-primary-container/25 px-4 py-2.5 text-xs font-bold text-primary hover:bg-primary-container/50 disabled:opacity-50 disabled:cursor-not-allowed cursor-pointer shrink-0 self-start sm:self-auto"
        >
          <KeyRound className="h-3.5 w-3.5" /> Đổi mật khẩu
        </button>
      </section>

      {!isDemoMode && (
        <section className="rounded-3xl border border-outline-variant/30 bg-white p-6 shadow-sm flex flex-col sm:flex-row gap-3 justify-between items-center">
          <div>
            <h3 className="font-headline text-base font-bold text-primary">Phiên đăng nhập</h3>
            <p className="font-body text-xs text-on-surface-variant">
              Quản lý đăng xuất phiên hiện tại hoặc toàn bộ thiết bị khác.
            </p>
          </div>
          <div className="flex flex-wrap gap-2">
            <button
              type="button"
              onClick={() => void onLogout()}
              className="inline-flex items-center gap-1.5 rounded-full border border-outline-variant px-4 py-2 text-xs font-bold text-on-surface-variant hover:text-primary cursor-pointer"
            >
              <LogOut className="h-3.5 w-3.5" /> Đăng xuất
            </button>
            <button
              type="button"
              onClick={() => void onLogoutAll()}
              className="inline-flex items-center gap-1.5 rounded-full border border-error/30 bg-error-container/30 px-4 py-2 text-xs font-bold text-on-error-container hover:bg-error-container cursor-pointer"
            >
              <LogOut className="h-3.5 w-3.5" /> Đăng xuất tất cả thiết bị
            </button>
          </div>
        </section>
      )}

      {!isDemoMode && (
        <ChangePasswordModal
          isOpen={isChangePasswordOpen}
          onClose={() => setIsChangePasswordOpen(false)}
          onPasswordChanged={onPasswordChanged}
          isDemoMode={isDemoMode}
        />
      )}
    </div>
  );
}
