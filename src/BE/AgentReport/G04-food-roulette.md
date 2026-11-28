# G04 Food Roulette

## Thông tin bàn giao

- Ngày/giờ và timezone: 2026-11-26 12:08 (ICT, UTC+7)
- Agent/task/lượt: Gemini G04 — Food Backend Engineer (Lượt 3 — sửa finding quy tắc trim .NET/SQL từ Codex re-review L2)
- Branch/worktree: `main` (workspace `D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE`)
- Baseline commit và dependency đã review:
  - Commit `4ab19218e62616ebbe5d743257094472968e4a5b` (`Merge reviewed G02 lifecycle and current workspace backup`) và `4132727f3dd43840d08b8c623f922614b3380df8` (`feat: snapshot foundation and reviewed couple lifecycle`, ghi nhận G02 passed Codex review L4, 143 tests passed).
  - Dependencies: G00 (`delivery-contract-phase12.md` v1.5), G01 (`ICoupleAccessGuard`, `ITransactionLockHelper`, `IIdempotencyService`, `IAuditWriter`, `IDbExceptionMapper`, `PagingOptions`, `SqlMigrationRunner`), G02 (`CoupleService`, `CoupleInvitationService`, `2026-11-20-02-g02-couple-lifecycle.sql`).
  - Bảo toàn chỉnh sửa có sẵn trong cùng workspace: giữ nguyên toàn bộ working diff của G03 (`AgentReport/G03-memory-files.md`, Memory/Files implementation & Script 03) và các file user/FE/docs có sẵn.
- Commit của task hoặc đường dẫn/phạm vi working diff: Working diff uncommitted tại `src/BE` (xem bảng file và exact G09 merge hunks bên dưới).
- Trạng thái thực hiện: `READY FOR REVIEW`
- Review của Codex: `CẦN SỬA (Codex L2)` ➔ Chờ re-review (L3). Findings UTC & tràn offset từ L1 đã được Codex L2 xác nhận FIXED; lượt L3 chỉ sửa finding quy tắc trim `.NET`/SQL. Agent không tự ghi Đạt/DONE.

---

## Kết quả và phạm vi

Triển khai hoàn chỉnh backend **Food Roulette** (Phase 2) gồm 7 endpoints, schema migration Script 04, domain methods, idempotent spin + replay, uniform randomness injection và kiểm thử trên SQL Server thật:

1. **Food Categories & Food Items CRUD (`GET /api/food-categories`, `GET/POST /api/food-items`, `PUT/DELETE /api/food-items/{id}`):**
   - `GET /api/food-categories`: trả danh sách danh mục đang `IsActive = true` (loại bỏ category không active).
   - `GET /api/food-items`: hỗ trợ lọc typed `categoryId`, `isActive`, `search`/`keyword`, `coupleId` (để former member đọc lịch sử couple cũ), và `sortBy`/`sortDirection` theo whitelist (`name`, `createdAt`, `updatedAt`, `isActive`, `asc`/`desc` — từ chối mọi raw column từ client với `400 VALIDATION_INVALID_FORMAT`). Luôn loại bỏ `IsDeleted = true`, dùng `LEFT JOIN` logic tới `FoodCategories` (không làm mất món có `CategoryId == null` hoặc category sau này bị tắt).
   - `POST /api/food-items` & `PUT /api/food-items/{id}`: chuẩn hóa `Name` (`Trim()`, bắt buộc 1–150 ký tự) và `Color` (optional, `Trim()`, tối đa 20 ký tự). Kiểm tra `CategoryId` nếu truyền phải tồn tại (`404 FOOD_CATEGORY_NOT_FOUND`) và `IsActive == true` (`422 FOOD_CATEGORY_INACTIVE`).
   - Chặn trùng tên không phân biệt hoa thường sau trim trong cùng couple với các món chưa xóa (`IsDeleted = 0`, bao gồm cả món đang `IsActive = false`), kể cả khi các request tạo đồng thời (tuần tự hóa bằng couple lock `WITH (UPDLOCK, ROWLOCK)` + filtered unique index `UX_FoodItems_Couple_Name` + `DbExceptionMapper` trả `409 FOOD_ITEM_DUPLICATE_NAME`). Cho phép dùng lại tên sau khi soft-delete và không gộp uniqueness giữa các couple khác nhau.
   - `DELETE /api/food-items/{id}`: soft-delete (`IsDeleted = true`, `UpdatedAt = now`), trả `204 No Content`, bảo toàn row cho FK của `app.FoodRouletteSpins`.

2. **Food Roulette Spin & Paged History (`POST /api/food-roulette/spins`, `GET /api/food-roulette/spins`):**
   - `POST /api/food-roulette/spins`:
     - Bắt buộc header `Idempotency-Key` chuẩn UUID v4 (`400 VALIDATION_REQUIRED` / `400 VALIDATION_INVALID_FORMAT`).
     - Hỗ trợ body JSON tùy chọn qua `IHttpRequestBodyDetectionFeature` (an toàn cả HTTP/2 unknown-length stream lẫn empty body); **bỏ qua hoàn toàn `selectedFoodItemId`/`selectedFoodId` nếu client gửi kèm**.
     - Kiểm tra `IdempotencyService.CheckOrReplayAsync` (scope `{ActorUserId}:FoodRoulette.Spin:{CoupleId}:{Key}`) cả trước khóa và **bên trong couple lock** để xử lý race cùng key. Replay trả snapshot đã commit kèm header `X-Cache-Lookup: HIT-IDEMPOTENT`; trùng key khác payload trả `409 COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH`.
     - Nếu couple đã disconnected sau lần gọi đầu và actor replay lại key cũ: kiểm tra fallback prior `IdempotencyRecord` + `CoupleAccessGuard(Write)` trả `409 COUPLE_DISCONNECTED_READONLY` (không bypass read-only sau disconnect).
     - Lọc tập ứng viên trên couple active hiện tại: `CoupleId == activeCoupleId && !IsDeleted && IsActive` (và đúng `CategoryId` nếu có, sau khi xác thực category tồn tại & active). Nếu tập rỗng -> trả `409 FOOD_ROULETTE_EMPTY`, tuyệt đối không ghi `FoodRouletteSpin`, `IdempotencyRecord`, hay `AuditLog`.
     - Chọn đều xác suất qua abstraction `IFoodRouletteRandomizer` (production dùng `CryptoFoodRouletteRandomizer` với `RandomNumberGenerator.GetInt32(count)`), lưu đồng thời `SelectedFoodItemId`, `SelectedFoodItemNameSnapshot` (`NVARCHAR(150) NOT NULL`), `SpunByUserId`, `ResultAt`, `Note`, `IdempotencyRecord`, và `AuditLog` (`FoodRoulette.Spun`) trong cùng transaction khóa couple row.
   - `GET /api/food-roulette/spins`: trả `PagedResult<FoodRouletteSpinHistoryResponse>` (`totalItems`), đọc trực tiếp từ `app.FoodRouletteSpins` theo `coupleId` (active hoặc history của couple cũ qua `ICoupleAccessGuard`), không join-filter `app.FoodItems` nên không đổi tên hoặc mất record lịch sử khi món bị sửa tên, deactivate hoặc soft-delete.

