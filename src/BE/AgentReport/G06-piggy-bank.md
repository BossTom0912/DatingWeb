# G06 Piggy Bank Backend

## Thông tin bàn giao

- Ngày/giờ và timezone: 2026-11-28 14:48 (`Asia/Ho_Chi_Minh`, UTC+07:00)
- Agent/task/lượt: Gemini G06 (Piggy Bank Backend Engineer) — Đợt 3, Lượt 1
- Branch/worktree: `g05-date-planner-tom` (working tree có chỉnh sửa G06 chưa commit; giữ nguyên toàn bộ commit và working tree hiện có)
- Baseline commit và dependency đã review:
  - `HEAD` hiện tại: `5a9c2f3` (`feat(be): implement G05 Date Planner with L1 fixes (incl. G03/G04 workspace)`)
  - Commit dependency G01/G02: `4ab1921` (`Merge reviewed G02 lifecycle and current workspace backup`) / `4132727` (`feat: snapshot foundation and reviewed couple lifecycle`)
- Commit của task hoặc đường dẫn/phạm vi working diff: Chưa tạo commit (theo quy định không auto-commit); working diff BE chỉ gồm các file G06 trong `src/DatingWeb.Domain`, `src/DatingWeb.Contracts`, `src/DatingWeb.Application`, `src/DatingWeb.Infrastructure`, `src/DatingWeb.Api`, `docs/DB/migrations/2026-11-20-06-g06-piggy-bank.sql`, `tests/DatingWeb.UnitTests`, `tests/DatingWeb.IntegrationTests`, và báo cáo/evidence dưới `AgentReport/`.
- Trạng thái thực hiện: `READY FOR REVIEW`
- Review của Codex: chưa review.

## Kết quả và phạm vi

Triển khai đầy đủ nghiệp vụ **G06 Piggy Bank** theo mô hình **manual ledger** (không chuyển tiền thật, chỉ cho phép couple ghi nhận biến động số dư thủ công), tuân thủ D02/D06/D07/D09/D10, delivery contract Phase 1–2, và quy chuẩn G01–G02. Chỉ triển khai 7 endpoints trong contract; **không** thêm API sửa/xóa giao dịch ledger (`PUT/DELETE transactions`) và **không** thêm API mở lại goal (`reopen`) sau khi `Completed` hoặc `Archived`.

