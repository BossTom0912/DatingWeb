# Báo cáo thực hiện G05 Date Planner

- **Task:** G05 — Date Planner Backend (Đợt 3 — Lượt 2 sau review Codex L1)
- **Trạng thái:** `READY FOR REVIEW` (CẦN SỬA L1 ➔ Chờ Codex re-review L2)
- **Branch / Working Tree:** `main` (chưa commit; bảo toàn toàn bộ thay đổi chưa commit của baseline và G03/G04)
- **Cập nhật:** 26/11/2026

## 1. Mục tiêu

Triển khai đầy đủ nghiệp vụ **Date Planner** (17 endpoints) tuân thủ [COMMON.md](Prompts/COMMON.md), [G05-date-planner.md](Prompts/G05-date-planner.md), các quyết định kiến trúc Phase 1/2 (D02, D03, D05, D09, D10 trong `docs/implementation/approved-decisions-phase12.md`) và `docs/implementation/delivery-contract-phase12.md`:

- Quản lý kế hoạch hẹn hò (`DatePlans`) theo phạm vi cặp đôi: list phân trang (`totalItems`), detail, create, update, transition status.
- Bổ sung trường ngân sách (`BudgetAmount DECIMAL(18,2)`, `CurrencyCode NVARCHAR(3)`) và kiểm tra cặp null / dương / ISO 4217 3 ký tự in hoa (`CK_DatePlans_Budget`).
- Chuẩn hóa múi giờ: `PlannedAt` lưu/trả UTC (`Z`), tính `PlannedLocalDate` và lọc `fromDate`/`toDate` theo `DatePlannerOptions:TimeZoneId` (mặc định `Asia/Ho_Chi_Minh`); `startTime`/`endTime` của activity theo định dạng `HH:mm:ss` local-time trong ngày (`endTime >= startTime`, từ chối `startAt`/`endAt` và overnight).
- Checklist API chấp nhận `title` (và alias `text`), ánh xạ xuống cột `Text` trong DB, tự tính `ProgressPercent` (`0` khi rỗng, làm tròn `MidpointRounding.AwayFromZero`) dưới lock tuần tự (`UPDLOCK, ROWLOCK` trên `app.Couples` và `app.DatePlans`), bỏ qua `progressPercent` client gửi.
- Diary Notes phân biệt rõ `CoupleOnly` vs `Private`, soft-delete (`IsDeleted`/`DeletedAt`), kiểm soát quyền theo thứ tự R3-01 (**Visibility First → Author-Only → Read-Only**), không rò rỉ dữ liệu `Private` qua list, detail, count, search, hay `AuditLogs`.
- Gắn ảnh bìa (`CoverFileId`, purpose `DatePlanCover`) thông qua `IFileStorageService` của G03 và bảo vệ đọc file `/api/files/{id}/content`.
- Bảo vệ cạnh tranh ghi vs ngắt kết nối (QA-19), lịch sử sau disconnect/reconnect (QA-18), cài đặt `CoupleSettings.AllowPartnerEditDatePlan`, và nâng cấp/preflight SQL Server (QA-23 Script 05).

## 2. Đã hoàn thành

### 2.1. Endpoints đã triển khai (`src/DatingWeb.Api/Controllers/DatePlansController.cs`, policy `CanManageOwnDatePlans`)

