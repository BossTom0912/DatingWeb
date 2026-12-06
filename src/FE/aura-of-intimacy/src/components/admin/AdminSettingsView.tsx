import React, { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertCircle, CheckCircle2, Loader2, Lock, RefreshCw, Save, Sliders } from 'lucide-react';
import { adminApi } from '../../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../../api/adapters';
import { AdminAppSettingResponse } from '../../api/types';
import { formatUtcDateTime } from '../../utils/dateTime';

export default function AdminSettingsView() {
  const [settings, setSettings] = useState<AdminAppSettingResponse[]>([]);
  const [draftValues, setDraftValues] = useState<Record<string, string>>({});
  const [isLoading, setIsLoading] = useState(false);
  const [savingKey, setSavingKey] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const load = useCallback(async () => {
    setIsLoading(true);
    setError(null);
    try {
      const list = await adminApi.listSettings();
      setSettings(list);
      const map: Record<string, string> = {};
      for (const s of list) {
        map[s.key] = s.isSensitive ? '' : s.value;
      }
      setDraftValues(map);
    } catch (err) {
      if (!isAbortError(err)) {
        setError(formatApiErrorMessage(err, 'Không thể tải cấu hình hệ thống.'));
      }
    } finally {
      setIsLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const grouped = useMemo(() => {
    const map = new Map<string, AdminAppSettingResponse[]>();
    for (const s of settings) {
      const list = map.get(s.groupName) ?? [];
      list.push(s);
      map.set(s.groupName, list);
    }
    return Array.from(map.entries());
  }, [settings]);

  const handleSave = async (setting: AdminAppSettingResponse) => {
    const nextVal = (draftValues[setting.key] ?? '').trim();
    if (!nextVal) {
      setError(`Giá trị cho ${setting.key} không được để trống.`);
      return;
    }

    setSavingKey(setting.key);
    setError(null);
    setNotice(null);
    try {
      const updated = await adminApi.updateSetting(setting.key, { value: nextVal });
      setSettings((prev) => prev.map((s) => (s.key === updated.key ? updated : s)));
      setDraftValues((prev) => ({ ...prev, [updated.key]: updated.isSensitive ? '' : updated.value }));
      setNotice(`Đã cập nhật ${updated.key} và làm mới cache runtime.`);
    } catch (err) {
      setError(formatApiErrorMessage(err, `Không thể lưu ${setting.key}.`));
    } finally {
      setSavingKey(null);
    }
  };

  return (
    <div className="space-y-4 max-w-5xl mx-auto">
      <div className="flex items-center justify-between gap-2 bg-white border border-[#e7e2df] rounded-xl p-3">
        <div className="flex items-center gap-2">
          <Sliders className="w-4 h-4 text-[#78555e]" />
          <div>
            <h2 className="text-sm font-bold text-stone-900">Cấu hình Runtime AppSettings</h2>
            <p className="text-[11px] text-stone-500">
              Thay đổi có hiệu lực ngay lập tức sau khi lưu và được ghi nhận vào AuditLog.
            </p>
          </div>
        </div>
        <button
          type="button"
          onClick={() => void load()}
          className="inline-flex items-center gap-1 rounded-lg border border-[#e7e2df] px-2.5 py-1.5 text-xs font-semibold text-stone-700 hover:bg-stone-50 cursor-pointer"
        >
          <RefreshCw className={`w-3.5 h-3.5 ${isLoading ? 'animate-spin' : ''}`} /> Tải lại
        </button>
      </div>

      {error && (
        <div className="flex items-center gap-2 rounded-xl bg-rose-50 border border-rose-200 px-3.5 py-2.5 text-xs text-rose-700">
          <AlertCircle className="w-4 h-4 shrink-0" />
          <span>{error}</span>
        </div>
      )}
      {notice && (
        <div className="flex items-center gap-2 rounded-xl bg-emerald-50 border border-emerald-200 px-3.5 py-2.5 text-xs text-emerald-700">
          <CheckCircle2 className="w-4 h-4 shrink-0" />
          <span>{notice}</span>
        </div>
      )}

      <div className="space-y-4">
        {grouped.map(([groupName, groupSettings]) => (
          <div key={groupName} className="rounded-xl bg-white border border-[#e7e2df] overflow-hidden">
            <div className="px-4 py-2.5 bg-[#faf9f7] border-b border-[#e7e2df] text-[11px] font-bold uppercase tracking-wider text-[#78555e]">
              {groupName}
            </div>
            <div className="divide-y divide-[#e7e2df]">
              {groupSettings.map((s) => {
                const draft = draftValues[s.key] ?? '';
                const isBool = s.valueType.toLowerCase() === 'bool' || s.valueType.toLowerCase() === 'boolean';
                const isInt = s.valueType.toLowerCase() === 'int' || s.valueType.toLowerCase() === 'integer';
                const isChanged = s.isSensitive ? draft.trim().length > 0 : draft !== s.value;

                return (
                  <div
                    key={s.id}
                    className="p-4 flex flex-col md:flex-row md:items-center justify-between gap-3 text-xs"
                  >
                    <div className="space-y-0.5 min-w-0">
                      <div className="flex items-center gap-2">
                        <span className="font-mono font-bold text-stone-900">{s.key}</span>
                        <span className="rounded bg-stone-100 px-1.5 py-0.5 font-mono text-[10px] text-stone-500">
                          {s.valueType}
                        </span>
                        {s.isSensitive && (
                          <span className="inline-flex items-center gap-1 rounded bg-amber-100 text-amber-800 px-1.5 py-0.5 text-[10px] font-bold">
                            <Lock className="w-2.5 h-2.5" /> Sensitive
                          </span>
                        )}
                      </div>
                      {s.description && <p className="text-[11px] text-stone-500">{s.description}</p>}
                      {s.updatedAt && (
                        <p className="text-[10px] text-stone-400 font-mono">
                          Cập nhật: {formatUtcDateTime(s.updatedAt)}
                          {s.updatedByName ? ` bởi ${s.updatedByName}` : ''}
                        </p>
                      )}
                    </div>

                    <div className="flex items-center gap-2 shrink-0">
                      {isBool ? (
                        <select
                          value={draft}
                          onChange={(e) => setDraftValues((prev) => ({ ...prev, [s.key]: e.target.value }))}
                          className="rounded-lg border border-[#e7e2df] bg-white px-3 py-1.5 font-mono text-xs outline-none focus:border-[#78555e] w-32"
                        >
                          <option value="true">true</option>
                          <option value="false">false</option>
                        </select>
                      ) : (
                        <input
                          type={s.isSensitive ? 'password' : isInt ? 'number' : 'text'}
                          value={draft}
                          placeholder={s.isSensitive ? 'Nhập giá trị mới để ghi đè (********)' : ''}
                          onChange={(e) => setDraftValues((prev) => ({ ...prev, [s.key]: e.target.value }))}
                          className="rounded-lg border border-[#e7e2df] bg-[#faf9f7] px-3 py-1.5 font-mono text-xs outline-none focus:border-[#78555e] w-48"
                        />
                      )}
                      <button
                        type="button"
                        disabled={!isChanged || savingKey === s.key}
                        onClick={() => void handleSave(s)}
                        className="inline-flex items-center gap-1 rounded-lg bg-[#78555e] hover:opacity-95 disabled:opacity-40 text-white px-3 py-1.5 font-bold cursor-pointer"
                      >
                        {savingKey === s.key ? (
                          <Loader2 className="w-3.5 h-3.5 animate-spin" />
                        ) : (
                          <Save className="w-3.5 h-3.5" />
                        )}
                        Lưu
                      </button>
                    </div>
                  </div>
                );
              })}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}