| Requirement/decision/UC/AC | API/flow | Đã làm | Chưa làm/sai lệch |
|---|---|---|---|
| D06 Manual Ledger & Negative Rejection | `POST /api/piggy-bank/goals/{id}/transactions` | Input `Amount > 0` (`decimal(18,2)`, tối đa 2 chữ số thập phân); `Amount <= 0` hoặc JSON amount không hợp lệ trả `400 PIGGY_AMOUNT_INVALID`. Chỉ hỗ trợ `Contribution` (`+`), `Withdrawal` (`-`), `Adjustment` (`Increase` `+` / `Decrease` `-`). | Không có. |
| D06 Adjustment Direction & Reason | `POST /api/piggy-bank/goals/{id}/transactions`, `GET .../transactions`, Script 06 | Bổ sung `PiggyBankAdjustmentDirection` (`Increase = 1`, `Decrease = 2`) vào entity/DB (`AdjustmentDirection TINYINT NULL`). `Adjustment` bắt buộc có `adjustmentDirection` và `note` khác rỗng/whitespace; `Contribution`/`Withdrawal` từ chối `adjustmentDirection != null`. | Không có. |
| D06 Ledger Reconciliation | `PiggyBankTransaction.ReconcileBalance`, Script 06 preflight `51012` | `GetSignedDelta` / `ComputeSignedDelta` chuẩn hóa dấu theo `(Type, AdjustmentDirection)`; Script 06 đối chiếu `CurrentAmount` vs tổng ký ledger trước khi siết CHECK constraints và **không** tự sửa dữ liệu lệch cũ. | Không có. |
| D07 Currency Lock | `PUT /api/piggy-bank/goals/{id}` | Mã tiền tệ 3 chữ cái ASCII in hoa `[A-Z]{3}` được sửa khi `TransactionCount == 0`; khi đã có ít nhất 1 giao dịch trong ledger, giữ nguyên mã cũ cho phép, đổi mã khác bị chặn với `409 PIGGY_GOAL_CURRENCY_LOCKED` (`isCurrencyLocked = true`). | Không có. |
| D07 Goal Lifecycle & Status Preservation | `POST /goals`, `PUT /goals/{id}`, `POST /goals/{id}/archive`, `POST /goals/{id}/transactions` | Tạo goal luôn `Active` (`CurrentAmount = 0`). Đạt `CurrentAmount >= TargetAmount` chuyển sang `Completed`. Cập nhật goal `Active` khiến `CurrentAmount >= TargetAmount` chuyển sang `Completed`; goal đã `Completed` giữ nguyên `Completed` ngay cả khi tăng `TargetAmount` hoặc rút tiền lúc option cho phép. `Archived` chặn cả `PUT`, `archive` lặp, và `POST transactions` (`409 PIGGY_GOAL_ARCHIVED`). | Không có. |
| D06 / D07 `PiggyBankOptions` Exceptions | `PiggyBankOptions` (`AllowOverTargetContribution`, `AllowCompletedGoalTransaction`) | Mặc định cả 2 đều `false` trong `PiggyBankOptions` và `appsettings*.json`: vượt target trả `409 PIGGY_AMOUNT_EXCEEDS_TARGET`, giao dịch vào goal `Completed` trả `409 PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED`, âm số dư luôn trả `409 PIGGY_CURRENT_AMOUNT_NEGATIVE`. Khi cấu hình từng flag = `true`, hành vi mở khóa khớp spec. | Không có. |
| D02 / QA-17 Optimistic Concurrency (`RowVersion`) | `PUT /goals/{id}`, `POST /goals/{id}/archive`, `POST /goals/{id}/transactions` | Bắt buộc `expectedRowVersion` (Base64 hợp lệ); thiếu/sai format trả `400`. So sánh cố định thời gian (`CryptographicOperations.FixedTimeEquals`) với row đang giữ khóa `UPDLOCK, ROWLOCK`; lệch version trả `409 PIGGY_GOAL_CONCURRENCY_CONFLICT`, không ghi ledger và không tự retry. Response trả về `RowVersion` mới do SQL Server sinh. | Không có. |
| D09 / QA-14 Idempotency Key & Snapshot Replay | `POST /api/piggy-bank/goals/{id}/transactions` | Bắt buộc duy nhất 1 header `Idempotency-Key` UUID v4. Kiểm tra quyền/trạng thái couple active **trước** replay (`CheckOrReplayAsync` callback). Same key + same canonical payload (kể cả khi `RowVersion` DB đã đổi ở giao dịch khác) replay nguyên trạng `201 Created` với `RowVersion` mới lúc ghi nhận kèm header `X-Cache-Lookup: HIT-IDEMPOTENT`, không trừ/cộng lại balance. Đổi payload cùng key trả `409 COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH`. | Không có. |
| D10 / QA-18 / QA-19 Ownership, BOLA, History & Disconnect Race | Toàn bộ 7 endpoints, `AuthPolicies.CanManageOwnPiggyBank` | User chưa ghép cặp, outsider (couple khác), `ADMIN`/`MANAGER` đọc/ghi đều nhận `404` (`COUPLE_NOT_FOUND` hoặc `PIGGY_GOAL_NOT_FOUND`). Former member sau disconnect vẫn đọc được history qua `GET /goals?coupleId=...`, `GET /goals/{id}`, `GET /goals/{id}/transactions`; mọi lệnh ghi sau disconnect (kể cả replay idempotent) trả `409 COUPLE_DISCONNECTED_READONLY`. Reconnect sang Couple 2 hoàn toàn cô lập với Couple 1. | Không có. |
| QA-23 Script 06 Schema & Preflight | `docs/DB/migrations/2026-11-20-06-g06-piggy-bank.sql`, `SqlMigrationRunner` | Bổ sung cột `AdjustmentDirection TINYINT NULL`, preflight errors `51009`..`51012` báo lỗi mà không mutate legacy data, CHECK constraints trên `PiggyBankGoals` và `PiggyBankTransactions` (tránh `UNKNOWN` trong SQL). Idempotent khi chạy lại nhiều lần. | Không có. |
| Phase 2/3 Reminder Notification Worker | Notification / background reminders | Theo phạm vi Phase 2 G06 chỉ quản lý goals/ledger & audit log; reminder notification (`EnablePiggyBankReminder`) thuộc phạm vi G07 / Phase sau. | Thuộc G07 / Phase sau (out of G06 scope). |

