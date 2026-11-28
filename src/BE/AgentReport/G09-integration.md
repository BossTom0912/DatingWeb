# Báo Cáo Tích Hợp Backend (G09 — Lượt A)

- **Role**: Gemini G09 — Integration Engineer & Independent QA
- **Commit / Branch**: `4c5865d8a4c9ac2c93c4f30584d01953d3bffd53` (`4c5865d`) trên nhánh `g08-frontend-integration-tom`
- **Ngày thực hiện**: 28/11/2026
- **Trạng thái G09 Lượt A**: `READY FOR REVIEW` (**CẦN SỬA** — phát hiện 2 lỗi tích hợp/kiểm thử mở và cổng review dependency chưa được Codex duyệt `Đạt`)

---

## 1. Bối cảnh & Kiểm tra Gate Dependency

1. Đối chiếu [INDEX.md](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/INDEX.md): toàn bộ các gói trước gồm `G00`–`G05` vẫn đang ghi `READY FOR REVIEW / CẦN SỬA ➔ Chờ re-review`, và `G06`–`G08` đang ghi `READY FOR REVIEW / Chưa review` (chưa có xác nhận Codex `Đạt`).
2. Tuy nhiên trên nhánh `g08-frontend-integration-tom`, user (`Tom`) đã commit tuần tự mã nguồn các đợt lên thẳng nhánh tích hợp:
   - `4132727` (`feat: snapshot foundation and reviewed couple lifecycle`) & `4ab1921` (`Merge reviewed G02 lifecycle and current workspace backup`) — gồm nền tảng `G01` & `G02`.
   - `5a9c2f3` (`feat(be): implement G05 Date Planner with L1 fixes (incl. G03/G04 workspace)`) — gồm `G03`, `G04`, `G05`.
   - `e0ec374` (`feat(be): implement G06 Piggy Bank`) — `G06`.
   - `8feef01` (`feat(be): implement G07 Dashboard and Notification API`) — `G07`.
   - `4c5865d` (`feat(fe): implement G08 frontend integration and two-session E2E verification`) — `G08`.
3. Tuân thủ nguyên tắc không ghi đè trạng thái duyệt của Codex và không tự sửa business logic module trong vai trò tích hợp/QA, G09 giữ nguyên baseline commit `4c5865d`, kiểm chứng toàn bộ wiring BE G01–G07 và báo cáo trung thực các finding theo owner.

---

## 2. Kết quả Kiểm tra Tích hợp BE (G01–G07)