3. **Phạm vi FE / G08:** API kết quả spin (`FoodRouletteSpinResultResponse`) đã trả đủ `spinId`, `selectedFoodItemId`, `selectedFoodItemNameSnapshot`, `selectedFoodItem` (gồm `id`, `name`, `color`, `categoryId`) để G08 tích hợp animation vòng quay dùng winner từ server; G04 không chỉnh sửa code FE.

| Requirement/decision/UC/AC | API/flow | Đã làm | Chưa làm/sai lệch |
|---|---|---|---|
| **D02** (Membership, BOLA 404, History, Read-only) | `FoodItemsController`, `FoodRouletteController` | `CoupleAccessGuard` cho list/history `coupleId` cũ chỉ đọc; cross-couple & ADMIN/MANAGER ngoài couple trả `404`; mọi write sau disconnect trả `409 COUPLE_DISCONNECTED_READONLY`; reconnect tạo Couple ID mới sạch dữ liệu. | Không có |
| **D04** (Food CRUD, Category active, Uniform Spin, Snapshot) | 7 endpoints Food Roulette + Script 04 | Trim & case-insensitive unique per couple (`IsDeleted = 0`), category active check, `IFoodRouletteRandomizer` (`RandomNumberGenerator.GetInt32`), `FOOD_ROULETTE_EMPTY`, snapshot tên món không đổi khi sửa/xóa món. | Không có |
| **D07** (Idempotency Key UUID v4 & Replay) | `POST /api/food-roulette/spins` | Scope actor + operation + couple + key; canonical payload hash; race double-check dưới couple lock; `X-Cache-Lookup: HIT-IDEMPOTENT`; mismatch `409`; disconnected replay bị chặn `409`. | Không có |
| **D09 / D10** (AuditLog cùng tx & SQL migration 04) | `FoodService`, `2026-11-20-04-g04-food-roulette.sql` | `AuditWriter.Stage` cho Create/Update/Delete/Spin cùng transaction; Script 04 idempotent có preflight, backfill snapshot, `NOT NULL`, `UX_FoodItems_Couple_Name`. | Không có |
| **UC-08 (Word) / UC-12 (MD)** & **AC-FOOD-01..06** | Toàn bộ flow Food Roulette | Đạt toàn bộ AC-FOOD-01..06, AC-COUPLE-06, AC-COUPLE-12. | FE animation integration thuộc G08 |
| **QA-09/10/13/14/18/19/23** | Unit + SQL Server Integration Tests | Đã kiểm thử bằng SQL Server thật + barrier concurrency + injected randomizer. | Không có |

---

## Sửa lỗi sau Codex re-review L2 (Lượt 3)

Đã đối chiếu log breakpoint (`D:\DeveloperData\Temp\tommy\g04-rereview-30d8af6274194db58f4986184b25cfc8\debug-breakpoints.txt`) và xác nhận hai findings UTC & tràn offset từ L1 đã FIXED (giữ nguyên toàn bộ code & regression tests của 2 findings đó); lượt L3 chỉ xử lý triệt để 1 finding còn mở về quy tắc trim giữa `.NET` và `SQL Server`:

### [P2] Quy tắc trim giữa .NET và SQL chưa thống nhất (`FoodService.HasDuplicateFoodNameAsync`, Script 04, `FoodItemConfiguration`)
- **Nguyên nhân:** `.NET string.Trim()` loại toàn bộ **25 ký tự `char.IsWhiteSpace` của Unicode** (`\t`, `\n`, `\v`, `\f`, `\r`, `' '`, `U+0085`, `U+00A0`, `U+1680`, `U+2000..U+200A`, `U+2028`, `U+2029`, `U+202F`, `U+205F`, `U+3000`), trong khi EF Core dịch `f.Name.Trim()` sang SQL `LTRIM(RTRIM([f].[Name]))` và Script 04 L2 dùng `LTRIM(RTRIM(...))` chỉ xóa ASCII space `' '` (`U+0020`). Ngoài ra, thử nghiệm trực tiếp trên SQL Server với `SQL_Latin1_General_CP1_CI_AS` cho thấy ngay cả hàm `TRIM(@wsChars FROM ...)` không gắn collation nhị phân vẫn bỏ sót 3 ký tự `U+1680`, `U+202F`, `U+205F` do collation weight của SQL collation cũ.
- **Lý do chọn thiết kế thống nhất tại tầng G04 (không refactor global):**
  - Toàn bộ 25 code point `char.IsWhiteSpace` (đã đối chiếu toàn bộ 65,536 code point Unicode BMP trên cả `.NET 8` và `SQL Server`) được gắn vào biểu thức `TRIM(@wsChars COLLATE Latin1_General_100_BIN2 FROM [Name] COLLATE Latin1_General_100_BIN2) COLLATE DATABASE_DEFAULT`. Phép kiểm tra toàn bộ 65,536 BMP code point trực tiếp trên SQL Server xác nhận `0` sai khác so với `.NET string.Trim()`: xóa đúng 25 ký tự whitespace ở đầu/cuối, giữ nguyên mọi ký tự khác và giữ nguyên hoàn toàn whitespace nằm giữa tên.
  - Định nghĩa biểu thức chuẩn hóa duy nhất này tại `NormalizedName` computed persisted column trên `app.FoodItems`, đồng bộ `FoodItemConfiguration`, preflight/UPDATE/column/index trong Script 04, và cho `FoodService.HasDuplicateFoodNameAsync` truy vấn trực tiếp `[f].[NormalizedName] == lowerName` trên SQL Server (`Database.IsSqlServer()`, giữ fallback `f.Name.Trim().ToLowerInvariant() == lowerName` cho EF `InMemory` unit test). Nhờ đó cả DB unique index, preflight, legacy upgrade, runtime duplicate check và `.NET Trim()` chia sẻ chính xác cùng 1 quy tắc.