## Thay đổi code và contract

| File | Lý do | File dùng chung? |
|---|---|---|
| `src/DatingWeb.Domain/Enums/PiggyBankAdjustmentDirection.cs` | Enum `Increase = 1`, `Decrease = 2` cho giao dịch `Adjustment`. | Không (mới) |
| `src/DatingWeb.Domain/Entities/PiggyBankGoal.cs` | Thêm `Create`, `UpdateDetails`, `Archive`, `ApplyTransaction`, `AdvanceRowVersionForNonSqlProvider`, hằng `MaxNameLength`, `CurrencyCodeLength`, `MaxMoneyAmount`. | Không (G06 entity) |
| `src/DatingWeb.Domain/Entities/PiggyBankTransaction.cs` | Thêm `AdjustmentDirection`, `Create`, `GetSignedDelta`, `ComputeSignedDelta`, `ReconcileBalance`, `MaxNoteLength`. | Không (G06 entity) |
| `src/DatingWeb.Contracts/PiggyBank/PiggyBankContracts.cs` | Request/query/response DTO cho 7 endpoints Piggy Bank. | Không (mới) |
| `src/DatingWeb.Application/Common/ErrorCodes.cs` | Bổ sung 3 hằng lỗi Piggy Bank: `PiggyGoalCurrencyLocked`, `PiggyAmountExceedsTarget`, `PiggyCoupleReadonly` (runtime disconnect ghi trả `CoupleDisconnectedReadonly` nhất quán với G02–G05). | Có (dùng chung toàn BE; chỉ append 3 constants Piggy Bank) |
| `src/DatingWeb.Application/PiggyBank/PiggyBankOptions.cs` | Options `AllowOverTargetContribution = false`, `AllowCompletedGoalTransaction = false`. | Không (mới) |
| `src/DatingWeb.Application/PiggyBank/IPiggyBankService.cs` | Interface `IPiggyBankService` và `PiggyBankTransactionOutcome`. | Không (mới) |
| `src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs` | Cấu hình `AdjustmentDirection` (`tinyint`) và CHECK constraints `CK_PiggyBankGoals_*`, `CK_PiggyBankTransactions_*` khớp Script 06. | Có (mapping EF dùng chung; chỉ chỉnh phần `PiggyBankGoalConfiguration` và `PiggyBankTransactionConfiguration`) |
| `src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs` | Thêm `2026-11-20-06-g06-piggy-bank.sql` vào `mandatoryPatches` trong `PreflightScripts`. | Có (migration runner; chỉ thêm 1 entry Script 06) |
| `src/DatingWeb.Infrastructure/PiggyBank/PiggyBankService.cs` | Toàn bộ business logic 7 operations, locking, RowVersion, idempotency, audit log, options. | Không (mới) |
| `src/DatingWeb.Infrastructure/DependencyInjection.cs` | Bind + `ValidateOnStart` cho `PiggyBankOptions` và đăng ký `IPiggyBankService` -> `PiggyBankService`. | Có (DI container; chỉ thêm 4 dòng cho Piggy Bank) |
| `src/DatingWeb.Api/Controllers/PiggyBankController.cs` | Controller `api/piggy-bank` với policy `CanManageOwnPiggyBank`, validate header `Idempotency-Key`, đọc raw JSON qua `IHttpRequestBodyDetectionFeature`, map `PIGGY_AMOUNT_INVALID`, set `X-Cache-Lookup: HIT-IDEMPOTENT`. | Không (mới) |
| `src/DatingWeb.Api/appsettings.json` | Thêm section `"PiggyBank"` với cả 2 option = `false`. | Có (config mặc định; chỉ thêm key `"PiggyBank"`, không secret) |
| `src/DatingWeb.Api/appsettings.Development.json` | Thêm section `"PiggyBank"` với cả 2 option = `false`. | Có (config Dev; chỉ thêm key `"PiggyBank"`, không secret) |
| `docs/DB/migrations/2026-11-20-06-g06-piggy-bank.sql` | Script migration 06: thêm cột `AdjustmentDirection`, preflight `51009`..`51012`, CHECK constraints idempotent. | Không (mới) |
| `tests/DatingWeb.UnitTests/SqlMigrationRunnerTests.cs` | Cập nhật `PreflightScripts_AllMandatoryFilesPresent_Passes` và thêm `PreflightScripts_MissingG06Patch_ThrowsFileNotFoundException`. | Có (test suite G01–G06; chỉ thêm check Script 06) |
| `tests/DatingWeb.UnitTests/PiggyBankUnitTests.cs` | Unit tests ledger math, domain status/options, service currency-lock/RowVersion, controller JSON/replay header. | Không (mới) |
| `tests/DatingWeb.IntegrationTests/QA23_FreshSchemaAndUpgradeTests.cs` | Cập nhật số lượng `SchemaVersions` từ 8 lên 9, kiểm tra schema/data upgrade V1 + rerun Script 06, thêm `QA23_Script06_PreflightFailures_ReportDiscrepancyWithoutMutatingLegacyData`. | Có (test migration QA-23; chỉ mở rộng cho Script 06) |
| `tests/DatingWeb.IntegrationTests/QA09_10_14_16_17_18_19_PiggyBankIntegrationTests.cs` | 5 real SQL Server integration tests covering QA-09, QA-10, QA-14, QA-16, QA-17, QA-18, QA-19. | Không (mới) |

