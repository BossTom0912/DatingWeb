# G02 Vòng đời cặp đôi (Couple Lifecycle)

## Thông tin bàn giao

- Ngày/giờ và timezone: 2026-11-25 18:35 (ICT, UTC+7)
- Agent/task/lượt: G02 - Vòng đời cặp đôi (Lượt 4)
- Branch/worktree: main (workspace `d:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE`)
- Baseline commit và dependency đã review: `d4593dec663d234831daab73fe48f942f34f5291` & G01 nền tảng (`2026-11-20-01-g01-core-idempotency-audit-settings.sql`, `TransactionLockHelper`, `NotificationWriter`, `AuditWriter`, `DbExceptionMapper`, `CoupleAccessGuard`, `PagingOptions`).
- Commit của task hoặc đường dẫn/phạm vi working diff: Working diff tại `src/BE` (xem `git status --short`)
- Trạng thái thực hiện: `READY FOR REVIEW`
- Review của Codex: Đang chờ Codex re-review Lượt 4 sau khi đã khắc phục triệt để 3 findings L3 (`G02-L3-F01` đến `G02-L3-F03`) và duy trì bảo vệ toàn bộ findings các lượt trước. Agent không tự điền Đạt/PASS.

---

## Tổng kết xử lý 3 Findings từ Codex Re-Review Lượt 3 (Lượt 3 -> Lượt 4)