| Nhóm | Method & Route | Ghi chú nghiệp vụ & Quyền |
|---|---|---|
| DatePlan | `GET /api/date-plans` | Danh sách phân trang (`totalItems`), mặc định ẩn `Archived` (hiện khi `status=Archived` hoặc `includeArchived=true`), lọc `fromDate`/`toDate` theo `Asia/Ho_Chi_Minh`, `search`, sort whitelist, `coupleId` đọc lịch sử. |
| DatePlan | `GET /api/date-plans/{id}` | Chi tiết plan kèm `activities`, `checklistItems`, và chỉ `diaryNotes` mà `currentUser` được phép thấy (`CoupleOnly` hoặc `Private` của chính author). |
| DatePlan | `POST /api/date-plans` | Chỉ cho tạo với `Draft` hoặc `Planned` (tạo với `Done`/`Cancelled`/`Archived` → `409 DATE_PLAN_INVALID_STATUS_TRANSITION`). Validate budget pair & `DatePlanCover`. |
| DatePlan | `PUT /api/date-plans/{id}` | Chỉ sửa được khi `Draft` hoặc `Planned`. Kiểm tra `CoupleSettings.AllowPartnerEditDatePlan` cho partner (`403 DATE_PLAN_PARTNER_EDIT_DISABLED`). Validate cover mới/thay đổi qua `IFileStorageService`. |
| DatePlan | `POST /api/date-plans/{id}/status` | State machine D05 (`Draft -> Planned/Cancelled/Archived`, `Planned -> Done/Cancelled/Archived`, `Done -> Archived`, `Cancelled -> Archived`, `Archived` terminal). Check `AllowPartnerEditDatePlan` cho partner. |
| Activity | `POST /api/date-plans/{id}/activities` | Chỉ tạo được khi `Draft`/`Planned`. Validate `HH:mm:ss`, `EndTime >= StartTime`, từ chối `startAt`/`endAt` (`400`) và overnight (`422`). Check `AllowPartnerEditDatePlan`. |
| Activity | `PUT /api/date-plans/{id}/activities/{activityId}` | Kiểm tra `activity.DatePlanId == plan.Id` (`404 DATE_PLAN_ACTIVITY_NOT_FOUND`), khóa trong `Done`/`Cancelled`/`Archived`, check `AllowPartnerEditDatePlan`. |
| Activity | `DELETE /api/date-plans/{id}/activities/{activityId}` | Xóa activity khi `Draft`/`Planned`, kiểm tra parent-child + `AllowPartnerEditDatePlan` (`204 NoContent`). |
| Checklist | `POST /api/date-plans/{id}/checklist-items` | Chấp nhận `title` (hoặc `text`), tính lại `ProgressPercent` dưới lock; `Done`/`Cancelled`/`Archived` → `409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED`. Check `AllowPartnerEditDatePlan`. |
| Checklist | `PUT /api/date-plans/{id}/checklist-items/{itemId}` | Cập nhật item trong `Draft`/`Planned`, kiểm tra parent-child (`404 DATE_PLAN_CHECKLIST_ITEM_NOT_FOUND`), block trong `Done`/`Cancelled`/`Archived` (`409`). Check `AllowPartnerEditDatePlan`. |
| Checklist | `DELETE /api/date-plans/{id}/checklist-items/{itemId}` | Xóa item khi `Draft`/`Planned` và tính lại `ProgressPercent` (trả `0` nếu rỗng). |
| Checklist | `POST /api/date-plans/{id}/checklist-items/{itemId}/complete` | Đọc body qua `IHttpRequestBodyDetectionFeature` + giới hạn dung lượng (hỗ trợ HTTP/2 empty body toggle hoặc `{"isCompleted": true/false}`), block trong `Done`/`Cancelled`/`Archived` (`409`), tính lại `ProgressPercent` dưới `UPDLOCK, ROWLOCK`. |
| Diary | `GET /api/date-plans/{id}/diary-notes` | Chỉ trả note chưa soft-delete thỏa `Visibility == CoupleOnly \|\| UserId == userId`. |
| Diary | `GET /api/date-plans/{id}/diary-notes/{noteId}` | Kiểm tra `note.DatePlanId == plan.Id`; note `Private` của partner trả `404 DATE_PLAN_DIARY_NOTE_NOT_FOUND`. |
| Diary | `POST /api/date-plans/{id}/diary-notes` | Chỉ tạo khi `plan.Status == Done` và `couple.Status == Active` (độc lập với `AllowPartnerEditDatePlan`). Note `Private` redact nội dung trong `AuditLogs`. |
| Diary | `PUT /api/date-plans/{id}/diary-notes/{noteId}` | R3-01: Private của người khác → `404`; CoupleOnly của người khác → `403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`; `Archived` hoặc `Couple != Active` (kể cả author) → `409 DATE_PLAN_DIARY_NOTE_READONLY`. |
| Diary | `DELETE /api/date-plans/{id}/diary-notes/{noteId}` | Soft-delete (`IsDeleted = 1, DeletedAt = utcNow`) tuân thủ đúng thứ tự R3-01 (`404 -> 403 -> 409`) và trả `204 NoContent`. |