- **Endpoint/method và DTO/error mới hoặc thay đổi:**
  - `GET /api/piggy-bank/goals` (`PiggyBankGoalQuery`: `status`, `includeArchived`, `coupleId`, `search`, `keyword`, `sortBy`, `sortDirection`) -> `200 OK` `ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>` (mặc định ẩn `Archived` trừ khi `includeArchived=true` hoặc `status=Archived`).
  - `GET /api/piggy-bank/goals/{id:guid}` -> `200 OK` `ApiResponse<PiggyBankGoalDetailResponse>` (gồm `transactionCount`, `isCurrencyLocked`, `rowVersion`).
  - `POST /api/piggy-bank/goals` (`CreatePiggyBankGoalRequest`) -> `201 Created` `ApiResponse<PiggyBankGoalDetailResponse>`.
  - `PUT /api/piggy-bank/goals/{id:guid}` (`UpdatePiggyBankGoalRequest` với `expectedRowVersion`) -> `200 OK` `ApiResponse<PiggyBankGoalDetailResponse>`.
  - `POST /api/piggy-bank/goals/{id:guid}/archive` (`ArchivePiggyBankGoalRequest` với `expectedRowVersion`) -> `200 OK` `ApiResponse<PiggyBankGoalDetailResponse>`.
  - `GET /api/piggy-bank/goals/{id:guid}/transactions` (`PiggyBankTransactionQuery` kế thừa `PagedQuery`: `type`, `adjustmentDirection`, `search`, `keyword`, `sortBy`, `sortDirection`, `pageNumber`, `pageSize`) -> `200 OK` `ApiResponse<PagedResult<PiggyBankTransactionResponse>>` (kèm `signedDelta`, `totalItems`).
  - `POST /api/piggy-bank/goals/{id:guid}/transactions` (`CreatePiggyBankTransactionRequest`, bắt buộc header `Idempotency-Key` UUID v4 + `expectedRowVersion`) -> `201 Created` `ApiResponse<PiggyBankTransactionResultResponse>` (replay đặt thêm header `X-Cache-Lookup: HIT-IDEMPOTENT`).
  - Error codes mới trong `ErrorCodes.cs`: `PIGGY_GOAL_CURRENCY_LOCKED` (`PiggyGoalCurrencyLocked`), `PIGGY_AMOUNT_EXCEEDS_TARGET` (`PiggyAmountExceedsTarget`), `PIGGY_COUPLE_READONLY` (`PiggyCoupleReadonly`). Controller map lỗi JSON parse ở field `amount` về `400 PIGGY_AMOUNT_INVALID`.

