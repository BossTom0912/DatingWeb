import { apiFetchAuthenticatedBlob, apiRequest, apiRequestWithMeta } from './client';
import { sessionManager } from './sessionManager';
import {
  AdminAppSettingResponse,
  AdminAuditLogItemResponse,
  AdminDisconnectionRequestItemResponse,
  AdminOverviewResponse,
  AdminRoleItemResponse,
  AdminRolesMatrixResponse,
  AdminUserDetailResponse,
  AdminUserSummaryResponse,
  AuraIdResponse,
  AuraLookupResponse,
  AuthTokenResponse,
  ChangePasswordRequest,
  ChangePasswordResponse,
  CoupleDetailResponse,
  CoupleDisconnectionRequestResponse,
  CoupleHistorySummaryResponse,
  CoupleHeroBackgroundStateResponse,
  CoupleInvitationBox,
  CoupleInvitationStatus,
  CoupleInvitationSummaryResponse,
  CoupleSummaryResponse,
  CreateDatePlanRequest,
  CreateFoodItemRequest,
  CreateOrUpdateMemoryRequest,
  CreatePiggyBankGoalRequest,
  CreatePiggyBankTransactionRequest,
  CreateReportRequest,
  CreateSupportTicketRequest,
  CurrentCoupleResponse,
  CurrentProfileResponse,
  CurrentUserResponse,
  DashboardResponse,
  DatePlanActivityRequest,
  DatePlanActivityResponse,
  DatePlanChecklistItemResponse,
  DatePlanDetailResponse,
  DatePlanDiaryNoteRequest,
  DatePlanDiaryNoteResponse,
  DatePlanStatus,
  DatePlanSummaryResponse,
  EmailVerificationDispatchResponse,
  FilePurpose,
  FoodCategoryResponse,
  FoodItemResponse,
  FoodRouletteSpinHistoryResponse,
  FoodRouletteSpinOutcome,
  FoodRouletteSpinResultResponse,
  ForgotPasswordRequest,
  LogoutAllResponse,
  LogoutResponse,
  ManagerDashboardResponse,
  ManagerFoodCategoryResponse,
  ManagerMilestoneTemplateResponse,
  ManagerReportDetailResponse,
  ManagerReportSummaryResponse,
  MarkAllNotificationsReadResponse,
  MemoryDetailResponse,
  MemoryQueryParams,
  MemorySummaryResponse,
  NotificationResponse,
  NotificationSettingsResponse,
  PagedResult,
  PasswordResetDispatchResponse,
  PasswordResetResponse,
  PiggyBankAdjustmentDirection,
  PiggyBankGoalDetailResponse,
  PiggyBankGoalStatus,
  PiggyBankGoalSummaryResponse,
  PiggyBankTransactionOutcome,
  PiggyBankTransactionResponse,
  PiggyBankTransactionResultResponse,
  PiggyBankTransactionType,
  ReplySupportTicketRequest,
  ReportNoteResponse,
  ResetPasswordRequest,
  SupportTicketDetailResponse,
  SupportTicketMessageResponse,
  SupportTicketSummaryResponse,
  UpdateDatePlanRequest,
  UpdateFoodItemRequest,
  UpdateNotificationSettingsRequest,
  UpdatePiggyBankGoalRequest,
  UpdateProfileRequest,
  UploadedFileDto,
  UserReportDetailResponse,
  UserReportSummaryResponse,
} from './types';

function toQueryString(params: Record<string, string | number | boolean | undefined | null>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && value !== '') {
      search.set(key, String(value));
    }
  }
  const qs = search.toString();
  return qs ? `?${qs}` : '';
}

