import type { MemoryImageResponse } from './api/types';

export interface Couple {
  coupleId?: string;
  name1: string;
  name2: string;
  startDate: string; // YYYY-MM-DD
  avatar1: string;
  avatar2: string;
  id1: string;
  id2: string;
  isConnected: boolean;
  daysTogether?: number;
  coupleStatus?: string;
  endedAt?: string | null;
  /** The first day this user entered Aura before pairing with someone (Demo mode). */
  soloSince?: string;
  /** Set after the user saves their personal profile at least once. */
  profileCompleted?: boolean;
}

export interface MemoryLocation {
  id: string;
  name: string;
  location: string;
  date: string;
  rawDate?: string; // YYYY-MM-DD
  image: string;
  type: 'visited' | 'wishlist';
  description?: string;
  coordinates: { x: number; y: number }; // Percentage values for placement on the custom map vector (visual only, never sent as GPS)
  latitude?: number | null;
  longitude?: number | null;
  visibility?: 'CoupleOnly' | 'Private';
  createdByUserId?: string;
  images?: MemoryImageResponse[];
  isFavorite?: boolean;
}

export interface SavingsGoal {
  id?: string;
  name: string;
  currentAmount: number;
  targetAmount: number;
  currencyCode?: string;
  targetDate?: string | null;
  status?: string;
  rowVersion?: string;
}

export interface SavingsTransaction {
  id: string;
  amount: number;
  date: string;
  note: string;
  sender: string;
  type?: string;
  adjustmentDirection?: string | null;
  signedDelta?: number;
}

export interface DateActivity {
  id: string;
  time: string;
  endTime?: string | null;
  title: string;
  description: string;
  icon: string;
  location?: string;
  sortOrder?: number;
}

export interface DatePlanner {
  id?: string;
  title: string;
  date: string;
  plannedAt?: string;
  plannedLocalDate?: string;
  timeZoneId?: string;
  locationName?: string | null;
  budgetAmount?: number | null;
  currencyCode?: string | null;
  coverFileId?: string | null;
  status?: string;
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
  categoryId?: string | null;
  categoryName?: string | null;
  isActive?: boolean;
}

export interface LastEaten {
  foodName: string;
  date: string;
  spunBy?: string | null;
  note?: string | null;
}

export type AppMode = 'unauthenticated' | 'authenticated' | 'demo';