- **Thay đổi đã thực hiện:**
  - `docs/DB/migrations/2026-11-20-04-g04-food-roulette.sql`:
    - Bước 5–6: Dùng `@wsChars` gồm đủ 25 `NCHAR(...)` của `.NET char.IsWhiteSpace` + `COLLATE Latin1_General_100_BIN2` trong cả preflight `THROW 51004` (duplicate sau chuẩn hóa, tách couple, giữ inactive chưa xóa, cho phép tái sử dụng soft-delete `IsDeleted = 1`), `THROW 51005` (`DATALENGTH(TRIM(...)) = 0` cho tên chỉ gồm whitespace) **trước** khi chạm dữ liệu, và `UPDATE app.FoodItems SET Name = TRIM(...) COLLATE DATABASE_DEFAULT` trên `IsDeleted = 0` (chạy sau backfill `SelectedFoodItemNameSnapshot` để bảo toàn snapshot cũ).
    - Bước 7–8: Kiểm tra `sys.computed_columns` theo đúng `is_persisted = 1` và `definition` chuẩn BIN2-TRIM (không chỉ kiểm tra `COL_LENGTH`); nếu DB đang mang biểu thức L2 (`lower(ltrim(rtrim([Name])))`) thì drop `UX_FoodItems_Couple_Name`, drop `NormalizedName` cũ và tạo lại với biểu thức BIN2-TRIM + unique filtered index `(CoupleId, NormalizedName) WHERE IsDeleted = 0`. Rerun raw Script 04 lần 2 không sửa/drop lại cột hay index.
  - `src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs`: cập nhật `HasComputedColumnSql` của `NormalizedName` trên `FoodItemConfiguration` khớp nguyên văn biểu thức SQL Server.
  - `src/DatingWeb.Infrastructure/Food/FoodService.cs`: cập nhật `HasDuplicateFoodNameAsync` trên SQL Server dùng `EF.Property<string?>(f, "NormalizedName") == lowerName` (Index seek trên `UX_FoodItems_Couple_Name`) và `InMemory` dùng `f.Name.Trim().ToLowerInvariant() == lowerName`.
- **Regression tests trên SQL Server thật:**
  - `QA13_14_FoodRouletteIntegrationTests.Regression_Finding1_LegacyPaddedFoodNameUpgrade_BlocksEquivalentCreateAndUpdateOnSqlServer`: seed trước migration legacy `"\tPho Bo\t"`, `"\r\nHu Tieu\r\n"`, `"\u00A0\u1680\u202F\u205F\u3000Mi Quang\u2003\u2028\u2029\u0085"`, `"\tBun\tCha\r\n"` (giữ `\t` ở giữa), inactive `"\tBun Rieu\u202F"`, soft-deleted `"\t\u3000Banh Cuon\r\n"`, Couple 2 `"\tpho bo\u3000"` và spin snapshot legacy -> nâng cấp Script 04 -> **chạy lại raw batches Script 04 trực tiếp** (`SanitizeAndSplitBatches`) -> verify tên normalized nhưng `\t` ở giữa `Bun\tCha` và snapshot `"\tPho Bo\t"` được bảo toàn -> HTTP `POST`/`PUT` trùng TAB/CR/LF/Unicode trả `409 FOOD_ITEM_DUPLICATE_NAME`, whitespace-only trả `400 VALIDATION_REQUIRED`, `"bun cha"` (khoảng trắng giữa) tạo tách biệt với `"Bun\tCha"`, direct SQL `INSERT` padded (`\t`, `\r\n`, `U+1680`, `U+202F`, `U+3000`, `U+205F`, inactive `\v`+`U+200A`) bị `UX_FoodItems_Couple_Name` chặn ném `SqlException`.
  - `QA23_FreshSchemaAndUpgradeTests.QA23_Script04_LegacyUnicodeWhitespaceDuplicatesAndBlank_FailsPreflightWithoutMutatingData`: verify legacy TAB + Unicode conflict ném `51004` giữ nguyên mọi dòng, và tên chỉ gồm whitespace ném `51005` giữ nguyên dòng.
  - `QA23_FreshSchemaAndUpgradeTests.QA23_Script04_UpgradeFromStaleL2Definition_RebuildsNormalizedNameAndRemainsRawIdempotent`: dựng schema biểu thức L2 cũ (`lower(ltrim(rtrim([Name])))`) + `"\tPho Bo\t"`/`"pho bo"` -> chạy raw Script 04 khi còn conflict ném `51004` không mất dữ liệu -> khi hết conflict chạy raw Script 04 nâng cấp cột & index từ L2 lên L3 BIN2-TRIM -> chạy raw Script 04 lần 2 idempotent hoàn toàn.
  - `FoodRouletteUnitTests.CreateAndUpdateFoodItem_RejectsEquivalentWhenExistingRowHasWhitespacePadding`: bổ sung assert Unicode whitespace-only và bảo toàn `\t` ở giữa tên.
- **Expected / Actual:**
  - Expected: Quy tắc `.Trim()` khớp đồng bộ giữa API/domain, preflight, legacy upgrade, computed column, unique index và `HasDuplicateFoodNameAsync`; mọi thao tác create/update/raw-SQL trùng sau chuẩn hóa bị chặn; raw rerun Script 04 idempotent thật sự.
  - Actual: **PASS** toàn bộ (`134/134` Unit, `7/7` QA13_14, `8/8` QA23, `63/63` Full Integration trên SQL Server thật).
- **Evidence:** [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt), [qa23-migration.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa23-migration.txt), [integration-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/integration-test-results.txt), [unit-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/unit-test-results.txt).

---

## Sửa lỗi sau Codex Review L1 (Lượt 2)

Đã đối chiếu log breakpoint (`D:\DeveloperData\Temp\tommy\g04-review-477dfbc5b21d4f42a5e6c038e3e63fbf\debug-breakpoints.txt`), xác nhận nguyên nhân và khắc phục triệt để đúng 3 findings trong phạm vi G04:

### 1. [P2] Trùng tên sau nâng cấp dữ liệu legacy (`FoodService.HasDuplicateFoodNameAsync`, Script 04, `FoodItemConfiguration`)
- **Nguyên nhân:** `HasDuplicateFoodNameAsync` chỉ so sánh `f.Name.ToLower() == lowerName` (không trim `f.Name`), trong khi Script 04 không chuẩn hóa khoảng trắng dữ liệu legacy trên `app.FoodItems.Name` và `UX_FoodItems_Couple_Name` đánh index trên cột `Name` gốc nên chuỗi có khoảng trắng đầu/cuối (ví dụ `"  Pho Bo  "`) không khớp `"pho bo"`.
- **Thay đổi đã thực hiện:**
  - `docs/DB/migrations/2026-11-20-04-g04-food-roulette.sql`:
    - Giữ backfill `SelectedFoodItemNameSnapshot` (bước 2) chạy trước chuẩn hóa `FoodItems.Name` để bảo toàn nguyên vẹn snapshot lịch sử của spin cũ.
    - Chạy preflight check (`THROW 51004` khi `GROUP BY CoupleId, LOWER(LTRIM(RTRIM(Name))) HAVING COUNT(*) > 1` trên `IsDeleted = 0`, kèm `THROW 51005` nếu tồn tại tên chỉ gồm khoảng trắng) **trước** mọi thay đổi dữ liệu/ràng buộc — nếu legacy đã có xung đột thì fail rõ ràng, không tự xóa, gộp hay trim dữ liệu.
    - Sau khi preflight đạt, chuẩn hóa dữ liệu legacy: `UPDATE app.FoodItems SET Name = LTRIM(RTRIM(Name)) WHERE IsDeleted = 0 AND DATALENGTH(Name) <> DATALENGTH(LTRIM(RTRIM(Name)));` (dùng `DATALENGTH` để bắt cả khoảng trắng cuối mà toán tử `<>` của SQL Server bỏ qua).
    - Thêm cột tính toán lưu trữ bền vững `NormalizedName AS CONVERT(NVARCHAR(150), LOWER(LTRIM(RTRIM(Name)))) PERSISTED` và chuyển `UX_FoodItems_Couple_Name` sang `ON app.FoodItems(CoupleId, NormalizedName) WHERE IsDeleted = 0` (tự xử lý nâng cấp từ index cũ một cách idempotent khi chạy lại Script 04, vẫn giữ uniqueness cho món inactive chưa xóa, cho phép tái sử dụng tên đã soft-delete `IsDeleted = 1`, và tách biệt theo `CoupleId`).
  - `src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs`: cập nhật `FoodItemConfiguration` với shadow property `NormalizedName` (`HasComputedColumnSql(..., stored: true)`) và `UX_FoodItems_Couple_Name` trên `("CoupleId", "NormalizedName")`.
  - `src/DatingWeb.Infrastructure/Food/FoodService.cs` (`HasDuplicateFoodNameAsync`): đổi `f.Name.ToLower() == lowerName` thành `f.Name.Trim().ToLower() == lowerName` (EF Core dịch sang `LOWER(LTRIM(RTRIM([f].[Name])))` trên SQL Server).