- **Ledger math & reconciliation examples:**
  - Giao dịch luôn lưu `Amount > 0` (`decimal(18,2)`); chiều biến động được xác định hoàn toàn bởi `(Type, AdjustmentDirection)`:
    1. `Contribution` (`Amount = 300.00`, `AdjustmentDirection = null`) -> `SignedDelta = +300.00` (Balance: `0.00 -> 300.00`).
    2. `Withdrawal` (`Amount = 120.50`, `AdjustmentDirection = null`) -> `SignedDelta = -120.50` (Balance: `300.00 -> 179.50`; nếu `Amount = 200.00` -> `179.50 - 200.00 < 0` bị chặn với `409 PIGGY_CURRENT_AMOUNT_NEGATIVE`).
    3. `Adjustment` (`Amount = 50.00`, `AdjustmentDirection = Increase`, `Note = "Manual bonus"`) -> `SignedDelta = +50.00` (Balance: `179.50 -> 229.50`).
    4. `Adjustment` (`Amount = 29.50`, `AdjustmentDirection = Decrease`, `Note = "Fee correction"`) -> `SignedDelta = -29.50` (Balance: `229.50 -> 200.00`).
  - `PiggyBankTransaction.ReconcileBalance(txs)` và Script 06 preflight `51012` cộng toàn bộ `SignedDelta` trên ledger: `300.00 - 120.50 + 50.00 - 29.50 = 200.00 == Goal.CurrentAmount`.

- **Permission, membership, visibility và read-only:**
  - Policy cấp controller: `AuthPolicies.CanManageOwnPiggyBank` (`USER` có permission Piggy Bank). Role `ADMIN`/`MANAGER` bị `403`, hoặc người ngoài couple kể cả có permission nhận `404` (`PiggyGoalNotFound` / `CoupleNotFound`) — không rò rỉ existence cross-couple.
  - Read endpoints (`GET`): cho phép `Active` hoặc `Disconnecting` hoặc former member trong couple `Disconnected` xem lịch sử (truyền `coupleId` khi cần).
  - Write endpoints (`POST /goals`, `PUT /goals/{id}`, `POST /archive`, `POST /transactions`): yêu cầu active couple membership; couple đã disconnect trả `409 COUPLE_DISCONNECTED_READONLY` (kể cả idempotent replay trên couple đã disconnect).

- **Schema script/order, preflight, fresh/upgrade và rollback/recovery:**
  - Script `docs/DB/migrations/2026-11-20-06-g06-piggy-bank.sql` chạy sau Script 05 (`SchemaVersions` tổng cộng 9 scripts).
  - Preflight trước khi tạo CHECK constraints (tất cả đều **báo lỗi để review thủ công, không tự sửa legacy data**):
    - `51009`: `PiggyBankGoals` có `TargetAmount <= 0`, `CurrentAmount < 0`, `Status NOT IN (1,2,3)`, hoặc `CurrencyCode` không đúng `[A-Z][A-Z][A-Z]` (BIN2).
    - `51010`: `PiggyBankTransactions` có `Amount <= 0` hoặc `Type NOT IN (1,2,3)`.
    - `51011`: `Adjustment` thiếu `AdjustmentDirection IN (1,2)` / thiếu `Note` khác 25 ký tự Unicode whitespace (BIN2), hoặc `Contribution`/`Withdrawal` lại có `AdjustmentDirection IS NOT NULL`.
    - `51012`: `PiggyBankGoals.CurrentAmount <> ledger.ReconciledAmount`.
  - CHECK constraints: `CK_PiggyBankGoals_TargetAmount`, `CK_PiggyBankGoals_CurrentAmount`, `CK_PiggyBankGoals_CurrencyCode`, `CK_PiggyBankGoals_Status`, `CK_PiggyBankTransactions_Amount`, `CK_PiggyBankTransactions_Type`, `CK_PiggyBankTransactions_Adjustment` (dùng `CASE ... = 1` tránh SQL `UNKNOWN`).

- **Options/defaults, cấu hình local cần cấp (chỉ key, không ghi secret):**
  - `PiggyBank:AllowOverTargetContribution` (mặc định `false`)
  - `PiggyBank:AllowCompletedGoalTransaction` (mặc định `false`)

