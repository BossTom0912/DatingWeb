# DatingWeb — Kế Hoạch Sửa Lỗi Ưu Tiên (v1.0.1) & Lộ Trình Phase Tiếp Theo — AGENT BE / DEVOPS

> **TRẠNG THÁI**: **ĐỢT 1 & ĐỢT 2 ĐÃ HOÀN TẤT 100% & MERGE VÀO `main` (`ea59e4c` -> `83ac564`)**.  
> **Kế hoạch hoạt động hiện tại (Đợt 3 Release Gate v1.0.1 & Đợt 4 Phase 4 / v2.0)**: Chuyển sang [BE_Action_Plan_Release_Gate_v1.0.1_and_Phase4.md](./BE_Action_Plan_Release_Gate_v1.0.1_and_Phase4.md).

> **Dành riêng cho**: **Agent BE / DevOps**  
> **Ngày lập**: 2027-01-01 (`Asia/Ho_Chi_Minh`)  
> **Baseline**: Nhánh `main` @ commit `9f13849` (sau Whole-Project `/code-reviewer` Audit)  
> **Nguyên tắc thực thi**: Làm đúng thứ tự **từ trên xuống dưới** (ưu tiên sửa hết lỗi trước, **tuyệt đối không nhảy sang Đợt 4 / v2.0** khi Đợt 1 & Đợt 2 chưa được Reviewer xác nhận `ĐẠT`). Sau mỗi đợt, **bắt buộc tạo file báo cáo `.md`** theo mẫu ở [Mục 4](#4-quy-chuẩn-tạo-report-md-bắt-buộc-sau-mỗi-đợt) và dừng ở trạng thái `READY FOR REVIEW` (**KHÔNG tự `git commit` / `git push`**).

---

## 1. Ranh Giới Sở Hữu File (Bắt Buộc Tuân Thủ)

- **Được phép sửa / tạo mới**:
  - `src/BE/**` (bao gồm `src/`, `tests/`, `docs/DB/`, `docs/`, `Dockerfile`, `.dockerignore`, `README.md`)
  - `docker-compose.yml`, `.env.example`, `.github/workflows/ci.yml`, `.gitignore`
  - `src/FE/aura-of-intimacy/nginx.conf`, `src/FE/aura-of-intimacy/Dockerfile`, `src/FE/aura-of-intimacy/.dockerignore` *(chỉ cấu hình hạ tầng container/proxy)*
  - `docs/*.docx`, `README.md` (chỉ ở Đợt 3 khi được giao đồng bộ tài liệu)
  - Báo cáo bàn giao tại `src/BE/AgentReport/*.md`
- **CẤM đụng chạm**:
  - `src/FE/aura-of-intimacy/src/**`
  - `src/FE/aura-of-intimacy/e2e/**`
  - `src/FE/aura-of-intimacy/package.json`, `package-lock.json`, `tsconfig.json`, `vite.config.ts`
  - `../new ux ui/**`
- **Quy tắc đồng bộ hợp đồng (Contract Handoff cho Agent FE)**:
  - Không phá vỡ các DTO / endpoint / `ErrorCode` đang hoạt động của FE (`C1`–`C3` Playwright E2E 11/11).
  - Nếu có thêm `ErrorCode` mới (ví dụ tách lỗi concurrency theo aggregate hoặc rate-limit mới cho `POST /api/couple-invitations`), bắt buộc liệt kê rõ tên mã lỗi + HTTP status + payload mẫu trong mục **Contract Handoff** của file report `.md`.

---

## 2. Thứ Tự Công Việc Từ Trên Xuống Dưới

### ĐỢT 1 — P0 HOTFIX CHẶN PHÁT HÀNH v1.0.1 (Làm đầu tiên — 1 CRITICAL + 2 HIGH)

#### [BE-P0-01] [CRITICAL] Sửa crash EF Core 500 khi cập nhật `UserRoles` & `RolePermissions` có phần tử trùng
- **File & dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Admin/AdminService.cs:697-734` (`UpdateUserRolesAsync`)
  - `src/BE/src/DatingWeb.Infrastructure/Admin/AdminService.cs:1103-1127` (`UpdateRolePermissionsAsync`)
  - Khóa kép tham chiếu: `src/BE/src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs:148, 181`
- **Root Cause**: Load entity bảng nối đang tracked (`UserRoles` / `RolePermissions`), gọi `RemoveRange(current...)` (vẫn giữ composite key `(UserId, RoleId)` / `(RoleId, PermissionId)` trong `ChangeTracker` ở trạng thái `Deleted`), rồi ngay lập tức gọi `.Add(UserRole.Create(...))` / `.Add(RolePermission.Create(...))` cho **toàn bộ** tập đích trong cùng `DbContext` → EF Core ném ngay `InvalidOperationException` (HTTP 500) hễ có bất kỳ role/permission nào trùng giữa tập cũ và tập mới (xảy ra 100% khi nâng `["USER"]` → `["USER", "MANAGER"]` hoặc sửa quyền của `ADMIN`).
- **Yêu cầu sửa**:
  1. Đổi cả 2 hàm sang thuật toán **set-diff**: chỉ xóa phần tử có trong `current` nhưng không có trong `target`, và chỉ `.Add(...)` phần tử có trong `target` nhưng chưa có trong `current`.
  2. Bổ sung Integration Tests happy-path trong `src/BE/tests/DatingWeb.IntegrationTests/QA25_Phase3ManagerAdminIntegrationTests.cs`:
     - `PUT /api/admin/users/{id}/roles` với phần tử trùng (`["USER"]` → `["USER", "MANAGER"]` → `["USER"]`).
     - `PUT /api/admin/roles/{id}/permissions` trên role `ADMIN` & `MANAGER` có giữ nguyên quyền cũ + thêm/bớt quyền mới.
- **DoD**: `UpdateUserRolesAsync` và `UpdateRolePermissionsAsync` chạy sạch với mọi trường hợp giao tập hợp; tối thiểu 2 integration tests mới PASS 100%.

#### [BE-P0-02] [HIGH] Sửa lỗi bỏ qua hoàn toàn validation `'Int32'` trong `AdminService.TryValidateSettingValue`
- **File & dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Admin/AdminService.cs:24-35, 1712-1752`
  - Seed thực tế: `src/BE/docs/DB/DB_DATINGWEB_V1.sql:828-842`, `src/BE/docs/DB/migrations/2026-12-06-10-phase3-manager-admin-ops.sql:374-401`
- **Root Cause**: Mọi setting số nguyên seed trong DB có `ValueType = 'Int32'`, nhưng `AdminService.cs:1713` chỉ check `normalizedType is "int" or "integer"`, khiến mọi setting `'Int32'` rơi thẳng xuống `return true;` (`:1751`). Admin lưu `"abc"` hoặc `"-5"` vào `Invitation.ExpiryDays` sẽ làm hỏng runtime (`409`).
- **Yêu cầu sửa**:
  1. Cập nhật nhánh integer thành `normalizedType is "int" or "int32" or "integer"`.
  2. Whitelist rõ ràng kiểu được chấp nhận (`"string"`, `"json"` nếu cần) và **từ chối (`return false`)** các `ValueType` lạ thay vì `return true`.
  3. Viết unit/integration test âm tính cho `Invitation.ExpiryDays`, `File.MaxUploadSizeMb` với `"abc"`, `"-5"`, `"999999"` → phải trả `400 ValidationError`.
- **DoD**: 100% setting `'Int32'` áp dụng đúng `int.TryParse` & `IntSettingRanges`.

#### [BE-P0-03] [HIGH] Nối thống nhất `IAppSettingReader` cho `CoupleService`, `PiggyBankService`, `DatePlanService` & `CoupleInvitationService`
- **File & dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Couples/CoupleService.cs:19-49, 374, 407-408, 686, 956, 1135, 1211`
  - `src/BE/src/DatingWeb.Infrastructure/Couples/CoupleDisconnectionExpiryProcessor.cs:107`
  - `src/BE/src/DatingWeb.Infrastructure/PiggyBank/PiggyBankService.cs:428, 921-926`
  - `src/BE/src/DatingWeb.Infrastructure/DatePlans/DatePlanService.cs:487`
  - `src/BE/src/DatingWeb.Infrastructure/CoupleInvitations/CoupleInvitationService.cs:18, 898-907`
- **Root Cause**:
  1. `CoupleService` không inject `IAppSettingReader` → bỏ qua 3 setting `CoupleDisconnection.*`, còn hardcode `"after 7 days"` (trong khi Migration 10 seed `14` ngày).
  2. `PiggyBankService.CreateTransactionAsync:921-926` dùng phép `||` (`_options.AllowOverTargetContribution || await _appSettingReader...`) khiến DB `false` không đè được `true`; `UpdateGoalAsync` & `DatePlanService.UpdateAsync` chỉ đọc `_options`.
  3. `PiggyBank.AllowCompletedGoalTransaction` đã seed ở Migration 10 nhưng không dùng ở đâu.
  4. `CoupleInvitationService` hardcode `"Invitation.ExpiryDays"` và query thẳng `_dbContext.AppSettings` bỏ qua cache `IAppSettingReader`.
- **Yêu cầu sửa**:
  1. Đọc tất cả runtime settings qua `IAppSettingReader` (fallback `IOptions<T>` chỉ khi key thiếu/không parse được trong DB).
  2. Xóa chuỗi hardcode `"after 7 days"`, dùng đúng số ngày đọc từ setting.
  3. Khai báo & nối `PiggyBank.AllowCompletedGoalTransaction` vào `AppSettingKeys` và `PiggyBankService` / `DatePlanService`.
  4. Đưa `CoupleInvitationService` về dùng `IAppSettingReader` + hằng số `AppSettingKeys`.
- **DoD**: Đổi setting qua Admin API phản ánh ngay vào hành vi runtime (có test kiểm chứng).

---

### ĐỢT 2 — P1 BẢO MẬT, CONCURRENCY, HIỆU NĂNG DB & HẠ TẦNG DOCKER/NGINX

#### [BE-P1-01] [HIGH] Rotate `SecurityStamp` + đẩy `SessionRevoked` khi phát hiện Refresh Token Reuse
- **File & dòng**: `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:746-757` (`RefreshAsync`)
- **Yêu cầu sửa**: Trong nhánh `if (refreshToken.IsRevoked())`, load `user`, gọi `user.RotateSecurityStamp(now)`, lưu DB, gọi `_sessionSecurityValidator?.InvalidateUser(user.Id)` và push `RealtimeCoupleEvents.SessionRevoked` qua SignalR. Bổ sung test chứng minh access token cũ bị từ chối `401` ngay lập tức sau khi reuse xảy ra.

#### [BE-P1-02] [HIGH] Tạo Migration 12: Unique Index `app.RefreshTokens(TokenHash)` + Filtered Unique Index chống trùng Open Report
- **File & dòng**:
  - Tạo mới: `src/BE/docs/DB/migrations/2027-01-01-12-refresh-token-hash-index-and-report-guard.sql` (idempotent!)
  - `src/BE/src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs:243-258` (đăng ký Migration 12 — hoặc nâng cấp tự động discover `migrations/*.sql` theo thứ tự chữ cái để hết hardcode danh sách)
  - `src/BE/src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs:198-222`
- **Yêu cầu sửa**:
  1. Tạo `CREATE UNIQUE INDEX UX_RefreshTokens_TokenHash ON app.RefreshTokens(TokenHash)` (chấm dứt full-table scan & table lock dưới `IsolationLevel.Serializable + UPDLOCK` trong `AuthService.RefreshAsync:726-733`).
  2. Tạo filtered unique index `UX_Reports_OpenTargetPerReporter ON app.Reports(ReporterUserId, TargetType, TargetId) WHERE Status IN (1, 2)` (chặn race chèn trùng open report ở `ReportService.CreateAsync:111-157`).
  3. Cập nhật test upgrade V1 → M12 trong `QA23` & `QA28` (15 SQL scripts).

#### [BE-P1-03] [HIGH] Đưa cuộc gọi mạng SMTP ra ngoài SQL Transaction / `sp_getapplock` + Timeout + xóa rò rỉ tên file config
- **File & dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:111-210` (`RegisterAsync`), `:556-623` (`ResendEmailVerificationAsync`), `:889-950` (`ForgotPasswordAsync`), `:1750`
  - `src/BE/src/DatingWeb.Infrastructure/Auth/SmtpEmailSender.cs:38-39, 98-107`
- **Yêu cầu sửa**:
  1. Commit/đóng SQL transaction và nhả `sp_getapplock` **trước** khi gọi mạng `_emailSender.Send*Async(...)`; nếu gửi mail thất bại thì chạy compensating cleanup ở 1 transaction ngắn riêng biệt (không giữ lock DB tới 100s khi SMTP chậm).
  2. Đặt `Timeout` rõ ràng (mặc định 15s, đọc từ `EmailVerificationOptions`); khuyến nghị nâng cấp từ `System.Net.Mail.SmtpClient` (obsolete) sang `MailKit` để hỗ trợ cả implicit TLS port 465.
  3. Sửa thông báo lỗi ở `AuthService.cs:1750` (xóa tên file nội bộ `appsettings.Local.json`); thống nhất UTF-8 tiếng Việt có dấu ở `SmtpEmailSender.cs:38-39`.

#### [BE-P1-04] [HIGH] Áp dụng `PasswordMaxLength` cho `RegisterAsync` & `LoginAsync` (chống DoS PBKDF2)
- **File & dòng**: `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:663-678, 1800-1812`
- **Yêu cầu sửa**: Chặn `password.Length > _authOptions.PasswordMaxLength` (128) ở `ValidateRegisterRequest` (`VALIDATION_MAX_LENGTH`) và từ chối sớm `InvalidCredentials()` ở `LoginAsync` trước khi gọi `_passwordHashService.VerifyPassword`.

#### [BE-P1-05] [HIGH] Khóa Race Condition & xử lý Concurrency 500 ở Phase 3
- **File & dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Admin/AdminService.cs:316, 480, 500-556, 717, 981-1035, 1137`
  - `src/BE/src/DatingWeb.Infrastructure/SupportTickets/SupportTicketService.cs:237-281, 615-752`
  - `src/BE/src/DatingWeb.Infrastructure/Manager/ManagerContentService.cs:153-179, 232-258, 326-352, 396-421`
  - `src/BE/src/DatingWeb.Infrastructure/Reports/ReportService.cs:111-157`
- **Yêu cầu sửa**:
  1. `AdminService.SoftDeleteUserAsync`: bọc transaction + `AcquireCoupleLockAsync` khi user có cặp đôi active.
  2. Serialize mọi thao tác lock/soft-delete/role-update ảnh hưởng `ADMIN` bằng `sp_getapplock` (`AdminGovernance`) để đảm bảo `IsLastActiveAdminAsync` không bao giờ race.
  3. `AdminService.UpdateRolePermissionsAsync:1137`: rotate `SecurityStamp` cho **cả `adminUserId`** nếu quyền của chính actor bị giảm.
  4. Bắt `DbUpdateConcurrencyException` → `409 Conflict` trong `SupportTicketService.CloseByUserAsync` & `AddMessageCoreAsync`.
  5. Bắt `DbExceptionMapper.IsUniqueConstraintViolation` → `409` trong `ManagerContentService`, `AdminService.CreateCustomRoleAsync` và `ReportService.CreateAsync`.

#### [BE-P1-06] [HIGH] Sửa nuốt ngoại lệ không log, bắt nhầm `OperationCanceledException`, `RollbackAsync` & sai mã lỗi Concurrency
- **File & dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Common/DbExceptionMapper.cs:33-38`
  - `FileStorageService.cs:82-91, 728-731`; `CoupleService.cs:367-399, 1496-1499, 1607-1610`; `DatePlanService.cs:411-414, 1477-1480, 1649-1652, 2675`; `FoodService.cs:281-284, 429-432, 506-509, 783-786`; `MemoryService.cs:407-410, 618-621, 715-718, 806-809`; `PiggyBankService.cs:313-316, 477-480, 596-599, 1032-1035`; `AuthService.cs:203, 616, 726, 943, 1515`; `TransactionLockHelper.cs:108, 118`; `CoupleInvitationService.cs`
- **Yêu cầu sửa**:
  1. Không bắt `OperationCanceledException` trong catch chung; ghi log `ILogger<T>.LogError(ex, ...)` cho mọi lỗi bất ngờ (tuyệt đối không log secret/PII).
  2. Tham số hóa `concurrencyErrorCode` trong `DbExceptionMapper.MapFailure` (không gán cứng `PIGGY_GOAL_CONCURRENCY_CONFLICT` cho toàn hệ thống).
  3. Truyền `CancellationToken.None` cho tất cả `transaction.RollbackAsync(...)` trong catch block; thêm guard `_dbContext.Database.IsRelational()` ở `AuthService.RefreshAsync:726`; sửa mất commit inline expiry ở `CoupleService.CreateDisconnectionRequestAsync:367-399`.

#### [BE-P1-07] [HIGH — DEVOPS] Sửa Nginx `X-Forwarded-Proto`, Security Headers SPA, Non-root Nginx, SQL non-`sa` & FE `.dockerignore`
- **File & dòng**:
  - `src/FE/aura-of-intimacy/nginx.conf:1-67`
  - `src/FE/aura-of-intimacy/Dockerfile:17` & `src/FE/aura-of-intimacy/.dockerignore:1-22`
  - `docker-compose.yml:50, 66-69, 93-115` & `.env.example:65`
  - `src/BE/Dockerfile:55`
- **Yêu cầu sửa**:
  1. Trong `nginx.conf`:
     - Dùng `map $http_x_forwarded_proto $forwarded_proto` (giữ `https` từ TLS proxy tin cậy phía trước, fallback `$scheme`) cho `/api/` và `/hubs/`.
     - Dùng `map $http_upgrade $connection_upgrade` cho `/hubs/` (tránh gán cứng `Connection "upgrade"` cho `POST /negotiate` & SSE).
     - Bổ sung bộ HTTP Security Headers cho SPA tĩnh (`X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: strict-origin-when-cross-origin`, `Permissions-Policy`, `Content-Security-Policy` tương thích Vite/Tailwind/SignalR/blob URL) và nhớ lặp lại trong các `location` có `add_header` riêng (`/assets/`, `= /index.html`).
  2. Chuyển FE runtime sang `nginxinc/nginx-unprivileged:1.27-alpine` (non-root port `8080`, cập nhật port mapping Compose & `HEALTHCHECK`).
  3. Trong `docker-compose.yml` & `.env.example`:
     - Tham số hóa `REVERSE_PROXY_FORWARD_LIMIT` (mặc định `1`, đặt `2` khi có TLS proxy ngoài).
     - Tạo SQL login quyền tối thiểu (`db_datareader` + `db_datawriter` trên schema `app`) cho container `api` thay vì dùng `User Id=sa` (giữ `sa` chỉ ở `migrator`).
     - Thêm `logging` rotation (`json-file`, `max-size: 10m`, `max-file: 3`), memory limits, pin tag SQL Server CU, và chuẩn hóa tên/parsing `CORS_ALLOWED_ORIGINS`.
  4. Thêm `e2e`, `playwright.config.ts`, `playwright-report`, `test-results`, `.playwright`, `blob-report`, `Thumbs.db` vào `src/FE/aura-of-intimacy/.dockerignore`; xóa dòng copy thừa `/app/db-scripts` khỏi stage `runtime-api` (`src/BE/Dockerfile:55`); bổ sung `**/appsettings.local.json` (lowercase) vào `.gitignore`.

#### [BE-P1-08] [MEDIUM] Bịt RBAC Policy, Rate Limit lời mời, BOLA Report User & File Validation Side-Effect
- **File & dòng**:
  - `src/BE/src/DatingWeb.Api/Controllers/DashboardController.cs:12` → gắn `[Authorize(Policy = AuthPolicies.CanUseUserApp)]`.
  - `src/BE/src/DatingWeb.Api/Controllers/FilesController.cs:13` → kiểm tra policy tương ứng từng `FilePurpose` khi upload.
  - `src/BE/src/DatingWeb.Api/Controllers/CoupleInvitationsController.cs:27` → thêm Rate Limiting policy cho `POST /api/couple-invitations` (NFR-SEC-05).
  - `src/BE/src/DatingWeb.Infrastructure/Reports/ReportService.cs:1145-1220` → giới hạn `TargetType.User` chỉ report được đối tác hiện tại/cũ hoặc người từng gửi/nhận lời mời ghép đôi (chặn user GUID enumeration).
  - `src/BE/src/DatingWeb.Infrastructure/Files/FileStorageService.cs:283-315, 709-732` → tách hàm kiểm tra quyền không gọi `SaveChangesAsync()`/`ChangeTracker.Clear()` khi chạy trong write-path; chuẩn hóa `ProfileService.cs:91-98` & `MemoryService.cs:1009-1030` dùng chung `IFileStorageService.ValidateFileOwnershipAndPurposeAsync`.

#### [BE-P1-09] [MEDIUM] Upload Streaming/Kestrel Limit, Thứ tự `UseCors` & Giới hạn/Phân trang truy vấn
- **File & dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Files/FileValidationHelper.cs:113-135` + `Program.cs:23-26`: Stream ra temp file khi kiểm magic bytes/hash thay vì buffer toàn bộ vào `MemoryStream` LOH; đồng bộ `MaxRequestBodySize` với `File.MaxUploadSizeMb`.
  - `src/BE/src/DatingWeb.Api/Program.cs:183, 245`: Đảm bảo lỗi 500 từ `UseExceptionHandler` không mất CORS headers trên browser cross-origin.
  - Áp dụng phân trang/giới hạn an toàn cho `GetPendingAdminDisconnectionRequestsAsync`, `FoodService.ListItemsAsync`, `PiggyBankService.ListGoalsAsync`, `DatePlanService.ListDiaryNotesAsync`.

---

### ĐỢT 3 — P2 RELEASE GATE v1.0.1 & ĐỒNG BỘ TÀI LIỆU (Làm sau khi Đợt 1 & 2 ĐẠT)

- **[OPS-P2-01] Live Docker Compose & CI Smoke Test**: Kiểm chứng thực `docker compose up -d --build` (trên host có Docker & trong `.github/workflows/ci.yml`), đóng trọn `ADV-C2O1-01..08`, thêm job CI compose smoke test + vulnerability scan (`dotnet list package --vulnerable`).
- **[OPS-P2-02] Real SMTP Staging Smoke Test**: Test gửi OTP đăng ký & quên mật khẩu qua nhà cung cấp SMTP thật trên staging.
- **[OPS-P2-03] Dọn EF/SQL Drift & Clean Architecture nhẹ**: Đồng bộ 4 index & 1 FK lệch giữa EF Fluent API và Migration 01/10; đổi `Microsoft.AspNetCore.App` trong `DatingWeb.Application.csproj` sang `Microsoft.Extensions.DependencyInjection.Abstractions`; inject interface trong `ManagerContentService`; tách DB probe khỏi `DatingWeb.Api/Services/ReadinessHealthService.cs`; cho `AuthController` kế thừa `ApiControllerBase`.
- **[OPS-P2-04] Đồng bộ Tài liệu SRS & Tiến độ**: Cập nhật `src/BE/docs/requirement/DatingWeb_Requirement_Document_V1.docx`, `src/BE/docs/traceability-matrix-v1.md`, `mvp-scope-v1.md`, `non-functional-requirements-v1.md`, `src/BE/README.md`, và dọn mâu thuẫn nhỏ trong 2 file `.docx` ở `docs/`.

---

### ĐỢT 4 — PHASE TIẾP THEO (CHẶNG 4 / v2.0 — CHỈ KÍCH HOẠT SAU RELEASE v1.0.1)

- **[C4-BE-01] Phase 4 Monetization & Horizontal Scale**:
  1. Xây đủ Contracts, Services, Controllers cho `Plans`, `UserSubscriptions`, Quota Free/Premium, Cổng thanh toán (PayOS/VNPay/MoMo/Stripe) + Webhook verify chữ ký & Idempotency.
  2. Triển khai Cloud Storage `IFileContentStore` (S3 / Cloudflare R2 / Azure Blob), SignalR Redis Backplane, Distributed Cache & Distributed Rate Limiting.
  3. Tích hợp OpenTelemetry/Sentry, Reminder Scheduler (`NotificationSettings` + tạo/seed `CoupleMilestones`), background cleanup job (token/pending/idempotency/orphan files) và backup tự động SQL + Uploads + DataProtectionKeys.

---

## 3. Lệnh Kiểm Chứng Bắt Buộc (Agent BE Tự Chạy Trước Khi Nộp Report)

```powershell
cd src/BE
$env:TEST_SQL_CONNECTION_STRING = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;"
dotnet build DatingWeb.sln --configuration Release --nologo
dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --configuration Release --no-build --verbosity minimal
dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --configuration Release --no-build --verbosity minimal
```
*(Nếu môi trường có Docker CLI, chạy thêm `docker compose --env-file .env.example config` và `docker compose up -d --build`.)*

---

## 4. Quy Chuẩn Tạo Report `.md` Bắt Buộc Sau Mỗi Đợt

Mỗi khi hoàn tất 1 đợt, Agent BE **BẮT BUỘC** tạo 1 file báo cáo Markdown theo đúng đường dẫn:
- Xong Đợt 1 + Đợt 2 (Hotfix v1.0.1): `src/BE/AgentReport/HOTFIX-v1.0.1-be-ops.md`
- Xong Đợt 3 (Release Gate v1.0.1): `src/BE/AgentReport/RELEASE-GATE-v1.0.1-be-ops.md`
- Xong Đợt 4 (`C4-BE-01`): `src/BE/AgentReport/C4-BE-01-monetization-scale-be.md`

### Mẫu cấu trúc bắt buộc của file Report `.md`
```markdown
# [<MÃ-ĐỢT>] Báo Cáo Bàn Giao — AGENT BE / DEVOPS

- Ngày/giờ (UTC+07:00): YYYY-MM-DD HH:mm
- Baseline commit (`HEAD`): <hash>
- Trạng thái: READY FOR REVIEW
- Commit / Push: KHÔNG thực hiện (giữ nguyên working tree để Reviewer kiểm tra)

## 1. Bảng Trạng Thái Từng Đầu Việc
| Mã Task | Mức độ | File & Dòng đã sửa | Trạng thái (DONE / BLOCKED) | Tóm tắt nguyên nhân & cách sửa |
|---|---|---|---|---|

## 2. Hợp Đồng API / ErrorCode / Migration Thay Đổi (Contract Handoff cho Agent FE)
- Migration mới (nếu có): ...
- ErrorCode / HTTP Status mới hoặc đổi (nếu có): ...
- Ảnh hưởng FE cần chú ý: ...

## 3. Kết Quả Build & Test Thực Tế (Copy nguyên số liệu thật)
- `dotnet build DatingWeb.sln -c Release`: ... Warning(s), ... Error(s)
- `DatingWeb.UnitTests`: X / X Passed (+N test mới)
- `DatingWeb.IntegrationTests`: Y / Y Passed (+M test mới)
- Danh sách test mới đã viết (tên hàm + kịch bản): ...

## 4. Rủi Ro Còn Tồn / Mục BLOCKED (nếu có, ghi trung thực)
...
```

---

## 5. Prompt Copy-Paste Giao Việc Cho Agent BE / DevOps

### Prompt Lượt 1 (Đợt 1 + Đợt 2 — Hotfix v1.0.1)
```text
BẠN LÀ AGENT BACKEND / DEVOPS CHO DỰ ÁN DATINGWEB.
Đọc toàn bộ file: docs/next-phase-action-plan/BE_Action_Plan_Hotfix_v1.0.1_and_Next_Phase.md.

PHẠM VI LƯỢT NÀY: Chỉ thực hiện ĐỢT 1 ([BE-P0-01]..[BE-P0-03]) và ĐỢT 2 ([BE-P1-01]..[BE-P1-09]) đúng theo thứ tự từ trên xuống dưới. CHƯA làm Đợt 3 và Đợt 4.

QUY TẮC BẮT BUỘC:
1. Sửa dứt điểm Đợt 1 (P0) trước rồi mới sang Đợt 2 (P1).
2. Tuân thủ tuyệt đối ranh giới file ở Mục 1 (KHÔNG sửa src/FE/aura-of-intimacy/src/**, e2e/**, package.json).
3. Viết đủ Unit Tests & SQL Integration Tests cho mọi lỗi CRITICAL/HIGH đã sửa (đặc biệt happy-path trùng role/permission trong QA25, Int32 setting validation, refresh reuse SecurityStamp, Migration 12 V1->M12, PasswordMaxLength, concurrency Phase 3).
4. Tự chạy đầy đủ lệnh kiểm chứng ở Mục 3 (Release build 0W/0E, 100% UnitTests & SQL IntegrationTests PASS).
5. Tạo báo cáo đầy đủ theo đúng mẫu Mục 4 tại: src/BE/AgentReport/HOTFIX-v1.0.1-be-ops.md ở trạng thái READY FOR REVIEW để gửi Reviewer kiểm tra. TUYỆT ĐỐI KHÔNG tự git commit / git push.
```