- **Regression tests:**
  - Unit test `CreateAndUpdateFoodItem_RejectsEquivalentWhenExistingRowHasWhitespacePadding` trong `FoodRouletteUnitTests.cs`.
  - SQL preflight test `QA23_Script04_LegacyPaddedDuplicateFoodName_FailsPreflightWithoutMutatingData` trong `QA23_FreshSchemaAndUpgradeTests.cs`.
  - SQL + HTTP upgrade integration test `Regression_Finding1_LegacyPaddedFoodNameUpgrade_BlocksEquivalentCreateAndUpdateOnSqlServer` trong `QA13_14_FoodRouletteIntegrationTests.cs` (cùng bổ sung assertions cho direct SQL `N'  PHO BO  '` và `N'  bun rieu  '` vào `QA09_QA10_QA13_...`).
- **Expected / Actual:**
  - Expected: DB có legacy `"  Pho Bo  "` (active) và `"  Bun Rieu  "` (inactive) sau upgrade được trim trong `app.FoodItems`, giữ nguyên snapshot spin cũ; cả `POST /api/food-items` (`"pho bo"`, `"  BUN RIEU "`), `PUT /api/food-items/{id}` (`"  PHO BO  "`), và raw SQL `INSERT` padded đều bị chặn (`409 FOOD_ITEM_DUPLICATE_NAME` / `SqlException`); legacy có sẵn xung đột sau chuẩn hóa ném `51004` giữ nguyên mọi dòng.
  - Actual: **PASS** (đã xác minh cả unit tests lẫn SQL Server thật).
- **Evidence:** [unit-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/unit-test-results.txt), [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt), [qa23-migration.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa23-migration.txt).

### 2. [P2] History làm mất thông tin UTC (`FoodService.ListSpinsAsync` & timestamps `FoodItems`)
- **Nguyên nhân:** Cột `DATETIME2` của SQL Server khi materialize qua EF Core mang `DateTimeKind.Unspecified`. `SpinAsync` trả trực tiếp `DateTime` từ `TimeProvider` (`Kind = Utc` -> serialize JSON có `"Z"`), còn `ListSpinsAsync` (và `ListItemsAsync`/`UpdateItemAsync` đọc `CreatedAt`/`UpdatedAt` từ DB) map `DateTimeKind.Unspecified` trực tiếp vào response nên `System.Text.Json` serialize thiếu `"Z"` / `+00:00`.
- **Thay đổi đã thực hiện:**
  - Bổ sung helper cục bộ trong `src/DatingWeb.Infrastructure/Food/FoodService.cs`: `NormalizeUtc(DateTime)` và `NormalizeUtc(DateTime?)` — nếu `Kind == DateTimeKind.Unspecified` thì gọi `DateTime.SpecifyKind(value, DateTimeKind.Utc)` (tuyệt đối không gọi `.ToUniversalTime()` trên `Unspecified` để không bị dịch giờ theo timezone host); nếu `Local` mới gọi `.ToUniversalTime()`.
  - Áp dụng `NormalizeUtc(...)` cho toàn bộ timestamp trả về của G04 trong `FoodService.cs`: `FoodRouletteSpinHistoryResponse.ResultAt` (`ListSpinsAsync`), `FoodRouletteSpinResultResponse.ResultAt` (`SpinAsync`, `BuildReplayOutcome`), và `FoodItemResponse.CreatedAt` / `UpdatedAt` (`ToFoodItemResponse` cho `GET/POST/PUT /api/food-items`).
  - Giới hạn thay đổi 100% trong `FoodService.cs`; không thêm converter toàn cục trên `DbContext` ảnh hưởng các module khác.
- **Regression tests:**
  - Unit test `ListSpinsAndListItems_PreserveUtcKindWithoutHostTimezoneShift` trong `FoodRouletteUnitTests.cs`.
  - HTTP + SQL Server raw JSON test `Regression_Finding2_FoodTimestampsPreserveUtcOverHttpAndSqlServer` trong `QA13_14_FoodRouletteIntegrationTests.cs` (kiểm tra raw JSON string của `POST/PUT/GET /api/food-items`, `POST /api/food-roulette/spins`, replay `X-Cache-Lookup: HIT-IDEMPOTENT`, và `GET /api/food-roulette/spins` đều có `"Z"` hoặc `"+00:00"`, `DateTimeOffset.Offset == TimeSpan.Zero`, `DateTime.Kind == Utc`, và khớp chính xác từng tick UTC).
- **Expected / Actual:**
  - Expected: Mọi timestamp `resultAt`, `createdAt`, `updatedAt` ở POST, replay và GET từ SQL Server giữ nguyên giá trị giờ UTC đã lưu và luôn mang timezone marker `"Z"` (hoặc `+00:00`).
  - Actual: **PASS** trên unit test và SQL Server HTTP test.
- **Evidence:** [unit-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/unit-test-results.txt), [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt).