| Finding ID | File & Method đã sửa | Nguyên nhân gốc | Cách sửa đã thực hiện | Regression Test tương ứng | Kết quả & Evidence |
|---|---|---|---|---|---|
| **G02-L3-F01** [P1] Context sau khóa có thể thuộc couple khác | `src/DatingWeb.Infrastructure/Couples/CoupleService.cs`<br>(`CreateDisconnectionRequestAsync`) | Method lookup `CoupleId` A ngoài transaction, acquire khóa couple A, rồi gọi `GetActiveCoupleContextAsync(userId)`. Nếu user bị disconnect khỏi A và reconnect sang B trong khoảng chờ, method khóa A nhưng thực hiện mutation trên B, bypass mutex của couple B và có thể gây deadlock SQL 1205. | Sau khi lấy khóa trên `activeCoupleLookup.CoupleId`, gọi `GetActiveCoupleContextAsync` và kiểm tra ràng buộc nghiêm ngặt: nếu `context.Value.CoupleId != activeCoupleLookup.CoupleId`, lập tức rollback transaction và trả về `409 Conflict (CommonConflict)`, thông báo context couple đã thay đổi. Ngăn chặn tuyệt đối việc ghi đè hay tạo request trên couple mới khi chỉ giữ khóa couple cũ. | `QA02_G02_L3_F01_Race_CreateDisconnection_ContextChangedAfterLock_ReturnsConflict_NoDeadlock` (Integration test: tạm dừng Create trên Couple 1 qua lock hook, disconnect Couple 1, reconnect User A vào Couple 2, tạo request hợp lệ trên Couple 2, cho Create cũ tiếp tục). | **PASS** (Task cũ trả về Conflict 409, 0 SQL 1205, Couple 2 hoàn toàn không bị ảnh hưởng, không trùng lặp request/audit)<br>`AgentReport/evidence/G02/L4/qa-integration-results.txt` |
| **G02-L3-F02** [P2] Respond bỏ qua expiry của PartnerRejected | `src/DatingWeb.Infrastructure/Couples/CoupleService.cs`<br>(`RespondToDisconnectionRequestAsync`) | Tại Lượt 3, kiểm tra `request.Status != PendingPartnerApproval` được đặt trước khối `ExpireRequestInlineAsync`. Trạng thái `PartnerRejected` vẫn `IsOpen = true` và được phép expire khi `now >= ExpiresAt`, nhưng bị từ chối với Conflict `RequestNotPending` trước khi đến logic inline expiry. | Đưa khối kiểm tra inline expiry cho các trạng thái đủ điều kiện (`PendingPartnerApproval` HOẶC `PartnerRejected` khi `now >= ExpiresAt`) lên thực thi **TRƯỚC** khi từ chối transition `request.Status != PendingPartnerApproval`. Nếu `PartnerRejected` đã quá hạn, request được chuyển Expired nguyên tử (persisted `IsOpen = false`, audit `Couple.DisconnectionRequest.Expired`, notification cho 2 bên). Nếu chưa quá hạn, request bị từ chối 409 và giữ nguyên `PartnerRejected`, `IsOpen = true`. | `QA02_G02_L3_F02_Respond_PartnerRejected_HandlesExpiryCorrectly`<br>`G02_L3_F02_Respond_PartnerRejected_Expired_ExpiresInlineAndReturnsConflict`<br>`G02_L3_F02_Respond_PartnerRejected_NotExpired_ReturnsConflictNotPending` | **PASS** (Part A: Quá hạn chuyển Expired, IsOpen=false, 1 audit, 2 notifications, gọi lại không duplicate; Part B: Chưa quá hạn giữ nguyên PartnerRejected, IsOpen=true)<br>`AgentReport/evidence/G02/L4/qa-integration-results.txt`<br>`AgentReport/evidence/G02/L4/test-results.txt` |
| **G02-L3-F03** [P2] Regression test GET chưa thực sự tạo race | `tests/DatingWeb.IntegrationTests/QA02_CoupleLifecycleIntegrationTests.cs`<br>(`QA02_G02_L2_F04_Race_GetReadsFirst_WorkerCommitsExpiry_GetTakesLock_FreshRowVersion`) | Test L3 await processor hoàn tất rồi mới gọi GET. Khi GET chạy, request đã `IsOpen = false` từ trước, nên GET trả 404 ngay tại truy vấn đầu mà không chạy qua điểm lock/reload RowVersion. Test không chứng minh được việc giải quyết lỗi stale tracked entity. | Viết lại test với cơ chế điều phối chính xác: 1. Tạo test decorator `HookedTransactionLockHelper` bọc `ITransactionLockHelper` thật.<br>2. Khởi động GET trên DbContext riêng. GET hoàn tất truy vấn initial read `AsNoTracking` rồi dừng lại tại hook trước khi lấy couple lock.<br>3. Barrier báo cho luồng chính chạy worker expiry processor trên DbContext riêng và commit expiry xuống SQL Server thật.<br>4. Thả cho GET tiếp tục lấy khóa SQL thật, thực hiện `ChangeTracker.Clear()` và reload `freshRequest` từ DB.<br>5. GET thấy request đã Expired, rollback nhẹ nhàng và trả về 404. | `QA02_G02_L2_F04_Race_GetReadsFirst_WorkerCommitsExpiry_GetTakesLock_FreshRowVersion` | **PASS** (Chứng minh GET hoàn tất initial read trước khi worker chạy, worker xử lý đúng 1 request, GET không ném `DbUpdateConcurrencyException`, trả về 404 chuẩn contract, đúng 1 audit expiry và 2 notifications)<br>`AgentReport/evidence/G02/L4/qa-integration-results.txt` |

---

## Lịch sử 5 Findings từ Codex Review Lượt 2 (được duy trì bảo vệ)

