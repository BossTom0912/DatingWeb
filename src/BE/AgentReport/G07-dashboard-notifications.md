# Báo cáo hoàn thành — G07 Dashboard và Notification API

- **TASK-ID:** `G07`
- **Vai trò:** Dashboard / Notification Backend Engineer
- **Nhánh hiện tại:** `g07-dashboard-notifications-tom` (tách từ `g06-piggy-bank-tom` @ `e0ec374`, sau khi commit G06 Piggy Bank theo xác nhận của user)
- **Trạng thái:** `READY FOR REVIEW` *(Unit tests & Build PASS; SQL Server Integration Tests `NOT RUN / BLOCKED` do chưa có `TEST_SQL_CONNECTION_STRING` trong shell hiện tại — đã xác nhận phương án này với user)*

---

## 1. Phạm vi triển khai (Files Added / Modified)

### 1.1 Shared UTC DaysTogether Calculator (G02 ↔ G07)
- Thêm [DaysTogetherCalculator.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/Couples/DaysTogetherCalculator.cs): interface `IDaysTogetherCalculator` và cài đặt chuẩn UTC `DaysTogetherCalculator` (`Math.Max(1, referenceDateUtc.DayNumber - relationshipStartDate.DayNumber + 1)`).
- Đăng ký `IDaysTogetherCalculator` dạng Singleton trong [DependencyInjection.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/DependencyInjection.cs).
- Cập nhật [CoupleService.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Couples/CoupleService.cs) (`GetCurrentAsync`, `GetHistoryAsync`, `GetByIdAsync`) để gọi dùng chung `DaysTogetherCalculator.Calculate(...)`, bảo đảm `GET /api/dashboard` và `GET /api/couples/current` dùng cùng một phép tính UTC.

### 1.2 Dashboard API (D08)
- Options & Interface:
  - [DashboardOptions.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/Dashboard/DashboardOptions.cs) (`UpcomingMilestoneWindowDays = 90`, `MaxUpcomingMilestones = 5`)
  - [IDashboardService.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/Dashboard/IDashboardService.cs)
- DTO Contracts: [DashboardContracts.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Contracts/Dashboard/DashboardContracts.cs) (`DashboardResponse`, `DashboardCoupleResponse`, `DashboardPartnerResponse`, `DashboardSummariesResponse`, `DashboardMilestoneResponse`)
- Service & Controller:
  - [DashboardService.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Dashboard/DashboardService.cs)
  - [DashboardController.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/Controllers/DashboardController.cs) (`GET /api/dashboard`)
