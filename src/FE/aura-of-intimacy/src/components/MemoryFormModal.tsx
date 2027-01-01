import React, { ChangeEvent, FormEvent, useEffect, useRef, useState } from 'react';
import { Camera, Eye, Heart, Loader2, Lock, MapPin, Trash2, Upload, X } from 'lucide-react';
import { MemoryLocation } from '../types';
import { filesApi, memoriesApi } from '../api/endpoints';
import { formatApiErrorMessage, isAbortError } from '../api/adapters';
import { sessionManager } from '../api/sessionManager';
import { MemoryType, MemoryVisibility } from '../api/types';
import { getLocalDateOnlyToday } from '../utils/dateTime';
import AuthImage from './AuthImage';

interface UploadedImageEntry {
  fileId: string;
  contentUrl: string;
  originalFileName: string;
}

interface MemoryFormModalProps {
  isOpen: boolean;
  isDemoMode: boolean;
  editingMemory?: MemoryLocation | null;
  contextGeneration: number;
  onClose: () => void;
  onSavedServerMemory: (savedId: string) => Promise<void> | void;
  onSaveDemoMemory?: (memory: MemoryLocation) => void;
}

const DEMO_PRESET_PHOTOS = [
  {
    title: 'Picnic Chiều',
    url: 'https://images.unsplash.com/photo-1526218626217-dc65a29bb444?q=80&w=600&auto=format&fit=cover',
  },
  {
    title: 'Quán Cà Phê',
    url: 'https://images.unsplash.com/photo-1543007630-9710e4a00a20?q=80&w=600&auto=format&fit=cover',
  },
  {
    title: 'Bãi Biển',
    url: 'https://images.unsplash.com/photo-1507525428034-b723cf961d3e?q=80&w=600&auto=format&fit=cover',
  },
  {
    title: 'Ăn Tối Lãng Mạn',
    url: 'https://images.unsplash.com/photo-1517248135467-4c7edcad34c4?q=80&w=600&auto=format&fit=cover',
  },
];