### 2.2. Mã lỗi bổ sung (`src/DatingWeb.Application/Common/ErrorCodes.cs`)

- `DATE_PLAN_NOT_FOUND`
- `DATE_PLAN_INVALID_STATUS_TRANSITION`
- `DATE_PLAN_ACTIVITY_NOT_FOUND`
- `DATE_PLAN_CHECKLIST_ITEM_NOT_FOUND`
- `DATE_PLAN_CHECKLIST_MUTATION_BLOCKED`
- `DATE_PLAN_PARTNER_EDIT_DISABLED`
- `DATE_PLAN_DIARY_NOTE_NOT_FOUND`
- `DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`
- `DATE_PLAN_DIARY_NOTE_READONLY`
- `DATE_PLAN_COUPLE_READONLY`

### 2.3. Thay đổi Schema & Migration (`docs/DB/migrations/2026-11-20-05-g05-date-planner.sql`)

- Bổ sung cột `BudgetAmount DECIMAL(18,2) NULL` và `CurrencyCode NVARCHAR(3) NULL` vào `app.DatePlans`.
- Bổ sung cột `DeletedAt DATETIME2 NULL` và `IsDeleted BIT NOT NULL CONSTRAINT DF_DatePlanDiaryNotes_IsDeleted DEFAULT 0` vào `app.DatePlanDiaryNotes`.
- Preflight SQL Server (không tự động sửa/xóa dữ liệu lỗi):
  - `THROW 51006`: phát hiện hàng có `BudgetAmount`/`CurrencyCode` không cùng null hoặc không hợp lệ trước khi tạo `CK_DatePlans_Budget`.
  - `THROW 51007`: phát hiện trùng `CoverFileId` khác `NULL` trong `app.DatePlans` trước khi tạo filtered unique index `UX_DatePlans_CoverFileId` (`WHERE CoverFileId IS NOT NULL`).
  - `THROW 51008`: phát hiện `DatePlanActivities` có `EndTime IS NOT NULL AND EndTime < StartTime` trước khi tạo `CK_DatePlanActivities_TimeRange`.
- Bổ sung filtered index `IX_DatePlanDiaryNotes_DatePlan_Active` trên `app.DatePlanDiaryNotes(DatePlanId) WHERE IsDeleted = 0`.
- Cập nhật `SqlMigrationRunner.PreflightScripts` (`src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs`) gồm đủ 8 version (baseline v1 + Scripts 01–05) và mapping `UX_DatePlans_CoverFileId` trong `DbExceptionMapper`.

## 3. Chưa xong

- Không có hạng mục chức năng nào của G05 còn dở. Các module khác (`G06`, `G07`, `G08`, `G09`) nằm ngoài phạm vi G05.

## 4. Files đã chạm

### Files tạo mới (G05)
- `docs/DB/migrations/2026-11-20-05-g05-date-planner.sql`
- `src/DatingWeb.Contracts/DatePlans/DatePlanContracts.cs`
- `src/DatingWeb.Application/DatePlans/DatePlannerOptions.cs`
- `src/DatingWeb.Application/DatePlans/IDatePlanService.cs`
- `src/DatingWeb.Infrastructure/DatePlans/DatePlanService.cs`
- `src/DatingWeb.Api/Controllers/DatePlansController.cs`
- `tests/DatingWeb.UnitTests/DatePlannerUnitTests.cs`
- `tests/DatingWeb.IntegrationTests/QA09_11_15_18_19_DatePlannerIntegrationTests.cs`
- `AgentReport/G05-date-planner.md`
- `AgentReport/evidence/G05/` (`build-date-planner.txt`, `unit-test-results.txt`, `qa23-migration.txt`, `qa09-11-15-18-19-date-planner.txt`, `integration-test-results.txt`)

