import React, { useState, useEffect } from 'react';
import { 
  Heart, 
  MapPin, 
  LayoutDashboard, 
  Map, 
  Utensils, 
  CalendarDays,
  X,
  Camera,
  Menu,
  Plus,
  LogOut
} from 'lucide-react';
import { 
  Couple, 
  MemoryLocation, 
  SavingsGoal, 
  SavingsTransaction, 
  DatePlanner, 
  FoodOption,
  LastEaten
} from './types';
import Sidebar from './components/Sidebar';
import LandingScreen from './components/LandingScreen';
import DashboardScreen from './components/DashboardScreen';
import MemoryMapScreen from './components/MemoryMapScreen';
import FoodRouletteScreen from './components/FoodRouletteScreen';
import DatePlannerScreen from './components/DatePlannerScreen';
import PersonalProfileScreen from './components/PersonalProfileScreen';

// PRESET MOCK DATA (couple, savings only)
const DEFAULT_COUPLE: Couple = {
  name1: 'Minh',
  name2: 'Thảo',
  startDate: '2023-02-15', // Matches 452 days as of original design date (May 2024)
  avatar1: 'https://lh3.googleusercontent.com/aida-public/AB6AXuDveXqts8VFju0kiC8T26yGDM7WSQ9aHG3U_0FbcwtelVgye_EIexYWHxk3T_OBMkVBvpS9FABHy8g4QdT8WV4fARNsbmOi9_ic8gukB4OnpijdKmxVW8gDW0RRbxYFnNyPubcWWFxBLQKuhT1K-twQ0LR_RZMMNmb2YXGp_fe8JYK5tuwNNnliwRMJh2aopqFXscFn5vWDshzYLS7r50rXTS6wtJdUeAtY18AD1XjBH5Yi8QfpZPuYB_DBuwi3vWISY-ooiR3SgDyN',
  avatar2: 'https://lh3.googleusercontent.com/aida-public/AB6AXuDvlU4KqX9s-H66BC8DDJ9eQ4U2_yisyTAoGCT_T209jb9GOGemj5y2KvY_CfEbvBw4I8P-LRCOTaJwVu6I4xArGx8wPvY7rfiDNdsIZZmXYvy5he7Enjtyv2TkYhKgcO8xnO1xftH9wQ8kRLwWZejrkFjF_FVudc4no09YUv-6vjJKobnF0vWN2bIogCTG7C5drWQ1mFOMmQgOU1H0iQRomc19B7Vq6IfCmMuoDST1LPsi8YTzxY58Jw_zKwCJZHc-6sBY8qbynKig',
  id1: 'AURA-8829',
  id2: 'AURA-5201',
  isConnected: false // Starts as unconnected so users can view the romantic onboarding process first
};

const DEFAULT_SAVINGS_GOAL: SavingsGoal = {
  name: 'Du lịch Đà Lạt',
  currentAmount: 12500000,
  targetAmount: 20000000
};

const DEFAULT_TRANSACTIONS: SavingsTransaction[] = [
  {
    id: 'tx-1',
    amount: 5000000,
    date: '12/05/2023',
    note: 'Góp quỹ đi Đà Lạt ngắm mây thung lũng ☁️',
    sender: 'Minh'
  },
  {
    id: 'tx-2',
    amount: 7500000,
    date: '10/04/2023',
    note: 'Tiết kiệm thưởng quý để hai đứa đi chơi',
    sender: 'Thảo'
  }
];

// SEED MIGRATION HELPERS (Strip old seed records while preserving user data)
const SEED_MEMORY_IDS = new Set(['mem-1', 'mem-2', 'mem-3', 'mem-4']);
const SEED_FOOD_IDS = new Set([
  'fd-1',
  'fd-2',
  'fd-3',
  'fd-4',
  'fd-5',
  'fd-6',
  'fd-7',
  'fd-8'
]);

export const sanitizeMemories = (raw: unknown): MemoryLocation[] => {
  if (!Array.isArray(raw)) return [];
  return raw.filter((item): item is MemoryLocation => {
    return (
      Boolean(item) &&
      typeof item === 'object' &&
      typeof (item as MemoryLocation).id === 'string' &&
      !SEED_MEMORY_IDS.has((item as MemoryLocation).id)
    );
  });
};

export const sanitizeFoods = (raw: unknown): FoodOption[] => {
  if (!Array.isArray(raw)) return [];
  return raw.filter((item): item is FoodOption => {
    return (
      Boolean(item) &&
      typeof item === 'object' &&
      typeof (item as FoodOption).id === 'string' &&
      !SEED_FOOD_IDS.has((item as FoodOption).id)
    );
  });
};

