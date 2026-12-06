import React, { useState } from 'react';
import { AlertTriangle, CheckCircle2, Flag, Loader2, X } from 'lucide-react';
import { reportsApi } from '../api/endpoints';
import { formatApiErrorMessage } from '../api/adapters';
import { ReportTargetType } from '../api/types';

const REPORT_REASONS = [
  { code: 'INAPPROPRIATE', label: 'Nội dung không phù hợp / phản cảm' },
  { code: 'HARASSMENT', label: 'Quấy rối, xúc phạm hoặc đe dọa' },
  { code: 'PRIVACY', label: 'Xâm phạm quyền riêng tư / thông tin nhạy cảm' },
  { code: 'SPAM', label: 'Spam hoặc nội dung gây phiền toái' },
  { code: 'OTHER', label: 'Lý do khác' },
] as const;

interface ReportContentModalProps {
  isOpen: boolean;
  targetType: ReportTargetType;
  targetId: string;
  targetTitle?: string | null;
  onClose: () => void;
}

export default function ReportContentModal({
  isOpen,
  targetType,
  targetId,
  targetTitle,
  onClose,
}: ReportContentModalProps) {
  const [reasonCode, setReasonCode] = useState<string>('INAPPROPRIATE');
  const [description, setDescription] = useState('');
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [submitted, setSubmitted] = useState(false);

  if (!isOpen) return null;

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setIsSubmitting(true);
    setError(null);
    try {
      await reportsApi.create({
        targetType,
        targetId,
        reasonCode,
        description: description.trim() || null,
      });
      setSubmitted(true);
    } catch (err) {
      setError(formatApiErrorMessage(err, 'Không thể gửi báo cáo. Vui lòng thử lại.'));
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleClose = () => {
    setSubmitted(false);
    setError(null);
    setDescription('');
    setReasonCode('INAPPROPRIATE');
    onClose();
  };

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/45 backdrop-blur-xs p-4"
      onClick={handleClose}
    >
      <div
        className="w-full max-w-md rounded-3xl bg-white border border-outline-variant/25 shadow-2xl overflow-hidden"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="flex items-center justify-between px-6 py-4 border-b border-outline-variant/15 bg-surface-container-low/60">
          <div className="flex items-center gap-2.5">
            <div className="w-9 h-9 rounded-full bg-rose-50 text-rose-600 flex items-center justify-center">
              <Flag className="w-4 h-4" />
            </div>
            <div>
              <h3 className="font-headline text-lg font-bold text-on-surface">Báo cáo nội dung</h3>
              {targetTitle && (
                <p className="text-xs text-on-surface-variant truncate max-w-[260px]">{targetTitle}</p>
              )}
            </div>
          </div>
          <button
            type="button"
            onClick={handleClose}
            className="p-1.5 rounded-full text-on-surface-variant hover:bg-surface-container cursor-pointer"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        {submitted ? (
          <div className="p-6 text-center space-y-4">
            <div className="mx-auto w-12 h-12 rounded-full bg-emerald-50 text-emerald-600 flex items-center justify-center">
              <CheckCircle2 className="w-6 h-6" />
            </div>
            <div>
              <p className="font-bold text-on-surface">Đã gửi báo cáo thành công</p>
              <p className="text-xs text-on-surface-variant mt-1">
                Đội ngũ kiểm duyệt sẽ xem xét và phản hồi trạng thái cho bạn trong mục Hỗ trợ & Báo cáo.
              </p>
            </div>
            <button
              type="button"
              onClick={handleClose}
              className="w-full rounded-full bg-primary text-on-primary font-bold py-2.5 text-sm hover:opacity-95 cursor-pointer"
            >
              Đóng
            </button>
          </div>
        ) : (
          <form onSubmit={(e) => void handleSubmit(e)} className="p-6 space-y-4">
            {error && (
              <div className="flex items-start gap-2 rounded-2xl bg-rose-50 border border-rose-200 px-3.5 py-2.5 text-xs text-rose-700">
                <AlertTriangle className="w-4 h-4 shrink-0 mt-0.5" />
                <span>{error}</span>
              </div>
            )}

            <div className="space-y-2">
              <label className="text-xs font-bold text-on-surface-variant uppercase tracking-wider">
                Lý do báo cáo
              </label>
              <div className="space-y-1.5">
                {REPORT_REASONS.map((r) => (
                  <label
                    key={r.code}
                    className={`flex items-center gap-3 rounded-2xl border px-3.5 py-2.5 text-xs cursor-pointer transition ${
                      reasonCode === r.code
                        ? 'border-primary bg-primary-container/25 text-primary font-bold'
                        : 'border-outline-variant/25 text-on-surface hover:bg-surface-container-low'
                    }`}
                  >
                    <input
                      type="radio"
                      name="report-reason"
                      value={r.code}
                      checked={reasonCode === r.code}
                      onChange={() => setReasonCode(r.code)}
                      className="accent-primary"
                    />
                    <span>{r.label}</span>
                  </label>
                ))}
              </div>
            </div>

            <div className="space-y-1.5">
              <label className="text-xs font-bold text-on-surface-variant uppercase tracking-wider">
                Chi tiết bổ sung (tùy chọn)
              </label>
              <textarea
                rows={3}
                maxLength={1000}
                value={description}
                onChange={(e) => setDescription(e.target.value)}
                placeholder="Mô tả ngắn gọn vấn đề bạn gặp phải..."
                className="w-full rounded-2xl border border-outline-variant/30 bg-surface-container-low/50 px-3.5 py-2.5 text-sm outline-none focus:border-primary resize-none"
              />
            </div>

            <div className="flex items-center justify-end gap-2 pt-2">
              <button
                type="button"
                onClick={handleClose}
                className="rounded-full px-4 py-2 text-xs font-bold text-on-surface-variant hover:bg-surface-container cursor-pointer"
              >
                Hủy
              </button>
              <button
                type="submit"
                disabled={isSubmitting}
                className="inline-flex items-center gap-2 rounded-full bg-rose-600 hover:bg-rose-700 disabled:opacity-50 text-white font-bold px-5 py-2 text-xs cursor-pointer"
              >
                {isSubmitting && <Loader2 className="w-3.5 h-3.5 animate-spin" />}
                Gửi báo cáo
              </button>
            </div>
          </form>
        )}
      </div>
    </div>
  );
}
