import React, { useState } from 'react';
import { 
  Heart, 
  Calendar, 
  PiggyBank as PiggyIcon, 
  Lightbulb, 
  Sparkles, 
  ArrowRight, 
  Camera, 
  UserRound,
  Plus, 
  DollarSign, 
  TrendingUp,
  MapPin,
  Clock
} from 'lucide-react';
import { Couple, MemoryLocation, SavingsGoal, SavingsTransaction } from '../types';

interface DashboardScreenProps {
  couple: Couple;
  daysTogether: number;
  visitedMemories: MemoryLocation[];
  setVisitedMemories: React.Dispatch<React.SetStateAction<MemoryLocation[]>>;
  savingsGoal: SavingsGoal;
  setSavingsGoal: React.Dispatch<React.SetStateAction<SavingsGoal>>;
  savingsTransactions: SavingsTransaction[];
  setSavingsTransactions: React.Dispatch<React.SetStateAction<SavingsTransaction[]>>;
  setActiveTab: (tab: string) => void;
  onAddMemoryClick: () => void;
}

export default function DashboardScreen({
  couple,
  daysTogether,
  visitedMemories,
  setVisitedMemories,
  savingsGoal,
  setSavingsGoal,
  savingsTransactions,
  setSavingsTransactions,
  setActiveTab,
  onAddMemoryClick
}: DashboardScreenProps) {
  const soloSince = new Date(couple.soloSince ?? couple.startDate);
  const soloSinceLabel = Number.isNaN(soloSince.getTime())
    ? 'hôm nay'
    : soloSince.toLocaleDateString('vi-VN');
  
  // Savings Deposit Modal State
  const [showSavingsModal, setShowSavingsModal] = useState(false);
  const [depositAmount, setDepositAmount] = useState('');
  const [depositNote, setDepositNote] = useState('');
  const [depositor, setDepositor] = useState(couple.name1);

  const handleDeposit = (e: React.FormEvent) => {
    e.preventDefault();
    const amount = parseFloat(depositAmount);
    if (isNaN(amount) || amount <= 0) return;

    // Update goal
    const updatedAmount = Math.min(savingsGoal.targetAmount, savingsGoal.currentAmount + amount);
    setSavingsGoal({
      ...savingsGoal,
      currentAmount: updatedAmount
    });

    // Add transaction record
    const newTx: SavingsTransaction = {
      id: Math.random().toString(),
      amount,
      date: new Date().toLocaleDateString('vi-VN'),
      note: depositNote.trim() || 'Gửi tiết kiệm chung 💖',
      sender: depositor
    };
    setSavingsTransactions([newTx, ...savingsTransactions]);

    // Reset and Close
    setDepositAmount('');
    setDepositNote('');
    setShowSavingsModal(false);
  };

  if (!couple.isConnected) {
    return (
      <div className="flex-grow">
        <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
          <div>
            <h2 className="font-headline text-3xl font-bold text-primary">Xin chào, {couple.name1}</h2>
            <p className="font-body text-sm text-on-surface-variant font-medium">Không gian này đang chờ một câu chuyện mới bắt đầu.</p>
          </div>
        </header>

        <section className="max-w-5xl mx-auto">
          <div className="relative overflow-hidden rounded-3xl border-[10px] border-white bg-gradient-to-br from-primary-container/65 via-surface-container-low to-secondary-container/50 px-6 py-16 text-center shadow-2xl md:px-12 md:py-24">
            <div className="absolute -top-14 -left-10 h-40 w-40 rounded-full bg-white/45 blur-2xl" />
            <div className="absolute -bottom-16 -right-10 h-48 w-48 rounded-full bg-primary/15 blur-2xl" />
            <div className="relative mx-auto max-w-lg">
              <div className="mx-auto mb-6 flex h-20 w-20 items-center justify-center rounded-full border-4 border-white bg-white/70 text-primary shadow-lg"><UserRound className="h-9 w-9" /></div>
              <span className="font-body text-xs font-bold uppercase tracking-[0.2em] text-secondary">Góc riêng của bạn</span>
              <h3 className="mt-3 font-headline text-4xl font-bold text-primary md:text-5xl">Bạn vẫn đang một mình</h3>
              <p className="mx-auto mt-4 max-w-md font-body text-base leading-relaxed text-on-surface-variant">Từ ngày {soloSinceLabel}, Aura là nơi để bạn hoàn thiện bản thân trước khi cùng ai đó lưu giữ những điều đẹp đẽ.</p>
              {!couple.profileCompleted && <button type="button" onClick={() => setActiveTab('profile')} className="mt-8 inline-flex items-center justify-center gap-2 rounded-full bg-primary px-6 py-3 font-body text-sm font-bold text-on-primary shadow-md transition hover:bg-primary/90">Hoàn thiện hồ sơ cá nhân <ArrowRight className="h-4 w-4" /></button>}
            </div>
          </div>
        </section>

        <section className="mx-auto mt-8 max-w-5xl rounded-3xl border border-primary-container/50 bg-white p-7 shadow-sm md:p-8">
          <h4 className="font-headline text-xl font-bold text-tertiary">Khi nào bạn sẵn sàng</h4>
          <p className="mt-2 font-body text-sm leading-relaxed text-on-surface-variant">Chỉnh sửa tên và ảnh đại diện để Aura phản ánh đúng bạn. Khi muốn kết nối, bạn có thể quay lại trang ghép đôi từ hồ sơ.</p>
        </section>
      </div>
    );
  }

  return (
    <div className="flex-grow">
      {/* Top Welcome App Bar */}
      <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Xin chào, {couple.name1} & {couple.name2}</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">Hôm nay của hai bạn thế nào? ✨</p>
        </div>
      </header>

      {/* Hero: Days Counter Card (Polaroid Style) */}
      <section className="mb-12 max-w-5xl mx-auto">
        <div className="relative group select-none">
          {/* Framed Image Card */}
          <div className="relative overflow-hidden rounded-3xl h-[380px] md:h-[480px] shadow-2xl border-[10px] border-white soft-float transition-all duration-700 hover:rotate-1">
            <img 
              className="w-full h-full object-cover" 
              src="https://lh3.googleusercontent.com/aida-public/AB6AXuDEYfIz4It4WHlnorKY-VhBdzlqx2yeb0NuIN0jlKZftlDTPKdycY5NQiAXh_OG8pQSlIGF6SAns1UgXnIzYhiPzpX-Ozf0RkQUFms2LHkonGpB6Ga9UYjO5TIJbQOpiz7UwhgghXinLpgM7hxdx_rK4uhQw8PYIfIqrHuYoy5OQrflGosmxswHPqdP06kJeR5l67vfpb5pQlzp1pIiPrd3ozz2x2lqAn1SAc4Ui2kUJAp8ZNaGNdLDKjAxfyCJGomjtdeCJbE_q0hJ" 
              alt="Our Story Portrait" 
            />
            {/* Soft Ambient Overlay */}
            <div className="absolute inset-0 bg-gradient-to-t from-primary/60 via-transparent to-transparent" />
            
            {/* Floating Days Badge */}
            <div className="absolute inset-0 flex flex-col items-center justify-center text-center p-8">
              <div className="bg-white/20 backdrop-blur-md rounded-2xl p-6 md:p-8 border border-white/30 text-white transform group-hover:scale-105 transition-all duration-500 shadow-xl max-w-sm">
                <span className="block font-body text-xs md:text-sm font-bold uppercase tracking-widest mb-2 text-primary-container">
                  Bên nhau được
                </span>
                <div className="flex items-baseline justify-center gap-2">
                  <h3 className="font-headline text-6xl md:text-7xl font-bold drop-shadow-md text-white">{daysTogether}</h3>
                  <span className="font-headline text-2xl md:text-3xl italic text-primary-container">ngày</span>
                </div>
                <div className="mt-4 flex items-center justify-center gap-2 text-xs font-semibold">
                  <Heart className="w-4 h-4 text-primary-container fill-primary-container" />
                  <p className="font-body">Kể từ ngày 15/02/2023</p>
                  <Heart className="w-4 h-4 text-primary-container fill-primary-container" />
                </div>
              </div>
            </div>
          </div>

          {/* Whimsical Deco Badge */}
          <div className="absolute -bottom-6 -right-6 w-24 h-24 bg-primary-container rounded-full flex items-center justify-center shadow-lg border-4 border-white animate-bounce hidden md:flex" style={{ animationDuration: '4s' }}>
            <Sparkles className="w-8 h-8 text-primary" />
          </div>
        </div>
      </section>

      {/* Bento Summary Grid */}
      <section className="grid grid-cols-1 md:grid-cols-3 gap-6 max-w-7xl mx-auto mb-12">
        
        {/* Card 1: Next Anniversary Countdown */}
        <div className="bg-white rounded-3xl p-8 shadow-md border border-primary-container/20 flex flex-col justify-between group hover:bg-primary-container/5 transition-all duration-300">
          <div>
            <div className="flex items-center justify-between mb-6">
              <h4 className="font-headline text-xl font-bold text-tertiary">Kỷ niệm tiếp theo</h4>
              <div className="p-3 bg-tertiary-container rounded-full text-tertiary">
                <Calendar className="w-5 h-5" />
              </div>
            </div>
            <p className="font-body text-xs text-on-surface-variant font-bold uppercase tracking-wider mb-2">Cột mốc ý nghĩa:</p>
            <p className="font-headline text-2xl font-bold text-primary">500 Ngày Yêu</p>
          </div>
          
          <div className="mt-8">
            <div className="flex justify-between items-end mb-2">
              <span className="font-body text-xs font-bold text-primary">Còn 48 ngày nữa</span>
              <span className="font-body text-xs text-on-surface-variant font-semibold">90%</span>
            </div>
            {/* Custom Progress Bar with heart pointer */}
            <div className="h-3.5 w-full bg-surface-container rounded-full relative">
              <div className="h-full bg-primary rounded-full" style={{ width: '90%' }} />
              <div className="absolute top-1/2 -translate-y-1/2" style={{ left: 'calc(90% - 12px)' }}>
                <Heart className="w-5 h-5 text-primary fill-primary heart-pulse" />
              </div>
            </div>
          </div>
        </div>

        {/* Card 2: Savings Goal (Piggy Bank) */}
        <div className="bg-white rounded-3xl p-8 shadow-md border border-primary-container/20 flex flex-col justify-between group hover:bg-secondary-container/5 transition-all duration-300">
          <div>
            <div className="flex items-center justify-between mb-6">
              <h4 className="font-headline text-xl font-bold text-secondary">Quỹ tiết kiệm chung</h4>
              <div className="p-3 bg-secondary-container rounded-full text-secondary">
                <PiggyIcon className="w-5 h-5" />
              </div>
            </div>
            <p className="font-body text-xs text-on-surface-variant font-bold uppercase tracking-wider mb-2">Mục tiêu: {savingsGoal.name}</p>
            <h3 className="font-headline text-2xl font-bold text-on-background">
              {savingsGoal.currentAmount.toLocaleString('vi-VN')}đ
            </h3>
            <p className="font-body text-xs font-semibold text-on-secondary-container/80 mt-1">
              Trên {savingsGoal.targetAmount.toLocaleString('vi-VN')}đ
            </p>
          </div>

          <div className="mt-8">
            {/* Progress track */}
            <div className="h-3 w-full bg-secondary-container rounded-full overflow-hidden">
              <div 
                className="h-full bg-secondary rounded-full transition-all duration-500" 
                style={{ width: `${(savingsGoal.currentAmount / savingsGoal.targetAmount) * 100}%` }} 
              />
            </div>
            <button 
              onClick={() => setShowSavingsModal(true)}
              className="mt-4 w-full py-2.5 bg-white border-2 border-secondary/20 hover:border-secondary hover:bg-secondary hover:text-white text-secondary rounded-full font-body text-xs font-bold transition-all active:scale-[0.98] cursor-pointer"
            >
              Gửi thêm tiền 💸
            </button>
          </div>
        </div>

        {/* Card 3: Date Suggestion (Routes directly to Date Planner) */}
        <div className="bg-primary-container/40 rounded-3xl p-8 shadow-md border border-primary-container/60 relative overflow-hidden group flex flex-col justify-between">
          <div>
            <div className="flex items-center justify-between mb-6">
              <h4 className="font-headline text-xl font-bold text-primary">Gợi ý hẹn hò tối nay</h4>
              <div className="p-3 bg-white rounded-full text-primary shadow-sm">
                <Lightbulb className="w-5 h-5" />
              </div>
            </div>
            <div className="italic font-headline text-xl text-primary leading-relaxed mb-4">
              "Hôm nay mình cùng đi dạo hồ Tây và ngắm hoàng hôn nhé?"
            </div>
            <p className="font-body text-xs text-on-primary-container/85 font-semibold">— Gợi ý cho một buổi chiều nhẹ nhàng</p>
          </div>

          <div className="mt-8 relative z-10">
            <button 
              onClick={() => setActiveTab('planner')}
              className="w-full bg-primary text-on-primary py-2.5 rounded-full font-body text-xs font-bold shadow-md hover:scale-[1.01] hover:shadow-lg transition-all active:scale-95 cursor-pointer flex items-center justify-center gap-2"
            >
              Lên lịch hẹn hò ngay
              <ArrowRight className="w-4 h-4" />
            </button>
          </div>
        </div>

      </section>

      {/* Memory Feed Showcase */}
      <section className="mt-12 max-w-7xl mx-auto">
        <div className="flex justify-between items-end mb-8">
          <div>
            <h3 className="font-headline text-2xl font-bold text-primary">Khoảnh khắc vừa qua</h3>
            <p className="font-body text-xs text-on-surface-variant font-medium">Những bức ảnh kỷ niệm lưu lại hạnh phúc của đôi mình</p>
          </div>
          <button 
            onClick={() => setActiveTab('map')}
            className="text-primary font-body text-sm font-bold flex items-center gap-1 hover:underline cursor-pointer"
          >
            Bản đồ kỷ niệm <ArrowRight className="w-4 h-4" />
          </button>
        </div>

        {/* Polaroid Memory Grid */}
        <div className="grid grid-cols-2 md:grid-cols-4 gap-6">
          {visitedMemories.slice(0, 3).map((memory) => (
            <div 
              key={memory.id} 
              className="aspect-square bg-white p-3 rounded-2xl shadow-md border border-outline-variant/30 hover:scale-105 transition-all duration-300 cursor-pointer flex flex-col justify-between"
            >
              <div className="w-full aspect-square overflow-hidden rounded-lg mb-2 bg-surface-container">
                <img 
                  className="w-full h-full object-cover filter saturate-90" 
                  src={memory.image} 
                  alt={memory.name} 
                  onError={(e) => {
                    // Fallback images if links fail
                    (e.target as HTMLImageElement).src = 'https://images.unsplash.com/photo-1518199266791-5375a83190b7?q=80&w=600&auto=format&fit=cover';
                  }}
                />
              </div>
              <div className="px-1 truncate">
                <p className="font-headline text-sm font-bold text-primary truncate">{memory.name}</p>
                <p className="font-body text-[10px] text-on-surface-variant font-medium flex items-center gap-0.5 truncate">
                  <MapPin className="w-3 h-3 shrink-0" /> {memory.location}
                </p>
              </div>
            </div>
          ))}

          {/* "Add Photo" Card trigger */}
          <div 
            onClick={onAddMemoryClick}
            className="aspect-square rounded-2xl bg-primary-container/30 border-4 border-dashed border-primary/20 hover:border-primary/40 flex flex-col items-center justify-center text-primary p-6 hover:scale-105 transition-all duration-300 cursor-pointer group"
          >
            <div className="p-4 bg-white rounded-full text-primary mb-3 shadow-sm group-hover:scale-110 transition-transform">
              <Camera className="w-6 h-6" />
            </div>
            <span className="font-body text-xs font-bold text-on-primary-container">Thêm ảnh kỷ niệm</span>
          </div>
        </div>
      </section>

      {/* Depositing Money into Piggy Bank Modal */}
      {showSavingsModal && (
        <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-4">
          <div className="bg-white rounded-3xl p-8 max-w-md w-full shadow-2xl border border-primary-container">
            <div className="flex items-center gap-3 mb-6">
              <div className="p-3 bg-secondary-container rounded-full text-secondary">
                <PiggyIcon className="w-6 h-6" />
              </div>
              <div>
                <h3 className="font-headline text-xl font-bold text-primary">Nuôi Heo Đất Chung 🐷</h3>
                <p className="font-body text-xs text-on-surface-variant font-medium">Tích lũy ngân quỹ du lịch cùng người ấy</p>
              </div>
            </div>

            <form onSubmit={handleDeposit} className="space-y-4">
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Số tiền đóng góp (đ)</label>
                <div className="relative">
                  <DollarSign className="absolute left-3 top-1/2 -translate-y-1/2 text-outline w-5 h-5" />
                  <input 
                    type="number" 
                    required
                    placeholder="Ví dụ: 500000"
                    value={depositAmount}
                    onChange={(e) => setDepositAmount(e.target.value)}
                    className="w-full bg-surface-container-low border border-outline-variant rounded-full py-3 pl-10 pr-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold"
                  />
                </div>
              </div>

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Lời nhắn ngọt ngào</label>
                <input 
                  type="text" 
                  placeholder="Để hai đứa cùng đi Đà Lạt nhé..."
                  value={depositNote}
                  onChange={(e) => setDepositNote(e.target.value)}
                  className="w-full bg-surface-container-low border border-outline-variant rounded-full py-3 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm"
                />
              </div>

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Ai là người gửi?</label>
                <div className="grid grid-cols-2 gap-2">
                  <button
                    type="button"
                    onClick={() => setDepositor(couple.name1)}
                    className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                      depositor === couple.name1 
                        ? 'bg-primary text-on-primary border-primary shadow-sm' 
                        : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                    }`}
                  >
                    {couple.name1}
                  </button>
                  <button
                    type="button"
                    onClick={() => setDepositor(couple.name2)}
                    className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                      depositor === couple.name2 
                        ? 'bg-primary text-on-primary border-primary shadow-sm' 
                        : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                    }`}
                  >
                    {couple.name2}
                  </button>
                </div>
              </div>

              {/* Transactions logs teaser inside form */}
              {savingsTransactions.length > 0 && (
                <div className="bg-surface-container-low p-4 rounded-2xl border border-outline-variant/30 mt-4">
                  <p className="text-xs font-bold text-secondary mb-2 flex items-center gap-1">
                    <TrendingUp className="w-3.5 h-3.5" /> Lịch sử đóng góp gần đây
                  </p>
                  <div className="space-y-2 max-h-24 overflow-y-auto custom-scrollbar">
                    {savingsTransactions.slice(0, 2).map((tx) => (
                      <div key={tx.id} className="flex justify-between items-center text-[10px] text-on-surface-variant font-semibold">
                        <span className="truncate max-w-[180px]">{tx.sender}: {tx.note}</span>
                        <span className="text-primary font-bold">+{tx.amount.toLocaleString('vi-VN')}đ</span>
                      </div>
                    ))}
                  </div>
                </div>
              )}

              <div className="flex gap-2 pt-4">
                <button
                  type="submit"
                  className="flex-grow bg-primary hover:bg-primary/95 text-on-primary py-3 rounded-full font-body text-sm font-bold shadow-md hover:scale-[1.01] transition-all cursor-pointer"
                >
                  Gửi Heo Đất 💖
                </button>
                <button
                  type="button"
                  onClick={() => setShowSavingsModal(false)}
                  className="bg-surface-container hover:bg-surface-container-high text-on-surface-variant py-3 px-6 rounded-full font-body text-sm font-bold transition-all cursor-pointer"
                >
                  Đóng
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

    </div>
  );
}