- **Transaction, lock order, RowVersion, idempotency, audit và notification:**
  - Luồng mutation giữ nguyên lock order G01–G05 qua `TransactionLockHelper.ExecuteWithCoupleLockAsync`:
    1. Khóa row `app.Couples` (`WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0 AND IsDeleted = 0`) + kiểm tra `CoupleMember.Status == Active` (ngăn race QA-19 write vs disconnect).
    2. Trong `CreateTransactionAsync`, kiểm tra lại `IdempotencyService.CheckOrReplayAsync` dưới lock trước khi đọc goal (tránh double-execution khi 2 request cùng `Idempotency-Key` đến đồng thời).
    3. Khóa row mục tiêu `app.PiggyBankGoals` (`WITH (UPDLOCK, ROWLOCK) WHERE Id = @p0 AND IsDeleted = 0`) và so sánh `RowVersion` (`CryptographicOperations.FixedTimeEquals`) + set `OriginalValue` và `Entry(goal).Property(g => g.UpdatedAt).IsModified = true`.
    4. Lưu ledger insert + goal balance/status/`RowVersion` + `AuditLog` (`PiggyBankGoal.Created`, `PiggyBankGoal.Updated`, `PiggyBankGoal.Archived`, `PiggyBankTransaction.Created`) trước bằng `PersistGoalChangesAsync` để SQL Server trả `RowVersion` mới qua `OUTPUT INSERTED.RowVersion`.
    5. Serialize `ApiResponse<PiggyBankTransactionResultResponse>` mang **`RowVersion` mới** vào `IdempotencyService.StageSnapshot`, lưu tiếp vào cùng DB transaction rồi commit. Nếu fault xảy ra ở bước 4 hoặc bước 5, SQL transaction rollback toàn bộ: không partial ledger, không lệch balance, không ghi nhầm `IdempotencyRecord`/`AuditLog`.

- **Dependency/module khác cần tích hợp:**
  - Đọc dữ liệu từ G01 (`Users`, `UserProfiles`, `AuditLogs`, `IdempotencyRecords`, `TransactionLockHelper`, `SqlMigrationRunner`) và G02 (`Couples`, `CoupleMembers`, `CoupleAccessGuard`). Không phụ thuộc G03/G04/G05.
  - G07 (Dashboard/Notifications) và G08 (Frontend) dùng 7 endpoints G06 qua contract DTO đã công bố.

- **Những chỉnh sửa có sẵn đã giữ nguyên:**
  - Giữ nguyên toàn bộ baseline commits và working diff không thuộc G06; không động chạm cấu trúc G01–G05 ngoài phần thêm tối thiểu trong `ErrorCodes.cs`, `SchemaEntityConfigurations.cs`, `SqlMigrationRunner.cs`, `DependencyInjection.cs`, `appsettings*.json`, `SqlMigrationRunnerTests.cs`, `QA23_FreshSchemaAndUpgradeTests.cs`.

## Kiểm thử

