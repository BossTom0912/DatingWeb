export interface Couple {
  name1: string;
  name2: string;
  startDate: string; // YYYY-MM-DD
  avatar1: string;
  avatar2: string;
  id1: string;
  id2: string;
  isConnected: boolean;
  /** The first day this user entered Aura before pairing with someone. */
  soloSince?: string;
  /** Set after the user saves their personal profile at least once. */
  profileCompleted?: boolean;
}

export interface MemoryLocation {
  id: string;
  name: string;
  location: string;
  date: string;
  image: string;
  type: 'visited' | 'wishlist';
  description?: string;
  coordinates: { x: number; y: number }; // Percentage values for placement on the custom map vector
  isFavorite?: boolean;
}

export interface SavingsGoal {
  name: string;
  currentAmount: number;
  targetAmount: number;
}

export interface SavingsTransaction {
  id: string;
  amount: number;
  date: string;
  note: string;
  sender: string;
}

export interface DateActivity {
  id: string;
  time: string;
  title: string;
  description: string;
  icon: string;
  location?: string;
}

export interface DatePlanner {
  title: string;
  date: string;
  image?: string;
  progress: number;
  itinerary: DateActivity[];
  checklist: { id: string; text: string; completed: boolean }[];
  diaryNotes?: {
    mood: string;
    text: string;
    date: string;
  };
}

export interface FoodOption {
  id: string;
  name: string;
  color: string;
}

export interface LastEaten {
  foodName: string;
  date: string;
}