// 1. Auth
export const authApi = {
  register: (body: { email: string; userName: string; password: string; displayName: string }) =>
    apiRequest<EmailVerificationDispatchResponse>('/api/auth/register', {
      method: 'POST',
      requireAuth: false,
      body: JSON.stringify(body),
    }),

  verifyEmail: (body: { email: string; code: string }) =>
    apiRequest<AuthTokenResponse>('/api/auth/verify-email', {
      method: 'POST',
      requireAuth: false,
      body: JSON.stringify(body),
    }),

  resendVerification: (email: string) =>
    apiRequest<EmailVerificationDispatchResponse>('/api/auth/resend-email-verification', {
      method: 'POST',
      requireAuth: false,
      body: JSON.stringify({ email }),
    }),

  login: (body: { login: string; password: string }) =>
    apiRequest<AuthTokenResponse>('/api/auth/login', {
      method: 'POST',
      requireAuth: false,
      body: JSON.stringify(body),
    }),

  logout: (refreshToken: string) =>
    apiRequest<LogoutResponse>('/api/auth/logout', {
      method: 'POST',
      body: JSON.stringify({ refreshToken }),
    }),

  logoutAll: () =>
    apiRequest<LogoutAllResponse>('/api/auth/logout-all', {
      method: 'POST',
    }),

  forgotPassword: (body: ForgotPasswordRequest) =>
    apiRequest<PasswordResetDispatchResponse>('/api/auth/forgot-password', {
      method: 'POST',
      requireAuth: false,
      body: JSON.stringify(body),
    }),

  resetPassword: (body: ResetPasswordRequest) =>
    apiRequest<PasswordResetResponse>('/api/auth/reset-password', {
      method: 'POST',
      requireAuth: false,
      body: JSON.stringify(body),
    }),

  changePassword: (body: ChangePasswordRequest) =>
    apiRequest<ChangePasswordResponse>('/api/auth/change-password', {
      method: 'POST',
      requireAuth: true,
      abortOnContextInvalidation: false,
      body: JSON.stringify(body),
    }),

  me: (signal?: AbortSignal) => apiRequest<CurrentUserResponse>('/api/auth/me', { signal }),
};

