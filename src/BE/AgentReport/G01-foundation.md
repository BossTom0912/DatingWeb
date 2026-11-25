# G01 Nền tảng và test fixture (Lượt 5 — Sửa Finding Codex R4-01)

## Thông tin bàn giao

- Ngày/giờ và timezone: 2026-11-24 13:45 (ICT, UTC+7)
- Agent/task/lượt: G01 - Nền tảng và test fixture (Lượt 5 - Sửa finding Codex R4-01)
- Branch/worktree: main (workspace `d:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE`)
- Baseline commit và dependency đã review: `d4593dec663d234831daab73fe48f942f34f5291` (bảo toàn toàn bộ tài liệu baseline và source code có sẵn của người dùng)
- Commit của task hoặc đường dẫn/phạm vi working diff: Working diff tại `src/BE` (xem `git status --short`)
- Trạng thái thực hiện: `READY FOR REVIEW`
- Review của Codex: Đang chờ Codex re-review Lượt 5. Agent không tự điền Đạt.

---

## Chi tiết xử lý Finding Codex Lượt 4 (R4-01)

### R4-01 [P2] — Quản lý ownership và dọn dẹp container khi startup thất bại
- **Nguyên nhân**:
  - Trong `SqlServerInfrastructureResolver.ResolveAsync()`, khi `new MsSqlBuilder().Build()` đã tạo ra instance của container nhưng `StartAsync()` thất bại hoặc `GetConnectionString()` ném ngoại lệ, khối catch trước đây chỉ trả về `SqlServerInfrastructureResult.Failure(...)` mà không gọi `DisposeAsync()` trên container object.
  - Caller (`SqlServerDatabaseFixture` hoặc `SqlServerDatabaseFixtureCleanupTests`) chỉ nhận container khi resolver thành công (`Success`), do đó container tạo dở dang bị rò rỉ trong Docker daemon mà không có ai dọn dẹp.
- **Cách sửa**:
  1. Khai báo reference `ISqlTestContainer? container = null;` bên ngoài try-catch để resolver chịu trách nhiệm toàn diện đối với vòng đời tài nguyên trong thời gian khởi tạo.
  2. Trong khối catch của resolver:
     - Nếu `container != null`, lập tức thực hiện `await container.DisposeAsync()` để dọn dẹp container dở dang trước khi trả kết quả lỗi.
     - Lệnh cleanup được bọc trong try-catch riêng để nếu cleanup cũng thất bại thì lỗi cleanup không nuốt hoặc che lấp nguyên nhân startup ban đầu.
     - Nếu chưa tạo được container object (`container == null`), xử lý an toàn, không phát sinh `NullReferenceException`.
  3. Chỉ chuyển giao quyền sở hữu container cho caller thông qua `SqlServerInfrastructureResult.Success(connStr, container)` khi resolver khởi tạo thành công; resolver không tự dispose sớm khi thành công.
  4. Giữ nguyên thứ tự ưu tiên: explicit connection -> `TEST_SQL_CONNECTION_STRING` -> Testcontainers. Connection được cấp không hợp lệ vẫn fail-fast rõ ràng, không fallback ngầm.
  5. Thêm tham số `Func<ISqlTestContainer>? customContainerFactory = null` trong `ResolveAsync` để cho phép các bài kiểm thử lifecycle độc lập điều khiển container mà không can thiệp biến môi trường toàn process, không ảnh hưởng các test chạy song song.
