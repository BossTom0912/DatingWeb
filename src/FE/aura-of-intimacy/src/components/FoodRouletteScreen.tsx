import React, { useState, useEffect, useRef } from 'react';
import {
  Heart,
  Utensils,
  Plus,
  RotateCw,
  Sparkles,
  Smile,
  Trash2
} from 'lucide-react';
import { FoodOption, Couple, LastEaten } from '../types';

interface FoodRouletteScreenProps {
  couple: Couple;
  foodOptions: FoodOption[];
  setFoodOptions: React.Dispatch<React.SetStateAction<FoodOption[]>>;
  lastEaten: LastEaten | null;
  setLastEaten: React.Dispatch<React.SetStateAction<LastEaten | null>>;
}

const formatLastEatenDate = (date: Date = new Date()): string => {
  const weekday = date.toLocaleDateString('vi-VN', { weekday: 'long' });
  const capitalizedWeekday = weekday.charAt(0).toUpperCase() + weekday.slice(1);
  return `${capitalizedWeekday}, ngày ${date.getDate()} tháng ${date.getMonth() + 1}`;
};

export default function FoodRouletteScreen({
  foodOptions,
  setFoodOptions,
  lastEaten,
  setLastEaten
}: FoodRouletteScreenProps) {

  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const [isSpinning, setIsSpinning] = useState(false);
  const [rotation, setRotation] = useState(0);
  const [winningFood, setWinningFood] = useState<FoodOption | null>(null);
  const [showResultModal, setShowResultModal] = useState(false);

  // Custom Addition Form State
  const [showAddForm, setShowAddForm] = useState(false);
  const [newFoodName, setNewFoodName] = useState('');
  const [newFoodColor, setNewFoodColor] = useState('#ffd1dc'); // Default pastel pink

  const presetColors = [
    '#FFD1DC', // Pastel Pink
    '#FFB2BC', // Coral Pink
    '#FFD2D7', // Soft Peach
    '#F2F0C4', // Creamy Yellow
    '#E7BBC6', // Dusty Rose
    '#FED9B8', // Melon
    '#E3C0A0', // Almond
    '#FFDCBE', // Light Sand
    '#D0E1D4', // Soft Sage
    '#C3ECF6'  // Baby Blue
  ];

  // Draw Spinning Wheel Canvas whenever foodOptions update
  useEffect(() => {
    drawWheel();
  }, [foodOptions]);

  const drawWheel = () => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    // Clear canvas before returning when empty
    ctx.clearRect(0, 0, 400, 400);

    const numSlices = foodOptions.length;
    if (numSlices === 0) return;

    const arcSize = (2 * Math.PI) / numSlices;
    const centerX = 200;
    const centerY = 200;
    const radius = 190;

    foodOptions.forEach((food, i) => {
      const angle = i * arcSize;

      // Slice background
      ctx.beginPath();
      ctx.fillStyle = food.color;
      ctx.moveTo(centerX, centerY);
      ctx.arc(centerX, centerY, radius, angle, angle + arcSize);
      ctx.lineTo(centerX, centerY);
      ctx.fill();

      // Border separator lines
      ctx.strokeStyle = '#ffffff';
      ctx.lineWidth = 4;
      ctx.stroke();

      // Label Text Render
      ctx.save();
      ctx.translate(centerX, centerY);
      ctx.rotate(angle + arcSize / 2);
      ctx.textAlign = 'right';
      ctx.fillStyle = '#78555e';
      ctx.font = 'bold 15px "Plus Jakarta Sans", sans-serif';

      // Draw text with a nice spacing from circumference
      ctx.fillText(food.name, radius - 25, 6);
      ctx.restore();
    });
  };

  const spinWheel = () => {
    if (isSpinning || foodOptions.length === 0) return;

    setIsSpinning(true);
    setWinningFood(null);

    // Pick a random winner in advance to calculate final rotational landing degree
    const totalSlices = foodOptions.length;
    const winnerIndex = Math.floor(Math.random() * totalSlices);
    const selectedWinner = foodOptions[winnerIndex];

    const arcSizeDeg = 360 / totalSlices;

    // We want to align the winning slice centered on the top pointer (at 270 degrees)
    // The rotation formula calculates the exact offset required
    const targetDeg = 360 - (winnerIndex * arcSizeDeg) - (arcSizeDeg / 2) + 270;
    const fullSpins = 5 * 360; // 5 full rotations for smooth suspense duration
    const finalRotation = rotation + fullSpins + (targetDeg - (rotation % 360));

    setRotation(finalRotation);

    // Fire modal exactly when transition ends (approx 4 seconds matching the CSS transition)
    setTimeout(() => {
      setWinningFood(selectedWinner);
      setShowResultModal(true);
      setIsSpinning(false);
      createConfetti();
    }, 4000);
  };

  // Falling celebratory confetti logic
  const createConfetti = () => {
    if (foodOptions.length === 0) return;
    for (let i = 0; i < 40; i++) {
      const confetti = document.createElement('div');
      confetti.style.position = 'fixed';
      confetti.style.width = `${Math.random() * 8 + 6}px`;
      confetti.style.height = `${Math.random() * 8 + 6}px`;

      // Pick a random color from option colors
      confetti.style.backgroundColor = foodOptions[Math.floor(Math.random() * foodOptions.length)].color;

      confetti.style.borderRadius = '50%';
      confetti.style.left = `${Math.random() * 100}vw`;
      confetti.style.top = `-10px`;
      confetti.style.zIndex = '9999';

      confetti.style.opacity = '0.9';
      confetti.style.transform = `rotate(${Math.random() * 360}deg)`;

      // Falling animation
      const duration = Math.random() * 2.5 + 1.5;
      confetti.style.transition = `transform ${duration}s linear, top ${duration}s linear, opacity ${duration}s ease-out`;

      document.body.appendChild(confetti);

      // Trigger actual animation
      setTimeout(() => {
        confetti.style.top = '110vh';
        confetti.style.transform = `translate(${Math.random() * 100 - 50}px, 100vh) rotate(${Math.random() * 720}deg)`;
        confetti.style.opacity = '0';
      }, 50);

      // Clean up DOM
      setTimeout(() => confetti.remove(), duration * 1000);
    }
  };

  const handleAddNewFood = (e: React.FormEvent) => {
    e.preventDefault();
    if (!newFoodName.trim()) return;

    const option: FoodOption = {
      id: Math.random().toString(),
      name: newFoodName.trim(),
      color: newFoodColor
    };

    setFoodOptions(prev => [...prev, option]);
    setNewFoodName('');
    setShowAddForm(false);
  };

  const handleRemoveFood = (id: string) => {
    setFoodOptions(prev => prev.filter(f => f.id !== id));
  };

  return (
    <div className="flex-grow">
      {/* Header */}
      <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Vòng Quay Ẩm Thực</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">Bí kíp giải cứu câu hỏi muôn thuở "Hôm nay ăn gì?"</p>
        </div>
      </header>

      <div className="max-w-5xl mx-auto py-4 space-y-12">
        {/* Intro */}
        <section className="text-center">
          <h2 className="font-headline text-3xl text-primary font-bold mb-2">Hôm nay ăn gì nhỉ?</h2>
          <p className="font-body text-base text-on-surface-variant font-medium">Để Aura quyết định giúp hai bạn một bữa ăn thật ngon nhé!</p>
        </section>

        {/* SPINNING CANVAS WHEEL SECTION */}
        <section className="flex flex-col items-center select-none relative">
          {foodOptions.length > 0 ? (
            <div className="relative w-80 h-80 md:w-[400px] md:h-[400px] mb-8">
              {/* Top Pointer Arrow */}
              <div className="absolute -top-6 left-1/2 -translate-x-1/2 z-30 filter drop-shadow-[0_4px_8px_rgba(183,110,121,0.3)] animate-pulse">
                <span className="text-tertiary text-5xl font-bold">▼</span>
              </div>

              {/* The Actual Rotating Canvas Container */}
              <div
                id="wheel-wrapper"
                style={{
                  transform: `rotate(${rotation}deg)`,
                  transition: 'transform 4s cubic-bezier(0.15, 0, 0.15, 1)'
                }}
                className="w-full h-full rounded-full border-[10px] border-white shadow-2xl overflow-hidden bg-white relative"
              >
                <canvas
                  ref={canvasRef}
                  id="wheelCanvas"
                  width="400"
                  height="400"
                  className="w-full h-full"
                />
              </div>

              {/* Center Tiny Heart Pin (Stationary overlay) */}
              <div className="absolute inset-0 m-auto w-14 h-14 bg-white rounded-full shadow-md flex items-center justify-center z-20 border border-outline-variant/20 hover:scale-105 transition-transform">
                <Heart className="w-6 h-6 text-primary fill-primary animate-pulse" />
              </div>
            </div>
          ) : (
            /* Clear Empty State */
            <div className="relative w-80 h-80 md:w-[400px] md:h-[400px] mb-8 flex flex-col items-center justify-center text-center p-8 bg-white/70 rounded-full border-4 border-dashed border-primary/20 shadow-inner">
              {/* Hidden canvas so canvasRef is mounted and drawWheel() can clear it */}
              <canvas
                ref={canvasRef}
                id="wheelCanvas"
                width="400"
                height="400"
                className="hidden"
              />

              <div className="p-4 bg-primary-container rounded-full text-primary mb-4 shadow-sm">
                <Utensils className="w-8 h-8" />
              </div>
              <p className="font-body text-sm text-on-surface-variant font-medium max-w-xs mb-4">
                Bạn hãy thêm đồ ăn yêu thích cùng người yêu của mình vào để quay vòng quay may mắn nhé.
              </p>
              <button
                type="button"
                onClick={() => setShowAddForm(true)}
                className="text-tertiary flex items-center gap-1.5 font-body text-xs font-bold hover:underline cursor-pointer bg-tertiary-container/30 px-4 py-2 rounded-full shadow-sm hover:bg-tertiary-container/50 transition-all"
              >
                <Plus className="w-4 h-4" /> Thêm món
              </button>
            </div>
          )}

          {/* SPIN ACTION BUTTON */}
          <button
            onClick={spinWheel}
            disabled={isSpinning || foodOptions.length === 0}
            className={`px-12 py-4.5 rounded-full font-body text-base font-bold transition-all flex items-center gap-3 ${
              foodOptions.length === 0
                ? 'bg-outline-variant/30 text-on-surface-variant/40 cursor-not-allowed shadow-none'
                : isSpinning
                  ? 'bg-primary opacity-40 text-on-primary cursor-not-allowed scale-95 shadow-lg'
                  : 'bg-primary hover:bg-primary/95 text-on-primary shadow-lg active:scale-95 cursor-pointer'
            }`}
          >
            <RotateCw className={`w-5 h-5 ${isSpinning ? 'animate-spin' : ''}`} />
            <span>{isSpinning ? 'Đang quay...' : 'Quay ngay'}</span>
          </button>
        </section>

        {/* BENTO GRID: FAV LISTS & SUGGESTIONS */}
        <div className="grid grid-cols-1 md:grid-cols-12 gap-8 pt-6">

          {/* Favorite Food List Block */}
          <div className="md:col-span-7 bg-white p-8 rounded-3xl shadow-md border border-primary-container/20 space-y-6">
            <div className="flex justify-between items-center">
              <div>
                <h3 className="font-headline text-xl font-bold text-primary">Danh mục món ăn của tụi mình</h3>
                <p className="font-body text-xs text-on-surface-variant font-medium">Bao gồm {foodOptions.length} lựa chọn trên vòng quay</p>
              </div>
              <button
                onClick={() => setShowAddForm(!showAddForm)}
                className="text-tertiary flex items-center gap-1 font-body text-xs font-bold hover:underline cursor-pointer bg-tertiary-container/30 px-3 py-1.5 rounded-full"
              >
                <Plus className="w-3.5 h-3.5" /> Thêm món
              </button>
            </div>

            {/* Add Custom Food Form Inline drawer */}
            {showAddForm && (
              <form onSubmit={handleAddNewFood} className="p-4 bg-surface-container-low rounded-2xl border border-outline-variant/30 animate-in fade-in slide-in-from-top-3">
                <h4 className="font-headline text-sm font-bold text-primary mb-3">Thêm món ăn mới</h4>
                <div className="flex flex-col sm:flex-row gap-3">
                  <input
                    type="text"
                    required
                    placeholder="Tên món ăn (Ví dụ: Gà Rán)"
                    value={newFoodName}
                    onChange={(e) => setNewFoodName(e.target.value)}
                    className="flex-grow bg-white border border-outline-variant rounded-full py-2 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold"
                  />

                  {/* Custom pastel color picker */}
                  <div className="flex items-center gap-1.5 self-center">
                    <span className="text-xs font-body text-on-surface-variant font-bold">Màu:</span>
                    <div className="flex gap-1">
                      {presetColors.slice(0, 5).map((color) => (
                        <button
                          key={color}
                          type="button"
                          onClick={() => setNewFoodColor(color)}
                          className={`w-6 h-6 rounded-full border transition-transform ${
                            newFoodColor === color ? 'scale-110 ring-2 ring-primary border-transparent' : 'border-outline-variant hover:scale-105'
                          }`}
                          style={{ backgroundColor: color }}
                        />
                      ))}
                    </div>
                  </div>

                  <button
                    type="submit"
                    className="bg-primary text-on-primary py-2 px-5 rounded-full font-body text-xs font-bold shadow-sm hover:bg-primary/95 cursor-pointer"
                  >
                    Thêm
                  </button>
                </div>
              </form>
            )}

            {/* Food Chips Grid list */}
            {foodOptions.length === 0 ? (
              <div className="p-6 text-center text-on-surface-variant/60 font-body text-xs font-semibold border border-dashed border-outline-variant/30 rounded-2xl">
                Chưa có món ăn nào trong danh sách.
              </div>
            ) : (
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                {foodOptions.map((food) => (
                  <div
                    key={food.id}
                    className="flex items-center justify-between p-3.5 bg-surface-container-low rounded-xl border border-transparent hover:border-primary/25 transition-all group"
                  >
                    <div className="flex items-center gap-3 min-w-0">
                      <div className="w-3.5 h-3.5 rounded-full shrink-0" style={{ backgroundColor: food.color }} />
                      <span className="font-body text-sm font-semibold text-on-surface truncate">{food.name}</span>
                    </div>
                    <button
                      onClick={() => handleRemoveFood(food.id)}
                      className="text-on-surface-variant/40 hover:text-error p-1 hover:scale-110 transition-colors cursor-pointer rounded-full hover:bg-error-container"
                      title="Xóa khỏi vòng quay"
                    >
                      <Trash2 className="w-3.5 h-3.5" />
                    </button>
                  </div>
                ))}
              </div>
            )}
          </div>

          {/* Suggestion & eaten history cards */}
          <div className="md:col-span-5 flex flex-col gap-6">

            {/* Last Eaten */}
            <div className="bg-primary-container p-6 rounded-3xl shadow-sm border border-primary-container/30 flex-1 flex flex-col justify-between">
              <h4 className="font-headline text-lg font-bold text-on-primary-container mb-3">Lần cuối ăn gì?</h4>
              {lastEaten ? (
                <div className="flex items-center gap-4 bg-white/60 p-4 rounded-2xl border border-white/40">
                  <div className="p-3 bg-primary rounded-full text-on-primary shadow-sm shrink-0">
                    <Utensils className="w-6 h-6" />
                  </div>
                  <div>
                    <p className="font-headline text-base font-bold text-primary">{lastEaten.foodName}</p>
                    <p className="font-body text-xs text-on-surface-variant font-medium">{lastEaten.date}</p>
                  </div>
                </div>
              ) : (
                <div className="flex items-center gap-4 bg-white/60 p-4 rounded-2xl border border-white/40">
                  <div className="p-3 bg-primary/20 rounded-full text-primary shadow-sm shrink-0">
                    <Utensils className="w-6 h-6 text-primary" />
                  </div>
                  <div>
                    <p className="font-body text-xs text-on-surface-variant font-medium">
                      2 bạn chưa từng ăn gì cùng nhau cả.
                    </p>
                  </div>
                </div>
              )}
            </div>

            {/* Quick date suggestion tips */}
            <div className="bg-surface-container-high p-6 rounded-3xl shadow-sm border border-outline-variant/20 flex-1">
              <h4 className="font-headline text-lg font-bold text-primary mb-2 flex items-center gap-1.5">
                <Smile className="w-5 h-5 text-primary" /> Mẹo nhỏ cho hai bạn
              </h4>
              <p className="font-body text-xs text-on-surface-variant leading-relaxed font-semibold">
                Đừng quên thử <strong className="text-primary">Food Roulette</strong> vào mỗi tối Thứ Sáu để tạo thêm bất ngờ và thắp lửa lãng mạn cho buổi hẹn hò của hai đứa nhé!
              </p>
            </div>

          </div>

        </div>
      </div>

      {/* ROULETTE WINNER MODAL */}
      {showResultModal && winningFood && (
        <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-6 animate-in fade-in">
          <div className="bg-white rounded-3xl p-8 md:p-10 max-w-md w-full text-center shadow-2xl border border-primary-container transform animate-in zoom-in-95">
            <div className="mb-4 text-center">
              <div className="w-20 h-20 bg-primary-container rounded-full flex items-center justify-center mx-auto shadow-md animate-bounce">
                <Sparkles className="w-10 h-10 text-primary" />
              </div>
            </div>

            <h3 className="font-headline text-3xl font-bold text-primary mb-2">Chốt rồi nhé!</h3>
            <p className="font-body text-sm text-on-surface-variant font-medium mb-6">Hôm nay đôi mình sẽ đi ăn món này nha:</p>

            {/* Winner container box displaying corresponding wheel color */}
            <div
              className="py-5 px-6 rounded-2xl mb-8 border border-white shadow-inner flex items-center justify-center gap-3"
              style={{ backgroundColor: winningFood.color }}
            >
              <Heart className="w-6 h-6 text-primary fill-primary heart-pulse" />
              <span className="text-2xl font-headline font-bold text-primary">{winningFood.name}</span>
              <Heart className="w-6 h-6 text-primary fill-primary heart-pulse" />
            </div>

            <div className="flex flex-col gap-2.5">
              <button
                onClick={() => {
                  setLastEaten({
                    foodName: winningFood.name,
                    date: formatLastEatenDate(new Date())
                  });
                  setShowResultModal(false);
                }}
                className="w-full bg-primary hover:bg-primary/95 text-on-primary py-3.5 rounded-full font-body text-sm font-bold shadow-md cursor-pointer"
              >
                Tuyệt vời, đi thôi! 🚀
              </button>
              <button
                onClick={() => {
                  setShowResultModal(false);
                  spinWheel();
                }}
                className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant py-3.5 rounded-full font-body text-sm font-bold cursor-pointer"
              >
                Quay lại lần nữa 🔄
              </button>
            </div>
          </div>
        </div>
      )}

    </div>
  );
}