### 3. [P3] Tràn số offset phân trang (`FoodService.ListSpinsAsync`)
- **Nguyên nhân:** Sau khi `_pagingOptions.Validate` chấp nhận `pageNumber >= 1` và `pageSize` `1..100`, phép tính `(query.PageNumber - 1) * query.PageSize` thực hiện bằng `int` 32-bit nên với `pageNumber=107374184&pageSize=20` bị tràn thành `-2147483636`, khiến SQL Server ném `"The offset specified in a OFFSET clause may not be negative."`.
- **Thay đổi đã thực hiện:**
  - Tại `FoodService.ListSpinsAsync`: tính `var offsetLong = ((long)query.PageNumber - 1L) * query.PageSize;` bằng `long` ngay từ trước phép nhân.
  - Nếu `offsetLong >= totalItems || offsetLong > int.MaxValue`, trả thẳng `Array.Empty<FoodRouletteSpin>()` mà không chạy truy vấn `Skip/Take`, vẫn tạo `PagedResult<FoodRouletteSpinHistoryResponse>.Create(...)` với metadata chính xác (`totalItems`, `totalPages`, `hasPreviousPage`, `hasNextPage`).
  - Chỉ ép `(int)offsetLong` khi đã bảo đảm `0 <= offsetLong < totalItems` và `offsetLong <= int.MaxValue`.
- **Regression tests:**
  - Unit test `ListSpinsAsync_HandlesLargePageOffsetOverflowGracefullyAndPreservesNormalPaging` trong `FoodRouletteUnitTests.cs`.
  - HTTP + SQL Server test `Regression_Finding3_SpinHistoryPaginationOverflowAndNormalPaging_WorksOnSqlServer` trong `QA13_14_FoodRouletteIntegrationTests.cs` (kiểm tra `pageNumber=107374184&pageSize=20`, `pageNumber=int.MaxValue` với `pageSize=20` & `100`, đồng thời kiểm tra phân trang bình thường `page 1..3` trả đúng thứ tự & metadata).
- **Expected / Actual:**
  - Expected: `200 OK`, `items: []`, `totalItems: 5`, `totalPages: 1`, `hasPreviousPage: true`, `hasNextPage: false`, không ném `SqlException`/HTTP 500; phân trang bình thường hoạt động chuẩn.
  - Actual: **PASS** trên unit test và SQL Server HTTP test.
- **Evidence:** [unit-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/unit-test-results.txt), [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt).

---

## Thay đổi code và contract

| File | Lý do | File dùng chung? | Hunk G04 (để G09 merge) |
|---|---|---|---|
| `docs/DB/migrations/2026-11-20-04-g04-food-roulette.sql` | Script 04: thêm `SelectedFoodItemNameSnapshot`, backfill snapshot trước khi trim, preflight (`THROW 51003`/`51004`/`51005` dùng 25-char BIN2 `TRIM`), alter `NOT NULL`, normalize legacy `FoodItems.Name` (`IsDeleted = 0`), upgrade/recreate persisted computed column `NormalizedName` & filtered unique index `UX_FoodItems_Couple_Name` | Không | Toàn file (new) |
| `src/DatingWeb.Domain/Entities/FoodCategory.cs` | Bổ sung factory method `Create` và `SetActive` | Có | Toàn bộ thêm mới G04 trong `FoodCategory` |
| `src/DatingWeb.Domain/Entities/FoodItem.cs` | Bổ sung `Create`, `Update`, `SoftDelete` với trim/length invariant | Có | Toàn bộ thêm mới G04 trong `FoodItem` |
| `src/DatingWeb.Domain/Entities/FoodRouletteSpin.cs` | Bổ sung `SelectedFoodItemNameSnapshot` và factory method `Create` | Có | Property + `Create(...)` trong `FoodRouletteSpin` |
| `src/DatingWeb.Contracts/Food/FoodContracts.cs` | DTOs `FoodCategoryResponse`, `FoodItemQuery`, `CreateFoodItemRequest`, `UpdateFoodItemRequest`, `FoodItemResponse`, `SpinFoodRouletteRequest`, `SelectedFoodItemSummary`, `FoodRouletteSpinResultResponse`, `FoodRouletteSpinHistoryQuery`, `FoodRouletteSpinHistoryResponse` | Không | Toàn file (new) |
| `src/DatingWeb.Application/Food/IFoodService.cs` | Interface `IFoodService` và `FoodRouletteSpinOutcome` | Không | Toàn file (new) |
| `src/DatingWeb.Application/Food/IFoodRouletteRandomizer.cs` | Interface inject randomness `NextIndex(int candidateCount)` | Không | Toàn file (new) |
| `src/DatingWeb.Application/Common/ErrorCodes.cs` | Bổ sung constants lỗi G04 (giữ nguyên phần G03 lines 66–84) | Có | Lines 86–91 (`FoodItemNotFound` .. `FoodCategoryInactive`) |
| `src/DatingWeb.Infrastructure/Common/DbExceptionMapper.cs` | Cập nhật nhánh `UX_FoodItems_Couple_Name` từ `CommonConflict` sang `FoodItemDuplicateName` (giữ nguyên nhánh `UX_MemoryImages_FileId` của G03 tại lines 102–107) | Có | Lines 96–101 |
| `src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs` | Cấu hình `NormalizedName` (BIN2 `TRIM` persisted computed column) & `UX_FoodItems_Couple_Name` trên `FoodItem` và `SelectedFoodItemNameSnapshot` trên `FoodRouletteSpin` (giữ nguyên phần G03 tại `UploadedFile`/`MemoryImage`) | Có | Lines 454–470 (`FoodItemConfiguration`) và Line 501 (`FoodRouletteSpinConfiguration`) |
| `src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs` | Bổ sung Script 04 vào `PreflightScripts` (giữ nguyên Script 03 của G03 tại line 242) | Có | Line 243 (`2026-11-20-04-g04-food-roulette.sql`) |
| `src/DatingWeb.Infrastructure/Food/CryptoFoodRouletteRandomizer.cs` | Triển khai uniform random qua `RandomNumberGenerator.GetInt32` | Không | Toàn file (new) |
| `src/DatingWeb.Infrastructure/Food/FoodService.cs` | Triển khai Food Categories, CRUD Food Items (`HasDuplicateFoodNameAsync` dùng `NormalizedName` trên SQL Server + `.Trim().ToLowerInvariant()` cho InMemory), Uniform Spin + Idempotency + Audit, `NormalizeUtc(...)`, và `ListSpinsAsync` `long offsetLong` safe paging | Không | Toàn file (new) |
| `src/DatingWeb.Infrastructure/DependencyInjection.cs` | Đăng ký `IFoodRouletteRandomizer` (Singleton) và `IFoodService` (Scoped) (giữ nguyên đăng ký G03 lines 44–55, 82–86) | Có | Lines 6, 15, 87–88 |
| `src/DatingWeb.Api/Controllers/FoodCategoriesController.cs` | `GET /api/food-categories` | Không | Toàn file (new) |
| `src/DatingWeb.Api/Controllers/FoodItemsController.cs` | `GET/POST /api/food-items`, `PUT/DELETE /api/food-items/{id}` | Không | Toàn file (new) |
| `src/DatingWeb.Api/Controllers/FoodRouletteController.cs` | `POST/GET /api/food-roulette/spins` (body detection, `X-Cache-Lookup: HIT-IDEMPOTENT`) | Không | Toàn file (new) |
| `tests/DatingWeb.UnitTests/SqlMigrationRunnerTests.cs` | Thêm `2026-11-20-04-g04-food-roulette.sql` vào happy preflight (line 117) và test `PreflightScripts_MissingG04Patch_ThrowsFileNotFoundException` (giữ nguyên G03 line 130–152) | Có | Lines 117, 154–178 |
| `tests/DatingWeb.UnitTests/FoodRouletteUnitTests.cs` | Unit tests domain, CRUD, filtering, injected randomizer, idempotency, snapshot, controller HTTP/2, và regression unit tests (Finding 1/2/3 + Unicode/internal whitespace) | Không | Toàn file (new) |
| `tests/DatingWeb.IntegrationTests/QA23_FreshSchemaAndUpgradeTests.cs` | Kiểm chứng Script 04 trong fresh schema, upgrade V1, rerun raw idempotency (7 scripts), `51004`/`51005` non-destructive preflight (gồm TAB/CR/LF/Unicode & blank), và nâng cấp từ L2 definition (giữ nguyên phần G03) | Có | Lines 89–101, 215–225, 307–316, 354, 386–390, 422–897 |
| `tests/DatingWeb.IntegrationTests/QA13_14_FoodRouletteIntegrationTests.cs` | Integration tests trên SQL Server thật cho QA-09/10/13/14/18/19 + SQL/HTTP regressions cho Finding 1 (L3 TAB/CRLF/Unicode + raw rerun), Finding 2, Finding 3 | Không | Toàn file (new) |
| `AgentReport/INDEX.md` | Chỉ cập nhật dòng G04 sang `G04 Food (Lượt 3)` / `CẦN SỬA (Codex L2) ➔ Chờ re-review (L3)` | Có | Line 11 |