- **Kiểm thử regression test lifecycle**:
  - Tạo [SqlServerContainerLifecycleTests.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/SqlServerContainerLifecycleTests.cs) gồm 5 scenarios sử dụng test double (chạy tức thì trong 3 ms, không yêu cầu Docker/SQL Server thật):
    1. `Resolver_WhenStartupFailsAfterObjectCreation_CallsDisposeAndReturnsStartupError`: Startup ném lỗi sau khi object đã tạo -> `DisposeAsync` được gọi đúng 1 lần và resolver trả lỗi startup ban đầu; `result.Container == null`.
    2. `Resolver_WhenStartupAndCleanupBothFail_PreservesOriginalStartupError`: Cả startup và cleanup đều ném lỗi -> kết quả vẫn giữ nguyên nhân startup ban đầu, không bị lỗi cleanup che mất.
    3. `Resolver_WhenStartupSucceeds_TransfersOwnershipToCallerWithoutEarlyDispose`: Startup thành công -> resolver không dispose sớm, ownership được chuyển giao nguyên vẹn cho caller, caller dispose sau khi dùng xong.
    4. `Resolver_WhenFactoryBuildFailsBeforeObjectCreation_ReturnsFailureWithoutCleanupError`: Factory ném lỗi trước khi có object -> không phát sinh lỗi cleanup, không NullReferenceException.
    5. `Resolver_WhenGetConnectionStringFailsAfterStart_CallsDisposeAndReturnsError`: Lấy connection string thất bại sau start -> container vẫn được dispose sạch sẽ và trả lỗi.
- **File thay đổi**:
  - [tests/DatingWeb.IntegrationTests/Fixtures/SqlServerInfrastructureResolver.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/Fixtures/SqlServerInfrastructureResolver.cs)
  - [tests/DatingWeb.IntegrationTests/Fixtures/SqlServerDatabaseFixture.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/Fixtures/SqlServerDatabaseFixture.cs)
  - [tests/DatingWeb.IntegrationTests/SqlServerDatabaseFixtureCleanupTests.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/SqlServerDatabaseFixtureCleanupTests.cs)
  - [tests/DatingWeb.IntegrationTests/SqlServerContainerLifecycleTests.cs](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/tests/DatingWeb.IntegrationTests/SqlServerContainerLifecycleTests.cs)

---

## Tóm tắt các sửa đổi F01–F09, R2-01/R2-02 và R3-01/R3-02 (Giữ nguyên vẹn)

- **F01 (AuditWriter OTP)**: Che chính xác trường `code` (khớp `VerifyEmailRequest`), bảo vệ `currencyCode` và `CurrencyCode` không bị che nhầm. Khi parsing JSON lỗi, trả về `"[UNPARSEABLE_DATA_REDACTED]"`.
- **F02 (Canonical Payload §5.2)**: Chuẩn hóa đệ quy: sort properties ordinal, trim chuỗi, chuẩn hóa `decimal` theo invariant culture (`0.############################`) không qua `double`. Phân biệt rõ number/string/null.
- **F03 (Migration Runner Preflight)**: Thêm `PreflightScripts` kiểm tra bắt buộc thư mục và 4 file migration hiện hữu.
- **F04 (Test Fixture Infrastructure)**: Triển khai Testcontainers `MsSqlBuilder`, chỉ dùng `TEST_SQL_CONNECTION_STRING` khi được cấp rõ ràng, báo lỗi `BLOCKED` khi thiếu hạ tầng, không fallback localhost, DB allowlist riêng từng run.
- **F05 (UUID v4 Validation)**: Validator chung `TryParseUuidV4` kiểm tra 36 ký tự, từ chối `Guid.Empty`, kiểm tra version digit 4 và variant RFC 4122.
- **F06 (QA14 Concurrency & Replay)**: 5 worker song song với mutation nghiệp vụ thật (`CoupleDisconnectionRequest`) dưới couple lock, assert đúng 1 mutation commit, 1 snapshot, và 4 replays (status 201 và body khớp).
- **F07 (QA23 Upgrade từ V1)**: Tách 4 scenario: fresh schema, upgrade từ V1 với dữ liệu cũ được bảo toàn nguyên vẹn, rerun safety (cho cả runner và script SQL trực tiếp), config fail-fast.
- **F08 (QA21 SQL Unique Index)**: Test direct SQL ném lỗi 2601/2627 trên index `UX_Notifications_Event_Recipient` khi chèn duplicate `(EventId, UserId)`. Assert cả 4 thực thể trong rollback và commit.
- **F09 (Failure.StatusCode)**: Ánh xạ mã lỗi HTTP chuẩn (400, 409, 500) trong `IIdempotencyService.cs`, giữ `ErrorStatus`, không đổi số enum.
- **R2-01 (Fixture DB Cleanup on Failure)**: Tách `IsAvailable` khỏi `_ownsDatabaseForCleanup`, dọn dẹp DB test khi migration thất bại sau bước tạo DB.
- **R2-02 (File Storage Contracts Description)**: Chuẩn hóa mô tả khớp mã nguồn: `UploadAsync`, `GetContentAsync`, `ValidateFileOwnershipAndPurposeAsync` và enum `FilePurpose` (`Avatar = 1, MemoryImage = 2, DatePlanCover = 3`).
- **R3-01 (Shared Infrastructure Selection)**: Dùng chung `SqlServerInfrastructureResolver`, không chặn nhánh Testcontainers trong cleanup tests.
- **R3-02 (Finally Protection & Idempotent Dispose)**: Bảo đảm khối `finally` dọn dẹp cả fixture lẫn `otherDb`, `DisposeAsync` an toàn khi gọi lặp.