// 2. Profile & Aura ID
export const profileApi = {
  getMe: (signal?: AbortSignal) => apiRequest<CurrentProfileResponse>('/api/me', { signal }),

  updateProfile: (body: UpdateProfileRequest) =>
    apiRequest<CurrentProfileResponse>('/api/me/profile', {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  regenerateAuraId: () =>
    apiRequest<AuraIdResponse>('/api/me/aura-id/regenerate', {
      method: 'POST',
    }),

  lookupByAuraId: (auraId: string, signal?: AbortSignal) =>
    apiRequest<AuraLookupResponse>(`/api/users/by-aura/${encodeURIComponent(auraId.trim().toUpperCase())}`, {
      signal,
    }),

  getNotificationSettings: (signal?: AbortSignal) =>
    apiRequest<NotificationSettingsResponse>('/api/me/notification-settings', { signal }),

  updateNotificationSettings: (body: UpdateNotificationSettingsRequest) =>
    apiRequest<NotificationSettingsResponse>('/api/me/notification-settings', {
      method: 'PUT',
      body: JSON.stringify(body),
    }),
};

// 3. Couple Invitations
export const invitationsApi = {
  list: (
    params: { box?: CoupleInvitationBox; status?: CoupleInvitationStatus; pageNumber?: number; pageSize?: number } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<CoupleInvitationSummaryResponse>>(
      `/api/couple-invitations${toQueryString(params)}`,
      { signal },
    ),

  send: (receiverAuraId: string, message?: string | null) =>
    apiRequest<CoupleInvitationSummaryResponse>('/api/couple-invitations', {
      method: 'POST',
      body: JSON.stringify({ receiverAuraId, message: message?.trim() || null }),
    }),

  accept: (id: string, relationshipStartDate?: string | null) =>
    apiRequest<CoupleSummaryResponse>(`/api/couple-invitations/${id}/accept`, {
      method: 'POST',
      abortOnContextInvalidation: false,
      body: JSON.stringify({ relationshipStartDate: relationshipStartDate || null }),
    }),

  reject: (id: string) =>
    apiRequest<CoupleInvitationSummaryResponse>(`/api/couple-invitations/${id}/reject`, {
      method: 'POST',
    }),

  cancel: (id: string) =>
    apiRequest<CoupleInvitationSummaryResponse>(`/api/couple-invitations/${id}/cancel`, {
      method: 'POST',
    }),
};

// 4. Couple Lifecycle, Disconnection & History
export const couplesApi = {
  getCurrent: (signal?: AbortSignal) =>
    apiRequest<CurrentCoupleResponse>('/api/couples/current', { signal }),

  getHistory: (params: { pageNumber?: number; pageSize?: number } = {}, signal?: AbortSignal) =>
    apiRequest<PagedResult<CoupleHistorySummaryResponse>>(
      `/api/couples/history${toQueryString(params)}`,
      { signal },
    ),

  getById: (coupleId: string, signal?: AbortSignal) =>
    apiRequest<CoupleDetailResponse>(`/api/couples/${coupleId}`, { signal }),

  getDisconnectionRequests: (
    coupleId: string,
    params: { pageNumber?: number; pageSize?: number } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<CoupleDisconnectionRequestResponse>>(
      `/api/couples/${coupleId}/disconnection-requests${toQueryString(params)}`,
      { signal },
    ),

  getCurrentDisconnectionRequest: (signal?: AbortSignal) =>
    apiRequest<CoupleDisconnectionRequestResponse>('/api/couples/current/disconnection-request', { signal }),

  createDisconnectionRequest: (reason: string) =>
    apiRequest<CoupleDisconnectionRequestResponse>('/api/couples/current/disconnection-requests', {
      method: 'POST',
      body: JSON.stringify({ reason }),
    }),

  respondToDisconnectionRequest: (requestId: string, approve: boolean, reason: string) =>
    apiRequest<CoupleDisconnectionRequestResponse>(
      `/api/couples/current/disconnection-requests/${requestId}/respond`,
      {
        method: 'POST',
        abortOnContextInvalidation: false,
        body: JSON.stringify({ approve, reason }),
      },
    ),

  escalateDisconnectionRequest: (requestId: string) =>
    apiRequest<CoupleDisconnectionRequestResponse>(
      `/api/couples/current/disconnection-requests/${requestId}/escalate`,
      { method: 'POST' },
    ),

  withdrawDisconnectionRequest: (requestId: string) =>
    apiRequest<CoupleDisconnectionRequestResponse>(
      `/api/couples/current/disconnection-requests/${requestId}/withdraw`,
      { method: 'POST' },
    ),

  setHeroBackground: (fileId: string) =>
    apiRequest<CoupleHeroBackgroundStateResponse>('/api/couples/current/hero-background', {
      method: 'POST',
      body: JSON.stringify({ fileId }),
    }),

  respondToHeroBackgroundSync: (requestId: string, approve: boolean) =>
    apiRequest<CoupleHeroBackgroundStateResponse>(
      `/api/couples/current/hero-background/sync-requests/${requestId}/respond`,
      {
        method: 'POST',
        body: JSON.stringify({ approve }),
      },
    ),

  clearHeroBackground: () =>
    apiRequest<CoupleHeroBackgroundStateResponse>('/api/couples/current/hero-background', {
      method: 'DELETE',
    }),
};

// 5. Dashboard
export const dashboardApi = {
  get: (signal?: AbortSignal) => apiRequest<DashboardResponse>('/api/dashboard', { signal }),
};

// 6. Files
export const filesApi = {
  upload: (file: File, purpose: FilePurpose, signal?: AbortSignal) => {
    const formData = new FormData();
    formData.append('file', file);
    formData.append('purpose', purpose);
    return apiRequest<UploadedFileDto>('/api/files', {
      method: 'POST',
      body: formData,
      signal,
    });
  },
};

// 7. Memories
export const memoriesApi = {
  list: (params: MemoryQueryParams = {}, signal?: AbortSignal) =>
    apiRequest<PagedResult<MemorySummaryResponse>>(
      `/api/memories${toQueryString(params as Record<string, string | number | boolean | undefined>)}`,
      { signal },
    ),

  getById: (id: string, signal?: AbortSignal) =>
    apiRequest<MemoryDetailResponse>(`/api/memories/${id}`, { signal }),

  create: (body: CreateOrUpdateMemoryRequest) =>
    apiRequest<MemoryDetailResponse>('/api/memories', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  update: (id: string, body: CreateOrUpdateMemoryRequest) =>
    apiRequest<MemoryDetailResponse>(`/api/memories/${id}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  delete: (id: string) =>
    apiRequest<void>(`/api/memories/${id}`, {
      method: 'DELETE',
    }),

  toggleFavorite: (id: string, isFavorite?: boolean) =>
    apiRequest<MemoryDetailResponse>(`/api/memories/${id}/favorite`, {
      method: 'POST',
      body: isFavorite === undefined ? undefined : JSON.stringify({ isFavorite }),
    }),
};

// 8. Food Roulette
export const foodApi = {
  getCategories: (signal?: AbortSignal) =>
    apiRequest<FoodCategoryResponse[]>('/api/food-categories', { signal }),

  listItems: (
    params: {
      categoryId?: string;
      isActive?: boolean;
      coupleId?: string;
      search?: string;
      sortBy?: 'name' | 'createdAt' | 'updatedAt' | 'isActive';
      sortDirection?: 'asc' | 'desc';
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<FoodItemResponse[]>(`/api/food-items${toQueryString(params)}`, { signal }),

  createItem: (body: CreateFoodItemRequest) =>
    apiRequest<FoodItemResponse>('/api/food-items', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateItem: (id: string, body: UpdateFoodItemRequest) =>
    apiRequest<FoodItemResponse>(`/api/food-items/${id}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  deleteItem: (id: string) =>
    apiRequest<void>(`/api/food-items/${id}`, {
      method: 'DELETE',
    }),

  spin: async (
    body: { categoryId?: string | null; note?: string | null },
    idempotencyKey: string,
    signal?: AbortSignal,
  ): Promise<FoodRouletteSpinOutcome> => {
    const res = await apiRequestWithMeta<FoodRouletteSpinResultResponse>('/api/food-roulette/spins', {
      method: 'POST',
      idempotencyKey,
      body: JSON.stringify({
        categoryId: body.categoryId || null,
        note: body.note?.trim() || null,
      }),
      signal,
    });

    return {
      result: res.data,
      isIdempotentReplay: res.headers.get('X-Cache-Lookup') === 'HIT-IDEMPOTENT',
    };
  },

  listSpins: (
    params: {
      coupleId?: string;
      search?: string;
      selectedFoodItemId?: string;
      pageNumber?: number;
      pageSize?: number;
      sortBy?: 'resultAt' | 'selectedFoodItemNameSnapshot';
      sortDirection?: 'asc' | 'desc';
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<FoodRouletteSpinHistoryResponse>>(
      `/api/food-roulette/spins${toQueryString(params)}`,
      { signal },
    ),
};

// 9. Date Planner
export const datePlansApi = {
  list: (
    params: {
      pageNumber?: number;
      pageSize?: number;
      search?: string;
      status?: DatePlanStatus;
      includeArchived?: boolean;
      fromDate?: string;
      toDate?: string;
      coupleId?: string;
      sortBy?: 'plannedAt' | 'createdAt' | 'updatedAt' | 'title' | 'status' | 'progressPercent';
      sortDirection?: 'asc' | 'desc';
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<DatePlanSummaryResponse>>(
      `/api/date-plans${toQueryString(params)}`,
      { signal },
    ),

  getById: (id: string, signal?: AbortSignal) =>
    apiRequest<DatePlanDetailResponse>(`/api/date-plans/${id}`, { signal }),

  create: (body: CreateDatePlanRequest) =>
    apiRequest<DatePlanDetailResponse>('/api/date-plans', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  update: (id: string, body: UpdateDatePlanRequest) =>
    apiRequest<DatePlanDetailResponse>(`/api/date-plans/${id}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  transitionStatus: (id: string, status: DatePlanStatus) =>
    apiRequest<DatePlanDetailResponse>(`/api/date-plans/${id}/status`, {
      method: 'POST',
      body: JSON.stringify({ status }),
    }),

  addActivity: (planId: string, body: DatePlanActivityRequest) =>
    apiRequest<DatePlanActivityResponse>(`/api/date-plans/${planId}/activities`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateActivity: (planId: string, activityId: string, body: DatePlanActivityRequest) =>
    apiRequest<DatePlanActivityResponse>(`/api/date-plans/${planId}/activities/${activityId}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  deleteActivity: (planId: string, activityId: string) =>
    apiRequest<void>(`/api/date-plans/${planId}/activities/${activityId}`, {
      method: 'DELETE',
    }),

  addChecklistItem: (planId: string, body: { title: string; sortOrder?: number | null }) =>
    apiRequest<DatePlanChecklistItemResponse>(`/api/date-plans/${planId}/checklist-items`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateChecklistItem: (planId: string, itemId: string, body: { title: string; sortOrder?: number | null }) =>
    apiRequest<DatePlanChecklistItemResponse>(`/api/date-plans/${planId}/checklist-items/${itemId}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  deleteChecklistItem: (planId: string, itemId: string) =>
    apiRequest<void>(`/api/date-plans/${planId}/checklist-items/${itemId}`, {
      method: 'DELETE',
    }),

  completeChecklistItem: (planId: string, itemId: string, isCompleted?: boolean) =>
    apiRequest<DatePlanChecklistItemResponse>(`/api/date-plans/${planId}/checklist-items/${itemId}/complete`, {
      method: 'POST',
      body: isCompleted === undefined ? undefined : JSON.stringify({ isCompleted }),
    }),

  listDiaryNotes: (planId: string, signal?: AbortSignal) =>
    apiRequest<DatePlanDiaryNoteResponse[]>(`/api/date-plans/${planId}/diary-notes`, { signal }),

  createDiaryNote: (planId: string, body: DatePlanDiaryNoteRequest) =>
    apiRequest<DatePlanDiaryNoteResponse>(`/api/date-plans/${planId}/diary-notes`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateDiaryNote: (planId: string, noteId: string, body: DatePlanDiaryNoteRequest) =>
    apiRequest<DatePlanDiaryNoteResponse>(`/api/date-plans/${planId}/diary-notes/${noteId}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  deleteDiaryNote: (planId: string, noteId: string) =>
    apiRequest<void>(`/api/date-plans/${planId}/diary-notes/${noteId}`, {
      method: 'DELETE',
    }),
};

// 10. Piggy Bank
export const piggyBankApi = {
  listGoals: (
    params: {
      status?: PiggyBankGoalStatus;
      includeArchived?: boolean;
      coupleId?: string;
      search?: string;
      sortBy?: 'name' | 'targetAmount' | 'currentAmount' | 'targetDate' | 'status' | 'createdAt' | 'updatedAt';
      sortDirection?: 'asc' | 'desc';
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PiggyBankGoalSummaryResponse[]>(`/api/piggy-bank/goals${toQueryString(params)}`, { signal }),

  getGoalById: (id: string, signal?: AbortSignal) =>
    apiRequest<PiggyBankGoalDetailResponse>(`/api/piggy-bank/goals/${id}`, { signal }),

  createGoal: (body: CreatePiggyBankGoalRequest) =>
    apiRequest<PiggyBankGoalDetailResponse>('/api/piggy-bank/goals', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateGoal: (id: string, body: UpdatePiggyBankGoalRequest) =>
    apiRequest<PiggyBankGoalDetailResponse>(`/api/piggy-bank/goals/${id}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  archiveGoal: (id: string, expectedRowVersion: string) =>
    apiRequest<PiggyBankGoalDetailResponse>(`/api/piggy-bank/goals/${id}/archive`, {
      method: 'POST',
      body: JSON.stringify({ expectedRowVersion }),
    }),

  listTransactions: (
    goalId: string,
    params: {
      pageNumber?: number;
      pageSize?: number;
      type?: PiggyBankTransactionType;
      adjustmentDirection?: PiggyBankAdjustmentDirection;
      search?: string;
      sortBy?: 'transactionDate' | 'createdAt' | 'amount' | 'type';
      sortDirection?: 'asc' | 'desc';
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<PiggyBankTransactionResponse>>(
      `/api/piggy-bank/goals/${goalId}/transactions${toQueryString(params)}`,
      { signal },
    ),

  createTransaction: async (
    goalId: string,
    body: CreatePiggyBankTransactionRequest,
    idempotencyKey: string,
    signal?: AbortSignal,
  ): Promise<PiggyBankTransactionOutcome> => {
    const res = await apiRequestWithMeta<PiggyBankTransactionResultResponse>(
      `/api/piggy-bank/goals/${goalId}/transactions`,
      {
        method: 'POST',
        idempotencyKey,
        body: JSON.stringify(body),
        signal,
      },
    );

    return {
      result: res.data,
      isIdempotentReplay: res.headers.get('X-Cache-Lookup') === 'HIT-IDEMPOTENT',
    };
  },
};

// 11. Notifications
export const notificationsApi = {
  list: (
    params: { pageNumber?: number; pageSize?: number; isRead?: boolean } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<NotificationResponse>>(
      `/api/notifications${toQueryString(params)}`,
      { signal },
    ),

  markAsRead: (id: string) =>
    apiRequest<NotificationResponse>(`/api/notifications/${id}/read`, {
      method: 'POST',
    }),

  markAllAsRead: () =>
    apiRequest<MarkAllNotificationsReadResponse>('/api/notifications/read-all', {
      method: 'POST',
    }),
};

// 12. User Reports (Phase 3 UC-16)
export const reportsApi = {
  create: (body: CreateReportRequest) =>
    apiRequest<UserReportDetailResponse>('/api/reports', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  listMy: (params: { pageNumber?: number; pageSize?: number; status?: string } = {}, signal?: AbortSignal) =>
    apiRequest<PagedResult<UserReportSummaryResponse>>(`/api/reports/my${toQueryString(params)}`, { signal }),

  getMyById: (id: string, signal?: AbortSignal) =>
    apiRequest<UserReportDetailResponse>(`/api/reports/my/${id}`, { signal }),
};

// 13. User Support Tickets (Phase 3 UC-16)
export const supportTicketsApi = {
  create: (body: CreateSupportTicketRequest) =>
    apiRequest<SupportTicketDetailResponse>('/api/support-tickets', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  listMy: (
    params: { pageNumber?: number; pageSize?: number; status?: string; priority?: string; search?: string } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<SupportTicketSummaryResponse>>(`/api/support-tickets/my${toQueryString(params)}`, { signal }),

  getMyById: (id: string, signal?: AbortSignal) =>
    apiRequest<SupportTicketDetailResponse>(`/api/support-tickets/my/${id}`, { signal }),

  reply: (id: string, body: ReplySupportTicketRequest) =>
    apiRequest<SupportTicketMessageResponse>(`/api/support-tickets/my/${id}/messages`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  close: (id: string) =>
    apiRequest<SupportTicketDetailResponse>(`/api/support-tickets/my/${id}/close`, {
      method: 'POST',
    }),
};

// 14. Manager Console APIs (Phase 3)
export const managerApi = {
  getDashboard: (signal?: AbortSignal) =>
    apiRequest<ManagerDashboardResponse>('/api/manager/dashboard', { signal }),

  listReports: (
    params: {
      pageNumber?: number;
      pageSize?: number;
      status?: string;
      targetType?: string;
      assignedToMe?: boolean;
      unassignedOnly?: boolean;
      search?: string;
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<ManagerReportSummaryResponse>>(`/api/manager/reports${toQueryString(params)}`, { signal }),

  getReportDetail: (id: string, signal?: AbortSignal) =>
    apiRequest<ManagerReportDetailResponse>(`/api/manager/reports/${id}`, { signal }),

  assignReport: (id: string, body: { assignedManagerId: string | null; expectedRowVersion?: string | null }) =>
    apiRequest<ManagerReportDetailResponse>(`/api/manager/reports/${id}/assign`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  addReportNote: (id: string, note: string) =>
    apiRequest<ReportNoteResponse>(`/api/manager/reports/${id}/notes`, {
      method: 'POST',
      body: JSON.stringify({ note }),
    }),

  updateReportStatus: (
    id: string,
    body: { status: string; resolutionNote?: string | null; expectedRowVersion?: string | null },
  ) =>
    apiRequest<ManagerReportDetailResponse>(`/api/manager/reports/${id}/status`, {
      method: 'PATCH',
      body: JSON.stringify(body),
    }),

  moderateReportTarget: (
    id: string,
    body: { action: 'Hide' | 'Restore'; reason: string; expectedRowVersion?: string | null },
  ) =>
    apiRequest<ManagerReportDetailResponse>(`/api/manager/reports/${id}/moderate-target`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  listSupportTickets: (
    params: {
      pageNumber?: number;
      pageSize?: number;
      status?: string;
      priority?: string;
      assignedToMe?: boolean;
      unassignedOnly?: boolean;
      search?: string;
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<SupportTicketSummaryResponse>>(`/api/manager/support-tickets${toQueryString(params)}`, {
      signal,
    }),

  getSupportTicketDetail: (id: string, signal?: AbortSignal) =>
    apiRequest<SupportTicketDetailResponse>(`/api/manager/support-tickets/${id}`, { signal }),

  assignSupportTicket: (id: string, body: { assignedManagerId: string | null; expectedRowVersion?: string | null }) =>
    apiRequest<SupportTicketDetailResponse>(`/api/manager/support-tickets/${id}/assign`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  replySupportTicket: (id: string, body: ReplySupportTicketRequest) =>
    apiRequest<SupportTicketMessageResponse>(`/api/manager/support-tickets/${id}/messages`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateSupportTicket: (
    id: string,
    body: { status?: string | null; priority?: string | null; expectedRowVersion?: string | null },
  ) =>
    apiRequest<SupportTicketDetailResponse>(`/api/manager/support-tickets/${id}`, {
      method: 'PATCH',
      body: JSON.stringify(body),
    }),

  listFoodCategories: (signal?: AbortSignal) =>
    apiRequest<ManagerFoodCategoryResponse[]>('/api/manager/templates/food-categories', { signal }),

  createFoodCategory: (body: { code: string; name: string; sortOrder: number; isActive: boolean }) =>
    apiRequest<ManagerFoodCategoryResponse>('/api/manager/templates/food-categories', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateFoodCategory: (id: string, body: { code: string; name: string; sortOrder: number; isActive: boolean }) =>
    apiRequest<ManagerFoodCategoryResponse>(`/api/manager/templates/food-categories/${id}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  listMilestones: (signal?: AbortSignal) =>
    apiRequest<ManagerMilestoneTemplateResponse[]>('/api/manager/templates/milestones', { signal }),

  createMilestone: (body: {
    code: string;
    name: string;
    dayNumber?: number | null;
    monthNumber?: number | null;
    isActive: boolean;
  }) =>
    apiRequest<ManagerMilestoneTemplateResponse>('/api/manager/templates/milestones', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateMilestone: (
    id: string,
    body: {
      code: string;
      name: string;
      dayNumber?: number | null;
      monthNumber?: number | null;
      isActive: boolean;
    },
  ) =>
    apiRequest<ManagerMilestoneTemplateResponse>(`/api/manager/templates/milestones/${id}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),
};

// 15. Admin Governance APIs (Phase 3)
export const adminApi = {
  getOverview: (signal?: AbortSignal) =>
    apiRequest<AdminOverviewResponse>('/api/admin/overview', { signal }),

  listUsers: (
    params: {
      pageNumber?: number;
      pageSize?: number;
      search?: string;
      status?: string;
      roleCode?: string;
      hasActiveCouple?: boolean;
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<AdminUserSummaryResponse>>(`/api/admin/users${toQueryString(params)}`, { signal }),

  getUserDetail: (id: string, signal?: AbortSignal) =>
    apiRequest<AdminUserDetailResponse>(`/api/admin/users/${id}`, { signal }),

  lockUser: (id: string, reason: string) =>
    apiRequest<AdminUserDetailResponse>(`/api/admin/users/${id}/lock`, {
      method: 'POST',
      body: JSON.stringify({ reason }),
    }),

  unlockUser: (id: string) =>
    apiRequest<AdminUserDetailResponse>(`/api/admin/users/${id}/unlock`, {
      method: 'POST',
    }),

  forceLogoutUser: (id: string) =>
    apiRequest<{ userId: string; revokedRefreshTokensCount: number }>(`/api/admin/users/${id}/force-logout`, {
      method: 'POST',
    }),

  softDeleteUser: (id: string, reason: string) =>
    apiRequest<AdminUserDetailResponse>(`/api/admin/users/${id}`, {
      method: 'DELETE',
      body: JSON.stringify({ reason }),
    }),

  forceRegenerateAuraId: (id: string) =>
    apiRequest<{ userId: string; oldAuraId: string; newAuraId: string }>(
      `/api/admin/users/${id}/force-regenerate-aura-id`,
      { method: 'POST' },
    ),

  updateUserRoles: (id: string, roleCodes: string[]) =>
    apiRequest<AdminUserDetailResponse>(`/api/admin/users/${id}/roles`, {
      method: 'PUT',
      body: JSON.stringify({ roleCodes }),
    }),

  listDisconnectionRequests: (
    params: { pageNumber?: number; pageSize?: number; status?: string; search?: string } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<AdminDisconnectionRequestItemResponse>>(
      `/api/admin/couple-disconnection-requests${toQueryString(params)}`,
      { signal },
    ),

  decideDisconnectionRequest: (requestId: string, body: { approve: boolean; reason: string }) =>
    apiRequest<CoupleDisconnectionRequestResponse>(
      `/api/admin/couple-disconnection-requests/${requestId}/decision`,
      {
        method: 'POST',
        body: JSON.stringify(body),
      },
    ),

  getRolesMatrix: (signal?: AbortSignal) =>
    apiRequest<AdminRolesMatrixResponse>('/api/admin/roles', { signal }),

  createRole: (body: { code: string; name: string; description?: string | null; permissionCodes: string[] }) =>
    apiRequest<AdminRoleItemResponse>('/api/admin/roles', {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  updateRolePermissions: (
    id: string,
    body: { permissionCodes: string[]; name?: string | null; description?: string | null },
  ) =>
    apiRequest<AdminRoleItemResponse>(`/api/admin/roles/${id}/permissions`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  deleteRole: (id: string) =>
    apiRequest<boolean>(`/api/admin/roles/${id}`, {
      method: 'DELETE',
    }),

  listSettings: (signal?: AbortSignal) =>
    apiRequest<AdminAppSettingResponse[]>('/api/admin/settings', { signal }),

  updateSetting: (key: string, body: { value: string; description?: string | null }) =>
    apiRequest<AdminAppSettingResponse>(`/api/admin/settings/${encodeURIComponent(key)}`, {
      method: 'PUT',
      body: JSON.stringify(body),
    }),

  listAuditLogs: (
    params: {
      pageNumber?: number;
      pageSize?: number;
      actorUserId?: string;
      action?: string;
      entityName?: string;
      entityId?: string;
      correlationId?: string;
      fromUtc?: string;
      toUtc?: string;
      search?: string;
    } = {},
    signal?: AbortSignal,
  ) =>
    apiRequest<PagedResult<AdminAuditLogItemResponse>>(`/api/admin/audit-logs${toQueryString(params)}`, { signal }),

  exportAuditLogs: async (
    params: {
      format: 'csv' | 'json';
      actorUserId?: string;
      action?: string;
      entityName?: string;
      fromUtc?: string;
      toUtc?: string;
      search?: string;
    },
  ): Promise<Blob> => {
    return apiFetchAuthenticatedBlob(
      `/api/admin/audit-logs/export${toQueryString(params)}`,
      sessionManager.getGeneration(),
    );
  },
};
