import React, { useState, useEffect } from 'react';
import { 
  Heart, 
  MapPin, 
  Calendar, 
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
  FoodOption 
} from './types';
import Sidebar from './components/Sidebar';
import LandingScreen from './components/LandingScreen';
import DashboardScreen from './components/DashboardScreen';
import MemoryMapScreen from './components/MemoryMapScreen';
import FoodRouletteScreen from './components/FoodRouletteScreen';
import DatePlannerScreen from './components/DatePlannerScreen';
import PersonalProfileScreen from './components/PersonalProfileScreen';

// PRESET MOCK DATA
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

const DEFAULT_MEMORIES: MemoryLocation[] = [
  {
    id: 'mem-1',
    name: 'Tiệm Cà Phê Túi Mơ To',
    location: 'Đà Lạt',
    date: '12/05/2023',
    image: 'https://lh3.googleusercontent.com/aida-public/AB6AXuAZ1CN86KWUrV3UP5tgEtaY1gkCszw7aixYhn_KUx-4LITRLk3ZucZKIqKtzn3zrA1b6XardANzslhXKiXuWZ3eq4f4csdPXZ2TCwZGGrJFRtIIcUyTmWCCUUr1o72mg8KL5Oo0c6JtotY9yIvbulVKBIrbJxxk2nTGlR4gx-CNSWQuMmNSu-MOYZ9_G8edINLh7s2hztQY8jLZ1CG8ajv-37q0NbdnutvdgxfO-5Eiel-aiHifYqL0wi_PbBZilZly8HAwtGdPrRke',
    type: 'visited',
    description: 'Một buổi chiều hoàng hôn tuyệt vời ngắm mây mờ che phủ thung lũng Đà Lạt bên tách cà phê ấm áp cùng người ấy.',
    coordinates: { x: 40, y: 35 },
    isFavorite: true
  },
  {
    id: 'mem-2',
    name: 'Bãi Sao',
    location: 'Phú Quốc',
    date: '28/03/2023',
    image: 'https://lh3.googleusercontent.com/aida-public/AB6AXuCcZptVjVpNOWiCcXJmMlxgOEFlh0F4CmdNj82mA1cCawltBOqnhcE-vwFzoIWpa9bkwFQNTrXGJ0lnAmNAZHxqX98BdMxYbe62Tjpjw4St_TsfA21gL3vGacD8rRbK63wWHqMLNjf5Zbfpi-buJR7IfaV-XW9Ko6SQmCDeuCiiOTF5d6lqAUIn0pfzO21ESlwCpUo7KWN6KGNOT47PYwNdps6x8aUlq_ujDuYeK1jAcl1-G1SxRX6q5x-UeRkoZwMu2FobFNYUE_ZI',
    type: 'wishlist',
    description: 'Hẹn nhau một chiều nắng ấm cùng dạo bước trên bãi cát trắng mịn của Bãi Sao, nhìn ngắm sóng biển xanh ngọc vỗ bờ.',
    coordinates: { x: 55, y: 25 },
    isFavorite: true
  },
  {
    id: 'mem-3',
    name: "Pizza 4P's",
    location: 'TP. Hồ Chí Minh',
    date: '14/02/2023',
    image: 'https://lh3.googleusercontent.com/aida-public/AB6AXuBH6RNEvg4sD2AfhLIAp0tnpIPv_IobBKWrdsRpytLkc8lhlWVfBHbVoZNwe5K38CpG-pjMmEwtpzRJf48C87E9pWJ2oDsUUvnZZHpEe6Dp1rWSms4QR3tMF9Iy2MiiZImB8N6qzWjlkd7U4Qy8izbZwd9VjiDC_5FQeXeMziDT4y8_XJfqyzlZwFBIWhdOP_TDjM4Ggm3u97duoQ58aJBjTyz3tyZfMJLv0fTuafQEVaBAcg6EzJvLkRhshLmXbKpDFsb7X361zK0f',
    type: 'visited',
    description: 'Buổi tối Lễ Tình Nhân lãng mạn bên ánh nến lung linh và những chiếc pizza hình trái tim ấm áp tại Pizza 4Ps Sài Gòn.',
    coordinates: { x: 28, y: 58 },
    isFavorite: true
  },
  {
    id: 'mem-4',
    name: 'Cà phê trứng Hà Nội',
    location: 'Hoàn Kiếm, Hà Nội',
    date: '08/03/2023',
    image: 'https://lh3.googleusercontent.com/aida-public/AB6AXuAZQag1aEwBaHEq0Lz87xujnAJp5ZtGGXeQ7RL1AAgESBLJpuvRkdgOt2vkfOdG3ramqBlDxdquqjnQ7fwkSid_YeqpXC6x_yrw6V37mTSZuPt5CVgyKySkS3kAxvJPf1M4_8j38xlOPBEllJD8SVqdMhucnGtA6qxU-j9hWdd1k78MTQQCVJKY87TAcfPWTFeURpGo0Hl-iJEZNs1gnjOc-0ZwN5ULWnis5tPBcDjmsjqoXAtK3TOkPt5QI_Mmkj9WA-6RS4TO5zao',
    type: 'visited',
    description: 'Hai đứa rúc vào một góc nhỏ ở quán Giảng cổ kính, nhấp vị béo ngậy nồng ấm của cà phê trứng giữa chiều Hà Nội trở gió.',
    coordinates: { x: 68, y: 45 },
    isFavorite: false
  }
];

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

