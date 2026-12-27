export interface ApiErrorItem {
  code: string;
  message: string;
  field?: string | null;
  details?: Record<string, unknown> | null;
}

export interface ApiEnvelope<T> {
  success: boolean;
  message?: string | null;
  data: T | null;
  errors?: ApiErrorItem[];
}

export interface PagedResult<T> {
  items: T[];
  pageNumber: number;
  pageSize: number;
  totalItems: number;
  totalPages: number;
  hasPreviousPage: boolean;
  hasNextPage: boolean;
}

export class ApiRequestError extends Error {
  constructor(
    public readonly code: string,
    message: string,
    public readonly status?: number,
    public readonly field?: string | null,
    public readonly details?: Record<string, unknown> | null,
    public readonly isAmbiguousNetworkOrServer = false,
    public readonly retryAfterSeconds: number | null = null,
  ) {
    super(message);
    this.name = 'ApiRequestError';
  }
}

// Auth & Session
export interface AuthUserDto {
  id: string;
  email: string;
  userName?: string | null;
  displayName?: string | null;
  roles: string[];
}

export interface AuthTokenResponse {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  user: AuthUserDto;
}

export interface CurrentUserResponse {
  id: string;
  email?: string | null;
  userName?: string | null;
  roles: string[];
  permissions: string[];
}

export interface EmailVerificationDispatchResponse {
  email: string;
  verificationCodeExpiresAt: string;
}

export interface LogoutResponse {
  loggedOut: boolean;
}

export interface LogoutAllResponse {
  revokedTokenCount: number;
}

export interface ForgotPasswordRequest {
  email: string;
}

export interface PasswordResetDispatchResponse {
  message: string;
  expiresInMinutes: number;
  resendCooldownSeconds: number;
}

export interface ResetPasswordRequest {
  email: string;
  code: string;
  newPassword: string;
}