export const isSeedPlanner = (raw: unknown): boolean => {
  if (!raw || typeof raw !== 'object') return false;
  const p = raw as DatePlanner;
  return (
    p.title === 'Sunset Picnic & Stargazing' &&
    p.date === 'Saturday, October 14th • 4:30 PM' &&
    Array.isArray(p.itinerary) &&
    p.itinerary.some(item => item.id === 'it-1' && item.title === 'Meet at the Flower Market')
  );
};

export const sanitizePlanner = (raw: unknown): DatePlanner | null => {
  if (!raw || typeof raw !== 'object') return null;
  if (isSeedPlanner(raw)) return null;
  return raw as DatePlanner;
};

const viteEnvironment = (import.meta as ImportMeta & { env?: { VITE_API_BASE_URL?: string } }).env;
const API_BASE_URL = (viteEnvironment?.VITE_API_BASE_URL ?? '').replace(/\/$/, '');

interface ApiEnvelope<T> {
  success: boolean;
  data: T;
}

interface AuthenticatedUser {
  userName: string;
}

export default function App() {
  // Auth and Session States
  const [currentUser, setCurrentUser] = useState<string | null>(() => {
    return localStorage.getItem('aura_current_user');
  });

  const [isDemoMode, setIsDemoMode] = useState<boolean>(() => {
    return localStorage.getItem('aura_is_demo') === 'true';
  });

  const [hasEntered, setHasEntered] = useState<boolean>(() => {
    return localStorage.getItem('aura_has_entered') === 'true';
  });
  
  // CORE STATES (Loaded persistently from localStorage if available; empty array/null fallback)
  const [couple, setCouple] = useState<Couple>(() => {
    const user = localStorage.getItem('aura_current_user');
    const saved = user
      ? localStorage.getItem(`aura_couple_${user}`)
      : localStorage.getItem('aura_couple');
    return saved ? JSON.parse(saved) : DEFAULT_COUPLE;
  });

  const [visitedMemories, setVisitedMemories] = useState<MemoryLocation[]>(() => {
    try {
      const user = localStorage.getItem('aura_current_user');
      const saved = user
        ? localStorage.getItem(`aura_memories_${user}`)
        : localStorage.getItem('aura_memories');
      return saved ? sanitizeMemories(JSON.parse(saved)) : [];
    } catch {
      return [];
    }
  });

  const [savingsGoal, setSavingsGoal] = useState<SavingsGoal>(() => {
    const user = localStorage.getItem('aura_current_user');
    const saved = user
      ? localStorage.getItem(`aura_savings_goal_${user}`)
      : localStorage.getItem('aura_savings_goal');
    return saved ? JSON.parse(saved) : DEFAULT_SAVINGS_GOAL;
  });

  const [savingsTransactions, setSavingsTransactions] = useState<SavingsTransaction[]>(() => {
    const user = localStorage.getItem('aura_current_user');
    const saved = user
      ? localStorage.getItem(`aura_savings_transactions_${user}`)
      : localStorage.getItem('aura_savings_transactions');
    return saved ? JSON.parse(saved) : DEFAULT_TRANSACTIONS;
  });

  const [plannerData, setPlannerData] = useState<DatePlanner | null>(() => {
    try {
      const user = localStorage.getItem('aura_current_user');
      const saved = user
        ? localStorage.getItem(`aura_planner_${user}`)
        : localStorage.getItem('aura_planner');
      return saved ? sanitizePlanner(JSON.parse(saved)) : null;
    } catch {
      return null;
    }
  });

  const [foodOptions, setFoodOptions] = useState<FoodOption[]>(() => {
    try {
      const user = localStorage.getItem('aura_current_user');
      const saved = user
        ? localStorage.getItem(`aura_foods_${user}`)
        : localStorage.getItem('aura_foods');
      return saved ? sanitizeFoods(JSON.parse(saved)) : [];
    } catch {
      return [];
    }
  });

  const [lastEaten, setLastEaten] = useState<LastEaten | null>(() => {
    try {
      const user = localStorage.getItem('aura_current_user');
      const saved = user
        ? localStorage.getItem(`aura_last_eaten_${user}`)
        : localStorage.getItem('aura_last_eaten');
      return saved ? JSON.parse(saved) : null;
    } catch {
      return null;
    }
  });

  // UI Flow States
  const [activeTab, setActiveTab] = useState<string>('dashboard');
  const [showAddMemoryModal, setShowAddMemoryModal] = useState(false);
  const [isMobileMenuOpen, setIsMobileMenuOpen] = useState(false);

  // New Memory Form State
  const [newMemName, setNewMemName] = useState('');
  const [newMemLocation, setNewMemLocation] = useState('');
  const [newMemDate, setNewMemDate] = useState(new Date().toISOString().split('T')[0]);
  const [newMemType, setNewMemType] = useState<'visited' | 'wishlist'>('visited');
  const [newMemImage, setNewMemImage] = useState('https://images.unsplash.com/photo-1526218626217-dc65a29bb444?q=80&w=600&auto=format&fit=cover');
  const [newMemDesc, setNewMemDesc] = useState('');

  // Sample preset images for user to click easily
  const presetPhotos = [
    { title: 'Picnic Chiều', url: 'https://images.unsplash.com/photo-1526218626217-dc65a29bb444?q=80&w=600&auto=format&fit=cover' },
    { title: 'Quán Cà Phê', url: 'https://images.unsplash.com/photo-1543007630-9710e4a00a20?q=80&w=600&auto=format&fit=cover' },
    { title: 'Bãi Biển', url: 'https://images.unsplash.com/photo-1507525428034-b723cf961d3e?q=80&w=600&auto=format&fit=cover' },
    { title: 'Ăn Tối Lãng Mạn', url: 'https://images.unsplash.com/photo-1517248135467-4c7edcad34c4?q=80&w=600&auto=format&fit=cover' }
  ];

  // One-time safe migration of legacy seed records in localStorage
  useEffect(() => {
    try {
      const storageKeys = Array.from(
        { length: localStorage.length },
        (_, index) => localStorage.key(index)
      ).filter((key): key is string => key !== null);

      for (const key of storageKeys) {
        if (key.startsWith('aura_memories')) {
          const raw = localStorage.getItem(key);
          if (raw) {
            const parsed = JSON.parse(raw);
            if (Array.isArray(parsed)) {
              const sanitized = sanitizeMemories(parsed);
              if (sanitized.length !== parsed.length) {
                localStorage.setItem(key, JSON.stringify(sanitized));
              }
            }
          }
        } else if (key.startsWith('aura_foods')) {
          const raw = localStorage.getItem(key);
          if (raw) {
            const parsed = JSON.parse(raw);
            if (Array.isArray(parsed)) {
              const sanitized = sanitizeFoods(parsed);
              if (sanitized.length !== parsed.length) {
                localStorage.setItem(key, JSON.stringify(sanitized));
              }
            }
          }
        } else if (key.startsWith('aura_planner')) {
          const raw = localStorage.getItem(key);
          if (raw) {
            try {
              const parsed = JSON.parse(raw);
              if (isSeedPlanner(parsed)) {
                localStorage.removeItem(key);
              }
            } catch {
              // Ignore
            }
          }
        }
      }
    } catch {
      // Ignore storage errors in restrictive environments
    }
  }, []);

  useEffect(() => {
    const accessToken = localStorage.getItem('aura_access_token');
    if (!accessToken) return;

    let isCancelled = false;
    const restoreSession = async () => {
      try {
        const response = await fetch(`${API_BASE_URL}/api/auth/me`, {
          headers: { Authorization: `Bearer ${accessToken}` },
        });
        const payload = (await response.json().catch(() => null)) as ApiEnvelope<AuthenticatedUser> | null;
        if (!response.ok || !payload?.success || !payload.data?.userName) {
          throw new Error('Session is invalid.');
        }
        if (isCancelled) return;

        setCurrentUser(payload.data.userName);
        setIsDemoMode(false);
        localStorage.setItem('aura_current_user', payload.data.userName);
        localStorage.setItem('aura_is_demo', 'false');
      } catch {
        if (isCancelled) return;

        localStorage.removeItem('aura_access_token');
        localStorage.removeItem('aura_refresh_token');
        localStorage.removeItem('aura_current_user');
        localStorage.removeItem('aura_has_entered');
        setCurrentUser(null);
        setHasEntered(false);
        setCouple(DEFAULT_COUPLE);
      }
    };

    void restoreSession();
    return () => {
      isCancelled = true;
    };
  }, []);

  // PERSIST STATE SYNC EFFECTS
  useEffect(() => {
    if (currentUser) {
      localStorage.setItem(`aura_couple_${currentUser}`, JSON.stringify(couple));
    } else {
      localStorage.setItem('aura_couple', JSON.stringify(couple));
    }
  }, [couple, currentUser]);

  useEffect(() => {
    if (currentUser) {
      localStorage.setItem(`aura_memories_${currentUser}`, JSON.stringify(visitedMemories));
    } else {
      localStorage.setItem('aura_memories', JSON.stringify(visitedMemories));
    }
  }, [visitedMemories, currentUser]);

  useEffect(() => {
    if (currentUser) {
      localStorage.setItem(`aura_savings_goal_${currentUser}`, JSON.stringify(savingsGoal));
    } else {
      localStorage.setItem('aura_savings_goal', JSON.stringify(savingsGoal));
    }
  }, [savingsGoal, currentUser]);

  useEffect(() => {
    if (currentUser) {
      localStorage.setItem(`aura_savings_transactions_${currentUser}`, JSON.stringify(savingsTransactions));
    } else {
      localStorage.setItem('aura_savings_transactions', JSON.stringify(savingsTransactions));
    }
  }, [savingsTransactions, currentUser]);

  useEffect(() => {
    const key = currentUser ? `aura_planner_${currentUser}` : 'aura_planner';
    if (plannerData) {
      localStorage.setItem(key, JSON.stringify(plannerData));
    } else {
      localStorage.removeItem(key);
    }
  }, [plannerData, currentUser]);

  useEffect(() => {
    if (currentUser) {
      localStorage.setItem(`aura_foods_${currentUser}`, JSON.stringify(foodOptions));
    } else {
      localStorage.setItem('aura_foods', JSON.stringify(foodOptions));
    }
  }, [foodOptions, currentUser]);

  useEffect(() => {
    const key = currentUser ? `aura_last_eaten_${currentUser}` : 'aura_last_eaten';
    if (lastEaten) {
      localStorage.setItem(key, JSON.stringify(lastEaten));
    } else {
      localStorage.removeItem(key);
    }
  }, [lastEaten, currentUser]);

  // DYNAMIC DAYS TOGETHER CALCULATION
  const calculateDaysTogether = () => {
    const start = new Date(couple.startDate);
    const today = new Date();
    const diffTime = Math.abs(today.getTime() - start.getTime());
    const diffDays = Math.ceil(diffTime / (1000 * 60 * 60 * 24));
    
    // Fallback to 452 if starting on the default date
    if (couple.startDate === '2023-02-15') {
      return 452;
    }
    return diffDays;
  };

  const daysTogether = calculateDaysTogether();

  // CREATING A NEW MEMORY HANDLER
  const handleCreateMemory = (e: React.FormEvent) => {
    e.preventDefault();
    if (!newMemName.trim() || !newMemLocation.trim()) return;

    // Place a new heart pin at randomized coordinates for unique look on the map
    const randX = Math.floor(Math.random() * 55) + 20; // 20% to 75%
    const randY = Math.floor(Math.random() * 55) + 20;

    // Convert date string from YYYY-MM-DD to DD/MM/YYYY for Vietnamese locales
    const dateParts = newMemDate.split('-');
    const formattedDate = dateParts.length === 3 
      ? `${dateParts[2]}/${dateParts[1]}/${dateParts[0]}` 
      : newMemDate;

    const newMemory: MemoryLocation = {
      id: `mem-${Math.random().toString()}`,
      name: newMemName.trim(),
      location: newMemLocation.trim(),
      date: formattedDate,
      image: newMemImage,
      type: newMemType,
      description: newMemDesc.trim() || 'Nơi ghi dấu bước chân và khoảnh khắc yêu thương của tụi mình.',
      coordinates: { x: randX, y: randY },
      isFavorite: false
    };

    setVisitedMemories([newMemory, ...visitedMemories]);

    // Reset Form & Close
    setNewMemName('');
    setNewMemLocation('');
    setNewMemDesc('');
    setShowAddMemoryModal(false);

    // Swap tab to map
    setActiveTab('map');
  };

  const handleLoginSuccess = (username: string, coupleData: Couple) => {
    setCurrentUser(username);
    setIsDemoMode(false);
    setHasEntered(false);
    setCouple(coupleData);

    localStorage.setItem('aura_current_user', username);
    localStorage.setItem('aura_is_demo', 'false');
    localStorage.setItem('aura_has_entered', 'false');

    const savedMemories = localStorage.getItem(`aura_memories_${username}`);
    let userMemories: MemoryLocation[] = [];
    if (savedMemories) {
      try {
        userMemories = sanitizeMemories(JSON.parse(savedMemories));
      } catch {
        userMemories = [];
      }
    }
    setVisitedMemories(userMemories);

    const savedSavingsGoal = localStorage.getItem(`aura_savings_goal_${username}`);
    setSavingsGoal(savedSavingsGoal ? JSON.parse(savedSavingsGoal) : DEFAULT_SAVINGS_GOAL);

    const savedTransactions = localStorage.getItem(`aura_savings_transactions_${username}`);
    setSavingsTransactions(savedTransactions ? JSON.parse(savedTransactions) : DEFAULT_TRANSACTIONS);

    const savedPlanner = localStorage.getItem(`aura_planner_${username}`);
    let userPlanner: DatePlanner | null = null;
    if (savedPlanner) {
      try {
        userPlanner = sanitizePlanner(JSON.parse(savedPlanner));
      } catch {
        userPlanner = null;
      }
    }
    setPlannerData(userPlanner);

    const savedFoods = localStorage.getItem(`aura_foods_${username}`);
    let userFoods: FoodOption[] = [];
    if (savedFoods) {
      try {
        userFoods = sanitizeFoods(JSON.parse(savedFoods));
      } catch {
        userFoods = [];
      }
    }
    setFoodOptions(userFoods);

    const savedLastEaten = localStorage.getItem(`aura_last_eaten_${username}`);
    let userLastEaten: LastEaten | null = null;
    if (savedLastEaten) {
      try {
        userLastEaten = JSON.parse(savedLastEaten);
      } catch {
        userLastEaten = null;
      }
    }
    setLastEaten(userLastEaten);
  };

  const handleEnterDemoMode = () => {
    setIsDemoMode(true);
    setCurrentUser(null);
    setHasEntered(true);
    localStorage.setItem('aura_is_demo', 'true');
    localStorage.setItem('aura_has_entered', 'true');
    localStorage.removeItem('aura_current_user');

    setCouple({
      ...DEFAULT_COUPLE,
      isConnected: true
    });
  };

  const handleLogout = () => {
    setCurrentUser(null);
    setIsDemoMode(false);
    setHasEntered(false);
    setCouple(DEFAULT_COUPLE);
    setVisitedMemories([]);
    setSavingsGoal(DEFAULT_SAVINGS_GOAL);
    setSavingsTransactions(DEFAULT_TRANSACTIONS);
    setPlannerData(null);
    setFoodOptions([]);
    setLastEaten(null);

    localStorage.removeItem('aura_current_user');
    localStorage.removeItem('aura_access_token');
    localStorage.removeItem('aura_refresh_token');
    localStorage.removeItem('aura_has_entered');
    localStorage.setItem('aura_is_demo', 'false');
  };

  const handleEnterApp = () => {
    setActiveTab('dashboard');
    setHasEntered(true);
    localStorage.setItem('aura_has_entered', 'true');
  };

  const handleReturnToPairing = () => {
    setActiveTab('dashboard');
    setHasEntered(false);
    localStorage.setItem('aura_has_entered', 'false');
  };

  // ROUTER FOR CENTRAL SCREEN
  const renderTabContent = () => {
    switch (activeTab) {
      case 'dashboard':
        return (
          <DashboardScreen 
            couple={couple}
            daysTogether={daysTogether}
            visitedMemories={visitedMemories}
            setVisitedMemories={setVisitedMemories}
            savingsGoal={savingsGoal}
            setSavingsGoal={setSavingsGoal}
            savingsTransactions={savingsTransactions}
            setSavingsTransactions={setSavingsTransactions}
            setActiveTab={setActiveTab}
            onAddMemoryClick={() => setShowAddMemoryModal(true)}
          />
        );
      case 'map':
        return (
          <MemoryMapScreen 
            couple={couple}
            visitedMemories={visitedMemories}
            setVisitedMemories={setVisitedMemories}
            onAddMemoryClick={() => setShowAddMemoryModal(true)}
          />
        );
      case 'food':
        return (
          <FoodRouletteScreen 
            couple={couple}
            foodOptions={foodOptions}
            setFoodOptions={setFoodOptions}
            lastEaten={lastEaten}
            setLastEaten={setLastEaten}
          />
        );
      case 'planner':
        return (
          <DatePlannerScreen 
            couple={couple}
            plannerData={plannerData}
            setPlannerData={setPlannerData}
          />
        );
      case 'profile':
        return <PersonalProfileScreen couple={couple} setCouple={setCouple} setActiveTab={setActiveTab} />;
      default:
        return null;
    }
  };

  // Keep authenticated users on the pairing screen until they explicitly enter the dashboard.
  if (!hasEntered) {
    return (
      <LandingScreen 
        couple={couple}
        setCouple={setCouple}
        currentUser={currentUser}
        isAuthenticated={Boolean(currentUser && !isDemoMode && localStorage.getItem('aura_access_token'))}
        onEnterApp={handleEnterApp}
        onLoginSuccess={handleLoginSuccess}
        onEnterDemoMode={handleEnterDemoMode}
        onLogout={handleLogout}
      />
    );
  }

  return (
    <div className="flex h-screen overflow-hidden bg-background">
      
      {/* 1. DESKTOP NAVIGATION SIDEBAR */}
      <Sidebar 
        activeTab={activeTab}
        setActiveTab={(tab) => {
          setActiveTab(tab);
          setIsMobileMenuOpen(false);
        }}
        couple={couple}
        daysTogether={daysTogether}
        onAddMemoryClick={() => setShowAddMemoryModal(true)}
        onDisconnect={handleReturnToPairing}
        onProfileClick={() => setActiveTab('profile')}
      />

      {/* 2. MAIN HUB CANVAS CONTENT AREA */}
      <main className="flex-1 flex flex-col h-full relative overflow-hidden">
        {isDemoMode && (
          <div className="bg-amber-50 border-b border-amber-200 px-6 py-2 flex flex-col sm:flex-row sm:items-center justify-between gap-2 text-xs text-amber-800 font-medium z-40 shadow-[0_1px_3px_rgba(0,0,0,0.05)] shrink-0">
            <div className="flex items-center gap-2">
              <span className="flex h-2 w-2 rounded-full bg-amber-500 animate-pulse" />
              <span>Bạn đang trải nghiệm <strong>Chế độ xem thử (Demo)</strong>. Hãy Đăng ký hoặc Đăng nhập để lưu vĩnh viễn các thay đổi.</span>
            </div>
            <button
              onClick={handleLogout}
              className="bg-amber-600 hover:bg-amber-700 text-white font-bold px-3 py-1.5 rounded-full transition-all text-[11px] whitespace-nowrap self-start sm:self-auto cursor-pointer"
            >
              Đăng ký / Đăng nhập ngay
            </button>
          </div>
        )}
        
        {/* MOBILE TOP BAR (Hidden on desktop) */}
        <header className="lg:hidden flex justify-between items-center w-full px-6 py-4 bg-white/80 backdrop-blur-md border-b border-outline-variant/20 sticky top-0 z-30 shadow-[0_2px_8px_rgba(183,110,121,0.06)]">
          <button 
            onClick={() => setIsMobileMenuOpen(!isMobileMenuOpen)}
            className="text-primary hover:scale-105 transition-transform cursor-pointer"
          >
            <Menu className="w-6 h-6" />
          </button>
          
          <div className="flex items-center gap-1">
            <Heart className="w-5 h-5 text-primary fill-primary/20 heart-pulse" />
            <span className="font-headline text-lg font-bold text-primary">Aura of Intimacy</span>
          </div>

          <div className="flex items-center gap-1">
            <img 
              className="w-8 h-8 rounded-full object-cover border border-primary/25" 
              src={couple.avatar1} 
              alt={couple.name1} 
            />
          </div>
        </header>

        {/* MOBILE SLIDE-IN NAV DRAWER */}
        {isMobileMenuOpen && (
          <div className="fixed inset-0 bg-primary/20 backdrop-blur-sm z-50 lg:hidden" onClick={() => setIsMobileMenuOpen(false)}>
            <div 
              className="w-72 bg-surface-container h-full p-6 space-y-6 flex flex-col justify-between animate-in slide-in-from-left duration-300" 
              onClick={(e) => e.stopPropagation()}
            >
              <div>
                <div className="flex justify-between items-center mb-6 border-b border-outline-variant/10 pb-4">
                  <div className="flex items-center gap-2">
                    <Heart className="w-6 h-6 text-primary fill-primary/10" />
                    <span className="font-headline text-lg font-bold text-primary">Menu</span>
                  </div>
                  <button onClick={() => setIsMobileMenuOpen(false)} className="text-on-surface-variant">
                    <X className="w-5 h-5" />
                  </button>
                </div>

                <nav className="space-y-2">
                  {[
                    { id: 'dashboard', name: 'Dashboard', icon: LayoutDashboard },
                    { id: 'map', name: 'Memory Map', icon: Map },
                    { id: 'food', name: 'Food Roulette', icon: Utensils },
                    { id: 'planner', name: 'Date Planner', icon: CalendarDays }
                  ].map((item) => {
                    const Icon = item.icon;
                    const isActive = activeTab === item.id;
                    return (
                      <button
                        key={item.id}
                        onClick={() => {
                          setActiveTab(item.id);
                          setIsMobileMenuOpen(false);
                        }}
                        className={`w-full flex items-center gap-4 px-4 py-3 rounded-full transition-all ${
                          isActive 
                            ? 'bg-primary-container text-on-primary-container font-bold shadow-sm' 
                            : 'text-on-surface-variant hover:bg-surface-variant/50 font-medium'
                        }`}
                      >
                        <Icon className="w-5 h-5" />
                        <span className="font-body text-sm">{item.name}</span>
                      </button>
                    );
                  })}
                </nav>
              </div>

              <div className="space-y-4">
                <button
                  onClick={() => {
                    setIsMobileMenuOpen(false);
                    setShowAddMemoryModal(true);
                  }}
                  className="w-full bg-primary text-on-primary font-bold py-3 px-4 rounded-full shadow flex items-center justify-center gap-2"
                >
                  <Plus className="w-4 h-4" />
                  <span>Add New Memory</span>
                </button>
                <button
                  onClick={() => {
                    setIsMobileMenuOpen(false);
                    setActiveTab('profile');
                  }}
                  className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all flex items-center justify-center gap-2 cursor-pointer"
                >
                  <Heart className="w-4 h-4" />
                  <span>Chỉnh sửa hồ sơ cá nhân</span>
                </button>
                <button
                  onClick={() => {
                    setIsMobileMenuOpen(false);
                    handleReturnToPairing();
                  }}
                  className="w-full bg-surface-container hover:bg-surface-container-high text-on-surface-variant hover:text-primary font-bold py-2.5 px-4 rounded-full border border-outline-variant/20 transition-all flex items-center justify-center gap-2 cursor-pointer"
                >
                  <LogOut className="w-4 h-4" />
                  <span>Quay lại Trang ghép</span>
                </button>
                <div className="text-center font-body text-xs text-on-surface-variant font-semibold">
                  {couple.isConnected ? `Hành trình ${daysTogether} ngày yêu 💖` : 'Không gian riêng của bạn'}
                </div>
              </div>
            </div>
          </div>
        )}

        {/* CONTAINER VIEWPORTS (Responsive custom margins) */}
        <div className="flex-1 overflow-y-auto custom-scrollbar px-6 md:px-10 pb-28 md:pb-12 pt-2">
          {renderTabContent()}
        </div>

        {/* 3. MOBILE FLOATING BOTTOM NAVBAR (Hidden on Desktop) */}
        <nav className="lg:hidden fixed bottom-0 left-0 w-full z-40 flex justify-around items-center px-4 pb-6 pt-2 bg-white/90 backdrop-blur-lg border-t border-outline-variant/15 shadow-[0_-4px_12px_rgba(183,110,121,0.08)] rounded-t-3xl select-none">
          {[
            { id: 'dashboard', label: 'Home', icon: LayoutDashboard },
            { id: 'map', label: 'Map', icon: Map },
            { id: 'food', label: 'Food', icon: Utensils },
            { id: 'planner', label: 'Plan', icon: CalendarDays }
          ].map((item) => {
            const Icon = item.icon;
            const isActive = activeTab === item.id;
            return (
              <button
                key={item.id}
                onClick={() => setActiveTab(item.id)}
                className={`flex flex-col items-center justify-center py-1 transition-all ${
                  isActive 
                    ? 'text-primary scale-110' 
                    : 'text-on-surface-variant/60 hover:text-primary'
                }`}
              >
                <div className={`p-1.5 rounded-full ${isActive ? 'bg-primary-container text-on-primary-container shadow-sm' : ''}`}>
                  <Icon className="w-5 h-5" />
                </div>
                <span className="font-body text-[10px] font-bold mt-1 uppercase tracking-widest">{item.label}</span>
              </button>
            );
          })}
        </nav>

      </main>

      {/* CENTRAL CREATE MEMORY POPUP MODAL (Shared by all pages) */}
      {showAddMemoryModal && (
        <div className="fixed inset-0 bg-primary/25 backdrop-blur-sm z-50 flex items-center justify-center p-4">
          <div className="bg-white rounded-3xl p-6 md:p-8 max-w-lg w-full shadow-2xl border border-primary-container max-h-[92vh] overflow-y-auto custom-scrollbar">
            
            <div className="flex justify-between items-center mb-6">
              <div className="flex items-center gap-2">
                <div className="p-2.5 bg-primary-container rounded-full text-primary">
                  <Heart className="w-5 h-5 fill-primary/10" />
                </div>
                <div>
                  <h3 className="font-headline text-xl font-bold text-primary">Lưu Kỷ Niệm Mới 📝</h3>
                  <p className="font-body text-xs text-on-surface-variant font-medium">Bổ sung kho tàng hạnh phúc của đôi mình</p>
                </div>
              </div>
              <button 
                onClick={() => setShowAddMemoryModal(false)}
                className="text-on-surface-variant hover:text-primary p-1.5 rounded-full hover:bg-surface-container transition-colors cursor-pointer"
              >
                <X className="w-5 h-5" />
              </button>
            </div>

            <form onSubmit={handleCreateMemory} className="space-y-4">
              
              {/* Type toggle */}
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1.5">Loại kỷ niệm</label>
                <div className="grid grid-cols-2 gap-2">
                  <button
                    type="button"
                    onClick={() => setNewMemType('visited')}
                    className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                      newMemType === 'visited' 
                        ? 'bg-primary text-on-primary border-primary shadow-sm' 
                        : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                    }`}
                  >
                    Đã đi ăn/chơi 🎉
                  </button>
                  <button
                    type="button"
                    onClick={() => setNewMemType('wishlist')}
                    className={`py-2 px-4 rounded-full font-body text-xs font-bold border transition-all cursor-pointer ${
                      newMemType === 'wishlist' 
                        ? 'bg-secondary text-on-secondary border-secondary shadow-sm' 
                        : 'bg-white text-on-surface-variant border-outline-variant hover:bg-surface-container-high'
                    }`}
                  >
                    Muốn đi trong tương lai ⭐
                  </button>
                </div>
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Tên kỷ niệm / Địa danh</label>
                  <input 
                    type="text" 
                    required
                    placeholder="Ví dụ: Đỉnh Langbiang"
                    value={newMemName}
                    onChange={(e) => setNewMemName(e.target.value)}
                    className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold text-on-surface"
                  />
                </div>
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Thành phố / Tỉnh</label>
                  <input 
                    type="text" 
                    required
                    placeholder="Ví dụ: Lâm Đồng"
                    value={newMemLocation}
                    onChange={(e) => setNewMemLocation(e.target.value)}
                    className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold text-on-surface"
                  />
                </div>
              </div>

              <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Ngày kỷ niệm</label>
                  <input 
                    type="date" 
                    required
                    value={newMemDate}
                    onChange={(e) => setNewMemDate(e.target.value)}
                    className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm font-semibold text-on-surface"
                  />
                </div>
                <div>
                  <label className="block text-xs font-bold text-on-surface-variant mb-1">Đường dẫn ảnh (URL)</label>
                  <input 
                    type="text" 
                    placeholder="https://images.unsplash.com/..."
                    value={newMemImage}
                    onChange={(e) => setNewMemImage(e.target.value)}
                    className="w-full bg-surface-container-low border border-outline-variant rounded-full py-2.5 px-4 focus:ring-2 focus:ring-primary/20 outline-none font-body text-xs font-semibold text-on-surface"
                  />
                </div>
              </div>

              {/* Sample preset photos picker */}
              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1.5">Hoặc chọn nhanh ảnh minh họa lãng mạn</label>
                <div className="grid grid-cols-4 gap-2">
                  {presetPhotos.map((photo, i) => (
                    <div 
                      key={i}
                      onClick={() => setNewMemImage(photo.url)}
                      className={`relative aspect-square rounded-xl overflow-hidden cursor-pointer border-2 transition-all ${
                        newMemImage === photo.url ? 'border-primary ring-2 ring-primary-container scale-95' : 'border-transparent hover:scale-105'
                      }`}
                    >
                      <img className="w-full h-full object-cover" src={photo.url} alt={photo.title} />
                      <div className="absolute inset-0 bg-black/25 flex items-end justify-center p-1">
                        <span className="text-[8px] text-white font-body font-bold truncate text-center">{photo.title}</span>
                      </div>
                    </div>
                  ))}
                </div>
              </div>

              <div>
                <label className="block text-xs font-bold text-on-surface-variant mb-1">Ghi chú / Nhật ký ngắn</label>
                <textarea 
                  rows={3}
                  placeholder="Ghi lại xúc cảm ngọt ngào lúc ấy..."
                  value={newMemDesc}
                  onChange={(e) => setNewMemDesc(e.target.value)}
                  className="w-full bg-surface-container-low p-4 rounded-2xl border border-outline-variant/45 focus:ring-2 focus:ring-primary/20 outline-none font-body text-sm italic"
                />
              </div>

              <div className="flex gap-2.5 pt-4 border-t border-outline-variant/10">
                <button
                  type="submit"
                  className="flex-grow bg-primary hover:bg-primary/95 text-on-primary py-3 rounded-full font-body text-sm font-bold shadow-md hover:scale-[1.01] transition-all cursor-pointer flex items-center justify-center gap-1"
                >
                  <Camera className="w-4 h-4" />
                  <span>Lưu kỷ niệm ngay</span>
                </button>
                <button
                  type="button"
                  onClick={() => setShowAddMemoryModal(false)}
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