| Finding ID | File & Method đã sửa | Tóm tắt nguyên nhân & cách xử lý Lượt 2 | Trạng thái bảo vệ Lượt 4 |
|---|---|---|---|
| **G02-L2-F01** [P1] Create vẫn đọc active context trước couple lock | `CoupleService.cs` | Tách lookup non-locking CoupleId ngoài tx; mở tx Serializable và couple lock đầu tiên; re-verify context dưới lock. | **Bảo vệ và hoàn thiện ở L3-F01** (ràng buộc context ID trùng locked ID) |
| **G02-L2-F02** [P1] Hai Send đồng thời vẫn gây deadlock | `CoupleInvitationService.cs` | Bổ sung `AcquireUserPairLocksAsync` khóa user pair canonical `min(A, B)` -> `max(A, B)` trên `app.Users` trước khi check duplicate; bắt 1205 map về Conflict. | **Bảo vệ toàn vẹn** |
| **G02-L2-F03** [P1] Cancel và Reject cạnh tranh vẫn gây deadlock vì khóa 2 user khác nhau | `CoupleInvitationService.cs` | Thống nhất thứ tự khóa phân cấp (user pair canonical -> invitation row lock) cho mọi mutation invitation. | **Bảo vệ toàn vẹn** |
| **G02-L2-F04** [P2] freshRequest dùng stale tracked entity và RowVersion từ query tracking ban đầu | `CoupleService.cs` | Initial read AsNoTracking; dưới couple lock gọi `ChangeTracker.Clear()` trước khi reload freshRequest từ DB. | **Bảo vệ và hoàn thiện ở L3-F03** (viết lại race test điều phối thực sự) |
| **G02-L2-F05** [P2] Former member bị coi là outsider sau disconnect | `CoupleService.cs` | Phân biệt outsider (404 BOLA) vs cựu thành viên (409 CommonConflict per §4.6 / NotPending / NotEscalatable). | **Bảo vệ toàn vẹn** |

---

## Lịch sử 9 Findings từ Codex Review Lượt 1 (được duy trì bảo vệ)

| Finding ID | File & Method đã sửa | Tóm tắt nguyên nhân & cách xử lý Lượt 1 | Trạng thái bảo vệ Lượt 4 |
|---|---|---|---|
| **G02-01** [P1] Thống nhất thứ tự khóa couple trước khi đọc request | `CoupleService.cs` | Thống nhất thứ tự khóa chuẩn `WITH (UPDLOCK, ROWLOCK)` trên couple trước khi đọc và mutation request. | **Bảo vệ toàn vẹn** |
| **G02-02** [P1] Không để ChangeTracker của item thất bại được lưu bởi item kế tiếp | `CoupleDisconnectionExpiryProcessor.cs` | Bổ sung `finally { _dbContext.ChangeTracker.Clear(); }` cho từng item trong batch. | **Bảo vệ toàn vẹn** |
| **G02-03** [P1] Chuyển invitation quá hạn khỏi Pending trước khi cho gửi lại | `CoupleInvitationService.cs` | Wrap `SendAsync` trong Serializable, chuẩn hóa expired invitations trước khi check duplicate và chèn mới. | **Bảo vệ toàn vẹn** |
| **G02-04** [P2] Tuần tự hóa expiry được kích hoạt từ GET | `CoupleService.cs` | Inline expiry của GET chạy qua tx Serializable + couple lock + re-reading state DB. | **Bảo vệ toàn vẹn** |
| **G02-05** [P2] Xử lý request quá hạn trước khi kiểm tra `IsOpen` trong Create | `CoupleService.cs` | Expire inline request quá hạn dưới couple lock trước khi check duplicate trong Create. | **Bảo vệ toàn vẹn** |
| **G02-06** [P2] Ghi đủ event `Invitation.Expired` khi invitation chuyển sang Expired | `CoupleInvitationService.cs` | Tạo helper dùng chung `ExpireInvitationInternalAsync` phát notification + audit log. | **Bảo vệ toàn vẹn** |
| **G02-07** [P2] Phát event `Invitation.Cancelled` cho từng invitation bị tự động hủy | `CoupleInvitationService.cs`, `CoupleService.cs` | Duyệt qua từng pending invitation bị hủy để stage notification và audit log độc lập. | **Bảo vệ toàn vẹn** |
| **G02-08** [P2] Kiểm tra visibility/membership theo D02 trước khi trả lỗi requester-only trong Withdraw | `CoupleService.cs` | Kiểm tra membership trước khi trả 403 requester-only để ngăn chặn BOLA enumeration. | **Bảo vệ toàn vẹn** |
| **G02-09** [P2] Validate cấu hình `RequestExpiryDays > 0` và `AdminRejectCooldownDays > 0` khi khởi động | `DependencyInjection.cs` | Validate options lúc DI startup bằng `.ValidateOnStart()`. | **Bảo vệ toàn vẹn** |

