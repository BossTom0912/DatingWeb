import React, { useState } from 'react';
import { 
  Heart, 
  MapPin, 
  Calendar, 
  CheckSquare, 
  BookOpen, 
  Sparkles, 
  Flower, 
  Utensils, 
  Activity, 
  Smile, 
  Lock, 
  PenTool,
  Save
} from 'lucide-react';
import { DatePlanner, Couple } from '../types';

interface DatePlannerScreenProps {
  couple: Couple;
  plannerData: DatePlanner;
  setPlannerData: React.Dispatch<React.SetStateAction<DatePlanner>>;
}

export default function DatePlannerScreen({
  couple,
  plannerData,
  setPlannerData
}: DatePlannerScreenProps) {
  
  const [diaryMood, setDiaryMood] = useState('💖');
  const [diaryText, setDiaryText] = useState('');
  const [isDiarySaved, setIsDiarySaved] = useState(false);

  // Calculate dynamic progress from checklist
  const totalItems = plannerData.checklist.length;
  const completedItems = plannerData.checklist.filter(item => item.completed).length;
  const calculatedProgress = totalItems > 0 ? Math.round((completedItems / totalItems) * 100) : 0;

  const handleToggleChecklist = (id: string) => {
    const updatedChecklist = plannerData.checklist.map(item => {
      if (item.id === id) {
        return { ...item, completed: !item.completed };
      }
      return item;
    });

    // Automatically recalculate progress value and set state
    const newCompleted = updatedChecklist.filter(item => item.completed).length;
    const newProgress = Math.round((newCompleted / totalItems) * 100);

    setPlannerData({
      ...plannerData,
      checklist: updatedChecklist,
      progress: newProgress
    });
  };

  const handleSaveDiary = (e: React.FormEvent) => {
    e.preventDefault();
    if (!diaryText.trim()) return;

    setPlannerData({
      ...plannerData,
      diaryNotes: {
        mood: diaryMood,
        text: diaryText.trim(),
        date: new Date().toLocaleDateString('vi-VN')
      }
    });

    setIsDiarySaved(true);
  };

  return (
    <div className="flex-grow">
      {/* Header */}
      <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Kế Hoạch Hẹn Hò</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">Cùng nhau chuẩn bị cho những ngày hẹn hò trọn vẹn và đong đầy yêu thương</p>
        </div>
      </header>

      <div className="max-w-7xl mx-auto space-y-12 pb-24">
        
        {/* Next Adventure Hero Summary Card */}
        <section className="mt-4">
          <div className="relative overflow-hidden rounded-3xl bg-white shadow-md p-8 flex flex-col md:flex-row gap-8 items-center border border-primary-container/20">
            <div className="flex-1 z-10">
              <span className="inline-block px-4 py-1.5 rounded-full bg-primary-container text-on-primary-container font-body text-[10px] font-bold tracking-widest mb-4">
                NEXT ADVENTURE
              </span>
              <h3 className="font-headline text-3xl font-bold text-primary mb-3">
                {plannerData.title}
              </h3>
              <p className="text-on-surface-variant font-body text-sm font-semibold flex items-center gap-2">
                <Calendar className="w-5 h-5 text-primary" />
                {plannerData.date}
              </p>
            </div>
            
            <div className="w-full md:w-80 h-48 rounded-2xl overflow-hidden z-10 shrink-0 shadow-sm border border-outline-variant/10">
              <img 
                className="w-full h-full object-cover filter saturate-90" 
                src={plannerData.image} 
                alt={plannerData.title} 
              />
            </div>
            {/* Soft Ambient decorative backdrop blur */}
            <div className="absolute -right-12 -top-12 w-48 h-48 bg-primary-container/20 rounded-full blur-3xl" />
          </div>
        </section>

        {/* Main Timeline Planner & Checklist Grid */}
        <div className="grid grid-cols-1 lg:grid-cols-3 gap-8">
          
          {/* Left Area: The Itinerary Timeline */}
          <section className="lg:col-span-2 space-y-6">
            <h4 className="font-headline text-xl font-bold text-primary flex items-center gap-2">
              <Activity className="w-5 h-5 text-primary" />
              Lịch trình buổi hẹn
            </h4>

            {/* Custom vertical timeline line */}
            <div className="relative space-y-8 before:absolute before:left-6 before:top-2 before:bottom-2 before:w-0.5 before:bg-primary-container">
              {plannerData.itinerary.map((activity, index) => {
                // Determine icons and highlights dynamically matching mockup style
                const isStep2Active = index === 1; // "The Picnic Feast" card is pink/active in screenshot
                
                return (
                  <div key={activity.id} className="relative pl-16 group select-none">
                    {/* Ring Marker */}
                    <div className={`absolute left-3 top-2.5 w-6 h-6 rounded-full border-4 transition-all z-10 ${
                      isStep2Active 
                        ? 'bg-primary border-primary ring-4 ring-primary-container' 
                        : 'bg-white border-primary-container'
                    }`} />

                    <div className={`p-6 rounded-2xl shadow-sm border transition-all duration-300 ${
                      isStep2Active 
                        ? 'bg-primary-container text-on-primary-container border-2 border-primary/20 scale-[1.01]' 
                        : 'bg-white text-on-surface border-outline-variant/30 hover:border-primary/20'
                    }`}>
                      <div className="flex justify-between items-start mb-2">
                        <div>
                          <p className={`font-body text-xs font-bold ${isStep2Active ? 'text-primary' : 'text-primary/70'}`}>
                            {activity.time}
                          </p>
                          <h5 className="font-headline text-lg font-bold mt-0.5">
                            {activity.title}
                          </h5>
                        </div>
                        {index === 0 ? <Flower className="w-5 h-5 text-primary" /> : null}
                        {index === 1 ? <Utensils className="w-5 h-5 text-primary fill-primary/15" /> : null}
                        {index === 2 ? <Sparkles className="w-5 h-5 text-primary" /> : null}
                      </div>
                      <p className={`font-body text-sm ${isStep2Active ? 'italic text-on-primary-container/90' : 'text-on-surface-variant'}`}>
                        {activity.description}
                      </p>

                      {activity.location && (
                        <div className={`mt-4 flex items-center gap-1.5 text-xs font-bold w-fit px-3 py-1 rounded-full ${
                          isStep2Active 
                            ? 'bg-white/50 text-on-primary-container' 
                            : 'bg-tertiary-container/30 text-on-tertiary-container'
                        }`}>
                          <MapPin className="w-3.5 h-3.5 shrink-0" />
                          <span>{activity.location}</span>
                        </div>
                      )}
                    </div>
                  </div>
                );
              })}
            </div>
          </section>

          {/* Right Area: Preparation Checklists, sliders and lock diaries */}
          <aside className="space-y-6">
            
            {/* Checklist Card */}
            <div className="bg-white p-6 rounded-3xl shadow-sm border border-outline-variant/30">
              <h4 className="font-headline text-lg font-bold text-primary mb-4 flex items-center gap-2">
                <CheckSquare className="w-5 h-5 text-primary" />
                Chuẩn bị chu đáo
              </h4>
              <div className="space-y-3.5">
                {plannerData.checklist.map((item) => (
                  <label 
                    key={item.id} 
                    className="flex items-center gap-3 cursor-pointer group select-none"
                  >
                    <input 
                      type="checkbox" 
                      checked={item.completed}
                      onChange={() => handleToggleChecklist(item.id)}
                      className="w-5 h-5 rounded-full border-outline text-primary focus:ring-primary cursor-pointer"
                    />
                    <span className={`font-body text-sm font-semibold transition-colors duration-300 ${
                      item.completed 
                        ? 'line-through text-on-surface-variant/50' 
                        : 'text-on-surface hover:text-primary'
                    }`}>
                      {item.text}
                    </span>
                  </label>
                ))}
              </div>
            </div>

            {/* Dynamic Planning Progress Heart Slider */}
            <div className="bg-secondary-container/50 p-6 rounded-3xl border border-secondary/10 select-none">
              <div className="flex justify-between items-center mb-3">
                <span className="font-body text-xs font-bold text-on-secondary-container">Tiến độ chuẩn bị</span>
                <span className="font-body text-xs font-bold text-on-secondary-container">{calculatedProgress}%</span>
              </div>
              <div className="h-3 w-full bg-white/50 rounded-full relative">
                <div 
                  className="absolute left-0 top-0 h-full bg-primary rounded-full transition-all duration-750" 
                  style={{ width: `${calculatedProgress}%` }} 
                />
                {/* Floating Heart indicator exactly on value */}
                <div 
                  className="absolute top-1/2 -translate-y-1/2 bg-white rounded-full p-1 shadow-md transition-all duration-750" 
                  style={{ left: `calc(${calculatedProgress}% - 12px)` }}
                >
                  <Heart className="w-3.5 h-3.5 text-primary fill-primary heart-pulse" />
                </div>
              </div>
              <p className="text-[11px] font-semibold mt-4 text-on-secondary-container/80 italic text-center leading-relaxed">
                {calculatedProgress === 100 
                  ? 'Tuyệt vời! Mọi chuẩn bị đã sẵn sàng cho buổi tối đặc biệt của đôi mình 💖' 
                  : 'Gần xong rồi, cùng chuẩn bị chu đáo cho ngày hẹn hò nhé...'}
              </p>
            </div>

            {/* Locked note section as a teaser */}
            {!plannerData.diaryNotes && !isDiarySaved ? (
              <div className="bg-surface-container-high p-6 rounded-3xl border-2 border-dashed border-primary/20 flex flex-col items-center text-center select-none">
                <BookOpen className="w-10 h-10 text-primary/40 mb-3" />
                <h4 className="font-headline text-base font-bold text-primary">Nhật ký cảm xúc</h4>
                <p className="font-body text-xs text-on-surface-variant mb-4 font-semibold leading-relaxed">
                  Tính năng khóa tự động cho đến khi buổi hẹn hò bắt đầu. Ghi lại những rung động sau đó nhé!
                </p>
                <button 
                  disabled 
                  className="w-full py-2.5 bg-on-surface-variant/20 text-white rounded-full font-body text-xs font-bold uppercase tracking-widest cursor-not-allowed flex items-center justify-center gap-1.5"
                >
                  <Lock className="w-3.5 h-3.5" />
                  Locked
                </button>
              </div>
            ) : null}

          </aside>
        </div>

        {/* POST-DATE DIARY WRITING SECTION ("Capturing the Glow") */}
        {/* Make this active so they can actually experience saving their emotional notes! */}
        <section className="mt-12 animate-in fade-in duration-500">
          <div className="bg-white p-8 rounded-3xl shadow-sm border border-outline-variant/30 space-y-6">
            <div className="flex justify-between items-center">
              <div>
                <h4 className="font-headline text-2xl font-bold text-primary">Ghi lại dư vị ngọt ngào</h4>
                <p className="font-body text-xs text-on-surface-variant font-medium">Nhật ký chia sẻ cảm xúc sau buổi tối hẹn hò</p>
              </div>
              <PenTool className="w-6 h-6 text-primary" />
            </div>

            {plannerData.diaryNotes ? (
              /* Display saved notes in beautiful polaroid style card */
              <div className="bg-primary-container/20 p-6 rounded-2xl border border-primary-container max-w-3xl">
                <div className="flex items-center gap-2 mb-3">
                  <span className="text-3xl">{plannerData.diaryNotes.mood}</span>
                  <div>
                    <h5 className="font-headline text-base font-bold text-primary">Cảm xúc của tụi mình</h5>
                    <p className="text-[10px] text-on-surface-variant font-semibold">Ghi lại lúc {plannerData.diaryNotes.date}</p>
                  </div>
                </div>
                <p className="font-headline text-base text-primary italic leading-relaxed">
                  "{plannerData.diaryNotes.text}"
                </p>
              </div>
            ) : (
              <form onSubmit={handleSaveDiary} className="grid grid-cols-1 md:grid-cols-2 gap-8">
                <div className="space-y-4">
                  <label className="block font-body text-xs font-bold text-on-surface-variant uppercase tracking-wider">
                    Tâm trạng hôm nay của đôi mình thế nào?
                  </label>
                  <div className="flex gap-3">
                    {['✨', '🌙', '💖', '🍷', '🌸', '🍿'].map((emoji) => (
                      <button 
                        key={emoji}
                        type="button"
                        onClick={() => setDiaryMood(emoji)}
                        className={`w-12 h-12 rounded-full border flex items-center justify-center text-2xl transition-all hover:scale-105 cursor-pointer ${
                          diaryMood === emoji 
                            ? 'bg-primary-container border-primary shadow-sm scale-110' 
                            : 'bg-white border-primary-container/35 hover:bg-primary-container/10'
                        }`}
                      >
                        {emoji}
                      </button>
                    ))}
                  </div>
                </div>

                <div className="space-y-2">
                  <label className="block font-body text-xs font-bold text-on-surface-variant uppercase tracking-wider">
                    Lời nhắn, cảm xúc gửi cho người ấy...
                  </label>
                  <textarea 
                    required
                    rows={3}
                    value={diaryText}
                    onChange={(e) => setDiaryText(e.target.value)}
                    placeholder="Ánh mắt người ấy lấp lánh phản chiếu ngàn ánh sao bên hồ..."
                    className="w-full bg-surface-container-low p-4 rounded-xl border border-outline-variant/40 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm italic"
                  />
                </div>

                <div className="md:col-span-2 flex justify-end gap-3 pt-4 border-t border-outline-variant/10">
                  <button 
                    type="submit"
                    className="bg-primary text-on-primary hover:bg-primary/95 font-body text-xs font-bold py-3 px-8 rounded-full shadow-md hover:scale-[1.01] transition-transform flex items-center gap-1.5 cursor-pointer"
                  >
                    <Save className="w-4 h-4" />
                    Lưu khoảnh khắc ngọt ngào
                  </button>
                </div>
              </form>
            )}
          </div>
        </section>

      </div>
    </div>
  );
}