### Files cập nhật (chỉ phần liên quan G05; giữ nguyên thay đổi baseline/G03/G04)
- `src/DatingWeb.Domain/Entities/DatePlan.cs`
- `src/DatingWeb.Domain/Entities/DatePlanActivity.cs`
- `src/DatingWeb.Domain/Entities/DatePlanChecklistItem.cs`
- `src/DatingWeb.Domain/Entities/DatePlanDiaryNote.cs`
- `src/DatingWeb.Application/Common/ErrorCodes.cs`
- `src/DatingWeb.Infrastructure/Common/DbExceptionMapper.cs`
- `src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs`
- `src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs`
- `src/DatingWeb.Infrastructure/DependencyInjection.cs`
- `src/DatingWeb.Api/appsettings.json`
- `src/DatingWeb.Api/appsettings.Development.json`
- `tests/DatingWeb.UnitTests/SqlMigrationRunnerTests.cs`
- `tests/DatingWeb.IntegrationTests/QA23_FreshSchemaAndUpgradeTests.cs`
- `AgentReport/INDEX.md` (chỉ cập nhật dòng `G05 Date`)

## 5. Kết quả kiểm tra

- **Môi trường kiểm thử SQL Server:** Host chưa cài Docker daemon (`Testcontainers` không dùng được container tự động), do đó toàn bộ integration test được chạy trên SQL Server thật qua `TEST_SQL_CONNECTION_STRING` với database cô lập theo từng run (`DatingWeb_Test_*`) và tự động dọn sạch (`0` DB `DatingWeb_Test_*` tồn dư sau khi chạy xong).