| Hạng mục tích hợp | Kết quả kiểm tra | Chi tiết xác minh trong mã nguồn |
|---|---|---|
| **Solution & Project Registration** | **PASS** | [DatingWeb.sln](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/DatingWeb.sln) đăng ký đầy đủ 5 src projects (`Api`, `Application`, `Contracts`, `Domain`, `Infrastructure`) và 2 test projects (`UnitTests`, `IntegrationTests`). |
| **DI Container & Options Validation** | **PASS** | [DependencyInjection.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/DependencyInjection.cs) và [DependencyInjection.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/DependencyInjection.cs) đăng ký đầy đủ options có `ValidateOnStart()`, `LocalFileContentStore`, `FileStorageService` cho cả `IFileStorageService` và `IFileApplicationService`, các service `G02`–`G07`, và hosted service `CoupleDisconnectionExpiryWorker`. |
| **G03 ↔ G05 Real File Provider Wiring** | **PASS** | [DatePlanService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/DatePlans/DatePlanService.cs) tiêm thật `IFileStorageService`, gọi `ValidateFileOwnershipAndPurposeAsync` (kiểm tra owner, purpose `DatePlanCover`, couple provenance) và `MarkBound`. [FileStorageService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Files/FileStorageService.cs) uỷ quyền đọc `DatePlanCover` qua `app.DatePlans.CoverFileId`. Không có test double/no-op trong production DI. |
| **Schema Patch Order & Preflight** | **PASS** | [SqlMigrationRunner.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs) thực thi đúng thứ tự: [DB_DATINGWEB_V1.sql](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/DB/DB_DATINGWEB_V1.sql) ➔ 2 pre-patches (`2026-07-13`, `2026-07-15`) ➔ `migrations/2026-11-20-01` đến `06`. Khớp mapping tại [SchemaEntityConfigurations.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs) và [MemoryConfiguration.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Persistence/Configurations/MemoryConfiguration.cs). |
| **Controllers, Policies & Scope Phase 1/2** | **PASS** | 17 controller trong `src/DatingWeb.Api/Controllers` sử dụng policy constants từ [AuthPolicies.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Application/Common/AuthPolicies.cs). Không lộ controller/endpoint Phase 3 (`Reports`, `SupportTickets`). |
| **CORS & Response Header Exposure** | **FAIL (`G09-INT-02`)** | [Program.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/Program.cs#L90-L94) thiếu `.WithExposedHeaders("X-Cache-Lookup")`, làm FE cross-origin đọc header replay idempotency bằng `null`. |
| **SQL Migration Fresh / Upgrade / Test Suite** | **PARTIAL (`G09-INT-03`)** | Build `0W/0E`; UnitTests `179/179 PASS`; IntegrationTests SQL Server `75/77 PASS` (2 FAIL tại `QA20_21` do sai lệch ngày `FakeTime` vs `DateTime.UtcNow`); `QA23` fresh + rerun `PASS`; `0` test DB sót lại. |

---

## 3. Lệnh & Kết quả kiểm thử Lượt A (Độc lập)

- `dotnet build DatingWeb.sln --nologo` ➔ **PASS** (`0 Warning(s), 0 Error(s)`) — [be-build.log](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G09/be-build.log)
- `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build -v normal --nologo` ➔ **PASS** (`179/179 Passed, 0 Failed`) — [be-unit-tests.log](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G09/be-unit-tests.log)
- `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build -v normal --nologo` (với `TEST_SQL_CONNECTION_STRING="Server=localhost;Database=master;Integrated Security=True;TrustServerCertificate=True;"`) ➔ **FAIL** (`75 Passed, 2 Failed, Total: 77`) — [be-integration-tests-summary.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G09/be-integration-tests-summary.txt)
- Kiểm chứng khởi tạo DB sạch độc lập qua `G09DbTool init-fresh` (gọi thật `SqlMigrationRunner.InitializeFreshDatabaseAsync` + chạy lại `ApplyMigrationsAsync`) ➔ **PASS** (`9` scripts trong `app.SchemaVersions`, chạy lại không lỗi, sau đó drop sạch DB test) — [e2e-qa-summary.json](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G09/e2e-qa-summary.json)

---

## 4. Open Findings (Lượt A Integration)

1. **`G09-INT-01 [P1 / Gate]` — Dependency reports chưa ghi nhận Codex `Đạt` trong `INDEX.md`**
   - **File**: [INDEX.md](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/INDEX.md#L7-L16)
   - **Thực tế vs Kỳ vọng**: Code G02–G08 đã được gộp lên nhánh `g08-frontend-integration-tom` (`4c5865d`), nhưng `INDEX.md` vẫn giữ `G00–G05` ở `CẦN SỬA ➔ Chờ re-review` và `G06–G08` ở `Chưa review`. G09 giữ nguyên các dòng này và báo cáo trung thực gate chưa khép kín.
   - **Owner**: Tom / Codex.

2. **`G09-INT-02 [P2 / Wiring]` — Chính sách CORS thiếu `.WithExposedHeaders("X-Cache-Lookup")`**
   - **Route / File / Line**: [Program.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/Program.cs#L90-L94), [endpoints.ts](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/FE/aura-of-intimacy/src/api/endpoints.ts#L342) & [endpoints.ts](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/FE/aura-of-intimacy/src/api/endpoints.ts#L540)
   - **Tái hiện**: Chạy FE (`http://localhost:3000`) gọi lặp `POST /api/food-roulette/spins` tới BE (`http://localhost:5299`) với cùng `Idempotency-Key`.
   - **Kỳ vọng / Thực tế**: Server trả `200 OK` kèm header `X-Cache-Lookup: HIT-IDEMPOTENT` (đã xác minh trực tiếp qua Node `fetch`), nhưng `Program.cs` không khai báo `.WithExposedHeaders("X-Cache-Lookup")` nên browser cross-origin `res.headers.get('X-Cache-Lookup')` luôn trả `null` và FE không bật cờ `isIdempotentReplay`.
   - **Ảnh hưởng**: Food Roulette và Piggy Bank mất tín hiệu UI khôi phục idempotent replay khi chạy cross-origin thật.
   - **Owner**: G01 / G08 / BE Foundation Wiring.

3. **`G09-INT-03 [P2 / Test Integration]` — `QA20_21_DashboardAndNotificationIntegrationTests` FAIL `2/3` test cases trên SQL Server**
   - **Route / File / Line**: [QA20_21_DashboardAndNotificationIntegrationTests.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/QA20_21_DashboardAndNotificationIntegrationTests.cs#L103), [#L160](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/QA20_21_DashboardAndNotificationIntegrationTests.cs#L160), [#L234](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/QA20_21_DashboardAndNotificationIntegrationTests.cs#L234), [#L502](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/QA20_21_DashboardAndNotificationIntegrationTests.cs#L502); đối chiếu [CustomWebApplicationFactory.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/Fixtures/CustomWebApplicationFactory.cs#L24) & [CoupleInvitationService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/CoupleInvitations/CoupleInvitationService.cs#L383-L392)
   - **Kỳ vọng / Thực tế**: `QA20_QA10_...` và `QA21_Notifications_...` gọi `PairUsersAsync(..., DateOnly.FromDateTime(DateTime.UtcNow))` (ngày host `2026-11-28`), trong khi `CustomWebApplicationFactory.FakeTime` cố định tại `2026-11-24T12:00:00Z`. `AcceptAsync` đối chiếu `_timeProvider.GetUtcNow()` (`2026-11-24`) và từ chối ngày tương lai với `400 VALIDATION_OUT_OF_RANGE`, làm `Assert.Equal(HttpStatusCode.OK, accResp.StatusCode)` fail ở cả 2 test.
   - **Ảnh hưởng**: Suite `DatingWeb.IntegrationTests` không xanh (`75/77`), dù bằng chứng G07 chỉ ghi danh sách discovery (`--list-tests`).
   - **Owner**: G07.

4. **`G09-INT-04 [P3]` — `AuthService`, `TokenService`, `ProfileService` dùng `DateTime.UtcNow` trực tiếp thay `TimeProvider` & dead branch `AUTH_USER_DELETED`**
   - **File / Line**: [AuthService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs#L78), [#L218](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs#L218), [#L397](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs#L397), [#L451](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs#L451), [#L707-L710](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs#L707-L710); [TokenService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Auth/TokenService.cs#L27); [ProfileService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Profile/ProfileService.cs#L111)
   - **Thực tế**: Không thể test hết hạn OTP / hết hạn refresh token trong `AuthService` bằng `FakeTimeProvider`; đồng thời `LoginAsync` lọc `!candidate.IsDeleted` trước `ValidateUserCanAuthenticate` nên nhánh `AUTH_USER_DELETED` chỉ chạy nếu dữ liệu DB bị lệch (`Status = 3` nhưng `IsDeleted = 0`), còn user xóa mềm chuẩn (`IsDeleted = 1`) trả `401 AUTH_INVALID_CREDENTIALS`.
   - **Owner**: G01.

5. **`G09-INT-05 [P3]` — Chuỗi event notification dùng literal, lazy invitation expiry & policy `NotificationSettings`**
   - **File / Line**: [CoupleInvitationService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/CoupleInvitations/CoupleInvitationService.cs#L171), [CoupleService.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Infrastructure/Couples/CoupleService.cs#L412), [MeController.cs](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/src/DatingWeb.Api/Controllers/MeController.cs#L81-L98)
   - **Thực tế**: Các call tới `StageEventNotificationsAsync` truyền chuỗi literal thay vì hằng `NotificationEventNames.*`; `Invitation.Expired` kiểm tra lười khi đọc/phản hồi (chưa có background worker riêng); `GET/PUT /api/me/notification-settings` kế thừa `[Authorize(Policy = AuthPolicies.CanManageOwnProfile)]` trên `MeController`.
   - **Owner**: G02 / G07.