| Test/scenario ID | Command hoặc bước tái lập | Expected | Actual | Trạng thái | Evidence |
|---|---|---|---|---|---|
| Build Solution | `dotnet build DatingWeb.sln --nologo` | 0 warnings, 0 errors | 0 Warning(s), 0 Error(s) (2.82s) | PASS | `evidence/G06/build-piggy-bank.txt` |
| Unit Tests (All G01–G06) | `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build -v normal --nologo` | Toàn bộ unit tests pass | 169/169 PASS (0 failed, 0 skipped, 1.7136s; gồm 4 `PiggyBankUnitTests` và 17 `SqlMigrationRunnerTests`) | PASS | `evidence/G06/unit-test-results.txt` |
| QA-23 Migration & Preflight (`51009`..`51012`) | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~QA23_FreshSchemaAndUpgradeTests" -v normal --nologo` | Fresh/V1 upgrade (9 scripts), idempotency, preflight `51009`..`51012` không mutate data | 10/10 PASS (43.2072s) | PASS | `evidence/G06/qa23-migration.txt` |
| QA-09 / QA-10 / QA-16 (Defaults) | `QA09_QA10_QA16_PiggyGoalAndLedgerLifecycle_DefaultsAndIsolation_WorksOnSqlServer` | CRUD + archive + paging `totalItems` + Contribution/Withdrawal/Adjustment 2 chiều + currency lock + target completion + chặn Completed/Archived/over-target/overdraft/JSON invalid amount + BOLA 404 | PASS (3s) | PASS | `evidence/G06/qa09-10-14-16-17-18-19-piggy-bank.txt` |
| QA-16 (`PiggyBankOptions` Enabled) | `QA16_PiggyBankExceptionOptionsEnabled_OverTargetAndCompletedGoalTransactions_FollowExactSpec` | Khi `AllowOverTargetContribution = true` & `AllowCompletedGoalTransaction = true`, over-target và post-completion transactions hợp lệ nhưng `Status` vẫn giữ `Completed`, đồng thời không vượt target/âm | PASS (3s) | PASS | `evidence/G06/qa09-10-14-16-17-18-19-piggy-bank.txt` |
| QA-17 (Concurrency + Fault Rollback) | `QA17_ConcurrentContributionAndWithdrawalSameVersion_AndFaultRollback_NoLostUpdateNoNegativeNoPartialLedger` | 4 worker đua cùng `expectedRowVersion`: đúng 1 winner (`201`), 3 loser (`409 PIGGY_GOAL_CONCURRENCY_CONFLICT`), không lost update/âm balance; fault injection giữa `UPDATE Goals` & `INSERT Transactions` (với `MaxBatchSize(1)`) và trước `INSERT IdempotencyRecords` rollback hoàn toàn trên SQL Server thật | PASS (1s) | PASS | `evidence/G06/qa09-10-14-16-17-18-19-piggy-bank.txt` |
| QA-14 (Idempotency Replay & Race) | `QA14_PiggyTransactionIdempotency_ReplayRaceMismatchActorIsolationAndDisconnectGuard_WorksOnSqlServer` | Thiếu/sai v4 key -> `400`; 5 worker `Barrier` cùng key/payload -> 5x `201` (4 replay có `X-Cache-Lookup: HIT-IDEMPOTENT`) nhưng chỉ 1 ledger tx & giữ nguyên `RowVersion` mới kể cả sau tx khác; payload đổi -> `409 COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH`; actor B cùng key thực thi giao dịch riêng không đè actor A; sau disconnect replay bị chặn `409` | PASS (1s) | PASS | `evidence/G06/qa09-10-14-16-17-18-19-piggy-bank.txt` |
| QA-18 / QA-19 (Disconnect/Reconnect & Write Race) | `QA18_QA19_PiggyDisconnectReadOnlyHistoryReconnectAndWriteRace_EnforcedOnSqlServer` | Đọc history sau disconnect qua `coupleId` và detail/txs; chặn toàn bộ write (`409 COUPLE_DISCONNECTED_READONLY`); reconnect tạo Couple 2 rỗng & giữ Couple 1 read-only; write đua với disconnect qua `UPDLOCK` không lọt ledger tx | PASS (1s) | PASS | `evidence/G06/qa09-10-14-16-17-18-19-piggy-bank.txt` |
| Full Integration Regression Suite (G01–G06) | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build -v normal --nologo` | Toàn bộ 74 SQL Server integration tests không hồi quy | 74/74 PASS (0 failed, 0 skipped, 46.2967s) | PASS | `evidence/G06/integration-test-results.txt` |

- Database engine/version và database TEST (không connection string): `Microsoft SQL Server 2025 (RTM) - 17.0.1000.7 (X64)` trên localhost; mỗi integration test tạo DB test cô lập prefix `DatingWeb_Test_*` và `DropDatabaseAsync` sau khi chạy. Đã kiểm tra sau toàn bộ suite: `0` DB `DatingWeb_Test_*` còn sót lại.
- API/FE environment và baseline code: `.NET 8.0.425` (`ASP.NET Core` WebApplicationFactory + EF Core 8 SQL Server); nhánh `g05-date-planner-tom` (`5a9c2f3`).
- Unit/integration/API E2E/browser E2E nào thực sự chạy: Đã chạy thực tế toàn bộ `169/169` unit tests (In-Memory EF/controller/domain/migration preflight) và `74/74` integration tests trên SQL Server thật (`74/74` full suite; `10/10` QA23 + `5/5` G06 Piggy Bank). Browser FE E2E chưa chạy (thuộc G08/G09).
- Clock control, seed/cleanup, concurrency barrier và connection độc lập: Dùng `FakeTimeProvider` trong `CustomWebApplicationFactory` và unit tests; đồng bộ đa luồng bằng `Barrier(4)` (QA-17) và `Barrier(5)` (QA-14); kiểm tra số liệu DB sau race/fault bằng `DatingWebDbContext` kết nối độc lập (`AsNoTracking()`); fault injection dùng `DbCommandInterceptor` với `MaxBatchSize(1)`.
- Database assertions: membership, state, ledger/balance, audit/notification: Kiểm chứng trực tiếp trong DB `app.PiggyBankGoals` (`CurrentAmount`, `Status`, `RowVersion`), `app.PiggyBankTransactions` (số lượng dòng, `Type`, `AdjustmentDirection`, `ReconcileBalance == CurrentAmount`, không âm, không partial insert sau rollback), `app.AuditLogs`, và `app.IdempotencyRecords` (`ResponseBodyJson` chứa đúng `RowVersion` mới, `KeyScope` theo actor).
- Test email giả hay SMTP test thực; không suy diễn kết quả giữa hai loại: `CustomWebApplicationFactory` sử dụng fake OTP email sender (`factory.EmailSender`) để tạo user/auth nhanh cho test Piggy Bank; không suy diễn sang SMTP thực.
- Redaction đã thực hiện cho logs/screenshots: Không ghi chuỗi kết nối `TEST_SQL_CONNECTION_STRING`, mật khẩu, token JWT, hay signing key vào báo cáo và thư mục `AgentReport/evidence/G06/`; đã quét toàn bộ file evidence xác nhận 0 chuỗi nhạy cảm rò rỉ.

## Vấn đề còn mở

| Severity | Điều kiện tái lập | Expected/actual | Tác động | Owner | Cần gì để xử lý |
|---|---|---|---|---|---|
| P2 | Chạy Integration Tests trên host Windows không có Docker daemon | Harness dùng Docker Testcontainers khi vắng biến môi trường `TEST_SQL_CONNECTION_STRING` | Khi chạy trên máy local không có Docker, reviewer truyền `TEST_SQL_CONNECTION_STRING` trỏ tới SQL Server thật | Reviewer / CI | Cấp `TEST_SQL_CONNECTION_STRING` (chỉ trong shell env, không commit) hoặc bật Docker |

## Hướng dẫn reviewer chạy lại

1. Prerequisites và cấu hình TEST cần có:
   - .NET 8 SDK (`8.0.x`) và một instance SQL Server đang chạy (hoặc Docker).
   - Đặt biến môi trường `TEST_SQL_CONNECTION_STRING` trong shell trỏ tới SQL Server test với `Database=master` (placeholder theo cấu hình local của reviewer; không lưu connection string thật vào repo/report).
2. Restore/build/schema/test commands theo đúng thứ tự:
   - `dotnet build DatingWeb.sln --nologo`
   - `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build -v normal --nologo`
   - `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~QA23_FreshSchemaAndUpgradeTests" -v normal --nologo`
   - `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~QA09_10_14_16_17_18_19_PiggyBankIntegrationTests" -v normal --nologo`
   - `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build -v normal --nologo`
   - Kiểm tra hygiene: `git diff --check` và xác nhận `SELECT name FROM sys.databases WHERE name LIKE 'DatingWeb_Test%'` trả 0 dòng.