> **Lưu ý cho integrator (G09):** Trong working tree hiện tại có đồng thời diff chưa commit của **G03** (`ApiControllerBase.cs`, `ApplicationResultStatus.cs`, `FilesController.cs`, `MemoriesController.cs`, `Memory*`, `File*`, `ProfileService.cs`, `CoupleService.cs`, `CustomWebApplicationFactory.cs`, `SqlServerDatabaseFixtureCleanupTests.cs`, `appsettings*.json`, Script 03) và các file/hunk của **G04** liệt kê ở bảng trên. G04 **không** sửa lại bất kỳ file/hunk nào của G03 ngoài việc giữ nguyên khi bổ sung phần G04 vào các file dùng chung (`ErrorCodes.cs`, `DbExceptionMapper.cs`, `SchemaEntityConfigurations.cs`, `SqlMigrationRunner.cs`, `DependencyInjection.cs`, `SqlMigrationRunnerTests.cs`, `QA23_FreshSchemaAndUpgradeTests.cs`, `INDEX.md`). Lưu ý cũng chỉnh deterministic `FakeTime.Advance` giữa các item trong `QA09_QA10_QA13_...` tại `QA13_14_FoodRouletteIntegrationTests.cs:270` để sort mặc định `CreatedAt, Id` hoàn toàn xác định.

### Chi tiết Endpoint, DTO, Error, Security & Transaction

- **Endpoints & Authorization (`[Authorize(Policy = AuthPolicies.CanManageOwnFoodItems)]`):**
  - `GET /api/food-categories` -> `200 OK` `ApiResponse<IReadOnlyList<FoodCategoryResponse>>`
  - `GET /api/food-items` (`categoryId?`, `isActive?`, `coupleId?`, `search?`/`keyword?`, `sortBy?`, `sortDirection?`) -> `200 OK` `ApiResponse<IReadOnlyList<FoodItemResponse>>`
  - `POST /api/food-items` (`CreateFoodItemRequest`) -> `201 Created` `ApiResponse<FoodItemResponse>`
  - `PUT /api/food-items/{id}` (`UpdateFoodItemRequest`) -> `200 OK` `ApiResponse<FoodItemResponse>`
  - `DELETE /api/food-items/{id}` -> `204 No Content`
  - `POST /api/food-roulette/spins` (Header `Idempotency-Key`, optional body `SpinFoodRouletteRequest`) -> `200 OK` `ApiResponse<FoodRouletteSpinResultResponse>` (replay kèm header `X-Cache-Lookup: HIT-IDEMPOTENT`)
  - `GET /api/food-roulette/spins` (`FoodRouletteSpinHistoryQuery`: `pageNumber`, `pageSize`, `coupleId?`, `search?`/`keyword?`, `selectedFoodItemId?`, `sortBy?`, `sortDirection?`) -> `200 OK` `ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>` (`totalItems`)
- **Error codes chính:**
  - `VALIDATION_REQUIRED` (400), `VALIDATION_INVALID_FORMAT` (400), `VALIDATION_MAX_LENGTH` (400), `VALIDATION_OUT_OF_RANGE` (400), `COMMON_INVALID_REQUEST` (400)
  - `AUTH_ACCESS_TOKEN_MISSING` / `AUTH_ACCESS_TOKEN_INVALID` (401), `AUTH_PERMISSION_REQUIRED` (403)
  - `COUPLE_NOT_FOUND` (404), `FOOD_ITEM_NOT_FOUND` (404), `FOOD_CATEGORY_NOT_FOUND` (404)
  - `FOOD_CATEGORY_INACTIVE` (422)
  - `FOOD_ITEM_DUPLICATE_NAME` (409), `FOOD_ROULETTE_EMPTY` (409), `COUPLE_DISCONNECTED_READONLY` (409), `COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH` (409)
- **Transaction & Lock Order:**
  - `CreateItemAsync`, `UpdateItemAsync`, `DeleteItemAsync`, `SpinAsync` đều gọi `ITransactionLockHelper.ExecuteWithCoupleLockAsync(coupleId, ...)` khóa row `app.Couples` với `WITH (UPDLOCK, ROWLOCK)` trước -> kiểm tra membership active -> double-check idempotency (với spin) -> validate category/duplicate/candidates -> ghi entity + `IdempotencyRecord` (với spin) + `AuditLog` trong cùng transaction.
- **Configuration:** Không cần thêm key mới trong `appsettings.json` (dùng `PagingOptions` có sẵn).

### API Examples (Sanitized)

1. **Lấy danh mục active (`GET /api/food-categories`):**
   ```http
   GET /api/food-categories HTTP/1.1
   Authorization: Bearer <access-token>
   ```
   Response (`200 OK`):
   ```json
   {
     "success": true,
     "message": "OK",
     "data": [
       {
         "id": "11111111-1111-1111-1111-111111111111",
         "code": "MAIN",
         "name": "Main Course",
         "isActive": true
       }
     ],
     "errors": []
   }
   ```