const DEFAULT_PLANNER: DatePlanner = {
  title: 'Sunset Picnic & Stargazing',
  date: 'Saturday, October 14th • 4:30 PM',
  image: 'https://lh3.googleusercontent.com/aida-public/AB6AXuD_A3spyEPGSwgne6dU9bjbko3RC394_8hKOFo0rblmI0VHDhzXKUiLUnm5zUj4ppjKQto3kgVFvJyeSQMPxu4pjOJLhFLWlEiUOsaIsCdIjWZex1vXdlbSJ443gXgU82AS7gBrkKR9ltEXUlos6lldjdfpRUSDuo0JvpdWobjVHbyCgjwQBn2zXsijIIngPpkZ0ZcpAkIGpblq5u3R_bv72GEfKoTadR9UtXzDZcVxJy28r-TTgZ_RWaccEgF47unKlLX9N1_y3yH6',
  progress: 75,
  itinerary: [
    {
      id: 'it-1',
      time: '16:30 - 17:00',
      title: 'Meet at the Flower Market',
      description: 'Ghé chợ hoa sớm mua một bó hoa mẫu đơn tươi tắn và hoa hồng trắng dịu dàng tặng Thảo.',
      icon: 'local_florist',
      location: 'Central Flower District'
    },
    {
      id: 'it-2',
      time: '17:30 - 19:00',
      title: 'The Picnic Feast',
      description: 'Sự kiện chính của ngày. Cùng nhau trải thảm picnic ăn uống và ngắm hoàng hôn buông xuống mặt hồ Tây thơ mộng.',
      icon: 'restaurant',
      location: 'West Lake Park, Hilltop Side'
    },
    {
      id: 'it-3',
      time: '19:30 - 21:00',
      title: 'Stargazing & Hot Cocoa',
      description: 'Ngắm nhìn các chòm sao lấp lánh trong đêm lạnh Hà Nội. Minh sẽ đem theo kính thiên văn và sưởi ấm bằng cacao nóng.',
      icon: 'auto_awesome'
    }
  ],
  checklist: [
    { id: 'chk-1', text: 'Pack the picnic basket', completed: true },
    { id: 'chk-2', text: 'Charge the Polaroid camera', completed: true },
    { id: 'chk-3', text: 'Download the \'Sky Guide\' app', completed: false },
    { id: 'chk-4', text: 'Buy premium hot cocoa mix', completed: false }
  ]
};

