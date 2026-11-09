import React, { useState, useEffect } from 'react';
import { 
  Heart, 
  MapPin, 
  Search, 
  Plus, 
  Minus, 
  MapPinPlus, 
  Calendar, 
  Compass
} from 'lucide-react';
import { MemoryLocation, Couple } from '../types';

interface MemoryMapScreenProps {
  couple: Couple;
  visitedMemories: MemoryLocation[];
  setVisitedMemories: React.Dispatch<React.SetStateAction<MemoryLocation[]>>;
  onAddMemoryClick: () => void;
}

export default function MemoryMapScreen({
  visitedMemories,
  setVisitedMemories,
  onAddMemoryClick
}: MemoryMapScreenProps) {
  
  const [activeSubTab, setActiveSubTab] = useState<'visited' | 'wishlist'>('visited');
  const [selectedMemory, setSelectedMemory] = useState<MemoryLocation | null>(null);
  const [searchQuery, setSearchQuery] = useState('');
  const [zoomLevel, setZoomLevel] = useState(1);

  // All memories in the current subtab
  const currentTabMemories = visitedMemories.filter(memory => memory.type === activeSubTab);
  const isTabEmpty = currentTabMemories.length === 0;

  // Filter memories by search query within current subtab
  const filteredMemories = currentTabMemories.filter(memory => {
    const trimmed = searchQuery.trim().toLowerCase();
    if (!trimmed) return true;
    return (
      memory.name.toLowerCase().includes(trimmed) ||
      memory.location.toLowerCase().includes(trimmed)
    );
  });

  const isSearchEmpty = !isTabEmpty && filteredMemories.length === 0;

  // Reset selectedMemory when changing tabs
  const handleTabChange = (tab: 'visited' | 'wishlist') => {
    setActiveSubTab(tab);
    setSelectedMemory(null);
  };

  // Close popup if selectedMemory is filtered out
  useEffect(() => {
    if (selectedMemory && !filteredMemories.some(m => m.id === selectedMemory.id)) {
      setSelectedMemory(null);
    }
  }, [filteredMemories, selectedMemory]);

  const handleToggleFavorite = (id: string, e: React.MouseEvent) => {
    e.stopPropagation();
    setVisitedMemories(prev => prev.map(m => {
      if (m.id === id) {
        return { ...m, isFavorite: !m.isFavorite };
      }
      return m;
    }));
  };

  const handleZoomIn = () => setZoomLevel(prev => Math.min(prev + 0.2, 1.8));
  const handleZoomOut = () => setZoomLevel(prev => Math.max(prev - 0.2, 0.8));

  const isSelectedVisible = Boolean(selectedMemory && filteredMemories.some(m => m.id === selectedMemory.id));

  return (
    <div className="flex-grow">
      {/* Top Header */}
      <header className="flex justify-between items-center w-full py-6 mb-8 max-w-7xl mx-auto border-b border-outline-variant/10">
        <div>
          <h2 className="font-headline text-3xl font-bold text-primary">Bản đồ Kỷ niệm</h2>
          <p className="font-body text-sm text-on-surface-variant font-medium">Bản đồ ghi dấu bước chân và những giấc mơ đi chung của tụi mình</p>
        </div>
      </header>

      {/* Grid Layout: Left Map, Right Feed */}
      <div className="grid grid-cols-1 lg:grid-cols-12 gap-8 max-w-7xl mx-auto h-[620px]">
        
        {/* LEFT CANVAS: MAP AREA (8 Columns) */}
        <div className="lg:col-span-8 relative bg-surface-container-low rounded-3xl overflow-hidden shadow-md flex flex-col border border-outline-variant/30 h-full">
          
          {/* MAP STATE TABS Overlay */}
          <div className="absolute top-4 left-4 z-20 flex bg-white/70 backdrop-blur-md p-1.5 rounded-full shadow-md border border-white/40">
            <button 
              id="tab-visited"
              onClick={() => handleTabChange('visited')}
              className={`px-6 py-2 rounded-full font-body text-xs font-bold transition-all duration-300 cursor-pointer ${
                activeSubTab === 'visited' 
                  ? 'bg-primary text-on-primary shadow-sm' 
                  : 'text-on-surface-variant hover:bg-white/40'
              }`}
            >
              Đã đi 🎉
            </button>
            <button 
              id="tab-wishlist"
              onClick={() => handleTabChange('wishlist')}
              className={`px-6 py-2 rounded-full font-body text-xs font-bold transition-all duration-300 cursor-pointer ${
                activeSubTab === 'wishlist' 
                  ? 'bg-secondary text-on-secondary shadow-sm' 
                  : 'text-on-surface-variant hover:bg-white/40'
              }`}
            >
              Muốn đi ⭐
            </button>
          </div>

          {/* ZOOM CONTROLS Overlay */}
          <div className="absolute right-4 top-4 z-20 flex flex-col space-y-2">
            <button 
              onClick={handleZoomIn}
              className="w-10 h-10 bg-white/90 backdrop-blur-sm rounded-full shadow-md flex items-center justify-center text-primary hover:bg-white active:scale-95 transition-all cursor-pointer border border-outline-variant/10"
            >
              <Plus className="w-5 h-5" />
            </button>
            <button 
              onClick={handleZoomOut}
              className="w-10 h-10 bg-white/90 backdrop-blur-sm rounded-full shadow-md flex items-center justify-center text-primary hover:bg-white active:scale-95 transition-all cursor-pointer border border-outline-variant/10"
            >
              <Minus className="w-5 h-5" />
            </button>
          </div>

          {/* CUSTOM VECTOR MAP CANVAS */}
          <div className="flex-1 w-full relative bg-[#eef1e6] map-texture overflow-hidden">
            
            {/* SVG Continent Shapes Layer with zoom scale */}
            <div 
              className="absolute inset-0 opacity-45 transition-transform duration-500"
              style={{ transform: `scale(${zoomLevel})` }}
            >
              <svg height="100%" width="100%" viewBox="0 0 800 600" preserveAspectRatio="none">
                <path d="M0,120 Q120,80 250,180 T500,90 T800,160 V600 H0 Z" fill="#d8e2dc" />
                <path d="M0,420 Q180,360 380,450 T800,390 V600 H0 Z" fill="#c9d5b1" />
                {/* Visual grid details */}
                <circle cx="200" cy="150" r="4" fill="#a7b89d" opacity="0.5" />
                <circle cx="450" cy="300" r="6" fill="#a7b89d" opacity="0.3" />
                <circle cx="650" cy="120" r="5" fill="#a7b89d" opacity="0.4" />
              </svg>
            </div>

            {/* Empty Map State Indicator */}
            {isTabEmpty && (
              <div className="absolute inset-0 flex items-center justify-center pointer-events-none z-10 p-4">
                <div className="bg-white/85 backdrop-blur-md px-6 py-4 rounded-2xl shadow-md border border-primary-container/30 text-center max-w-xs">
                  <MapPin className="w-8 h-8 text-primary/40 mx-auto mb-2" />
                  <p className="font-body text-xs font-semibold text-on-surface-variant">
                    Hãy thêm địa điểm vào hành trình của bạn nhé.
                  </p>
                </div>
              </div>
            )}

            {/* INTERACTIVE MARKERS LAYER */}
            <div 
              className="absolute inset-0 z-10 transition-all duration-500"
              style={{ transform: `scale(${zoomLevel})` }}
            >
              {filteredMemories.map((memory) => {
                const isSelected = selectedMemory?.id === memory.id;
                return (
                  <div 
                    key={memory.id}
                    className="absolute group cursor-pointer transition-all duration-300"
                    style={{ 
                      top: `${memory.coordinates.y}%`, 
                      left: `${memory.coordinates.x}%`,
                      transform: 'translate(-50%, -50%)' 
                    }}
                    onClick={() => setSelectedMemory(memory)}
                  >
                    {/* Glowing Heart Ring Marker */}
                    <div className="relative">
                      <div className={`p-1.5 rounded-full shadow-xl transition-all ${
                        isSelected 
                          ? 'bg-primary text-white scale-125 ring-4 ring-primary-container' 
                          : 'bg-white text-primary hover:bg-primary-container hover:text-on-primary-container scale-100 hover:scale-110'
                      }`}>
                        <Heart className="w-5 h-5 fill-current text-current heart-pulse" />
                      </div>
                      
                      {/* Miniature Hover Popup */}
                      <div className="absolute -bottom-10 left-1/2 -translate-x-1/2 bg-white px-3 py-1.5 rounded-full shadow-lg text-xs font-bold text-on-surface whitespace-nowrap opacity-0 group-hover:opacity-100 pointer-events-none transition-opacity duration-300 border border-outline-variant/30 flex items-center gap-1">
                        <MapPin className="w-3 h-3 text-primary shrink-0" />
                        {memory.name}
                      </div>
                    </div>
                  </div>
                );
              })}
            </div>

            {/* PIN MEMORY DETAIL OVERLAY WINDOW */}
            {isSelectedVisible && selectedMemory && (
              <div className="absolute bottom-20 left-4 right-4 md:left-6 md:right-6 bg-white/95 backdrop-blur-md p-5 rounded-2xl shadow-2xl z-30 border border-primary-container/40 flex flex-col md:flex-row gap-4 max-w-2xl mx-auto transform animate-in fade-in slide-in-from-bottom-5">
                <div className="w-full md:w-40 h-28 rounded-xl overflow-hidden bg-surface-container shrink-0">
                  <img 
                    className="w-full h-full object-cover" 
                    src={selectedMemory.image} 
                    alt={selectedMemory.name} 
                    onError={(e) => {
                      (e.target as HTMLImageElement).src = 'https://images.unsplash.com/photo-1518199266791-5375a83190b7?q=80&w=600&auto=format&fit=cover';
                    }}
                  />
                </div>
                <div className="flex-grow flex flex-col justify-between min-w-0">
                  <div>
                    <div className="flex justify-between items-start">
                      <h4 className="font-headline text-lg font-bold text-primary truncate pr-4">{selectedMemory.name}</h4>
                      <button 
                        onClick={(e) => handleToggleFavorite(selectedMemory.id, e)}
                        className="text-primary hover:scale-110 transition-transform cursor-pointer shrink-0"
                      >
                        <Heart className={`w-5 h-5 ${selectedMemory.isFavorite ? 'fill-primary' : ''}`} />
                      </button>
                    </div>
                    <p className="font-body text-xs text-on-surface-variant font-bold flex items-center gap-1 mb-1.5">
                      <MapPin className="w-3.5 h-3.5 text-primary" /> {selectedMemory.location}
                    </p>
                    <p className="font-body text-xs text-on-surface-variant line-clamp-2 italic">
                      "{selectedMemory.description || 'Nơi lưu giữ kỉ niệm hạnh phúc bên nhau của chúng mình.'}"
                    </p>
                  </div>
                  
                  <div className="flex justify-between items-center mt-3 pt-2 border-t border-outline-variant/20">
                    <span className="font-body text-[10px] font-bold text-primary/70 uppercase tracking-widest flex items-center gap-1">
                      <Calendar className="w-3 h-3" /> {selectedMemory.date}
                    </span>
                    <button 
                      onClick={() => setSelectedMemory(null)}
                      className="font-body text-xs font-bold text-on-surface-variant hover:text-primary cursor-pointer"
                    >
                      Đóng
                    </button>
                  </div>
                </div>
              </div>
            )}

            {/* MAP SEARCH BAR FLOATING Overlay */}
            <div className="absolute bottom-6 left-1/2 -translate-x-1/2 w-[85%] max-w-md z-20">
              <div className="bg-white/95 backdrop-blur-md rounded-full px-5 py-3.5 flex items-center shadow-xl border border-primary-container">
                <Search className="w-5 h-5 text-primary mr-3 shrink-0" />
                <input 
                  type="text" 
                  value={searchQuery}
                  onChange={(e) => setSearchQuery(e.target.value)}
                  placeholder="Tìm kiếm địa điểm kỷ niệm..."
                  className="bg-transparent border-none focus:ring-0 focus:outline-none w-full text-sm font-body font-semibold placeholder:text-on-surface-variant/40"
                />
                <Compass className="w-5 h-5 text-on-surface-variant/40 hover:text-primary cursor-pointer shrink-0 ml-2" />
              </div>
            </div>

          </div>
        </div>

        {/* RIGHT COLUMN: SPOT JOURNAL / RECENT LIST (4 Columns) */}
        <div className="lg:col-span-4 flex flex-col h-full overflow-hidden space-y-4">
          <div className="flex items-center justify-between shrink-0">
            <h3 className="font-headline text-xl font-bold text-primary">Danh sách ({filteredMemories.length})</h3>
            <span className="font-body text-xs font-semibold text-on-surface-variant/70 uppercase tracking-widest">
              {activeSubTab === 'visited' ? 'Đã đi' : 'Muốn đi'}
            </span>
          </div>

          {/* Scrollable container */}
          <div className="flex-1 overflow-y-auto custom-scrollbar pr-1 space-y-3">
            {filteredMemories.length > 0 ? (
              filteredMemories.map((spot) => (
                <div 
                  key={spot.id}
                  onClick={() => {
                    setSelectedMemory(spot);
                  }}
                  className={`bg-white p-3.5 rounded-2xl shadow-sm border transition-all cursor-pointer group flex gap-3 ${
                    selectedMemory?.id === spot.id 
                      ? 'border-primary ring-2 ring-primary-container bg-primary-container/5' 
                      : 'border-outline-variant/30 hover:border-primary/45'
                  }`}
                >
                  <div className="w-16 h-16 rounded-xl overflow-hidden bg-surface-container shrink-0">
                    <img 
                      className="w-full h-full object-cover filter saturate-90 group-hover:scale-105 transition-transform" 
                      src={spot.image} 
                      alt={spot.name} 
                      onError={(e) => {
                        (e.target as HTMLImageElement).src = 'https://images.unsplash.com/photo-1518199266791-5375a83190b7?q=80&w=600&auto=format&fit=cover';
                      }}
                    />
                  </div>
                  <div className="flex-1 min-w-0 flex flex-col justify-between">
                    <div>
                      <h4 className="font-headline text-sm font-bold text-on-surface truncate group-hover:text-primary transition-colors">
                        {spot.name}
                      </h4>
                      <p className="font-body text-[10px] text-on-surface-variant font-bold flex items-center gap-0.5 mt-0.5 truncate">
                        <MapPin className="w-3.5 h-3.5 text-primary shrink-0" /> {spot.location}
                      </p>
                    </div>
                    <div className="flex justify-between items-center mt-1">
                      <span className="text-[9px] uppercase tracking-wider font-bold text-primary/60">
                        {spot.date}
                      </span>
                      <button 
                        onClick={(e) => handleToggleFavorite(spot.id, e)}
                        className="text-primary/70 hover:text-primary p-0.5 cursor-pointer"
                      >
                        <Heart className={`w-3.5 h-3.5 ${spot.isFavorite ? 'fill-primary text-primary' : ''}`} />
                      </button>
                    </div>
                  </div>
                </div>
              ))
            ) : isTabEmpty ? (
              /* Tab thật sự chưa có dữ liệu */
              <div className="border-2 border-dashed border-primary/20 rounded-2xl p-8 flex flex-col items-center justify-center text-center opacity-70 bg-white/30">
                <MapPinPlus className="w-10 h-10 text-primary/30 mb-3" />
                <p className="font-body text-xs font-semibold text-on-surface-variant">
                  Hãy thêm địa điểm vào hành trình của bạn nhé.
                </p>
              </div>
            ) : isSearchEmpty ? (
              /* Có dữ liệu nhưng tìm kiếm không ra */
              <div className="border-2 border-dashed border-outline-variant/30 rounded-2xl p-8 flex flex-col items-center justify-center text-center bg-white/30">
                <Search className="w-10 h-10 text-on-surface-variant/30 mb-3" />
                <p className="font-body text-xs font-semibold text-on-surface-variant">
                  Không tìm thấy địa điểm nào phù hợp với từ khóa "{searchQuery}".
                </p>
              </div>
            ) : null}
          </div>

          {/* ADD NEW MEMORY BUTTON AT BOTTOM */}
          <button 
            onClick={onAddMemoryClick}
            className="w-full bg-secondary-container hover:bg-secondary-container/90 text-on-secondary-container font-body text-sm font-bold py-4 rounded-2xl shadow-sm hover:shadow flex items-center justify-center gap-2 active:scale-95 transition-all cursor-pointer shrink-0 border border-secondary/15"
          >
            <MapPinPlus className="w-4 h-4" />
            <span>Thêm địa điểm kỷ niệm mới</span>
          </button>
        </div>

      </div>
    </div>
  );
}