export interface PasswordResetResponse {
  message: string;
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface ChangePasswordResponse {
  message: string;
  revokedRefreshTokenCount: number;
}

// Profile & Aura ID
export interface CurrentProfileResponse {
  id: string;
  email: string;
  userName: string;
  displayName: string;
  bio?: string | null;
  birthDate?: string | null; // YYYY-MM-DD
  gender?: number | null;
  avatarFileId?: string | null;
  avatarUrl?: string | null;
  auraId: string;
  status: string;
  activeCoupleId?: string | null;
}

export interface UpdateProfileRequest {
  displayName: string;
  bio?: string | null;
  birthDate?: string | null; // YYYY-MM-DD
  avatarFileId?: string | null;
  gender?: number | null;
}

export interface AuraIdResponse {
  auraId: string;
}

export interface AuraLookupResponse {
  auraId: string;
  displayName: string;
  avatarUrl?: string | null;
}

// Couple Invitations
export type CoupleInvitationBox = 'inbox' | 'sent';
export type CoupleInvitationStatus = 'Pending' | 'Accepted' | 'Rejected' | 'Expired' | 'Cancelled';

export interface CoupleInvitationSummaryResponse {
  id: string;
  senderUserId: string;
  senderDisplayName?: string | null;
  receiverUserId?: string | null;
  receiverAuraId: string;
  receiverDisplayName?: string | null;
  status: CoupleInvitationStatus | string;
  expiresAt: string;
  respondedAt?: string | null;
  createdAt: string;
  message?: string | null;
}

export interface CoupleSummaryResponse {
  coupleId: string;
  displayName?: string | null;
  relationshipStartDate: string; // YYYY-MM-DD
  status: string;
}

// Couple Lifecycle, Disconnection & History
export interface CurrentCoupleMemberResponse {
  userId: string;
  displayName: string;
  avatarUrl?: string | null;
  memberRole: string;
}

export interface CurrentCoupleResponse {
  id: string;
  displayName?: string | null;
  relationshipStartDate: string; // YYYY-MM-DD
  daysTogether: number;
  status: string;
  members: CurrentCoupleMemberResponse[];
}

export interface CoupleHistorySummaryResponse {
  id: string;
  displayName?: string | null;
  relationshipStartDate: string; // YYYY-MM-DD
  endedAt?: string | null;
  daysTogether: number;
  status: string;
  members: CurrentCoupleMemberResponse[];
}

export interface CoupleDetailResponse {
  id: string;
  displayName?: string | null;
  relationshipStartDate: string; // YYYY-MM-DD
  endedAt?: string | null;
  daysTogether: number;
  status: string;
  createdAt: string;
  members: CurrentCoupleMemberResponse[];
}

export type DisconnectionRequestStatus =
  | 'PendingPartnerApproval'
  | 'PartnerApproved'
  | 'PartnerRejected'
  | 'PendingAdminReview'
  | 'AdminApproved'
  | 'AdminRejected'
  | 'Withdrawn'
  | 'Expired';

export interface CoupleDisconnectionRequestResponse {
  id: string;
  coupleId: string;
  requestedByUserId: string;
  requestedByDisplayName: string;
  requestReason: string;
  respondedByUserId?: string | null;
  partnerReason?: string | null;
  adminReviewedByUserId?: string | null;
  adminDecisionReason?: string | null;
  status: DisconnectionRequestStatus | string;
  createdAt: string;
  respondedAt?: string | null;
  adminReviewedAt?: string | null;
  partnerDeadlineAt?: string | null;
  expiresAt?: string | null;
  canWithdraw: boolean;
  canEscalate: boolean;
  rowVersion?: string | null;
}

// Dashboard
export interface DashboardCoupleResponse {
  id: string;
  displayName?: string | null;
  relationshipStartDate: string; // YYYY-MM-DD
  daysTogether: number;
  status: string;
}

export interface DashboardPartnerResponse {
  userId: string;
  displayName: string;
  avatarUrl?: string | null;
  accountStatus?: string | null;
}

export interface DashboardSummariesResponse {
  memoriesCount: number;
  datePlansCount: number;
  foodItemsCount: number;
  activePiggyGoalsCount: number;
}

export interface DashboardMilestoneResponse {
  id: string;
  templateId?: string | null;
  title: string;
  targetDate: string; // YYYY-MM-DD
  daysUntil: number;
}

export interface DashboardHeroSyncRequestResponse {
  id: string;
  proposedByUserId: string;
  proposedByDisplayName: string;
  targetUserId: string;
  fileId: string;
  imageUrl: string;
  status: 'Pending' | 'Accepted' | 'Declined' | 'Superseded' | string;
  createdAt: string;
}

export interface CoupleHeroBackgroundStateResponse {
  heroBackgroundUrl?: string | null;
  pendingHeroSync?: DashboardHeroSyncRequestResponse | null;
}

export interface DashboardResponse {
  hasActiveCouple: boolean;
  couple: DashboardCoupleResponse | null;
  partner: DashboardPartnerResponse | null;
  daysTogether: number;
  summaries: DashboardSummariesResponse;
  upcomingMilestones: DashboardMilestoneResponse[];
  heroBackgroundUrl?: string | null;
  pendingHeroSync?: DashboardHeroSyncRequestResponse | null;
}

// Files
export type FilePurpose =
  | 'Avatar'
  | 'MemoryImage'
  | 'DatePlanCover'
  | 'CoupleHeroBackground'
  | 'SupportAttachment';

export interface UploadedFileDto {
  id: string;
  originalFileName: string;
  contentType: string;
  fileSizeBytes: number;
  createdAt: string;
}

// Memories
export type MemoryType = 'Visited' | 'Wishlist';
export type MemoryVisibility = 'CoupleOnly' | 'Private';

export interface MemoryImageResponse {
  id: string;
  fileId: string;
  contentUrl: string;
  originalFileName: string;
  contentType: string;
  fileSizeBytes: number;
  sortOrder: number;
  caption?: string | null;
}

export interface MemorySummaryResponse {
  id: string;
  coupleId: string;
  title: string;
  locationName?: string | null;
  latitude?: number | null;
  longitude?: number | null;
  memoryDate: string; // YYYY-MM-DD
  type: MemoryType | string;
  note?: string | null;
  isFavorite: boolean;
  visibility: MemoryVisibility | string;
  status: string;
  createdByUserId: string;
  updatedByUserId?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  imageCount: number;
  coverImageUrl?: string | null;
  images: MemoryImageResponse[];
}

export interface MemoryDetailResponse {
  id: string;
  coupleId: string;
  title: string;
  locationName?: string | null;
  latitude?: number | null;
  longitude?: number | null;
  memoryDate: string; // YYYY-MM-DD
  type: MemoryType | string;
  note?: string | null;
  isFavorite: boolean;
  visibility: MemoryVisibility | string;
  status: string;
  createdByUserId: string;
  updatedByUserId?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  images: MemoryImageResponse[];
}

export interface CreateOrUpdateMemoryRequest {
  title: string;
  locationName?: string | null;
  latitude?: number | null;
  longitude?: number | null;
  memoryDate: string; // YYYY-MM-DD
  type: MemoryType;
  note?: string | null;
  visibility: MemoryVisibility;
  fileIds?: string[];
}

export interface MemoryQueryParams {
  pageNumber?: number;
  pageSize?: number;
  search?: string;
  type?: MemoryType;
  isFavorite?: boolean;
  visibility?: MemoryVisibility;
  fromDate?: string;
  toDate?: string;
  coupleId?: string;
  sortBy?: 'memoryDate' | 'createdAt' | 'title' | 'updatedAt';
  sortDirection?: 'asc' | 'desc';
}

// Food Roulette
export interface FoodCategoryResponse {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
}

export interface FoodItemResponse {
  id: string;
  coupleId: string;
  name: string;
  color?: string | null;
  categoryId?: string | null;
  categoryCode?: string | null;
  categoryName?: string | null;
  createdByUserId: string;
  isActive: boolean;
  createdAt: string;
  updatedAt?: string | null;
}

export interface CreateFoodItemRequest {
  name: string;
  color?: string | null;
  categoryId?: string | null;
}

export interface UpdateFoodItemRequest {
  name: string;
  color?: string | null;
  categoryId?: string | null;
  isActive?: boolean | null;
}

export interface SelectedFoodItemSummary {
  id: string;
  name: string;
  color?: string | null;
  categoryId?: string | null;
}

export interface FoodRouletteSpinResultResponse {
  spinId: string;
  coupleId: string;
  selectedFoodItemId: string;
  selectedFoodItemNameSnapshot: string;
  spunByUserId: string;
  spunByDisplayName?: string | null;
  resultAt: string;
  note?: string | null;
  selectedFoodItem: SelectedFoodItemSummary;
}

export interface FoodRouletteSpinOutcome {
  result: FoodRouletteSpinResultResponse;
  isIdempotentReplay: boolean;
}

export interface FoodRouletteSpinHistoryResponse {
  id: string;
  coupleId: string;
  selectedFoodItemId: string;
  selectedFoodItemNameSnapshot: string;
  spunByUserId: string;
  spunByDisplayName?: string | null;
  resultAt: string;
  note?: string | null;
}

// Date Planner
export type DatePlanStatus = 'Draft' | 'Planned' | 'Done' | 'Cancelled' | 'Archived';
export type DiaryVisibility = 'CoupleOnly' | 'Private';

export interface DatePlanActivityResponse {
  id: string;
  datePlanId: string;
  startTime: string; // HH:mm:ss
  endTime?: string | null; // HH:mm:ss
  title: string;
  description?: string | null;
  locationName?: string | null;
  sortOrder: number;
}

export interface DatePlanChecklistItemResponse {
  id: string;
  datePlanId: string;
  title: string;
  isCompleted: boolean;
  completedAt?: string | null;
  sortOrder: number;
  progressPercent: number;
}

export interface DatePlanDiaryNoteResponse {
  id: string;
  datePlanId: string;
  userId: string;
  mood?: string | null;
  content: string;
  visibility: DiaryVisibility | string;
  writtenAt: string;
  updatedAt?: string | null;
}

export interface LinkedPiggyGoalSummary {
  goalId: string;
  currentAmount: number;
  targetAmount: number;
  currencyCode: string;
  status: PiggyBankGoalStatus | string;
}

export interface DatePlanSummaryResponse {
  id: string;
  coupleId: string;
  title: string;
  description?: string | null;
  plannedAt: string; // UTC ISO
  plannedLocalDate: string; // YYYY-MM-DD
  timeZoneId: string;
  locationName?: string | null;
  locations?: string[] | null;
  budgetAmount?: number | null;
  currencyCode?: string | null;
  coverFileId?: string | null;
  coverUrl?: string | null;
  status: DatePlanStatus | string;
  progressPercent: number;
  createdByUserId: string;
  updatedByUserId?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  activityCount: number;
  checklistTotalCount: number;
  checklistCompletedCount: number;
  visibleDiaryNoteCount: number;
  linkedPiggyGoal?: LinkedPiggyGoalSummary | null;
}

export interface DatePlanDetailResponse {
  id: string;
  coupleId: string;
  title: string;
  description?: string | null;
  plannedAt: string; // UTC ISO
  plannedLocalDate: string; // YYYY-MM-DD
  timeZoneId: string;
  locationName?: string | null;
  locations?: string[] | null;
  budgetAmount?: number | null;
  currencyCode?: string | null;
  coverFileId?: string | null;
  coverUrl?: string | null;
  status: DatePlanStatus | string;
  progressPercent: number;
  createdByUserId: string;
  updatedByUserId?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  activities: DatePlanActivityResponse[];
  checklistItems: DatePlanChecklistItemResponse[];
  diaryNotes: DatePlanDiaryNoteResponse[];
  linkedPiggyGoal?: LinkedPiggyGoalSummary | null;
}

export interface CreateDatePlanRequest {
  title: string;
  description?: string | null;
  plannedAt?: string | null;
  locationName?: string | null;
  locations?: string[] | null;
  budgetAmount?: number | null;
  currencyCode?: string | null;
  coverFileId?: string | null;
  status?: 'Draft' | 'Planned';
}

export interface UpdateDatePlanRequest {
  title: string;
  description?: string | null;
  plannedAt?: string | null;
  locationName?: string | null;
  locations?: string[] | null;
  budgetAmount?: number | null;
  currencyCode?: string | null;
  coverFileId?: string | null;
}

export interface DatePlanActivityRequest {
  title: string;
  startTime: string; // HH:mm:ss
  endTime?: string | null; // HH:mm:ss
  description?: string | null;
  locationName?: string | null;
  sortOrder?: number | null;
}

export interface DatePlanDiaryNoteRequest {
  content: string;
  mood?: string | null;
  visibility: DiaryVisibility;
}

// Piggy Bank
export type PiggyBankGoalStatus = 'Active' | 'Completed' | 'Archived';
export type PiggyBankTransactionType = 'Contribution' | 'Withdrawal' | 'Adjustment';
export type PiggyBankAdjustmentDirection = 'Increase' | 'Decrease';

export interface PiggyBankGoalSummaryResponse {
  id: string;
  coupleId: string;
  name: string;
  targetAmount: number;
  currentAmount: number;
  currencyCode: string;
  targetDate?: string | null; // YYYY-MM-DD
  status: PiggyBankGoalStatus | string;
  createdByUserId: string;
  createdAt: string;
  updatedAt?: string | null;
  rowVersion: string;
  datePlanId?: string | null;
  datePlanTitle?: string | null;
  datePlanStatus?: string | null;
  datePlanCancelledAt?: string | null;
}

export interface PiggyBankGoalDetailResponse {
  id: string;
  coupleId: string;
  name: string;
  targetAmount: number;
  currentAmount: number;
  currencyCode: string;
  targetDate?: string | null; // YYYY-MM-DD
  status: PiggyBankGoalStatus | string;
  createdByUserId: string;
  createdAt: string;
  updatedAt?: string | null;
  transactionCount: number;
  isCurrencyLocked: boolean;
  rowVersion: string;
  datePlanId?: string | null;
  datePlanTitle?: string | null;
  datePlanStatus?: string | null;
  datePlanCancelledAt?: string | null;
}

export interface CreatePiggyBankGoalRequest {
  name: string;
  targetAmount: number;
  currencyCode: string;
  targetDate?: string | null;
}

export interface UpdatePiggyBankGoalRequest {
  name: string;
  targetAmount: number;
  currencyCode?: string | null;
  targetDate?: string | null;
  expectedRowVersion: string;
}

export interface CreatePiggyBankTransactionRequest {
  amount: number;
  type: PiggyBankTransactionType;
  adjustmentDirection?: PiggyBankAdjustmentDirection | null;
  note?: string | null;
  expectedRowVersion: string;
}

export interface PiggyBankTransactionResponse {
  id: string;
  goalId: string;
  userId: string;
  userDisplayName?: string | null;
  amount: number;
  type: PiggyBankTransactionType | string;
  adjustmentDirection?: PiggyBankAdjustmentDirection | string | null;
  signedDelta: number;
  note?: string | null;
  transactionDate: string;
  createdAt: string;
}

export interface PiggyBankTransactionResultResponse {
  goalId: string;
  currentAmount: number;
  targetAmount: number;
  currencyCode: string;
  status: PiggyBankGoalStatus | string;
  rowVersion: string;
  transaction: PiggyBankTransactionResponse;
}

export interface PiggyBankTransactionOutcome {
  result: PiggyBankTransactionResultResponse;
  isIdempotentReplay: boolean;
}

// Notifications & Settings
export interface NotificationResponse {
  id: string;
  type: number;
  title: string;
  message: string;
  dataJson?: string | null;
  eventId?: string | null;
  isRead: boolean;
  readAt?: string | null;
  createdAt: string;
}

export interface MarkAllNotificationsReadResponse {
  updatedCount: number;
}

export interface NotificationSettingsResponse {
  enableCoupleInvitations: boolean;
  enableCoupleDisconnection: boolean;
  enableAnniversaryReminder: boolean;
  enableDatePlanReminder: boolean;
  enablePiggyBankReminder: boolean;
  reminderTime?: string | null; // HH:mm:ss
  updatedAt?: string | null;
}

export interface UpdateNotificationSettingsRequest {
  enableCoupleInvitations: boolean;
  enableCoupleDisconnection: boolean;
  enableAnniversaryReminder: boolean;
  enableDatePlanReminder: boolean;
  enablePiggyBankReminder: boolean;
  reminderTime?: string | null; // HH:mm:ss
}

// ============================================================
// Phase 3: Reports, Support Tickets, Manager & Admin Consoles
// ============================================================

export type ReportTargetType = 'Memory' | 'Diary' | 'User' | 'Other';
export type ReportStatus = 'Pending' | 'Reviewing' | 'Resolved' | 'Rejected';
export type SupportTicketStatus = 'Open' | 'InProgress' | 'Resolved' | 'Closed';
export type SupportTicketPriority = 'Low' | 'Normal' | 'High';

export interface CreateReportRequest {
  targetType: ReportTargetType;
  targetId: string;
  reasonCode: string;
  description?: string | null;
}

export interface UserReportSummaryResponse {
  id: string;
  targetType: ReportTargetType | string;
  targetId: string;
  reasonCode: string;
  description?: string | null;
  status: ReportStatus | string;
  resolutionNote?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  resolvedAt?: string | null;
}

export interface UserReportDetailResponse extends UserReportSummaryResponse {
  targetSummary?: string | null;
}

export interface ManagerReportSummaryResponse {
  id: string;
  reporterUserId: string;
  reporterDisplayName: string;
  reporterEmail: string;
  targetType: ReportTargetType | string;
  targetId: string;
  targetSummary?: string | null;
  reasonCode: string;
  description?: string | null;
  status: ReportStatus | string;
  assignedManagerId?: string | null;
  assignedManagerName?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  resolvedAt?: string | null;
  rowVersion: string;
}

export interface ReportEvidenceAttachmentResponse {
  fileId: string;
  contentUrl: string;
  caption?: string | null;
}

export interface ReportEvidenceResponse {
  targetType: ReportTargetType | string;
  targetId: string;
  title?: string | null;
  body?: string | null;
  moderationStatus?: string | null;
  targetIsDeleted: boolean;
  authorUserId?: string | null;
  authorDisplayName?: string | null;
  coupleId?: string | null;
  contentCreatedAt?: string | null;
  images: ReportEvidenceAttachmentResponse[];
}

export interface ReportNoteResponse {
  id: string;
  managerUserId: string;
  managerDisplayName: string;
  note: string;
  createdAt: string;
}

export interface ManagerReportDetailResponse {
  id: string;
  reporterUserId: string;
  reporterDisplayName: string;
  reporterEmail: string;
  targetType: ReportTargetType | string;
  targetId: string;
  reasonCode: string;
  description?: string | null;
  status: ReportStatus | string;
  assignedManagerId?: string | null;
  assignedManagerName?: string | null;
  resolutionNote?: string | null;
  resolvedByUserId?: string | null;
  resolvedByName?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  resolvedAt?: string | null;
  rowVersion: string;
  evidence: ReportEvidenceResponse;
  notes: ReportNoteResponse[];
}

export interface CreateSupportTicketRequest {
  subject: string;
  message: string;
  priority?: SupportTicketPriority;
  attachmentFileId?: string | null;
}

export interface ReplySupportTicketRequest {
  message: string;
  attachmentFileId?: string | null;
}

export interface SupportTicketMessageResponse {
  id: string;
  ticketId: string;
  senderUserId: string;
  senderDisplayName: string;
  isStaff: boolean;
  message: string;
  attachmentFileId?: string | null;
  attachmentUrl?: string | null;
  createdAt: string;
}

export interface SupportTicketSummaryResponse {
  id: string;
  userId: string;
  userDisplayName: string;
  userEmail: string;
  subject: string;
  status: SupportTicketStatus | string;
  priority: SupportTicketPriority | string;
  assignedManagerId?: string | null;
  assignedManagerName?: string | null;
  messageCount: number;
  lastRepliedAt?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  resolvedAt?: string | null;
  closedAt?: string | null;
  rowVersion: string;
}

export interface SupportTicketDetailResponse {
  id: string;
  userId: string;
  userDisplayName: string;
  userEmail: string;
  subject: string;
  status: SupportTicketStatus | string;
  priority: SupportTicketPriority | string;
  assignedManagerId?: string | null;
  assignedManagerName?: string | null;
  lastRepliedAt?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  resolvedAt?: string | null;
  closedAt?: string | null;
  rowVersion: string;
  messages: SupportTicketMessageResponse[];
}

export interface ManagerDashboardResponse {
  pendingReportsCount: number;
  reviewingReportsCount: number;
  unassignedReportsCount: number;
  openTicketsCount: number;
  inProgressTicketsCount: number;
  unassignedTicketsCount: number;
  highPriorityOpenTicketsCount: number;
  activeFoodCategoriesCount: number;
  activeMilestoneTemplatesCount: number;
  urgentReports: ManagerReportSummaryResponse[];
  urgentTickets: SupportTicketSummaryResponse[];
}

export interface ManagerFoodCategoryResponse {
  id: string;
  code: string;
  name: string;
  isActive: boolean;
  sortOrder: number;
  referencedFoodItemCount: number;
  createdAt: string;
  updatedAt?: string | null;
}

export interface ManagerMilestoneTemplateResponse {
  id: string;
  code: string;
  name: string;
  dayNumber?: number | null;
  monthNumber?: number | null;
  isActive: boolean;
  referencedCoupleMilestoneCount: number;
  createdAt: string;
}

export interface AdminOverviewResponse {
  totalUsersCount: number;
  activeUsersCount: number;
  lockedUsersCount: number;
  deletedUsersCount: number;
  activeCouplesCount: number;
  pendingAdminDisconnectionsCount: number;
  openReportsCount: number;
  openSupportTicketsCount: number;
  rolesCount: number;
  auditLogsLast24HoursCount: number;
}

export interface AdminUserSummaryResponse {
  id: string;
  email: string;
  userName: string;
  displayName: string;
  auraId: string;
  status: 'Active' | 'Locked' | 'Deleted' | string;
  emailConfirmed: boolean;
  roles: string[];
  hasActiveCouple: boolean;
  activeCoupleId?: string | null;
  lastLoginAt?: string | null;
  createdAt: string;
}

export interface AdminUserDetailResponse {
  id: string;
  email: string;
  userName: string;
  displayName: string;
  bio?: string | null;
  phoneNumber?: string | null;
  auraId: string;
  status: 'Active' | 'Locked' | 'Deleted' | string;
  emailConfirmed: boolean;
  lockReason?: string | null;
  lockedAt?: string | null;
  lockedByUserId?: string | null;
  lockedByName?: string | null;
  roles: string[];
  permissions: string[];
  activeRefreshTokenCount: number;
  hasActiveCouple: boolean;
  activeCoupleId?: string | null;
  activeCoupleDisplayName?: string | null;
  partnerUserId?: string | null;
  partnerDisplayName?: string | null;
  partnerEmail?: string | null;
  reportsFiledCount: number;
  supportTicketsCount: number;
  lastLoginAt?: string | null;
  createdAt: string;
  updatedAt?: string | null;
  deletedAt?: string | null;
}

export interface AdminDisconnectionRequestItemResponse {
  id: string;
  coupleId: string;
  coupleDisplayName?: string | null;
  requestedByUserId: string;
  requestedByDisplayName: string;
  requestedByEmail: string;
  requestReason: string;
  partnerUserId?: string | null;
  partnerDisplayName?: string | null;
  partnerEmail?: string | null;
  respondedByUserId?: string | null;
  partnerReason?: string | null;
  adminReviewedByUserId?: string | null;
  adminReviewedByName?: string | null;
  adminDecisionReason?: string | null;
  status: string;
  createdAt: string;
  respondedAt?: string | null;
  adminReviewedAt?: string | null;
  partnerDeadlineAt?: string | null;
  expiresAt?: string | null;
}

export interface PermissionCatalogItemResponse {
  id: string;
  code: string;
  name: string;
  groupName: string;
  description?: string | null;
}

export interface AdminRoleItemResponse {
  id: string;
  code: string;
  name: string;
  description?: string | null;
  isSystemRole: boolean;
  assignedUserCount: number;
  permissionCodes: string[];
  createdAt: string;
  updatedAt?: string | null;
}

export interface AdminRolesMatrixResponse {
  roles: AdminRoleItemResponse[];
  permissions: PermissionCatalogItemResponse[];
}

export interface AdminAppSettingResponse {
  id: string;
  key: string;
  value: string;
  valueType: string;
  groupName: string;
  description?: string | null;
  isSensitive: boolean;
  updatedAt?: string | null;
  updatedByUserId?: string | null;
  updatedByName?: string | null;
}

export interface AdminAuditLogItemResponse {
  id: string;
  actorUserId?: string | null;
  actorDisplayName?: string | null;
  actorEmail?: string | null;
  action: string;
  entityName: string;
  entityId?: string | null;
  oldValueJson?: string | null;
  newValueJson?: string | null;
  eventId?: string | null;
  correlationId?: string | null;
  requestPath?: string | null;
  httpMethod?: string | null;
  ipAddress?: string | null;
  userAgent?: string | null;
  createdAt: string;
}