2. **Tạo món ăn (`POST /api/food-items`):**
   ```http
   POST /api/food-items HTTP/1.1
   Authorization: Bearer <access-token>
   Content-Type: application/json

   {
     "name": "  Pho Bo  ",
     "color": "#FFD1DC",
     "categoryId": "11111111-1111-1111-1111-111111111111"
   }
   ```
   Response (`201 Created`):
   ```json
   {
     "success": true,
     "message": "OK",
     "data": {
       "id": "22222222-2222-2222-2222-222222222222",
       "coupleId": "33333333-3333-3333-3333-333333333333",
       "name": "Pho Bo",
       "color": "#FFD1DC",
       "categoryId": "11111111-1111-1111-1111-111111111111",
       "categoryCode": "MAIN",
       "categoryName": "Main Course",
       "createdByUserId": "44444444-4444-4444-4444-444444444444",
       "isActive": true,
       "createdAt": "2026-11-26T04:30:00Z",
       "updatedAt": null
     },
     "errors": []
   }
   ```

3. **Quay món idempotent (`POST /api/food-roulette/spins`):**
   ```http
   POST /api/food-roulette/spins HTTP/1.1
   Authorization: Bearer <access-token>
   Idempotency-Key: 55555555-5555-4555-8555-555555555555
   Content-Type: application/json

   {
     "categoryId": "11111111-1111-1111-1111-111111111111",
     "note": "Friday dinner"
   }
   ```
   Response (`200 OK`, replay cùng key/payload trả kèm header `X-Cache-Lookup: HIT-IDEMPOTENT`):
   ```json
   {
     "success": true,
     "message": "OK",
     "data": {
       "spinId": "66666666-6666-6666-6666-666666666666",
       "coupleId": "33333333-3333-3333-3333-333333333333",
       "selectedFoodItemId": "22222222-2222-2222-2222-222222222222",
       "selectedFoodItemNameSnapshot": "Pho Bo",
       "spunByUserId": "44444444-4444-4444-4444-444444444444",
       "spunByDisplayName": "Alice",
       "resultAt": "2026-11-26T04:31:00Z",
       "note": "Friday dinner",
       "selectedFoodItem": {
         "id": "22222222-2222-2222-2222-222222222222",
         "name": "Pho Bo",
         "color": "#FFD1DC",
         "categoryId": "11111111-1111-1111-1111-111111111111"
       }
     },
     "errors": []
   }
   ```
   Khi tập hợp rỗng -> `409 Conflict`:
   ```json
   {
     "success": false,
     "message": "No active food item is available to spin.",
     "data": null,
     "errors": [
       {
         "code": "FOOD_ROULETTE_EMPTY",
         "message": "No active food item is available to spin.",
         "field": null,
         "details": null
       }
     ]
   }
   ```

4. **Lịch sử spin phân trang (`GET /api/food-roulette/spins?pageNumber=1&pageSize=20`):**
   Response (`200 OK`):
   ```json
   {
     "success": true,
     "message": "OK",
     "data": {
       "items": [
         {
           "id": "66666666-6666-6666-6666-666666666666",
           "coupleId": "33333333-3333-3333-3333-333333333333",
           "selectedFoodItemId": "22222222-2222-2222-2222-222222222222",
           "selectedFoodItemNameSnapshot": "Pho Bo",
           "spunByUserId": "44444444-4444-4444-4444-444444444444",
           "spunByDisplayName": "Alice",
           "resultAt": "2026-11-26T04:31:00Z",
           "note": "Friday dinner"
         }
       ],
       "pageNumber": 1,
       "pageSize": 20,
       "totalItems": 1,
       "totalPages": 1,
       "hasPreviousPage": false,
       "hasNextPage": false
     },
     "errors": []
   }
   ```

---

## Kiểm thử

Sau chỉnh sửa cuối cùng ở Lượt 3:
- **UnitTests:** `134/134 Passed`, `0 Failed`, `0 Skipped` (`+3` so với `131` ở L1 do thêm 3 regression unit tests cho Finding 1/2/3 trong `FoodRouletteUnitTests.cs`, gồm cả Unicode whitespace-only và internal whitespace).
- **QA13_14_FoodRouletteIntegrationTests:** `7/7 Passed`, `0 Failed`, `0 Skipped` (`+3` so với `4` ở L1; L3 mở rộng `Regression_Finding1...` bao phủ legacy TAB/CR/LF/Unicode whitespace, internal whitespace, whitespace-only 400, direct SQL `UX_FoodItems_Couple_Name`, và raw rerun Script 04).
- **QA23_FreshSchemaAndUpgradeTests:** `8/8 Passed`, `0 Failed`, `0 Skipped` (`+2` so với `6` ở L2 và `+3` so với `5` ở L1: bổ sung `QA23_Script04_LegacyUnicodeWhitespaceDuplicatesAndBlank_FailsPreflightWithoutMutatingData` & `QA23_Script04_UpgradeFromStaleL2Definition_RebuildsNormalizedNameAndRemainsRawIdempotent`).
- **Full IntegrationTests:** `63/63 Passed`, `0 Failed`, `0 Skipped` (`+2` so với `61` ở L2 và `+6` so với `57` ở L1).