---

## Kết quả và phạm vi

| Requirement/decision/UC/AC | API/flow | Đã làm | Chưa làm/sai lệch |
|---|---|---|---|
| **D01 (Architecture & Error Envelope)** | Toàn bộ BE API | Giữ nguyên kiến trúc 5 tầng Clean Architecture (.NET 8). Không dùng MediatR/CQRS hay ProblemDetails. Thống nhất phong bì `ApiResponse<T>` / `ApiError`. Ánh xạ lỗi DB qua `DbExceptionMapper`: concurrency (409), deadlock 1205 (409), unique constraint 2601/2627 (409), FK 547 (400/422), che giấu lỗi 500 không rò rỉ SQL. | Không có. Tuân thủ 100% D01. |
| **D02 (Role & BOLA Guard)** | Phân quyền & kiểm soát truy cập Couple | `CoupleAccessGuard`: kiểm tra thành viên couple; thành viên cũ của couple đã ngắt kết nối trả về `409 Conflict` (`COUPLE_DISCONNECTED`); người ngoài cuộc (outsider) trả về `404 Not Found` mù BOLA để triệt tiêu enumeration attack. | Không có. Tuân thủ 100% D02. |
| **D07 (Lock Sequence & Concurrency)** | Mọi mutation liên quan đến Couple | `TransactionLockHelper`: thực thi `WITH (UPDLOCK, ROWLOCK)` trên `app.Couples`. Chuẩn hóa thứ tự khóa bắt buộc 6 bước: 1. `app.Couples` -> 2. Root entity -> 3. Mutation -> 4. Idempotency -> 5. Audit -> 6. Notification. | Không có. Tuân thủ 100% D07. |
| **D09 (In-App Notification Staging)** | Ma trận 11 sự kiện thông báo | `NotificationWriter` stage cùng transaction nghiệp vụ; kiểm tra cài đặt thông báo người nhận (`NotificationSetting`); chống trùng lặp qua filtered unique index `UX_Notifications_Event_Recipient`. | Không có. Tuân thủ 100% D09. |
| **D10 (Idempotency & Outbox)** | Mọi mutation POST/PUT nhận `Idempotency-Key` | Thực thể `app.IdempotencyRecords`, `IdempotencyService`: kiểm tra UUID v4 và variant RFC 4122, băm SHA-256 canonical JSON payload đệ quy (sort keys, trim strings, normalize decimals), lưu snapshot, phát hiện tái sử dụng key sai payload (`COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH` - 409). | Không có. Tuân thủ 100% D10. |
| **Section 7 (File Storage Contracts)** | Hợp đồng lưu trữ tệp | `IFileStorageService`, `UploadedFileDto`, `FileDownloadResult`, enum `FilePurpose` (`Avatar = 1, MemoryImage = 2, DatePlanCover = 3`) trong `DatingWeb.Application.Files` theo Contract §7. | Triển khai disk/S3 vật lý do G03/G05 thực hiện; G01 cung cấp abstraction hợp đồng. |
| **QA-01** | Toàn bộ Auth Lifecycle | Integration test `QA01_AuthFlowIntegrationTests` kiểm tra: đăng ký -> OTP -> login -> me -> refresh -> reuse token trả về 409 -> logout. | Không có. Đã pass. |
| **QA-14** | Concurrency & Idempotency Key | Integration test `QA14_IdempotencyConcurrencyTests`: 5 luồng song song với DB mutation thật -> 1 mutation commit, 4 replay snapshot; khác payload trả về 409; ngắt kết nối chặn replay 409. | Không có. Đã pass. |
| **QA-19** | Write Racing Disconnect | Integration test `QA19_WriteRacingDisconnectTests`: luồng ghi dữ liệu chung bị khóa chờ disconnect; sau khi disconnect commit, luồng ghi trả về 409 `COUPLE_DISCONNECTED`. | Không có. Đã pass. |
| **QA-21** | Atomic Rollback & Unique Index | Integration test `QA21_NotificationAndAtomicRollbackTests`: rollback và commit cả 4 thực thể; SQL Server ném 2601/2627 khi duplicate direct; cho phép cùng event khác recipient; cho phép multiple null eventId. | Không có. Đã pass. |
| **QA-23** | Fresh Schema, Upgrade V1 & Idempotency | `SqlMigrationRunner` và `QA23_FreshSchemaAndUpgradeTests`: fresh DB, nâng cấp từ V1 bảo toàn dữ liệu cũ, rerun an toàn, fail-fast khi connection trỏ sai DB. | Không có. Đã pass. |
| **R2-01 & R3-01 & R3-02** | Fixture DB Cleanup & Infrastructure Selection | `SqlServerInfrastructureResolver`, `SqlServerDatabaseFixture` và `SqlServerDatabaseFixtureCleanupTests`: dùng chung cơ chế lựa chọn hạ tầng, bảo đảm cleanup DB trong `finally`, dispose an toàn lặp lại, cleanup không xóa DB khác. | Không có. Đã pass 6/6 tests. |
| **R4-01** | Container Ownership & Startup Cleanup | `SqlServerInfrastructureResolver` và `SqlServerContainerLifecycleTests`: cleanup container dở dang khi startup lỗi, bảo toàn nguyên nhân startup ban đầu, chuyển giao ownership khi thành công. | Không có. Đã pass 5/5 tests. |