---

## Thay đổi code và contract

| File | Lý do thay đổi | File dùng chung? |
|---|---|---|
| `src/DatingWeb.Infrastructure/Couples/CoupleService.cs` | L3-F01: Ràng buộc context CoupleId sau khóa phải trùng CoupleId đã khóa; nếu đổi trả về `409 Conflict (CommonConflict)`; L3-F02: Chuyển khối inline expiry của `(PendingPartnerApproval \|\| PartnerRejected)` lên trước khi từ chối transition trong `RespondToDisconnectionRequestAsync` | Có |
| `tests/DatingWeb.UnitTests/CoupleLifecycleUnitTests.cs` | Bổ sung 2 unit tests mới kiểm tra L3-F02 (`PartnerRejected` đã hết hạn chuyển Expired; chưa hết hạn giữ nguyên `PartnerRejected`) | Không |
| `tests/DatingWeb.IntegrationTests/QA02_CoupleLifecycleIntegrationTests.cs` | Bổ sung `HookedTransactionLockHelper`; viết lại `QA02_G02_L2_F04` với race barrier điều phối thực sự (L3-F03); bổ sung `QA02_G02_L3_F01` (Create race với disconnect/reconnect) và `QA02_G02_L3_F02` (Respond PartnerRejected expiry) | Không |

---

## Kết quả kiểm thử Lượt 4

| Nhóm kiểm thử | Command thực thi | Số lượng test | Kết quả | Evidence |
|---|---|---|---|---|
| **Couple Lifecycle Unit Tests** | `dotnet test tests/DatingWeb.UnitTests --filter "FullyQualifiedName~CoupleLifecycleUnitTests"` | 34 tests | **34/34 PASS** | `AgentReport/evidence/G02/L4/test-results.txt` |
| **Toàn bộ Unit Tests Suite** | `dotnet test tests/DatingWeb.UnitTests` | 95 tests | **95/95 PASS** | `AgentReport/evidence/G02/L4/test-results.txt` |
| **QA-02 Couple Lifecycle Integration Tests** | `dotnet test tests/DatingWeb.IntegrationTests --filter "FullyQualifiedName~QA02_CoupleLifecycleIntegrationTests"` | 22 tests | **22/22 PASS** | `AgentReport/evidence/G02/L4/qa-integration-results.txt` |
| **QA-23 Fresh Schema & Upgrade Migration** | `dotnet test tests/DatingWeb.IntegrationTests --filter "FullyQualifiedName~QA23"` | 4 tests | **4/4 PASS** | `AgentReport/evidence/G02/L4/qa23-migration.txt` |
| **Toàn bộ Integration Tests Suite** | `dotnet test tests/DatingWeb.IntegrationTests` | 48 tests | **48/48 PASS** | `AgentReport/evidence/G02/L4/qa-integration-results.txt` |
| **Tổng cộng Test Suite** | Unit + Integration Tests | **143 tests** | **143/143 PASS** (0 Failed, 0 Skipped) | Đầy đủ trong thư mục `evidence/G02/L4/` |

---

## Môi trường kiểm thử

- **Database engine**: Microsoft SQL Server (local instance `MSSQLSERVER`, kết nối qua Windows Authentication: `Server=localhost;Database=master;Integrated Security=True;TrustServerCertificate=True;`).
- **Cơ chế cô lập**: Từng integration test run tự động tạo database riêng biệt dạng `DatingWeb_Test_{guid}`, chạy toàn bộ preflight migration và tự động drop database trong khối `finally` sau khi test xong.
- **Clock control**: Sử dụng `Microsoft.Extensions.Time.Testing.FakeTimeProvider` để điều khiển thời gian tức thì, không dùng `Thread.Sleep`.
- **Redaction**: Không chứa secret, connection string nhạy cảm, hay credential trong report và evidence.