| Hạng mục | Lệnh chạy | Kết quả | Evidence |
|---|---|---|---|
| Build solution | `dotnet build DatingWeb.sln --nologo` | **PASS** (`0 Warning(s), 0 Error(s)`) | `evidence/G05/build-date-planner.txt` |
| Unit Tests | `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo -v normal` | **164/164 PASS** (gồm `DatePlannerUnitTests`, `SqlMigrationRunnerTests`, và toàn bộ unit test G01–G04) | `evidence/G05/unit-test-results.txt` |
| QA-23 SQL Migration & Preflight | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo --filter "FullyQualifiedName~QA23_FreshSchemaAndUpgradeTests" -v normal` | **9/9 PASS** (fresh schema 8 versions, v1->v5 upgrade, idempotency, preflight 51006/51007/51008) | `evidence/G05/qa23-migration.txt` |
| QA-09/10/11/15/18/19 G05 Integration | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo --filter "FullyQualifiedName~QA09_11_15_18_19_DatePlannerIntegrationTests" -v normal` | **4/4 PASS** (empty state, budget, `+07:00`/UTC & F01 rejection, F02 Description-only audit, F03 `toDate=9999-12-31`, activities/SQL CHECK, F04 checklist concurrent race & DB re-query, lifecycle/Archived, cross-couple/parent-child/partner setting, cover auth, Private diary R3-01, post-disconnect & reconnect, QA-19 write race) | `evidence/G05/qa09-11-15-18-19-date-planner.txt` |
| Full Integration Suite | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo -v normal` | **68/68 PASS** (`0` failed, `0` skipped) | `evidence/G05/integration-test-results.txt` |
| Git & DB Hygiene | `git diff --check` và `sqlcmd ... "SELECT name FROM sys.databases WHERE name LIKE 'DatingWeb_Test%'"` | **PASS** (`git diff --check` clean, `0 rows affected` leftover test DB) | Đã xác minh trực tiếp |

## 6. Xử lý các Findings sau Review Codex L1

| Finding | Mức độ | Nguyên nhân gốc | Cách sửa | Kiểm thử & Kết quả |
|---|---|---|---|---|
| **G05-F01** | P2 | `NullableUtcDateTimeJsonConverter.Read` dùng `DateTimeOffset.TryParse` cho phép định dạng lỏng (`"12:30:00"`, `"01/02/2026"`, `"2026-12-25"`, space separator) vượt qua parse. | Thay bằng `DateTimeOffset.TryParseExact` với whitelist ISO 8601 extended datetime nghiêm ngặt (`AllowedIsoDateTimeFormats` yêu cầu đầy đủ `yyyy-MM-dd'T'HH:mm[:ss[.f..fffffff]][K]`, `AssumeUniversal \| AdjustToUniversal`), không fallback `TryParse`. | Unit test (`PlannedAtJsonConverter_NormalizesOffsetAndUtcWithoutHostTimezoneShift_AndRejectsNonIsoFormats`) + Integration HTTP `POST`/`PUT` (`400 BadRequest`, không tạo/cập nhật plan): **PASS**. |
| **G05-F02** | P2 | `SerializePlanAuditSnapshot` và `SerializeActivityAuditSnapshot` thiếu thuộc tính `Description`, làm `OldValueJson` và `NewValueJson` trùng nhau khi chỉ sửa mô tả. | Bổ sung `plan.Description` và `activity.Description` vào hai snapshot tương ứng trong cùng transaction; giữ nguyên redaction cho diary `Private`. | Unit test (`AuditSnapshots_IncludeDescriptionOnlyEditsForPlanAndActivity_WhileRedactingPrivateDiaryContent`) + Integration SQL (`AuditLogs` cho cả Plan & Activity cập nhật riêng `Description`, cùng test diary `Private`): **PASS**. |
| **G05-F03** | P3 | `ListAsync` gọi `query.ToDate.Value.AddDays(1)` trực tiếp nên `toDate=9999-12-31` (`DateOnly.MaxValue`) ném `ArgumentOutOfRangeException` (HTTP 500). Bổ sung guard cho `DateOnly.MinValue` ở `FromDate` với timezone offset dương (`+07:00`). | Chỉ tính upper-bound `PlannedAt < toExclusiveUtc` khi `query.ToDate.Value < DateOnly.MaxValue`; thêm `TryConvertLocalDateStartToUtc` an toàn biên min. Giữ nguyên local timezone `Asia/Ho_Chi_Minh`. | Unit test (`ListAsync_LocalTimezoneFilterWindow_AndDateOnlyExtremeBounds_WorkWithoutOverflow`) + Integration SQL (`GET /api/date-plans?toDate=9999-12-31` trả `200 OK`, giữ đúng test ranh giới `2026-12-25`/`+07:00`): **PASS**. |
| **G05-F04** | P3 | Fixture race trong `QA15_ConcurrentChecklistTickRace_NoLostUpdateAndAccurateProgressOnSqlServer` chọn `itemIds[2]` (đã `IsCompleted = true`) rồi ghi `ProgressPercent = 75` gây lệch `2/4` vs `75%`. | Đổi sang `itemIds[0]` (chưa hoàn thành), assert `Assert.False(uncompletedItem.IsCompleted)` trước khi tick, sau khi 2 task kết thúc mở `verifyDb` độc lập kiểm tra đồng thời `Status == Done`, tổng `4` item, `3` item hoàn thành và `ProgressPercent == 75`. | Integration SQL (`QA15_ConcurrentChecklistTickRace_NoLostUpdateAndAccurateProgressOnSqlServer`): **PASS**. |

## 7. Rủi ro và phụ thuộc

- **P2 — Hạ tầng Docker trên host:** Máy host không có Docker nên các integration test dùng `TEST_SQL_CONNECTION_STRING` trỏ SQL Server local; pipeline CI/CD có Docker vẫn chạy đồng bộ qua `SqlServerInfrastructureResolver`.
- **Phụ thuộc G03/G04:** G05 sử dụng trực tiếp `IFileStorageService` (`ValidateFileOwnershipAndPurposeAsync`) và `/api/files/{id}/content` authorization cho `DatePlanCover` từ working diff hiện có của G03 trên `main`.

## 8. Checklist

- [x] Không dùng fallback InMemory cho integration test; chạy trực tiếp trên SQL Server thật.
- [x] Bảo toàn toàn bộ thay đổi chưa commit của baseline và G03/G04; không commit/push/reset.
- [x] Không ghi secrets, connection string thật, JWT, OTP hay nội dung nhật ký Private vào report hoặc evidence.
- [x] Đầy đủ 17 endpoint Date Planner, state machine D05, budget `CK_DatePlans_Budget`, timezone `Asia/Ho_Chi_Minh`, activity `HH:mm:ss`, checklist concurrent progress lock, Private diary R3-01 và QA-18/QA-19/QA-23.
- [x] Chỉ cập nhật dòng G05 trong `AgentReport/INDEX.md` với trạng thái `READY FOR REVIEW` (không tự duyệt Codex review).