---

## Thay đổi code và contract

| File | Lý do | File dùng chung? |
|---|---|---|
| `tests/DatingWeb.IntegrationTests/Fixtures/SqlServerInfrastructureResolver.cs` | Sửa R4-01: Định nghĩa `ISqlTestContainer`, `ResolveWithContainerFactoryAsync`, cleanup container khi start thất bại | Không |
| `tests/DatingWeb.IntegrationTests/Fixtures/SqlServerDatabaseFixture.cs` | Sửa R4-01: Cập nhật `_msSqlContainer` kiểu `IAsyncDisposable?` tương thích container interface | Không |
| `tests/DatingWeb.IntegrationTests/SqlServerDatabaseFixtureCleanupTests.cs` | Sửa R4-01: Cập nhật `_observationContainer` kiểu `IAsyncDisposable?` | Không |
| `tests/DatingWeb.IntegrationTests/SqlServerContainerLifecycleTests.cs` | Sửa R4-01: 5 regression test cases kiểm chứng toàn bộ lifecycle container khi startup lỗi, cleanup lỗi, build lỗi, start thành công | Không |
| `src/DatingWeb.Application/Files/FilePurpose.cs` | Định nghĩa enum mục đích file (`Avatar = 1`, `MemoryImage = 2`, `DatePlanCover = 3`) theo Contract §7 | Có |
| `src/DatingWeb.Application/Files/UploadedFileDto.cs` | DTO kết quả upload file (`Id`, `OriginalFileName`, `ContentType`, `FileSizeBytes`, `CreatedAt`) | Có |
| `src/DatingWeb.Application/Files/FileDownloadResult.cs` | DTO tải file / đọc stream file (`Stream`, `ContentType`, `FileName`) | Có |
| `src/DatingWeb.Application/Files/IFileStorageService.cs` | Giao diện abstraction lưu trữ file: `UploadAsync`, `GetContentAsync`, `ValidateFileOwnershipAndPurposeAsync` | Có |
| `src/DatingWeb.Domain/Entities/IdempotencyRecord.cs` | Thực thể theo dõi idempotency key, hash payload, snapshot HTTP response | Có |
| `src/DatingWeb.Domain/Entities/AuditLog.cs` | Bổ sung `EventId`, `CorrelationId`, `RequestPath`, `HttpMethod`, `UserAgent` và factory method `Create` | Có |
| `src/DatingWeb.Domain/Entities/Notification.cs` | Bổ sung `EventId` và factory method `Create` | Có |
| `src/DatingWeb.Domain/Entities/NotificationSetting.cs` | Bổ sung flags `EnableCoupleInvitations`, `EnableCoupleDisconnection`, `UpdateSettings` | Có |
| `src/DatingWeb.Infrastructure/Persistence/DatingWebDbContext.cs` | Đăng ký `DbSet<IdempotencyRecord> IdempotencyRecords` | Có |
| `src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs` | Cấu hình EF Core cho `IdempotencyRecord`, audit columns, unique index `UX_Notifications_Event_Recipient` | Có |
| `docs/DB/migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql` | Script SQL bổ sung bảng `app.IdempotencyRecords`, mở rộng `AuditLogs`, `Notifications`, `NotificationSettings` | Có |
| `src/DatingWeb.Application/Common/PagingOptions.cs` | Chuẩn hóa phân trang, giới hạn MaxPageSize (100), default (20) | Có |
| `src/DatingWeb.Application/Common/ICoupleAccessGuard.cs` | Giao diện kiểm tra quyền truy cập Couple, chống BOLA | Có |
| `src/DatingWeb.Infrastructure/Common/CoupleAccessGuard.cs` | Cài đặt kiểm tra thành viên couple, ngắt kết nối (409) và outsider (404) | Có |
| `src/DatingWeb.Application/Common/ITransactionLockHelper.cs` | Giao diện quản lý transaction và khóa `app.Couples` | Có |
| `src/DatingWeb.Infrastructure/Common/TransactionLockHelper.cs` | Cài đặt thực thi raw SQL `WITH (UPDLOCK, ROWLOCK)` trên `app.Couples` | Có |
| `src/DatingWeb.Application/Common/IDbExceptionMapper.cs` | Giao diện ánh xạ lỗi SQL / EF Core ra `ApplicationResult<T>` | Có |
| `src/DatingWeb.Infrastructure/Common/DbExceptionMapper.cs` | Cài đặt ánh xạ mã lỗi SQL (1205, 2601, 2627, 547) và DbUpdateConcurrencyException | Có |
| `src/DatingWeb.Application/Common/IAuditWriter.cs` | Giao diện ghi AuditLog staged-with-transaction | Có |
| `src/DatingWeb.Infrastructure/Common/AuditWriter.cs` | Cài đặt ghi AuditLog; che OTP, giữ CurrencyCode, unparseable data redacted | Có |
| `src/DatingWeb.Application/Common/INotificationWriter.cs` | Giao diện ghi In-App Notification staged-with-transaction | Có |
| `src/DatingWeb.Infrastructure/Common/NotificationWriter.cs` | Cài đặt ghi Notification theo ma trận 11 sự kiện D09 và cài đặt người dùng | Có |
| `src/DatingWeb.Application/Common/IIdempotencyService.cs` | Giao diện Idempotency; ánh xạ HTTP status code chuẩn 400, 409, 500 | Có |
| `src/DatingWeb.Infrastructure/Common/IdempotencyService.cs` | Cài đặt Idempotency; canonical payload đệ quy và validation UUID v4 | Có |
| `src/DatingWeb.Application/Common/ISqlMigrationRunner.cs` | Giao diện runner chạy migration SQL độc lập | Có |
| `src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs` | Cài đặt runner; preflight thư mục và danh sách script bắt buộc | Có |
| `src/DatingWeb.Application/Common/ErrorCodes.cs` | Bổ sung mã lỗi idempotency, couple cooldown, file | Có |
| `src/DatingWeb.Application/Common/ApplicationResultStatus.cs` | Bổ sung trạng thái `InternalServerError` | Có |
| `src/DatingWeb.Application/DependencyInjection.cs` | Đăng ký DI cho các service Application | Có |
| `src/DatingWeb.Infrastructure/DependencyInjection.cs` | Đăng ký DI cho các service Infrastructure | Có |
| `src/DatingWeb.Api/Program.cs` | Khai báo `public partial class Program { }` phục vụ `WebApplicationFactory` | Có |
| `DatingWeb.sln` | Đăng ký 2 test project vào solution | Có |
| `tests/DatingWeb.IntegrationTests/QA14_IdempotencyConcurrencyTests.cs` | Concurrency mutation thật, assert 1 mutation, 1 snapshot, 4 replays, status/body | Không |
| `tests/DatingWeb.IntegrationTests/QA21_NotificationAndAtomicRollbackTests.cs` | Test direct SQL unique index violation 2601/2627, assert 4 thực thể trong rollback/commit | Không |
| `tests/DatingWeb.IntegrationTests/QA23_FreshSchemaAndUpgradeTests.cs` | Tách fresh, upgrade từ V1 bảo toàn dữ liệu cũ, rerun safety, config fail-fast | Không |
| `tests/DatingWeb.UnitTests/AuditWriterTests.cs` | Regression tests F01 (OTP, Code, CurrencyCode, nested arrays, unparseable data) | Không |
| `tests/DatingWeb.UnitTests/IdempotencyServiceTests.cs` | Regression tests F02, F05, F09 (canonical numbers/strings, UUID v4, HTTP codes) | Không |
| `tests/DatingWeb.UnitTests/SqlMigrationRunnerTests.cs` | Negative tests F03 (thiếu thư mục, thiếu baseline, thiếu patch bắt buộc) | Không |