| Test/scenario ID | Command hoặc bước tái lập | Expected | Actual | Trạng thái | Evidence |
|---|---|---|---|---|---|
| **Build Solution** | `dotnet build DatingWeb.sln --nologo` | Biên dịch sạch 0 Warning, 0 Error | `Build succeeded. 0 Warning(s), 0 Error(s).` | **PASS** | [build-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/build-food-roulette.txt) |
| **Unit Tests Suite** | `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo -v normal` | Toàn bộ 134 unit tests (131 từ L1 + 3 regression L2/L3) pass | `134/134 Passed` (0 Failed, 0 Skipped) | **PASS** | [unit-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/unit-test-results.txt) |
| **QA-09, QA-10, QA-13** | `QA09_QA10_QA13_FoodCrudCategoriesFilteringSnapshotAndIsolation_WorksOnSqlServer` + `QA13_ConcurrentDuplicateFoodNameRace_ExactlyOneCreatedAndOthersReturn409OnSqlServer` | Category active, CRUD trim/case-insensitive unique (kể cả 5 concurrent requests), SQL `UX_FoodItems_Couple_Name` chặn cả `pho bo`, `  PHO BO  `, inactive `  bun rieu  `, BOLA 404 & 403, sort whitelist, empty spin `FOOD_ROULETTE_EMPTY`, deterministic randomizer, snapshot giữ nguyên | `2/2 Passed` trên SQL Server thật + barrier | **PASS** | [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt) |
| **QA-14** | `QA14_FoodSpinIdempotency_ReplayMismatchConcurrentRaceAndActorIsolation_WorksOnSqlServer` | Thiếu/sai UUID v4 -> 400; 5 concurrent requests cùng key -> 1 spin & 1 idempotency record; replay `X-Cache-Lookup: HIT-IDEMPOTENT`; mismatch `409`; actor B chạy độc lập | `Passed` trên SQL Server thật | **PASS** | [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt) |
| **QA-18, QA-19** | `QA18_QA19_FoodDisconnectReadOnlyHistoryIsolationAndWriteRace_EnforcedOnSqlServer` | Write đua Disconnect dưới `UPDLOCK, ROWLOCK` trả `409 COUPLE_DISCONNECTED_READONLY` (0 row ghi); chặn write/replay sau disconnect; former member đọc history cũ; reconnect tạo Couple ID mới sạch dữ liệu | `Passed` trên SQL Server thật | **PASS** | [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt) |
| **L2/L3 Regressions (F1, F2, F3)** | `Regression_Finding1_LegacyPaddedFoodNameUpgrade_...`, `Regression_Finding2_FoodTimestampsPreserveUtcOverHttpAndSqlServer`, `Regression_Finding3_SpinHistoryPaginationOverflowAndNormalPaging_WorksOnSqlServer` | Upgrade V1 trimmed legacy `\t`/CR/LF/Unicode whitespace (giữ middle whitespace & snapshot cũ), rerun raw Script 04 idempotent, create/update & raw SQL duplicate `409`/`SqlException`, whitespace-only `400`; UTC `'Z'`/`+00:00` qua SQL `DATETIME2`; offset `107374184*20` & `int.MaxValue` `200 OK` đúng metadata | `3/3 Passed` trên SQL Server thật + HTTP | **PASS** | [qa13-14-18-19-food-roulette.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa13-14-18-19-food-roulette.txt) |
| **QA-23** | `QA23_FreshSchemaAndUpgradeTests` (8 tests) | Fresh schema có `SelectedFoodItemNameSnapshot` & `NormalizedName` BIN2 `TRIM` + `UX_FoodItems_Couple_Name`; upgrade V1 & nâng cấp từ biểu thức L2 cũ; raw rerun idempotent (7 scripts); preflight throw `51004`/`51005` không sửa/xóa data; reject DB thật | `8/8 Passed` trên SQL Server thật | **PASS** | [qa23-migration.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/qa23-migration.txt) |
| **Full Integration Suite** | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build -v normal --nologo` | Toàn bộ 63 integration tests (G01 + G02 + G03 + G04 + L2/L3 regressions + QA23) pass | `63/63 Passed` (0 Failed, 0 Skipped) | **PASS** | [integration-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G04/integration-test-results.txt) |

- **Database engine/version và database TEST:** Microsoft SQL Server local instance (`MSSQLSERVER`), dùng DB cô lập sinh động `DatingWeb_Test_*` qua `SqlServerDatabaseFixture` + `TEST_SQL_CONNECTION_STRING` (không dùng `DatingWebDb` / `DefaultConnection`; đã xác minh qua `sqlcmd` sau chạy không còn DB `DatingWeb_Test_*` tồn đọng).
- **API/FE environment:** ASP.NET Core 8 `WebApplicationFactory<Program>` với JWT thật, policy thật (`CanManageOwnFoodItems`), SQL Server thật; FE chưa tích hợp ở task này (thuộc G08).
- **Clock control, seed/cleanup, concurrency barrier và connection độc lập:** `FakeTimeProvider` trong unit/race/UTC tests; `Barrier` trên concurrent duplicate create (5 luồng HTTP) và concurrent same-key spin (5 luồng HTTP); `TaskCompletionSource` + `DbContext`/connection độc lập cho QA-19 write-vs-disconnect SQL `UPDLOCK, ROWLOCK`; DB test tự động drop sau mỗi run.
- **Database assertions:**
  - Kiểm tra trực tiếp `app.FoodItems` (`Name` trimmed sau Script 04, cột tính `NormalizedName`, `IsDeleted`, `UX_FoodItems_Couple_Name` qua SQL `INSERT` ném `SqlException`).
  - Kiểm tra trực tiếp `app.FoodRouletteSpins` (`SelectedFoodItemNameSnapshot NVARCHAR(150) NOT NULL`, bảo toàn snapshot legacy pre-upgrade `"  Pho Bo  "`, đếm `0` row khi empty spin / racing disconnect, đếm đúng `1` row khi 5 concurrent same-key spin).
  - Kiểm tra trực tiếp `app.IdempotencyRecords` (`0` row khi fail, `1` row per actor scope).
  - Kiểm tra trực tiếp `app.SchemaVersions` (7 scripts) và dữ liệu legacy không bị xóa/sửa khi preflight `51004` kích hoạt.
- **Test email:** `TestEmailSender` giả lập trong `CustomWebApplicationFactory` cho bước đăng ký account test; không chứng minh SMTP thật.
- **Redaction:** Đã kiểm tra không có connection string, password, JWT signing key, OTP hay raw token trong report và toàn bộ file evidence (`Select-String` trả rỗng).

---

## Vấn đề còn mở

| Severity | Điều kiện tái lập | Expected/actual | Tác động | Owner | Cần gì để xử lý |
|---|---|---|---|---|---|
| P2 | Host Windows không có Docker daemon (`docker` CLI) | Testcontainers không chạy được container; integration suite chạy qua `TEST_SQL_CONNECTION_STRING` trên SQL Server thật với DB cô lập `DatingWeb_Test_*` | Không ảnh hưởng kết quả test trên SQL Server thật tại dev host | CI / DevOps | Cấp `TEST_SQL_CONNECTION_STRING` hoặc bật Docker trong CI |

---

## Hướng dẫn reviewer chạy lại

1. **Prerequisites và cấu hình TEST:**
   ```powershell
   cd D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE
   $env:TEST_SQL_CONNECTION_STRING = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;"
   ```
2. **Build & Unit Tests:**
   ```powershell
   dotnet build DatingWeb.sln --nologo
   dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo -v normal
   ```
   Kỳ vọng: `Build succeeded (0 Warning(s), 0 Error(s))`, `134/134 Passed`.
3. **Integration Tests (G04 + QA-23 + Toàn suite):**
   ```powershell
   dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~QA13_14_FoodRouletteIntegrationTests" --nologo -v normal
   dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~QA23" --nologo -v normal
   dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo -v normal
   ```
   Kỳ vọng: `7/7`, `8/8`, và `63/63 Passed`.
4. **Kiểm tra whitespace & diff:**
   ```powershell
   git status --short
   git diff --check
   ```

---

## Checklist bàn giao

- [x] Chỉ sửa phạm vi task G04 (đúng 3 findings L1) và wiring tối thiểu; giữ nguyên thay đổi người dùng và working diff G03.
- [x] Khớp approved decisions (D02, D04, D07, D09, D10) và `delivery-contract-phase12.md` v1.5.
- [x] Có negative/cross-couple/read-only/idempotency/concurrency/injected-randomizer/snapshot/legacy-upgrade-trim/UTC-JSON/paging-overflow tests trên SQL Server thật.
- [x] Không secret/credential/token/OTP/private content trong report và evidence.
- [x] File dùng chung và exact hunks được liệt kê rõ cho G09 merge.
- [x] `AgentReport/INDEX.md` chỉ cập nhật dòng G04 thành `READY FOR REVIEW` / `CẦN SỬA (Codex L2) ➔ Chờ re-review (L3)`; chờ Codex re-review.