3. Kịch bản UI/API và query/assertion cần xem:
   - Xem `QA09_10_14_16_17_18_19_PiggyBankIntegrationTests.cs` và `QA23_Script06_PreflightFailures_ReportDiscrepancyWithoutMutatingLegacyData` để đối chiếu từng assertion trên DB thật (`CurrentAmount >= 0`, `ReconcileBalance`, `RowVersion` rotation, `UPDLOCK, ROWLOCK`, fault rollback, idempotency replay header `X-Cache-Lookup: HIT-IDEMPOTENT`).
4. Evidence đã sanitize và giới hạn kiểm chứng:
   - Evidence tại `AgentReport/evidence/G06/` gồm log build, unit tests, QA-23 migration, G06 Piggy Bank integration tests, và toàn bộ 74 integration tests đã loại trừ thông tin secret/connection string.

## Checklist bàn giao

- [x] Chỉ sửa phạm vi task, giữ thay đổi người dùng.
- [x] Khớp approved decisions và delivery contract đã review.
- [x] Có negative/cross-couple/read-only/concurrency tests liên quan.
- [x] Không secret/credential/token/OTP/private content trong report/evidence.
- [x] File dùng chung và schema/config changes được liệt kê.
- [x] INDEX chỉ cập nhật task của mình; chờ Codex review.