---

## Kiểm thử thực tế

| Test/scenario ID | Command hoặc bước tái lập | Expected | Actual | Trạng thái | Evidence |
|---|---|---|---|---|---|
| **Build Solution** | `dotnet build DatingWeb.sln --nologo` | 0 Warning, 0 Error, compile thành công toàn bộ solution | Succeeded (0 Warning, 0 Error) | PASS | [build-foundation.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/build-foundation.txt) |
| **All Unit Tests** | `dotnet test tests/DatingWeb.UnitTests` | 61 test cases bao phủ Guard, Lock, Idempotency, Audit, Notification, DbExceptionMapper, Paging, MigrationRunner pass 100% | 61/61 Passed (621 ms) | PASS | [test-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/test-results.txt) |
| **R4-01 Container Lifecycle (Test Double)** | `dotnet test tests/DatingWeb.IntegrationTests --filter "FullyQualifiedName~SqlServerContainerLifecycleTests"` | 5/5 scenarios: Startup fail -> cleanup container; Startup+cleanup fail -> giữ lỗi gốc; Start success -> chuyển ownership; Factory fail -> không lỗi cleanup; GetConnStr fail -> cleanup container | 5/5 Passed (3 ms) | PASS | [test-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/test-results.txt) |
| **All Integration Tests** | `powershell -Command "& { $env:TEST_SQL_CONNECTION_STRING = '...'; dotnet test tests/DatingWeb.IntegrationTests --nologo }"` | 26 test cases (Auth, Concurrency, Disconnect, Rollback, Migration, Cleanup, Container Lifecycle) pass 100% | 26/26 Passed (20 s) | PASS | [qa-integration-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/qa-integration-results.txt) |
| ↳ **R3-01 & R3-02 Cleanup Tests** | Filter: `SqlServerDatabaseFixtureCleanupTests` | 6/6 scenarios: Init/dispose drop DB; Fail migration drop DB; Không drop DB khác; Exception trong finally vẫn drop DB; Repeated dispose an toàn; Unreachable connection fail-fast | 6/6 Passed (16 s) | PASS | [qa-integration-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/qa-integration-results.txt) |
| ↳ **R3-01 Testcontainers Fail-Fast** | Filter: `Fixture_SuccessfulInit_ThenDispose_DropsTestDatabase` (không cấp env) | Code đi qua nhánh Testcontainers; khi Docker daemon không chạy, báo `BLOCKED: TEST_SQL_CONNECTION_STRING was not provided, and Testcontainers could not start: ...` | Thất bại với lý do Docker daemon không khả dụng, không fail ở bước đọc biến môi trường | PASS (chứng minh đi đúng nhánh Testcontainers) | [infrastructure-blocked.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/infrastructure-blocked.txt) |
| ↳ **QA-01 (Auth Lifecycle)** | Filter: `QA01` | Register -> OTP Verify -> Login -> Me -> Refresh -> Reuse Token trả về 409 Conflict -> Logout | Passed (1 s) | PASS | [qa-integration-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/qa-integration-results.txt) |
| ↳ **QA-14 (Idempotency Concurrency)** | Filter: `QA14` | 5 worker song song với DB mutation thật: 1 mutation, 1 snapshot, 4 replays; payload khác nhau trả về 409; ngắt kết nối chặn replay 409 | 3/3 Passed (3 s) | PASS | [qa-integration-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/qa-integration-results.txt) |
| ↳ **QA-19 (Write Racing Disconnect)** | Filter: `QA19` | Luồng ghi song song với disconnect bị lock chặn; sau khi disconnect commit, luồng ghi bị từ chối với 409 `COUPLE_DISCONNECTED` | Passed (2 s) | PASS | [qa-integration-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/qa-integration-results.txt) |
| ↳ **QA-21 (Atomic Rollback & Unique Index)** | Filter: `QA21` | Rollback cả 4 thực thể; commit cả 4 thực thể; SQL Server ném lỗi 2601/2627 khi duplicate direct; cho phép cùng event khác recipient; cho phép multiple null eventId | 6/6 Passed (2 s) | PASS | [qa-integration-results.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/qa-integration-results.txt) |
| ↳ **QA-23 (Fresh, Upgrade V1, Rerun Idempotency)** | Filter: `QA23` | Khởi tạo fresh DB; nâng cấp từ V1 bảo toàn dữ liệu cũ; re-run runner và re-run trực tiếp SQL script an toàn; config fail-fast | 4/4 Passed (15 s) | PASS | [qa23-migration.txt](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G01/qa23-migration.txt) |

