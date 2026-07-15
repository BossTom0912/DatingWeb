import { FormEvent, useState } from 'react';
import { ArrowLeft, Camera, Check, Heart, UserRound } from 'lucide-react';
import { Couple } from '../types';

interface PersonalProfileScreenProps {
  couple: Couple;
  setCouple: (couple: Couple) => void;
  setActiveTab: (tab: string) => void;
}

export default function PersonalProfileScreen({ couple, setCouple, setActiveTab }: PersonalProfileScreenProps) {
  const [name, setName] = useState(couple.name1);
  const [avatarUrl, setAvatarUrl] = useState(couple.avatar1);
  const [isSaved, setIsSaved] = useState(false);

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    const cleanName = name.trim();
    if (!cleanName) return;
    setCouple({ ...couple, name1: cleanName, avatar1: avatarUrl.trim() || couple.avatar1, profileCompleted: true });
    setIsSaved(true);
  };

  return (
    <div className="mx-auto max-w-3xl py-6">
      <button type="button" onClick={() => setActiveTab('dashboard')} className="mb-6 inline-flex items-center gap-2 font-body text-sm font-bold text-primary hover:underline"><ArrowLeft className="h-4 w-4" /> Quay lại Dashboard</button>
      <section className="overflow-hidden rounded-3xl border border-primary-container/50 bg-white shadow-md">
        <div className="bg-gradient-to-r from-primary-container/60 to-secondary-container/50 px-6 py-8 md:px-10"><div className="flex items-center gap-3 text-primary"><UserRound className="h-7 w-7" /><div><h2 className="font-headline text-3xl font-bold">Hồ sơ cá nhân</h2><p className="mt-1 font-body text-sm text-on-surface-variant">Đây là hình ảnh bạn sẽ mang theo khi kết nối với một Aura khác.</p></div></div></div>
        <form onSubmit={handleSubmit} className="space-y-6 p-6 md:p-10">
          <div className="flex flex-col items-center gap-4 sm:flex-row sm:items-start"><img src={avatarUrl || couple.avatar1} alt={name || 'Ảnh đại diện'} className="h-24 w-24 rounded-full border-4 border-white object-cover shadow-lg" /><div className="w-full"><label className="mb-2 flex items-center gap-2 font-body text-sm font-bold text-secondary"><Camera className="h-4 w-4" /> Link ảnh đại diện</label><input type="url" value={avatarUrl} onChange={(event) => { setAvatarUrl(event.target.value); setIsSaved(false); }} placeholder="https://..." className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div></div>
          <div><label className="mb-2 block font-body text-sm font-bold text-secondary">Tên hiển thị</label><input value={name} onChange={(event) => { setName(event.target.value); setIsSaved(false); }} placeholder="Tên của bạn" className="w-full rounded-xl border border-outline-variant bg-white px-4 py-3 text-sm outline-none transition focus:border-primary focus:ring-2 focus:ring-primary/15" /></div>
          <div className="rounded-2xl bg-surface-container-low p-4"><p className="font-body text-xs font-bold uppercase tracking-wider text-secondary">Aura ID của bạn</p><p className="mt-1 font-headline text-lg font-bold text-primary">{couple.id1}</p></div>
          {isSaved && <p className="flex items-center gap-2 rounded-xl bg-primary-container px-4 py-3 font-body text-sm font-semibold text-on-primary-container"><Check className="h-4 w-4" /> Đã lưu hồ sơ cá nhân của bạn.</p>}
          <button type="submit" className="flex w-full items-center justify-center gap-2 rounded-full bg-primary px-5 py-3 font-body text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90"><Heart className="h-4 w-4" /> Lưu thay đổi</button>
        </form>
      </section>
    </div>
  );
}