- Domain entity helper (chỉ C# factory/method phục vụ test & nghiệp vụ milestone, không đổi SQL schema):
  - [CoupleMilestone.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Domain/Entities/CoupleMilestone.cs) (`CoupleMilestone.Create`, `CoupleMilestone.MarkCompleted`)

### 1.3 Notification & Settings APIs (D09)
- ErrorCodes: [ErrorCodes.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/Common/ErrorCodes.cs) bổ sung `NOTIFICATION_NOT_FOUND` (`404`) và `NOTIFICATION_NOT_OWNER` (`403`) theo `docs/error-code-standard-v1.md` §14.
- Interface & DTOs:
  - [INotificationService.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/Notifications/INotificationService.cs)
  - [NotificationContracts.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Contracts/Notifications/NotificationContracts.cs) (`NotificationQuery`, `NotificationResponse`, `MarkAllNotificationsReadResponse`, `NotificationSettingsResponse`, `UpdateNotificationSettingsRequest`)
- Service & Controllers:
  - [NotificationService.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Notifications/NotificationService.cs)
  - [NotificationsController.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/Controllers/NotificationsController.cs) (`GET /api/notifications`, `POST /api/notifications/{id:guid}/read`, `POST /api/notifications/read-all`)
  - [MeController.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/Controllers/MeController.cs) (`GET /api/me/notification-settings`, `PUT /api/me/notification-settings`)
- DI & Config:
  - [DependencyInjection.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/DependencyInjection.cs) (đăng ký `DashboardOptions` kèm `ValidateOnStart`, `IDashboardService`, `INotificationService`)
  - [appsettings.json](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/appsettings.json) & [appsettings.Development.json](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/appsettings.Development.json)

### 1.4 Tests
- Unit Tests: [DashboardAndNotificationUnitTests.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.UnitTests/DashboardAndNotificationUnitTests.cs) (10 unit tests)
- Integration Tests: [QA20_21_DashboardAndNotificationIntegrationTests.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/QA20_21_DashboardAndNotificationIntegrationTests.cs) (`QA20_QA10`, `QA21`, `QA11`)

---

## 2. Query, Business Logic & Permission Expectations

### 2.1 Ma trận Endpoint, Quyền hạn và Mã lỗi

| Endpoint | Authorize Policy | Input / Query | Hành vi & Lỗi trả về |
|---|---|---|---|
| `GET /api/dashboard` | `[Authorize]` *(Delivery Contract §5.1)* | Không | `401` nếu thiếu/sai JWT; `404 USER_NOT_FOUND` nếu user đã bị xóa mềm; `200` với D08 empty payload (`hasActiveCouple=false`, `couple=null`, `partner=null`, `daysTogether=0`, summaries=`0`, `upcomingMilestones=[]`) nếu chưa ghép đôi/đã disconnect; ngược lại trả active couple, partner profile/avatar URL, `daysTogether` chuẩn UTC, summaries cô lập đúng visibility/status/activeCouple và tối đa 5 upcoming milestones trong 90 ngày. *(Giữ nguyên `GET /api/couples/current` trả `404 COUPLE_NOT_FOUND` khi chưa ghép đôi).* |
| `GET /api/notifications` | `[Authorize(Policy = AuthPolicies.CanReadOwnNotifications)]` | `pageNumber`, `pageSize`, `isRead` (`bool?`) | `401` nếu chưa auth; `403 AUTH_PERMISSION_REQUIRED` nếu thiếu quyền; `400 VALIDATION_OUT_OF_RANGE` nếu `pageNumber < 1` hoặc `pageSize` ngoài `[1, 100]` (`PagingOptions`); chỉ lọc `UserId == currentUserId`, sort `CreatedAt DESC, Id DESC`, trả `PagedResult<NotificationResponse>` dùng `totalItems`. |
| `POST /api/notifications/{id}/read` | `[Authorize(Policy = AuthPolicies.CanReadOwnNotifications)]` | Route `id:guid` | `404 NOTIFICATION_NOT_FOUND` nếu không tồn tại; `403 NOTIFICATION_NOT_OWNER` nếu thuộc user khác; cập nhật atomic `Where(Id == id && UserId == userId && ReadAt == null)` trên SQL Server rồi đọc lại bản ghi nên gọi lặp/đua song song luôn giữ nguyên `ReadAt` đầu tiên. |
| `POST /api/notifications/read-all` | `[Authorize(Policy = AuthPolicies.CanReadOwnNotifications)]` | Không | Cập nhật atomic `ReadAt = snapshotNow` cho `UserId == userId && ReadAt == null && CreatedAt <= snapshotNow`; không ghi đè `ReadAt` cũ và không đánh dấu notification phát sinh sau `snapshotNow`; trả `{ updatedCount }`. |
| `GET /api/me/notification-settings` | `[Authorize(Policy = AuthPolicies.CanManageOwnProfile)]` *(class-level `MeController`)* | Không | `401` / `403 AUTH_PERMISSION_REQUIRED` / `404 USER_NOT_FOUND`; nếu user chưa có row trong `app.NotificationSettings` (ví dụ account seed trực tiếp), trả mặc định 5 cờ `true`, `reminderTime: null`, `updatedAt: null` mà không tự tạo bản ghi rác trên GET. |
| `PUT /api/me/notification-settings` | `[Authorize(Policy = AuthPolicies.CanManageOwnProfile)]` *(class-level `MeController`)* | `UpdateNotificationSettingsRequest` (5 cờ `bool?` bắt buộc + `TimeOnly? ReminderTime`) | Validate đủ 5 cờ boolean trong envelope `ApiResponse` (`400 VALIDATION_REQUIRED` nếu thiếu); upsert an toàn với `DbUpdateException` conflict retry (`UX_NotificationSettings_UserId`), ghi `AuditLog` (`NotificationSettings.Updated`); chỉ ảnh hưởng tới các sự kiện phát sinh sau thời điểm cập nhật. |

### 2.2 Quy tắc lọc Dashboard Summary & Milestone
- **Memories (`memoriesCount`):** `CoupleId == activeCouple.Id && !IsDeleted && Status == MemoryStatus.Active && (Visibility == CoupleOnly || (Visibility == Private && CreatedByUserId == userId))`. Không lộ `Private` của đối phương hay couple cũ.
- **Date Plans (`datePlansCount`):** `CoupleId == activeCouple.Id && !IsDeleted && Status != DatePlanStatus.Archived`.
- **Food Items (`foodItemsCount`):** `CoupleId == activeCouple.Id && !IsDeleted && IsActive`.
- **Piggy Goals (`activePiggyGoalsCount`):** `CoupleId == activeCouple.Id && !IsDeleted && Status == PiggyBankGoalStatus.Active`.
- **Upcoming Milestones (`upcomingMilestones`):** `CoupleId == activeCouple.Id && CompletedAt == null && TargetDate >= utcToday && TargetDate <= utcToday.AddDays(UpcomingMilestoneWindowDays)`, sắp xếp `TargetDate ASC, Id ASC`, giới hạn `MaxUpcomingMilestones` (5). Không seed milestone giả khi couple rỗng.

---

## 3. Configuration & Schema Expectations

### 3.1 Cấu hình `appsettings.json` / `appsettings.Development.json`
```json
"Dashboard": {
  "UpcomingMilestoneWindowDays": 90,
  "MaxUpcomingMilestones": 5
}
```
- `DashboardOptions` được bind và kiểm tra `.ValidateOnStart()` yêu cầu `UpcomingMilestoneWindowDays > 0` và `MaxUpcomingMilestones > 0`.
- `PagingOptions` tiếp tục dùng cấu hình mặc định (`DefaultPageNumber = 1`, `DefaultPageSize = 20`, `MaxPageSize = 100`).

### 3.2 Schema Database
- **Không tạo migration SQL mới:** G07 sử dụng trực tiếp schema từ `DB_DATINGWEB_V1.sql` và Migration 01 (`2026-11-20-01-g01-core-idempotency-audit-settings.sql`): `app.CoupleMilestones`, `app.Notifications` (cùng `EventId` và `UX_Notifications_Event_Recipient`), `app.NotificationSettings` (cùng `EnableCoupleInvitations`, `EnableCoupleDisconnection`, `UX_NotificationSettings_UserId`).
- **Không** triển khai email/push provider mới, reminder scheduler, Report/Support hay Manager dashboard (thuộc Phase 3).

---

## 4. Đối chiếu Event Emission G02 với Notification Catalog (§6.1 Delivery Contract)

Đã đối chiếu trực tiếp toàn bộ 11 sự kiện trong `docs/implementation/delivery-contract-phase12.md` §6.1 với mã nguồn G02 (`CoupleInvitationService.cs`, `CoupleService.cs`, `CoupleDisconnectionExpiryProcessor.cs`, `NotificationWriter.cs`):

| # | Catalog Event (§6.1) | Người nhận & Setting kỳ vọng | Vị trí phát sinh trong G02 | EventId đồng bộ Audit | Kết luận đối chiếu |
|---|---|---|---|---|---|
| 1 | `Invitation.Sent` | Receiver (`EnableCoupleInvitations`) | `CoupleInvitationService.cs:169` | Có | Khớp |
| 2 | `Invitation.Cancelled` | Receiver (`EnableCoupleInvitations`) | `CoupleInvitationService.cs:870` & `CoupleService.cs:1018` | Có | Khớp |
| 3 | `Invitation.Accepted` | Sender (`EnableCoupleInvitations`) | `CoupleInvitationService.cs:421` | Có | Khớp |
| 4 | `Invitation.Rejected` | Sender (`EnableCoupleInvitations`) | `CoupleInvitationService.cs:555` | Có | Khớp |
| 5 | `Invitation.Expired` | Sender & Receiver (`EnableCoupleInvitations`) | `CoupleInvitationService.cs:834` | Có | Khớp *(xem Finding #2)* |
| 6 | `Disconnect.Requested` | Partner của requester (`EnableCoupleDisconnection`) | `CoupleService.cs:411` | Có | Khớp |
| 7 | `Disconnect.Escalated` | Partner của requester (`EnableCoupleDisconnection`) | `CoupleService.cs:674` | Có | Khớp |
| 8 | `Disconnect.Withdrawn` | Partner của requester (`EnableCoupleDisconnection`) | `CoupleService.cs:806` | Có | Khớp |
| 9 | `Disconnect.PartnerResponded` | Requester (`EnableCoupleDisconnection`) | `CoupleService.cs:558` | Có | Khớp |
| 10 | `Disconnect.AdminDecided` | Cả hai thành viên (`EnableCoupleDisconnection`) | `CoupleService.cs:934` | Có | Khớp |
| 11 | `Disconnect.Expired` | Cả hai thành viên (`EnableCoupleDisconnection`) | `CoupleService.cs:1063` & `CoupleDisconnectionExpiryProcessor.cs:108` | Có | Khớp |

### Findings ghi nhận (Không nhân đôi event hay sửa G02 ngoài scope)
1. **Hardcoded literals & magic `Type` (Owner: G02 / G09 cleanup nếu chuẩn hóa):** G02 truyền literal `"Invitation.Sent"`, `"Disconnect.Requested"`, ... và `byte Type = 1` trực tiếp thay vì tham chiếu `NotificationEventNames.*` và một `NotificationType` enum tường minh. Hiện tại giá trị khớp `NotificationWriter.cs` nên hành vi opt-out hoạt động đúng.
2. **Lazy expiry cho `Invitation.Expired` (Owner: G02 / G09 / Phase 3):** Khác với `Disconnect.Expired` (có thêm `CoupleDisconnectionExpiryWorker` chạy định kỳ 5 phút), `Invitation.Expired` hiện chỉ được kích hoạt lười (lazy expiry) khi có lời gọi vào `CoupleInvitationService` sau mốc `ExpiresAt`. Nếu cần đẩy notification hết hạn lời mời theo thời gian thực không phụ thuộc request, cần bổ sung background sweep ở Phase 3 / G09.
3. **Constructor optional param (Owner: G02):** `CoupleInvitationService` khai báo `INotificationWriter? notificationWriter = null`, nhưng runtime DI đã đăng ký đầy đủ `INotificationWriter` nên không bị mất event trong API thực tế.

---

## 5. Kết quả Kiểm thử và Evidence

| Hạng mục | Lệnh chạy | Kết quả | Evidence |
|---|---|---|---|
| Build toàn solution | `dotnet build DatingWeb.sln --no-restore --nologo` | **PASS** (`0 Warning(s), 0 Error(s)`) | [build-g07.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G07/build-g07.txt) |
| Full Unit Tests | `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo --verbosity normal` | **PASS** (`Total: 179, Passed: 179, Failed: 0, Skipped: 0`, gồm 10 unit tests mới của G07) | [unit-test-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G07/unit-test-results.txt) |
| Integration Test Discovery | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo --filter "FullyQualifiedName~QA20_21_DashboardAndNotificationIntegrationTests" --list-tests` | **PASS** (discover đủ 3 test `QA20_QA10`, `QA21`, `QA11`) | [integration-test-discovery.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G07/integration-test-discovery.txt) |
| Whitespace / Diff Hygiene | `git diff --check` | **PASS** (`exit code 0`) | [git-diff-check.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G07/git-diff-check.txt) |
| SQL Server Integration Tests (`QA-20`, `QA-21`, `QA-10`, `QA-11`) | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo --filter "FullyQualifiedName~QA20_21_DashboardAndNotificationIntegrationTests"` | **NOT RUN / BLOCKED** (`TEST_SQL_CONNECTION_STRING` chưa đặt & không có Docker trong môi trường hiện tại) | — |

### Hướng dẫn chạy lại SQL Server Integration Tests cho Reviewer / QA
```powershell
$env:TEST_SQL_CONNECTION_STRING = "Server=<HOST>;Database=master;User Id=<USER>;Password=<PASSWORD>;TrustServerCertificate=True;Encrypt=False"
dotnet test tests\DatingWeb.IntegrationTests\DatingWeb.IntegrationTests.csproj --filter "FullyQualifiedName~QA20_21_DashboardAndNotificationIntegrationTests" --nologo --verbosity normal
dotnet test tests\DatingWeb.IntegrationTests\DatingWeb.IntegrationTests.csproj --nologo --verbosity normal
```