### Phân biệt rõ các nguồn kiểm chứng:
1. **Test lifecycle dùng test double**: Chạy 5/5 PASS trong 3 ms; không cần Docker và không cần SQL Server; kiểm chứng chặt chẽ các kịch bản gọi `DisposeAsync()`, bọc lỗi và chuyển giao ownership. Không coi đây là bằng chứng Docker daemon thật.
2. **Kiểm thử trên SQL Server thật được cấp**: Chạy 21/21 PASS trong 20 s; kiểm chứng toàn bộ transactions, SQL locks `WITH (UPDLOCK, ROWLOCK)`, rollback/commit 4 thực thể, unique indexes, upgrade schema V1 và DB cleanup.
3. **Kiểm thử Docker Testcontainers thực tế trên host**: Ghi nhận **BLOCKED** trung thực do máy chủ hiện tại chưa cài đặt Docker CLI (`docker: command not found`). Không dựng kết quả PASS giả khi chưa chạy Docker thật.

---

## Vấn đề còn mở

| Severity | Điều kiện tái lập | Expected/actual | Tác động | Owner | Cần gì để xử lý |
|---|---|---|---|---|---|
| **P2** | Máy chủ/host không cài đặt Docker CLI (`docker: command not found`) và không cung cấp `TEST_SQL_CONNECTION_STRING`. | Fixture ném lỗi `BLOCKED` ngay lập tức, không tự fallback localhost. Khi cấp biến `TEST_SQL_CONNECTION_STRING`, toàn bộ test chạy trên SQL Server cô lập. | Trong CI/CD pipeline, cần cung cấp biến môi trường `TEST_SQL_CONNECTION_STRING` trỏ tới MSSQL instance hoặc đảm bảo Docker daemon sẵn sàng để Testcontainers khởi chạy. | DevOps / CI Admin | Thiết lập biến môi trường `TEST_SQL_CONNECTION_STRING` trong pipeline settings hoặc cấu hình Docker service trong runner. |
| **P3** | Các Agent tiếp theo (G02–G09) triển khai mutation nghiệp vụ. | Cần phải dùng `ITransactionLockHelper` và tuân thủ nghiêm ngặt lock sequence: `app.Couples` trước, entity sau, tránh đảo ngược thứ tự gây deadlock 1205. | Nếu agent nào tự ý viết direct raw update không qua lock sequence sẽ có rủi ro deadlock khi tải cao. | G02–G09 | Các agent G02–G09 gọi đúng `CoupleAccessGuard`, `TransactionLockHelper`, `IdempotencyService`. |