const DEFAULT_FOODS: FoodOption[] = [
  { id: 'fd-1', name: 'Phở', color: '#FFD1DC' },
  { id: 'fd-2', name: 'Pizza', color: '#FFB2BC' },
  { id: 'fd-3', name: 'Bún Đậu', color: '#FFD2D7' },
  { id: 'fd-4', name: 'Sushi', color: '#F2F0C4' },
  { id: 'fd-5', name: 'Lẩu Thái', color: '#E7BBC6' },
  { id: 'fd-6', name: 'Mì Ý', color: '#FED9B8' },
  { id: 'fd-7', name: 'Cơm Tấm', color: '#E3C0A0' },
  { id: 'fd-8', name: 'Bánh Mì', color: '#FFDCBE' }
];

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
  
  // CORE STATES (Loaded persistently from localStorage if available)
  const [couple, setCouple] = useState<Couple>(() => {
    const user = localStorage.getItem('aura_current_user');
    const saved = user
      ? localStorage.getItem(`aura_couple_${user}`)
      : localStorage.getItem('aura_couple');
    return saved ? JSON.parse(saved) : DEFAULT_COUPLE;
  });

  const [visitedMemories, setVisitedMemories] = useState<MemoryLocation[]>(() => {
    const user = localStorage.getItem('aura_current_user');
    const saved = user
      ? localStorage.getItem(`aura_memories_${user}`)
      : localStorage.getItem('aura_memories');
    return saved ? JSON.parse(saved) : DEFAULT_MEMORIES;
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

  const [plannerData, setPlannerData] = useState<DatePlanner>(() => {
    const user = localStorage.getItem('aura_current_user');
    const saved = user
      ? localStorage.getItem(`aura_planner_${user}`)
      : localStorage.getItem('aura_planner');
    return saved ? JSON.parse(saved) : DEFAULT_PLANNER;
  });

  const [foodOptions, setFoodOptions] = useState<FoodOption[]>(() => {
    const user = localStorage.getItem('aura_current_user');
    const saved = user
      ? localStorage.getItem(`aura_foods_${user}`)
      : localStorage.getItem('aura_foods');
    return saved ? JSON.parse(saved) : DEFAULT_FOODS;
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
    if (currentUser) {
      localStorage.setItem(`aura_planner_${currentUser}`, JSON.stringify(plannerData));
    } else {
      localStorage.setItem('aura_planner', JSON.stringify(plannerData));
    }
  }, [plannerData, currentUser]);

  useEffect(() => {
    if (currentUser) {
      localStorage.setItem(`aura_foods_${currentUser}`, JSON.stringify(foodOptions));
    } else {
      localStorage.setItem('aura_foods', JSON.stringify(foodOptions));
    }
  }, [foodOptions, currentUser]);

  // DYNAMIC DAYS TOGETHER CALCULATION
  const calculateDaysTogether = () => {
    const start = new Date(couple.startDate);
    const today = new Date();
    const diffTime = Math.abs(today.getTime() - start.getTime());
    const diffDays = Math.ceil(diffTime / (1000 * 60 * 60 * 24));
    
    // Fallback to beautiful 452 if starting on the default date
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

    // Swap tab to map or stay, let's swap to relevant view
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
    setVisitedMemories(savedMemories ? JSON.parse(savedMemories) : DEFAULT_MEMORIES);

    const savedSavingsGoal = localStorage.getItem(`aura_savings_goal_${username}`);
    setSavingsGoal(savedSavingsGoal ? JSON.parse(savedSavingsGoal) : DEFAULT_SAVINGS_GOAL);

    const savedTransactions = localStorage.getItem(`aura_savings_transactions_${username}`);
    setSavingsTransactions(savedTransactions ? JSON.parse(savedTransactions) : DEFAULT_TRANSACTIONS);

    const savedPlanner = localStorage.getItem(`aura_planner_${username}`);
    setPlannerData(savedPlanner ? JSON.parse(savedPlanner) : DEFAULT_PLANNER);

    const savedFoods = localStorage.getItem(`aura_foods_${username}`);
    setFoodOptions(savedFoods ? JSON.parse(savedFoods) : DEFAULT_FOODS);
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
    setVisitedMemories(DEFAULT_MEMORIES);
    setSavingsGoal(DEFAULT_SAVINGS_GOAL);
    setSavingsTransactions(DEFAULT_TRANSACTIONS);
    setPlannerData(DEFAULT_PLANNER);
    setFoodOptions(DEFAULT_FOODS);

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