---

## Vấn đề còn mở

| Severity | Điều kiện tái lập | Expected/actual | Tác động | Owner | Cần gì để xử lý |
|---|---|---|---|---|---|
| P2 | Môi trường không có Docker daemon chạy trên host Windows | `Testcontainers` báo Docker unavailable; fixture tự động fallback sử dụng `TEST_SQL_CONNECTION_STRING` trỏ tới local SQL Server instance | Không ảnh hưởng đến độ tin cậy của test vì toàn bộ 48 integration tests đều chạy trực tiếp trên SQL Server thật | Backend Team | Sử dụng `TEST_SQL_CONNECTION_STRING` trên máy trạm dev |

---

## Hướng dẫn reviewer chạy lại

1. **Prerequisites**:
   - .NET 8 SDK (`dotnet --version` >= 8.0.x).
   - SQL Server local instance:
     ```powershell
     $env:TEST_SQL_CONNECTION_STRING="Server=localhost;Database=master;Integrated Security=True;TrustServerCertificate=True;"
     ```

2. **Build solution**:
   ```powershell
   dotnet build DatingWeb.sln --nologo
   ```
   *Kỳ vọng*: 0 Warning(s), 0 Error(s).

3. **Chạy Unit Tests**:
   ```powershell
   dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj -v normal --nologo
   ```
   *Kỳ vọng*: 95/95 passed.

4. **Chạy QA-02 Couple Lifecycle Integration Tests (22 tests bao gồm L1, L2, L3 findings & race tests)**:
   ```powershell
   [System.Environment]::SetEnvironmentVariable('TEST_SQL_CONNECTION_STRING', 'Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;', 'Process'); dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --filter "FullyQualifiedName~QA02_CoupleLifecycleIntegrationTests" -v normal --nologo
   ```
   *Kỳ vọng*: 22/22 passed.

5. **Chạy QA-23 Fresh Schema & Upgrade Migration (4 tests)**:
   ```powershell
   [System.Environment]::SetEnvironmentVariable('TEST_SQL_CONNECTION_STRING', 'Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;', 'Process'); dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --filter "FullyQualifiedName~QA23" -v normal --nologo
   ```
   *Kỳ vọng*: 4/4 passed.

6. **Chạy toàn bộ Integration Tests Suite (48 tests)**:
   ```powershell
   [System.Environment]::SetEnvironmentVariable('TEST_SQL_CONNECTION_STRING', 'Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;', 'Process'); dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj -v normal --nologo
   ```
   *Kỳ vọng*: 48/48 passed.

---

## Checklist bàn giao Lượt 4

- [x] Đã khắc phục triệt để 3/3 findings Lượt 3 (`G02-L3-F01` đến `G02-L3-F03`).
- [x] Duy trì bảo vệ toàn bộ findings Lượt 1 (9 findings) và Lượt 2 (5 findings).
- [x] Viết lại test `QA02_G02_L2_F04` với cơ chế lock hook điều phối race thực sự giữa GET và Worker Expiry.
- [x] Bổ sung regression race tests `QA02_G02_L3_F01` và `QA02_G02_L3_F02` trên SQL Server cô lập thật.
- [x] Bổ sung 2 unit tests mới trong `CoupleLifecycleUnitTests.cs`.
- [x] Bảo toàn toàn bộ thay đổi chưa commit của người dùng trong docs, Word, generator và FE.
- [x] Không git reset, stash, commit hoặc push.
- [x] Không tự đánh dấu Codex review PASS (ghi nhận `READY FOR REVIEW`, chờ Codex re-review Lượt 4).
- [x] Cập nhật đầy đủ file report `AgentReport/G02-couple-lifecycle.md` và `AgentReport/INDEX.md`.
- [x] Không chứa secret hay credential trong code, test hay báo cáo.