export default function MemoryFormModal({
  isOpen,
  isDemoMode,
  editingMemory,
  contextGeneration,
  onClose,
  onSavedServerMemory,
  onSaveDemoMemory,
}: MemoryFormModalProps) {
  const [title, setTitle] = useState('');
  const [locationName, setLocationName] = useState('');
  const [memoryDate, setMemoryDate] = useState(getLocalDateOnlyToday());
  const [type, setType] = useState<MemoryType>('Visited');
  const [visibility, setVisibility] = useState<MemoryVisibility>('CoupleOnly');
  const [note, setNote] = useState('');
  const [latitudeStr, setLatitudeStr] = useState('');
  const [longitudeStr, setLongitudeStr] = useState('');
  const [uploadedImages, setUploadedImages] = useState<UploadedImageEntry[]>([]);
  const [demoImageUrl, setDemoImageUrl] = useState(DEMO_PRESET_PHOTOS[0].url);

  const [isUploading, setIsUploading] = useState(false);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const uploadAbortRef = useRef<AbortController | null>(null);

  useEffect(() => {
    return () => {
      uploadAbortRef.current?.abort();
    };
  }, []);

  useEffect(() => {
    if (!isOpen) {
      uploadAbortRef.current?.abort();
      setIsUploading(false);
      return;
    }
    setError(null);
    if (editingMemory) {
      setTitle(editingMemory.name);
      setLocationName(
        editingMemory.location === 'Chưa ghi địa điểm' ? '' : editingMemory.location,
      );
      setMemoryDate(editingMemory.rawDate || getLocalDateOnlyToday());
      setType(editingMemory.type === 'wishlist' ? 'Wishlist' : 'Visited');
      setVisibility(editingMemory.visibility === 'Private' ? 'Private' : 'CoupleOnly');
      setNote(editingMemory.description ?? '');
      setLatitudeStr(
        editingMemory.latitude !== null && editingMemory.latitude !== undefined
          ? String(editingMemory.latitude)
          : '',
      );
      setLongitudeStr(
        editingMemory.longitude !== null && editingMemory.longitude !== undefined
          ? String(editingMemory.longitude)
          : '',
      );
      setUploadedImages(
        (editingMemory.images ?? []).map((img) => ({
          fileId: img.fileId,
          contentUrl: img.contentUrl,
          originalFileName: img.originalFileName,
        })),
      );
      setDemoImageUrl(editingMemory.image || DEMO_PRESET_PHOTOS[0].url);
    } else {
      setTitle('');
      setLocationName('');
      setMemoryDate(getLocalDateOnlyToday());
      setType('Visited');
      setVisibility('CoupleOnly');
      setNote('');
      setLatitudeStr('');
      setLongitudeStr('');
      setUploadedImages([]);
      setDemoImageUrl(DEMO_PRESET_PHOTOS[0].url);
    }
  }, [isOpen, editingMemory, contextGeneration]);

  if (!isOpen) return null;

  const handleFilesSelected = async (e: ChangeEvent<HTMLInputElement>) => {
    const selectedFiles = Array.from(e.target.files ?? []);
    e.target.value = '';
    if (selectedFiles.length === 0 || isDemoMode) return;

    if (uploadedImages.length + selectedFiles.length > 10) {
      setError('Tối đa 10 ảnh cho mỗi kỷ niệm.');
      return;
    }

    uploadAbortRef.current?.abort();
    const controller = new AbortController();
    uploadAbortRef.current = controller;
    const gen = sessionManager.getGeneration();
    setIsUploading(true);
    setError(null);
    try {
      for (const file of selectedFiles) {
        const dto = await filesApi.upload(file, 'MemoryImage', controller.signal);
        if (controller.signal.aborted || gen !== sessionManager.getGeneration()) return;
        const entry: UploadedImageEntry = {
          fileId: dto.id,
          contentUrl: `/api/files/${dto.id}/content`,
          originalFileName: dto.originalFileName,
        };
        setUploadedImages((prev) =>
          prev.some((img) => img.fileId === entry.fileId) ? prev : [...prev, entry],
        );
      }
    } catch (err) {
      if (controller.signal.aborted || isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể tải ảnh kỷ niệm lên máy chủ.'));
    } finally {
      if (!controller.signal.aborted && gen === sessionManager.getGeneration()) {
        setIsUploading(false);
      }
    }
  };

  const handleSubmit = async (e: FormEvent) => {
    e.preventDefault();
    const cleanTitle = title.trim();
    if (!cleanTitle) {
      setError('Vui lòng nhập tên kỷ niệm.');
      return;
    }

    if (isDemoMode && onSaveDemoMemory) {
      const randX = Math.floor(Math.random() * 55) + 20;
      const randY = Math.floor(Math.random() * 55) + 20;
      const parts = memoryDate.split('-');
      const formattedDate = parts.length === 3 ? `${parts[2]}/${parts[1]}/${parts[0]}` : memoryDate;
      onSaveDemoMemory({
        id: editingMemory?.id ?? `mem-${Math.random().toString(36).slice(2)}`,
        name: cleanTitle,
        location: locationName.trim() || 'Chưa ghi địa điểm',
        date: formattedDate,
        rawDate: memoryDate,
        image: demoImageUrl || DEMO_PRESET_PHOTOS[0].url,
        type: type === 'Wishlist' ? 'wishlist' : 'visited',
        description: note.trim() || undefined,
        coordinates: editingMemory?.coordinates ?? { x: randX, y: randY },
        isFavorite: editingMemory?.isFavorite ?? false,
      });
      onClose();
      return;
    }

    const hasLat = latitudeStr.trim() !== '';
    const hasLon = longitudeStr.trim() !== '';
    if (hasLat !== hasLon) {
      setError('Nếu nhập tọa độ GPS, hãy nhập đủ cả Vĩ độ (Latitude) và Kinh độ (Longitude).');
      return;
    }

    let latitude: number | null = null;
    let longitude: number | null = null;
    if (hasLat && hasLon) {
      latitude = Number(latitudeStr.trim());
      longitude = Number(longitudeStr.trim());
      if (
        Number.isNaN(latitude) ||
        Number.isNaN(longitude) ||
        latitude < -90 ||
        latitude > 90 ||
        longitude < -180 ||
        longitude > 180
      ) {
        setError('Tọa độ GPS không hợp lệ (Latitude: -90..90, Longitude: -180..180).');
        return;
      }
    }

    const gen = sessionManager.getGeneration();
    setIsSubmitting(true);
    setError(null);
    try {
      const payload = {
        title: cleanTitle,
        locationName: locationName.trim() || null,
        latitude,
        longitude,
        memoryDate,
        type,
        note: note.trim() || null,
        visibility,
        fileIds: uploadedImages.map((img) => img.fileId),
      };

      const saved = editingMemory
        ? await memoriesApi.update(editingMemory.id, payload)
        : await memoriesApi.create(payload);

      if (gen !== sessionManager.getGeneration()) return;
      await onSavedServerMemory(saved.id);
      onClose();
    } catch (err) {
      if (isAbortError(err) || gen !== sessionManager.getGeneration()) return;
      setError(formatApiErrorMessage(err, 'Không thể lưu kỷ niệm lên máy chủ.'));
    } finally {
      if (gen === sessionManager.getGeneration()) {
        setIsSubmitting(false);
      }
    }
  };

  return (
    <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-4">
      <div className="bg-white rounded-3xl p-6 md:p-8 max-w-lg w-full shadow-2xl border border-primary-container max-h-[92vh] overflow-y-auto custom-scrollbar">
        <div className="flex justify-between items-center mb-6">
          <div className="flex items-center gap-2">
            <div className="p-2.5 bg-primary-container rounded-full text-primary">
              <Heart className="w-5 h-5 fill-primary/10" />
            </div>
            <div>
              <h3 className="font-headline text-xl font-bold text-primary">
                {editingMemory ? 'Chỉnh Sửa Kỷ Niệm' : 'Lưu Kỷ Niệm Mới 📝'}
              </h3>
              <p className="font-body text-xs text-on-surface-variant font-medium">
                Bổ sung kho tàng hạnh phúc của đôi mình
              </p>
            </div>
          </div>
          <button
            type="button"
            onClick={onClose}
            className="text-on-surface-variant hover:text-primary p-1.5 rounded-full hover:bg-surface-container transition-colors cursor-pointer"
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="space-y-4">
          {/* Type toggle */}
          <div>
            <label className="block text-xs font-bold text-on-surface-variant mb-1.5">Loại kỷ niệm</label>
            <div className="grid grid-cols-2 gap-2">
              <button
                type="button"
                onClick={() => setType('Visited')}
                className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                  type === 'Visited'
                    ? 'bg-primary text-on-primary border-primary shadow-sm'
                    : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                }`}
              >
                Đã đi ăn/chơi 🎉
              </button>
              <button
                type="button"
                onClick={() => setType('Wishlist')}
                className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                  type === 'Wishlist'
                    ? 'bg-secondary text-on-secondary border-secondary shadow-sm'
                    : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                }`}
              >
                Muốn đi trong tương lai ⭐
              </button>
            </div>
          </div>

          {!isDemoMode && (
            <div>
              <label className="block text-xs font-bold text-on-surface-variant mb-1.5">Quyền hiển thị</label>
              <div className="grid grid-cols-2 gap-2">
                <button
                  type="button"
                  onClick={() => setVisibility('CoupleOnly')}
                  className={`flex items-center justify-center gap-1.5 py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                    visibility === 'CoupleOnly'
                      ? 'bg-primary text-on-primary border-primary shadow-sm'
                      : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                  }`}
                >
                  <Eye className="w-3.5 h-3.5" />
                  Cả hai cùng xem (CoupleOnly)
                </button>
                <button
                  type="button"
                  onClick={() => setVisibility('Private')}
                  className={`flex items-center justify-center gap-1.5 py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                    visibility === 'Private'
                      ? 'bg-tertiary text-on-tertiary border-tertiary shadow-sm'
                      : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                  }`}
                >
                  <Lock className="w-3.5 h-3.5" />
                  Chỉ mình tôi (Private)
                </button>
              </div>
            </div>
          )}

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div>
              <label className="block text-xs font-bold text-on-surface-variant mb-1">
                Tên kỷ niệm / Địa danh *
              </label>
              <input
                type="text"
                required
                maxLength={200}
                placeholder="Ví dụ: Đỉnh Langbiang"
                value={title}
                onChange={(e) => setTitle(e.target.value)}
                className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold text-on-surface"
              />
            </div>
            <div>
              <label className="block text-xs font-bold text-on-surface-variant mb-1">
                Địa điểm (tùy chọn)
              </label>
              <input
                type="text"
                maxLength={250}
                placeholder="Ví dụ: Lâm Đồng"
                value={locationName}
                onChange={(e) => setLocationName(e.target.value)}
                className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold text-on-surface"
              />
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div>
              <label className="block text-xs font-bold text-on-surface-variant mb-1">
                Ngày kỷ niệm (YYYY-MM-DD) *
              </label>
              <input
                type="date"
                required
                value={memoryDate}
                onChange={(e) => setMemoryDate(e.target.value)}
                className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold text-on-surface"
              />
            </div>

            {isDemoMode ? (
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">
                  Đường dẫn ảnh (Demo URL)
                </label>
                <input
                  type="text"
                  placeholder="https://images.unsplash.com/..."
                  value={demoImageUrl}
                  onChange={(e) => setDemoImageUrl(e.target.value)}
                  className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-xs font-semibold text-on-surface"
                />
              </div>
            ) : (
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">
                  Ảnh kỷ niệm riêng tư ({uploadedImages.length}/10)
                </label>
                <label className="flex items-center justify-center gap-2 rounded-full border border-primary/35 bg-primary-container/25 px-4 py-2 text-xs font-bold text-primary hover:bg-primary-container/50 cursor-pointer">
                  {isUploading ? <Loader2 className="w-4 h-4 animate-spin" /> : <Upload className="w-4 h-4" />}
                  <span>{isUploading ? 'Đang tải ảnh...' : 'Chọn ảnh (JPG/PNG/WebP)'}</span>
                  <input
                    type="file"
                    multiple
                    accept=".jpg,.jpeg,.png,.webp,image/jpeg,image/png,image/webp"
                    className="hidden"
                    disabled={isUploading || uploadedImages.length >= 10}
                    onChange={handleFilesSelected}
                  />
                </label>
              </div>
            )}
          </div>

          {!isDemoMode && uploadedImages.length > 0 && (
            <div className="grid grid-cols-4 gap-2">
              {uploadedImages.map((img) => (
                <div
                  key={img.fileId}
                  className="relative aspect-square rounded-xl overflow-hidden border border-outline-variant/40 group"
                >
                  <AuthImage
                    src={img.contentUrl}
                    alt={img.originalFileName}
                    className="w-full h-full object-cover"
                    contextKey={`mem-modal-${contextGeneration}`}
                  />
                  <button
                    type="button"
                    onClick={() =>
                      setUploadedImages((prev) => prev.filter((item) => item.fileId !== img.fileId))
                    }
                    className="absolute top-1 right-1 rounded-full bg-black/60 p-1 text-white hover:bg-error cursor-pointer"
                    title="Gỡ ảnh"
                  >
                    <Trash2 className="w-3 h-3" />
                  </button>
                </div>
              ))}
            </div>
          )}

          {isDemoMode && (
            <div>
              <label className="block text-xs font-bold text-on-surface-variant mb-1.5">
                Hoặc chọn nhanh ảnh minh họa lãng mạn
              </label>
              <div className="grid grid-cols-4 gap-2">
                {DEMO_PRESET_PHOTOS.map((photo, i) => (
                  <div
                    key={i}
                    onClick={() => setDemoImageUrl(photo.url)}
                    className={`relative aspect-square rounded-xl overflow-hidden cursor-pointer border-2 transition-all ${
                      demoImageUrl === photo.url
                        ? 'border-primary ring-2 ring-primary-container scale-95'
                        : 'border-transparent hover:scale-105'
                    }`}
                  >
                    <img className="w-full h-full object-cover" src={photo.url} alt={photo.title} />
                    <div className="absolute inset-0 bg-black/25 flex items-end justify-center p-1">
                      <span className="text-[8px] text-white font-body font-bold truncate text-center">
                        {photo.title}
                      </span>
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}

          {!isDemoMode && (
            <div className="grid grid-cols-2 gap-3 rounded-2xl bg-surface-container-low p-3 border border-outline-variant/25">
              <div>
                <label className="flex items-center gap-1 text-[11px] font-bold text-on-surface-variant mb-1">
                  <MapPin className="w-3 h-3 text-primary" /> Vĩ độ GPS (tùy chọn)
                </label>
                <input
                  type="number"
                  step="any"
                  min={-90}
                  max={90}
                  placeholder="Chưa có (Unknown)"
                  value={latitudeStr}
                  onChange={(e) => setLatitudeStr(e.target.value)}
                  className="w-full bg-white border border-outline-variant rounded-full py-1.5 px-3 text-xs outline-none focus:border-primary"
                />
              </div>
              <div>
                <label className="flex items-center gap-1 text-[11px] font-bold text-on-surface-variant mb-1">
                  <MapPin className="w-3 h-3 text-primary" /> Kinh độ GPS (tùy chọn)
                </label>
                <input
                  type="number"
                  step="any"
                  min={-180}
                  max={180}
                  placeholder="Chưa có (Unknown)"
                  value={longitudeStr}
                  onChange={(e) => setLongitudeStr(e.target.value)}
                  className="w-full bg-white border border-outline-variant rounded-full py-1.5 px-3 text-xs outline-none focus:border-primary"
                />
              </div>
            </div>
          )}

          <div>
            <label className="block text-xs font-bold text-on-surface-variant mb-1">Ghi chú / Nhật ký ngắn</label>
            <textarea
              rows={3}
              maxLength={2000}
              placeholder="Ghi lại xúc cảm ngọt ngào lúc ấy..."
              value={note}
              onChange={(e) => setNote(e.target.value)}
              className="w-full bg-surface-container-low p-4 rounded-2xl border border-outline-variant/45 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm italic"
            />
          </div>

          {error && (
            <p className="rounded-xl bg-error-container px-4 py-2.5 text-xs font-semibold text-on-error-container">
              {error}
            </p>
          )}

          <div className="flex gap-2.5 pt-4 border-t border-outline-variant/10">
            <button
              type="submit"
              disabled={isSubmitting || isUploading}
              className="flex-grow bg-primary hover:bg-primary/95 disabled:opacity-60 text-on-primary py-3 rounded-full font-body text-sm font-bold shadow-md hover:scale-[1.01] transition-all cursor-pointer flex items-center justify-center gap-1"
            >
              <Camera className="w-4 h-4" />
              <span>{isSubmitting ? 'Đang lưu...' : editingMemory ? 'Cập nhật kỷ niệm' : 'Lưu kỷ niệm ngay'}</span>
            </button>
            <button
              type="button"
              onClick={onClose}
              className="bg-surface-container hover:bg-surface-container-high text-on-surface-variant py-3 px-6 rounded-full font-body text-sm font-bold transition-all cursor-pointer"
            >
              Đóng
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