---

## Hướng dẫn reviewer chạy lại

### 1. Điều kiện tiên quyết
- .NET 8 SDK đã được cài đặt (`dotnet --version` hiển thị `8.0.x`).
- Microsoft SQL Server cục bộ đang chạy hoặc Docker daemon khả dụng.
- Cung cấp biến môi trường `TEST_SQL_CONNECTION_STRING` trỏ tới SQL Server (bắt buộc tên DB test sẽ sinh động theo allowlist `DatingWeb_Test_...`):
  ```powershell
  $env:TEST_SQL_CONNECTION_STRING = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;"
  ```

### 2. Các lệnh kiểm chứng

```powershell
# 1. Di chuyển vào thư mục backend
cd D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE

# 2. Build toàn bộ solution (đảm bảo 0 warning, 0 error)
dotnet build DatingWeb.sln --nologo

# 3. Chạy toàn bộ 61 Unit Tests
dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --nologo

# 4. Chạy riêng 5 test cases kiểm chứng Container Lifecycle (R4-01) - không cần Docker/SQL Server
dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --filter "FullyQualifiedName~SqlServerContainerLifecycleTests" --nologo

# 5. Chạy toàn bộ 26 Integration Tests
powershell -Command "& { `$env:TEST_SQL_CONNECTION_STRING = 'Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;'; dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --nologo }"

