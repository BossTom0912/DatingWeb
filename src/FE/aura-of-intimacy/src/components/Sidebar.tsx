import React from 'react';
import { 
  LayoutDashboard, 
  Map, 
  Utensils, 
  CalendarDays, 
  PiggyBank as PiggyIcon, 
  PlusCircle, 
  Heart,
  LogOut
} from 'lucide-react';
import { Couple } from '../types';

interface SidebarProps {
  activeTab: string;
  setActiveTab: (tab: string) => void;
  couple: Couple;
  daysTogether: number;
  onAddMemoryClick: () => void;
  onDisconnect: () => void;
  onProfileClick: () => void;
}

export default function Sidebar({ 
  activeTab, 
  setActiveTab, 
  couple, 
  daysTogether,
  onAddMemoryClick,
  onDisconnect,
  onProfileClick
}: SidebarProps) {
  
  const navItems = [
    { id: 'dashboard', name: 'Dashboard', icon: LayoutDashboard },
    { id: 'map', name: 'Memory Map', icon: Map },
    { id: 'food', name: 'Food Roulette', icon: Utensils },
    { id: 'planner', name: 'Date Planner', icon: CalendarDays },
  ];

  return (
    <aside id="app-sidebar" className="hidden lg:flex flex-col h-screen w-72 bg-surface-container-low border-r border-outline-variant/20 py-8 space-y-4 shrink-0 z-40 relative shadow-[8px_0_24px_rgba(183,110,121,0.08)]">
      {/* Brand Header */}
      <div className="px-6 mb-6">
        <div className="flex items-center gap-3 mb-2">
          <Heart className="w-8 h-8 text-primary heart-pulse fill-primary/20" />
          <h1 className="font-headline text-2xl font-bold text-primary">Aura of Intimacy</h1>
        </div>
        <p className="font-body text-xs text-on-surface-variant/80 font-medium">
          {couple.isConnected ? `Hành trình ${daysTogether} ngày yêu` : 'Không gian riêng của bạn'}
        </p>
      </div>

      {/* Navigation Links */}
      <nav className="flex-1 space-y-2 px-2">
        {navItems.map((item) => {
          const Icon = item.icon;
          const isActive = activeTab === item.id;
          return (
            <button
              key={item.id}
              id={`nav-${item.id}`}
              onClick={() => setActiveTab(item.id)}
              className={`w-full flex items-center gap-4 px-4 py-3 rounded-full transition-all duration-300 ${
                isActive 
                  ? 'bg-primary-container text-on-primary-container font-bold translate-x-1 shadow-sm' 
                  : 'text-on-surface-variant hover:bg-surface-variant/50 font-medium'
              }`}
            >
              <Icon className={`w-5 h-5 ${isActive ? 'fill-primary/10' : ''}`} />
              <span className="font-body text-sm">{item.name}</span>
            </button>
          );
        })}
      </nav>

      {/* Actions & Profile */}
      <div className="px-4 mt-auto space-y-4">
        {/* Add Memory Trigger */}
        <button
          id="btn-sidebar-add-memory"
          onClick={onAddMemoryClick}
          className="w-full bg-primary hover:bg-primary/90 text-on-primary font-bold py-3.5 px-4 rounded-full shadow-lg transition-all active:scale-[0.98] flex items-center justify-center gap-2 cursor-pointer"
        >
          <PlusCircle className="w-5 h-5" />
          <span className="font-body text-sm">Add New Memory</span>
        </button>

        {/* Personal profile button */}
        <button
          id="btn-sidebar-profile"
          onClick={onProfileClick}
          className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all active:scale-[0.98] flex items-center justify-center gap-2 cursor-pointer"
        >
          <Heart className="w-4 h-4" />
          <span className="font-body text-xs">Chỉnh sửa hồ sơ cá nhân</span>
        </button>

        {/* Return to pairing screen button */}
        <button
          id="btn-sidebar-disconnect"
          onClick={onDisconnect}
          className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all active:scale-[0.98] flex items-center justify-center gap-2 cursor-pointer"
        >
          <LogOut className="w-4 h-4" />
          <span className="font-body text-xs">Quay lại Trang ghép</span>
        </button>

        {/* Profile Widget */}
        <div className="p-3 bg-surface-container rounded-2xl border border-outline-variant/20 flex items-center gap-3">
          <div className="relative flex shrink-0">
            <img
              className="w-10 h-10 rounded-full object-cover border-2 border-white shadow-sm z-10" 
              src={couple.avatar1} 
              alt={couple.name1} 
            />
            {couple.isConnected && <img
              className="w-10 h-10 rounded-full object-cover border-2 border-white shadow-sm -ml-4" 
              src={couple.avatar2} 
              alt={couple.name2} 
            />}
          </div>
          <div className="overflow-hidden">
            <p className="text-sm font-bold text-on-surface truncate">
              {couple.isConnected ? `${couple.name1} & ${couple.name2}` : couple.name1}
            </p>
            <p className="text-xs text-on-surface-variant/70 font-medium truncate">
              {couple.isConnected ? 'Couple Profile' : 'Hồ sơ cá nhân'}
            </p>
          </div>
        </div>
      </div>
    </aside>
  );
}