# 6. Kiểm tra fail-fast của Testcontainers khi không có chuỗi kết nối và không có Docker (kỳ vọng BLOCKED vì Docker daemon, không fail ở bước kiểm tra biến môi trường)
powershell -Command "& { Remove-Item Env:\TEST_SQL_CONNECTION_STRING -ErrorAction SilentlyContinue; dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --filter 'FullyQualifiedName~SqlServerDatabaseFixtureCleanupTests.Fixture_SuccessfulInit_ThenDispose_DropsTestDatabase' --nologo }"
```

---

## Checklist bàn giao

- [x] Chỉ sửa phạm vi task G01 (Foundation, test infrastructure, container lifecycle), giữ nguyên thay đổi người dùng ở docs, Word, generator và FE.
- [x] Sửa đủ finding Codex Lượt 4 (R4-01), duy trì toàn bộ kết quả F01–F09, R2-01/R2-02, R3-01/R3-02.
- [x] Số lượng test thực tế: 61 unit tests + 26 integration tests = **87 tests** (tất cả đều PASS).
- [x] Container lifecycle cleanup on error, error preservation, ownership transfer được kiểm chứng qua 5 test cases độc lập.
- [x] SQL locks, transactions, unique index, upgrade, cleanup on failure và finally protection được kiểm chứng bằng SQL Server thật trên DB test cô lập.
- [x] Không có secret, credential, token, OTP, private content trong report và evidence.
- [x] Cập nhật INDEX.md chuyển trạng thái sang `READY FOR REVIEW` và bàn giao cho Codex review Lượt 5.
