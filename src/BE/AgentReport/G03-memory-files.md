# G03 Memory và File

## Thông tin bàn giao

- Ngày/giờ và timezone: 2026-11-26 11:05 (ICT, UTC+7)
- Agent/task/lượt: Gemini G03 — Memory/File Backend Engineer (Lượt 2 — khắc phục G03-L1-F01)
- Branch/worktree: `main` (workspace `D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE`)
- Baseline commit và dependency đã review:
  - Commit `4ab19218e62616ebbe5d743257094472968e4a5b` (`Merge reviewed G02 lifecycle and current workspace backup`) và `4132727f3dd43840d08b8c623f922614b3380df8` (`G02 passed Codex review L4; backend build and 143 tests passed`).
  - Dependencies: G00 (`delivery-contract-phase12.md` v1.5), G01 (`ICoupleAccessGuard`, `ITransactionLockHelper`, `IAuditWriter`, `IDbExceptionMapper`, `PagingOptions`, `SqlMigrationRunner`, `IFileStorageService` trong `DatingWeb.Application.Files`), G02 (`CoupleService`, `CoupleInvitationService`, `2026-11-20-02-g02-couple-lifecycle.sql`).
  - Lưu ý trạng thái: `AgentReport/INDEX.md` trước khi G03 chạy vẫn giữ nguyên dòng trạng thái Lượt trước của G00–G02; căn cứ xác nhận dependency Đạt là commit snapshot đã merge `4132727` / `4ab1921`. G03 không sửa các dòng G00–G02 trong `INDEX.md`.
- Commit của task hoặc đường dẫn/phạm vi working diff: Working diff uncommitted tại `src/BE` (xem bảng file bên dưới và `git status --short`).
- Trạng thái thực hiện: `READY FOR REVIEW`
- Review của Codex: `CẦN SỬA (L1)` -> đã khắc phục finding `G03-L1-F01` ở Lượt 2, đang chờ Codex re-review L2 (chưa tự đánh dấu Đạt hoặc mở gate G04).

---

## Kết quả và phạm vi

Triển khai hoàn chỉnh backend **Memory Map** (CRUD, detail, list/filter/sort/pagination, favorite, soft-delete) và **Local File Storage** (`POST /api/files`, `GET /api/files/{id}/content`, `IFileStorageService` + `IFileContentStore` abstraction) cho Phase 2:

1. **Memory Map APIs (6 endpoints):**
   - `GET /api/memories`: Phân trang `PagedResult<MemorySummaryResponse>` (`totalItems`), lọc theo `type` (`Visited` | `Wishlist`), `isFavorite`, `visibility` (`CoupleOnly` | `Private`), `fromDate`/`toDate`, `search`/`keyword` (tìm theo title, locationName, note/description), `coupleId` tùy chọn để đọc history couple cũ theo `ICoupleAccessGuard` (`Read`), sort whitelist (`memoryDate`, `createdAt`, `title`, `updatedAt`, `asc`/`desc`). Chỉ trả `CoupleOnly` hoặc `Private` do chính caller tạo; loại bỏ soft-deleted.
   - `GET /api/memories/{id}`: Chi tiết kèm danh sách ảnh (`ContentUrl = /api/files/{fileId}/content`); kiểm tra membership + visibility trước (`Private` của partner hoặc couple khác trả `404 MEMORY_NOT_FOUND`).
   - `POST /api/memories`: Dùng active couple hiện tại; `note` và alias `description` map vào `Memory.Description`; `locationName` tùy chọn (`NULL` theo F11); cặp `latitude`/`longitude` tùy chọn (`-90..90`, `-180..180`, lệch/thiếu cặp trả `422 MEMORY_COORDINATE_INVALID`); từ chối `Public` (`422 MEMORY_PUBLIC_SHARING_NOT_ALLOWED`); giới hạn tối đa `MaxImagesPerMemory` = 10 (`422 MEMORY_FILE_LIMIT_EXCEEDED`); khóa couple row bằng `ITransactionLockHelper` + re-verify active membership + kiểm tra ownership/purpose/provenance từng file + ghi `AuditLog` cùng transaction.
   - `PUT /api/memories/{id}`: Kiểm tra visibility trước (`Private` của partner trả `404`), sau đó khóa couple row (nếu disconnected trả `409 COUPLE_DISCONNECTED_READONLY`); nếu `CreatedByUserId != currentUserId` tuân thủ `CoupleSetting.AllowPartnerEditMemory` (`403 COMMON_FORBIDDEN` khi tắt) và chặn partner đổi `CoupleOnly` sang `Private`; đồng bộ `fileIds` (giữ ảnh cũ của memory, kiểm tra chặt ảnh mới gắn, giữ provenance cho ảnh gỡ ra mà không hard-delete file vật lý).
   - `DELETE /api/memories/{id}`: Soft-delete (`IsDeleted = true`, `DeletedAt = now`), tuân thủ visibility + `AllowPartnerEditMemory` + `COUPLE_DISCONNECTED_READONLY`, trả `204 No Content`. Không hard-delete `MemoryImages`, `UploadedFiles` hay file vật lý còn tham chiếu.
   - `POST /api/memories/{id}/favorite`: Cờ chung cho cả 2 thành viên active trên `CoupleOnly` (nhận `{"isFavorite": bool}` hoặc body rỗng để toggle `!IsFavorite`); chặn partner trên `Private` (`404 MEMORY_NOT_FOUND`); chặn sau disconnect (`409 COUPLE_DISCONNECTED_READONLY`).

2. **File Storage & Content Authorization (2 endpoints + Provider Abstraction):**
   - `POST /api/files`: Hỗ trợ Phase 2 `Avatar` (max 3 MB), `MemoryImage` (max 10 MB), `DatePlanCover` (max 10 MB); từ chối `SupportAttachment` và giá trị không hợp lệ (`400 VALIDATION_INVALID_FORMAT`). Kiểm tra filename/path traversal (`/`, `\`, `:`, `..`, `\0`, control chars), extension đơn (`.jpg`, `.jpeg`, `.png`, `.webp`; chặn double extension như `shell.php.jpg`, `a.png.jpg`), MIME whitelist (`image/jpeg`, `image/png`, `image/webp`), magic bytes signature (JPEG/PNG/WebP khớp cả extension lẫn MIME), giới hạn size theo options và SHA-256 hash.
   - `LocalFileContentStore` (implement `IFileContentStore`): Lưu ngoài public webroot (mặc định `App_Data/Uploads`, có guard lúc startup từ chối đường dẫn nằm trong `WebRootPath` hoặc `wwwroot`), tên file lưu do server tạo (`{Guid:N}{ext}`), ghi qua thư mục `_staging` -> verify kích thước -> move nguyên tử -> verify lại file đích, dọn staging trong `finally`/`catch`; rollback xóa file vật lý nếu DB `SaveChangesAsync` lỗi.
   - `GET /api/files/{id}/content`: Yêu cầu authenticated (`CanUseUserApp`), không trả physical path hoặc `PublicUrl`. File chưa gắn (kể cả `Avatar`) chỉ uploader đọc; `Avatar` đã gắn trong `UserProfiles.AvatarFileId` (đồng thời đúng `Purpose == Avatar` và `OwnerUserId == profile.UserId`) cho phép authenticated user đọc; `MemoryImage` theo parent memory (Private chỉ tác giả, CoupleOnly cho current/former member); `DatePlanCover` cho current/former member của couple. Mọi truy cập trái phép hoặc parent soft-deleted trả `404 FILE_NOT_FOUND`.
   - Sửa lỗ hổng `ProfileService` & `CoupleService`: siết `PUT /api/me/profile` bắt buộc `OwnerUserId == userId`, `Purpose == Avatar`, chưa gắn cho entity/user khác (vẫn giữ rule R2-02 không yêu cầu couple cho avatar cá nhân), và chỉ xuất `AvatarUrl = "/api/files/{id}/content"` khi file đúng purpose `Avatar` và đúng chủ sở hữu profile, chặn biến `GET /api/users/by-aura/{auraId}` thành private-content bypass.

| Requirement/decision/UC/AC | API/flow | Đã làm | Chưa làm/sai lệch |
|---|---|---|---|
| **D02** (Visibility, BOLA, History, Read-only) | `GET/POST/PUT/DELETE /api/memories*`, `GET /api/files/{id}/content` | Kiểm tra visibility trước (`404`), former member đọc `coupleId` cũ theo visibility, chặn write sau disconnect (`409 COUPLE_DISCONNECTED_READONLY`), khóa couple row cùng transaction, ADMIN/MANAGER không bypass membership/private. | Không có |
| **D03** (Memory & File, F03/F04/F11/F17) | `POST /api/files`, `GET /api/files/{id}/content`, `MemoriesController` | `note`/`description` -> `Description`, `locationName` nullable, tọa độ optional cặp hợp lệ, favorite cờ chung, từ chối `Public`, storage ngoài webroot, signature/extension/MIME/size/count/provenance checks, no hard-delete. | `SupportAttachment` giữ backlog Phase 3 theo scope |
| **UC-07 (Word) / UC-11 (MD)** | Memory Map & File Upload/Download | Đủ 6 endpoint Memory + 2 endpoint File + Avatar lookup hardening. | Không có |
| **AC-MEM-01..07** | Memory CRUD, list pagination (`totalItems`), BOLA 404, max 10 images (`422`), soft-delete (`204`), coordinate pair (`422`), reject `Public` (`422`) | Triển khai và kiểm thử integration trên SQL Server thật. | Không có |
| **AC-FILE-01..05** | Upload valid/invalid ext/size/MIME/signature, authorized content stream, avatar isolation & provenance | Triển khai và kiểm thử unit + integration trên SQL Server + disk thật. | Không có |
| **D09 / D10 / QA-09..12/18/19/23** | Audit staging, `TransactionLockHelper`, Schema Patch 03 | Stage `AuditLog` cùng transaction (che nội dung `Private`), test concurrent attach & write-vs-disconnect race, fresh/upgrade migration 03. | Không có |

---

## Thay đổi code và contract

| File | Lý do | File dùng chung? |
|---|---|---|
| `src/DatingWeb.Domain/Entities/Memory.cs` | Đổi `LocationName` sang `string?` (F11), thêm `Create`, `Update`, `SetFavorite`, `SoftDelete` và validate tọa độ/visibility | Có |
| `src/DatingWeb.Domain/Entities/MemoryImage.cs` | Thêm `Create`, `UpdateSortOrder` | Có |
| `src/DatingWeb.Domain/Entities/UploadedFile.cs` | Thêm `Purpose`, `Sha256Hash`, `OriginCoupleId`, `BoundCoupleId`, `BoundEntityId`, `DeletedAt`, `Create`, `MarkBound`, `SoftDelete` | Có |
| `src/DatingWeb.Application/Common/ApplicationResultStatus.cs` | Bổ sung `NoContent` (204) và `UnprocessableEntity` (422) ở cuối enum (giữ nguyên số enum cũ) | Có |
| `src/DatingWeb.Application/Common/ErrorCodes.cs` | Bổ sung error codes `FILE_*` và `MEMORY_*` theo `error-code-standard-v1.md` | Có |
| `src/DatingWeb.Application/Files/FileStorageProviders.cs` | Constant provider name `Local` | Không |
| `src/DatingWeb.Application/Files/FileStorageOptions.cs` | Options giới hạn V1 (`MaxAvatarBytes = 3MB`, `MaxMemoryImageBytes = 10MB`, `MaxDatePlanCoverBytes = 10MB`, `MaxImagesPerMemory = 10`, whitelist ext/MIME, `LocalRootPath`) | Không |
| `src/DatingWeb.Application/Files/FileOperationException.cs` | Exception mang `ApplicationResultStatus` và `ErrorCode` cho `IFileStorageService` | Không |
| `src/DatingWeb.Application/Files/IFileContentStore.cs` | Abstraction storage binary (`SaveAsync`, `OpenReadAsync`, `ExistsAsync`, `DeleteIfExistsAsync`) | Không |
| `src/DatingWeb.Application/Files/IFileApplicationService.cs` | Service wrapper trả `ApplicationResult<T>` cho `FilesController` | Không |
| `src/DatingWeb.Application/Memories/IMemoryService.cs` | Interface nghiệp vụ Memory Map | Không |
| `src/DatingWeb.Contracts/Memories/MemoryContracts.cs` | DTOs `MemoryQuery`, `CreateMemoryRequest`, `UpdateMemoryRequest`, `FavoriteMemoryRequest`, `MemoryImageResponse`, `MemorySummaryResponse`, `MemoryDetailResponse` | Không |
| `docs/DB/migrations/2026-11-20-03-g03-files-memory.sql` | Schema Patch 03: mở rộng `app.Files`, backfill legacy V1 files, alter `LocationName` sang `NULL`, preflight & `CK_Memories_Coordinates`, `UX_MemoryImages_FileId` | Không |
| `src/DatingWeb.Infrastructure/Persistence/SqlMigrationRunner.cs` | Thêm Script 03 vào `PreflightScripts` | Có |
| `src/DatingWeb.Infrastructure/Persistence/Configurations/MemoryConfiguration.cs` | `LocationName` optional (`IsRequired(false)`), check constraint `CK_Memories_Coordinates` | Có |
| `src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs` | Cấu hình cột mới cho `UploadedFile` và unique index `UX_MemoryImages_FileId` | Có |
| `src/DatingWeb.Infrastructure/Common/DbExceptionMapper.cs` | Map `UX_MemoryImages_FileId` sang `FILE_ATTACH_INVALID_PROVENANCE` | Có |
| `src/DatingWeb.Infrastructure/Files/LocalFileContentStore.cs` | Local storage provider ngoài webroot, path containment, atomic `_staging` + cleanup | Không |
| `src/DatingWeb.Infrastructure/Files/FileValidationHelper.cs` | Validate purpose, filename/path traversal, single extension, MIME, magic bytes (JPEG/PNG/WebP), size limit và SHA-256 | Không |
| `src/DatingWeb.Infrastructure/Files/FileStorageService.cs` | Implement `IFileStorageService` & `IFileApplicationService`, rollback disk khi DB fail, phân quyền `GetContentAsync` & `ValidateFileOwnershipAndPurposeAsync` | Không |
| `src/DatingWeb.Infrastructure/Memories/MemoryService.cs` | Implement `IMemoryService` với couple lock, audit, visibility, provenance | Không |
| `src/DatingWeb.Infrastructure/Profile/ProfileService.cs` | Kiểm tra ownership + `Purpose == Avatar` + unattached khi update avatar; không biến Aura lookup thành bypass | Có |
| `src/DatingWeb.Infrastructure/Couples/CoupleService.cs` | Xuất `AvatarUrl = "/api/files/{id}/content"` chỉ khi file là `Avatar` hợp lệ của member đó | Có |
| `src/DatingWeb.Infrastructure/DependencyInjection.cs` | Đăng ký `FileStorageOptions` (`.ValidateOnStart()`), `IFileContentStore`, `IFileStorageService`, `IFileApplicationService`, `IMemoryService` | Có |
| `src/DatingWeb.Api/Controllers/ApiControllerBase.cs` | Map `NoContent` (204) và `UnprocessableEntity` (422) | Có |
| `src/DatingWeb.Api/Controllers/FilesController.cs` | `POST /api/files`, `GET /api/files/{id}/content` | Không |
| `src/DatingWeb.Api/Controllers/MemoriesController.cs` | `GET/POST/PUT/DELETE/favorite /api/memories*`; Lượt 2 sửa `ToggleFavorite` dùng `IHttpRequestBodyDetectionFeature.CanHaveBody` để đọc body JSON HTTP/2 không có `Content-Length`/`Transfer-Encoding` | Không |
| `src/DatingWeb.Api/appsettings.json` & `appsettings.Development.json` | Thêm section cấu hình `FileStorage` | Có |
| `tests/DatingWeb.UnitTests/SqlMigrationRunnerTests.cs` | Cập nhật preflight tests cho Script 03 | Có |
| `tests/DatingWeb.UnitTests/MemoryAndFileUnitTests.cs` | 27 unit tests mới (26 Lượt 1 + 1 regression controller `ToggleFavorite` dùng `IHttpRequestBodyDetectionFeature` Lượt 2) | Không |
| `tests/DatingWeb.IntegrationTests/Fixtures/CustomWebApplicationFactory.cs` | Cô lập `FileStorage:LocalRootPath` vào temp directory riêng cho từng test run và dọn khi dispose | Có |
| `tests/DatingWeb.IntegrationTests/QA23_FreshSchemaAndUpgradeTests.cs` | Xác nhận Script 03 trong fresh schema, upgrade V1 có legacy memory/file backfill và rerun idempotency (6 scripts) | Có |
| `tests/DatingWeb.IntegrationTests/SqlServerDatabaseFixtureCleanupTests.cs` | Copy động toàn bộ `migrations/*.sql` thay vì hardcode danh sách 01–02 | Có |
| `tests/DatingWeb.IntegrationTests/QA09_12_MemoryAndFileIntegrationTests.cs` | Integration tests đầy đủ trên SQL Server thật + local disk cho QA-09, QA-10, QA-11, QA-12, QA-18, QA-19 | Không |
| `tests/DatingWeb.IntegrationTests/G03_FavoriteHttp2RegressionTests.cs` | Regression test Kestrel HTTP/2 thật + `HttpClient` (`RequestVersionExact`) + `NonSeekableStream` + JWT Auth + SQL Server kiểm chứng trạng thái persisted cho `G03-L1-F01` (kịch bản a–f) | Không |

### Endpoint/method, DTO và Error mới

- **Files API (`FilesController`, `[Authorize(Policy = AuthPolicies.CanUseUserApp)]`):**
  - `POST /api/files` (`multipart/form-data`: `file`, `purpose`) -> `201 Created` `ApiResponse<UploadedFileDto>`
  - `GET /api/files/{id}/content` -> `200 OK` binary stream (với header `X-Content-Type-Options: nosniff`, `Cache-Control: private, no-store`), hoặc `404 FILE_NOT_FOUND`
- **Memories API (`MemoriesController`, `[Authorize(Policy = AuthPolicies.CanManageOwnMemories)]`):**
  - `GET /api/memories` (`MemoryQuery`: `pageNumber`, `pageSize`, `search`, `keyword`, `type`, `isFavorite`, `visibility`, `fromDate`, `toDate`, `coupleId`, `sortBy`, `sortDirection`) -> `200 OK` `ApiResponse<PagedResult<MemorySummaryResponse>>`
  - `GET /api/memories/{id}` -> `200 OK` `ApiResponse<MemoryDetailResponse>`
  - `POST /api/memories` (`CreateMemoryRequest`) -> `201 Created` `ApiResponse<MemoryDetailResponse>`
  - `PUT /api/memories/{id}` (`UpdateMemoryRequest`) -> `200 OK` `ApiResponse<MemoryDetailResponse>`
  - `DELETE /api/memories/{id}` -> `204 No Content`
  - `POST /api/memories/{id}/favorite` (`FavoriteMemoryRequest?` tùy chọn) -> `200 OK` `ApiResponse<MemoryDetailResponse>`
- **Error codes chính sử dụng:**
  - `FILE_EMPTY` (400), `FILE_TOO_LARGE` (400), `FILE_EXTENSION_NOT_ALLOWED` (400), `FILE_MIME_NOT_ALLOWED` (400), `FILE_INVALID_FORMAT` (400), `FILE_OWNER_REQUIRED` (401), `FILE_NOT_FOUND` (404), `FILE_ATTACH_INVALID_PROVENANCE` (422), `FILE_STORAGE_FAILED` (500).
  - `MEMORY_NOT_FOUND` (404), `MEMORY_COORDINATE_INVALID` (422), `MEMORY_PUBLIC_SHARING_NOT_ALLOWED` (422), `MEMORY_FILE_LIMIT_EXCEEDED` (422), `COUPLE_DISCONNECTED_READONLY` (409), `COUPLE_NOT_FOUND` (404), `COMMON_FORBIDDEN` (403).

### File API Examples (Sanitized)

1. **Upload MemoryImage (`POST /api/files`)**:
   ```http
   POST /api/files HTTP/1.1
   Authorization: Bearer <access-token>
   Content-Type: multipart/form-data; boundary=----Boundary

   file=<binary image bytes>; filename="dalat-trip.jpg"; Content-Type: image/jpeg
   purpose=MemoryImage
   ```
   Response (`201 Created`):
   ```json
   {
     "success": true,
     "message": "OK",
     "data": {
       "id": "11111111-2222-3333-4444-555555555555",
       "originalFileName": "dalat-trip.jpg",
       "contentType": "image/jpeg",
       "fileSizeBytes": 204800,
       "createdAt": "2026-11-26T03:30:00Z"
     },
     "errors": []
   }
   ```

2. **Tạo Memory (`POST /api/memories`)**:
   ```json
   POST /api/memories
   {
     "title": "Da Lat First Trip",
     "locationName": null,
     "latitude": 11.940419,
     "longitude": 108.458313,
     "memoryDate": "2026-11-20",
     "type": "Visited",
     "note": "Peaceful pine forest walk",
     "visibility": "CoupleOnly",
     "fileIds": ["11111111-2222-3333-4444-555555555555"]
   }
   ```
   Response (`201 Created`):
   ```json
   {
     "success": true,
     "message": "OK",
     "data": {
       "id": "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee",
       "coupleId": "99999999-8888-7777-6666-555555555555",
       "title": "Da Lat First Trip",
       "locationName": null,
       "latitude": 11.940419,
       "longitude": 108.458313,
       "memoryDate": "2026-11-20",
       "type": "Visited",
       "note": "Peaceful pine forest walk",
       "isFavorite": false,
       "visibility": "CoupleOnly",
       "status": "Active",
       "createdByUserId": "12345678-1234-1234-1234-123456789012",
       "updatedByUserId": null,
       "createdAt": "2026-11-26T03:31:00Z",
       "updatedAt": null,
       "images": [
         {
           "id": "bbbbbbbb-cccc-dddd-eeee-ffffffffffff",
           "fileId": "11111111-2222-3333-4444-555555555555",
           "contentUrl": "/api/files/11111111-2222-3333-4444-555555555555/content",
           "originalFileName": "dalat-trip.jpg",
           "contentType": "image/jpeg",
           "fileSizeBytes": 204800,
           "sortOrder": 0,
           "caption": null
         }
       ]
     },
     "errors": []
   }
   ```

3. **Đọc nội dung ảnh có phân quyền (`GET /api/files/{id}/content`)**:
   ```http
   GET /api/files/11111111-2222-3333-4444-555555555555/content HTTP/1.1
   Authorization: Bearer <partner-or-owner-access-token>
   ```
   - Hợp lệ: `200 OK`, binary stream (`Content-Type: image/jpeg`, `X-Content-Type-Options: nosniff`, `Cache-Control: private, no-store`).
   - Outsider / Partner đọc file unattached / Partner đọc file `Private` memory / Staff ngoài couple: `404 Not Found` (`FILE_NOT_FOUND`).

### Storage, Configuration, Transaction & G05 Synchronization

- **Storage / Options config keys (`appsettings.json`, `appsettings.Development.json`):**
  - `FileStorage:Provider` (`"Local"`)
  - `FileStorage:LocalRootPath` (`"App_Data/Uploads"` — bắt buộc ngoài `wwwroot`/`WebRootPath`, kiểm tra ngay khi khởi tạo `LocalFileContentStore`)
  - `FileStorage:MaxAvatarBytes` (`3145728` = 3 MB)
  - `FileStorage:MaxMemoryImageBytes` (`10485760` = 10 MB)
  - `FileStorage:MaxDatePlanCoverBytes` (`10485760` = 10 MB)
  - `FileStorage:MaxImagesPerMemory` (`10`)
  - `FileStorage:AllowedExtensions` (`[".jpg", ".jpeg", ".png", ".webp"]`)
  - `FileStorage:AllowedContentTypes` (`["image/jpeg", "image/png", "image/webp"]`)
  - `FileStorage:AllowMultipleDotsInFileName` (`false`)
- **Test Configuration Keys (`CustomWebApplicationFactory`):**
  - `TEST_SQL_CONNECTION_STRING` trỏ SQL Server test (`DatingWeb_Test_*` allowlist).
  - `FileStorage:LocalRootPath` tự động ghi đè sang thư mục tạm cô lập theo mỗi test factory (`%TEMP%/DatingWeb_TestFiles_{guid}`) và xóa sạch khi `Dispose`.
- **Transaction, Lock Order & Audit:**
  - Mọi shared write của Memory đều gọi `ITransactionLockHelper.ExecuteWithCoupleLockAsync(coupleId, ...)` để khóa `app.Couples` với `WITH (UPDLOCK, ROWLOCK)` trước khi đọc/ghi `Memories`, `MemoryImages`, `UploadedFiles` và `AuditLogs` (cùng transaction).
  - `AuditLog` ghi metadata sự kiện (`File.Uploaded`, `Memory.Created`, `Memory.Updated`, `Memory.Deleted`, `Memory.FavoriteToggled`); với memory `Private`, không ghi `Title`/`LocationName`/`Description` vào `AuditLogs`.
- **Đồng bộ với G05 (Date Planner):**
  - Giữ nguyên tuyệt đối chữ ký `IFileStorageService` (`UploadAsync`, `GetContentAsync`, `ValidateFileOwnershipAndPurposeAsync`) và các type trong `DatingWeb.Application.Files` (`UploadedFileDto`, `FileDownloadResult`, `FilePurpose`) theo Section 7 của `delivery-contract-phase12.md`.
  - G05 gọi `IFileStorageService.ValidateFileOwnershipAndPurposeAsync(coverFileId, FilePurpose.DatePlanCover, currentUserId, ct)` khi gắn cover mới cho DatePlan (khi `PUT /api/date-plans/{id}` giữ nguyên `CoverFileId` cũ của chính plan đó thì không gọi lại check unattached); `GET /api/files/{id}/content` đã đọc trực tiếp `app.DatePlans.CoverFileId` để ủy quyền cho thành viên active/former của couple.

---

## Kiểm thử

| Test/scenario ID | Command hoặc bước tái lập | Expected | Actual | Trạng thái | Evidence |
|---|---|---|---|---|---|
| **Build Solution** | `dotnet build DatingWeb.sln --no-restore --nologo` | 0 Warning, 0 Error | `Build succeeded. 0 Warning(s), 0 Error(s).` | **PASS** | [build-memory-files.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/build-memory-files.txt) |
| **G03-L1-F01 Regression (trước sửa)** | `dotnet test` trên `MemoriesController.cs` cũ (Unit + `G03_FavoriteHttp2RegressionTests` Kestrel HTTP/2 + SQL Server) | Fail chứng minh lỗi bỏ qua body không có `Content-Length` | Unit fail tại `MemoryAndFileUnitTests.cs:581` (`Expected: False, Actual: True`); Integration fail tại `G03_FavoriteHttp2RegressionTests.cs:256` (`Expected: False, Actual: True`) | **FAIL (tái hiện thành công)** | [regression-before-fix.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/regression-before-fix.txt) |
| **G03-L1-F01 Regression (sau sửa)** | `dotnet test` lọc `MemoriesController_ToggleFavorite_UsesBodyDetectionFeatureForUnknownLengthBody` & `G03_FavoriteHttp2RegressionTests` | Kịch bản a–f HTTP/2 (`StreamContent` `CanSeek=false`, `ContentLength=null`, `CanHaveBody=true`, empty body, malformed JSON, `ByteArrayContent`) và assertion DB pass | Unit `1/1 Passed`; Kestrel HTTP/2 + SQL Server `1/1 Passed` | **PASS** | [regression-after-fix.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/regression-after-fix.txt) |
| **Unit Tests Suite** | `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo -v normal` | Toàn bộ 123 unit tests (95 G01/G02 + 27 G03 + 1 preflight G03) pass | `123/123 Passed` (0 Failed, 0 Skipped) | **PASS** | [unit-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/unit-test-results.txt) |
| **QA-09, QA-10, QA-11** | `QA09_QA10_QA11_MemoryCrudFilterFavoritePartnerSettingAndIsolation_WorksEndToEndOnSqlServer` | A tạo Shared/Private, B đọc/sửa đúng `AllowPartnerEditMemory`, favorite cờ chung, C/D & ADMIN/MANAGER bị chặn `404`, thiếu permission `403`, soft-delete `204` giữ nguyên file vật lý | `Passed` trên SQL Server thật + local disk | **PASS** | [qa09-12-18-19-memory-files.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/qa09-12-18-19-memory-files.txt) |
| **QA-12** | `QA12_FileSecurity_ValidationAvatarBypassOldCoupleProvenanceAndConcurrency_Enforced` + unit rollback/staging tests | Chặn `SupportAttachment`, empty, >size, ext kép, path traversal, spoofed MIME/signature; solo avatar OK; chặn Aura lookup bypass; chặn reattach couple cũ & detached file; `DatePlanCover` auth; concurrent attach 1/2 thắng; DB/storage fault cleanup | `Passed` | **PASS** | [qa09-12-18-19-memory-files.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/qa09-12-18-19-memory-files.txt) |
| **QA-18, QA-19** | `QA18_QA19_DisconnectHistoryVisibilityReadOnlyAndWriteRace_EnforcedOnSqlServer` | Write đua disconnect trả `409 COUPLE_DISCONNECTED_READONLY`; former member đọc `coupleId` cũ theo visibility; reconnect ID mới sạch; mọi write sau disconnect bị chặn | `Passed` | **PASS** | [qa09-12-18-19-memory-files.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/qa09-12-18-19-memory-files.txt) |
| **QA-23** | `QA23_FreshSchemaAndUpgradeTests` (4 tests) | Fresh schema, upgrade V1 bảo toàn legacy memory/backfill file, rerun Script 01–03 idempotent (6 scripts), config fail-fast | `4/4 Passed` | **PASS** | [qa23-migration.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/qa23-migration.txt) |
| **Full Integration Suite** | `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo -v normal` (với `TEST_SQL_CONNECTION_STRING`) | Toàn bộ 52 integration tests (G01 + G02 + G03 + HTTP/2 regression + QA23) pass | `52/52 Passed` (0 Failed, 0 Skipped) | **PASS** | [integration-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/integration-test-results.txt) |

- **Database engine/version và database TEST:** Microsoft SQL Server local instance (`MSSQLSERVER`), dùng database test cô lập sinh động `DatingWeb_Test_{guid}` qua `SqlServerDatabaseFixture` (không dùng `DatingWebDb` hay `DefaultConnection`).
- **API/FE environment:** ASP.NET Core 8 `WebApplicationFactory<Program>` (`CustomWebApplicationFactory`) với JWT thật, policy thật, local file store tạm cô lập. FE chưa tích hợp ở task này (thuộc G08).
- **Clock control, seed/cleanup, concurrency barrier:** `FakeTimeProvider`; barrier `TaskCompletionSource` + connection/DbContext độc lập cho concurrent file attach race và write-vs-disconnect SQL `UPDLOCK, ROWLOCK` race; database và thư mục test storage tự xóa sau khi chạy.
- **Database assertions:** Kiểm tra trực tiếp `app.Memories` (`Description`, `LocationName IS NULL`, `IsDeleted`, `DeletedAt`), `CK_Memories_Coordinates` qua SQL `INSERT`, `UX_MemoryImages_FileId`, `app.Files` (`Purpose`, `Sha256Hash`, `OriginCoupleId`, `BoundCoupleId`, `BoundEntityId`, `IsDeleted`), và `app.AuditLogs`.
- **Test email:** `TestEmailSender` giả lập trong `CustomWebApplicationFactory` phục vụ đăng ký/verify account test; không chứng minh SMTP thật.
- **Redaction:** Toàn bộ logs/report/evidence không chứa connection string thật, JWT signing key, mật khẩu, OTP hoặc ảnh/nội dung riêng tư thật (chỉ dùng header byte tổng hợp tối thiểu trong test).

---

## Vấn đề còn mở

| Severity | Điều kiện tái lập | Expected/actual | Tác động | Owner | Cần gì để xử lý |
|---|---|---|---|---|---|
| P2 | Host Windows không có Docker daemon (`docker` CLI) | Testcontainers không chạy được Docker container; test suite chạy qua `TEST_SQL_CONNECTION_STRING` trên local SQL Server thật với DB cô lập `DatingWeb_Test_{guid}` | Không ảnh hưởng kết quả test trên SQL Server thật tại dev host | CI / DevOps | Cấp `TEST_SQL_CONNECTION_STRING` hoặc bật Docker trong CI |

---

## Hướng dẫn reviewer chạy lại

1. **Prerequisites và cấu hình TEST:**
   - .NET 8 SDK (`8.0.x`), local SQL Server chạy sẵn (Windows Auth).
   ```powershell
   cd D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE
   $env:TEST_SQL_CONNECTION_STRING = "Server=localhost;Database=master;Integrated Security=True;TrustServerCertificate=True;"
   ```
2. **Build & Unit Tests:**
   ```powershell
   dotnet build DatingWeb.sln --no-restore --nologo
   dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo
   ```
   Kỳ vọng: `Build succeeded (0 Warning, 0 Error)`, `123/123 Passed`.
3. **Integration Tests (G03 + HTTP/2 Regression + QA-23 + toàn suite):**
   ```powershell
   dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~G03_FavoriteHttp2RegressionTests" --nologo
   dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~QA09_12" --nologo
   dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~QA23" --nologo
   dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo
   ```
   Kỳ vọng: `1/1`, `3/3`, `4/4`, và `52/52 Passed`.
4. **Kiểm tra whitespace & diff:**
   ```powershell
   git status --short
   git diff --check
   ```

---

## Checklist bàn giao

- [x] Chỉ sửa phạm vi task G03 và wiring/avatar security tối thiểu; giữ nguyên thay đổi người dùng.
- [x] Khớp approved decisions (D02, D03, D09, D10) và `delivery-contract-phase12.md` v1.5.
- [x] Có negative/cross-couple/read-only/private/file-security/rollback/concurrency tests liên quan trên SQL Server thật.
- [x] Không secret/credential/token/OTP/private content thật trong code, report và evidence.
- [x] File dùng chung và schema/config changes được liệt kê đầy đủ.
- [x] `AgentReport/INDEX.md` chỉ cập nhật dòng G03 thành `READY FOR REVIEW`; đã khắc phục `G03-L1-F01` và chờ Codex re-review L2.

---

## Codex review L1 — 2026-11-26 (Asia/Bangkok)

**[P2] G03-L1-F01 — Đọc JSON body HTTP/2 theo body detection của server**
Vị trí: `src/DatingWeb.Api/Controllers/MemoriesController.cs:149` (guard), `:177` (truyền request xuống service).

Khi gọi `POST /api/memories/{id}/favorite` bằng HTTP/2 với body stream không biết trước độ dài, Kestrel nhận `ContentLength = null`, không có header `Transfer-Encoding`, nhưng `IHttpRequestBodyDetectionFeature.CanHaveBody = true`. Guard ở dòng 149 đánh giá false nên bỏ qua body JSON. `favoriteRequest` vẫn null tại dòng 177 và `MemoryService` thực hiện toggle thay vì lưu giá trị caller yêu cầu. Tái hiện với memory đang `IsFavorite = false`, body `{"isFavorite":false}`: expected vẫn false; actual HTTP 200 và trạng thái đã lưu thành true. Cùng payload có `Content-Length: 20` cho kết quả false đúng như yêu cầu. Đây là lỗi ghi trạng thái, không chỉ khác biệt response.

### Evidence và phạm vi debug

- [review-codex-l1.txt](evidence/G03/review-codex-l1.txt): lệnh kiểm chứng, transcript breakpoint, project và source của harness để chạy lại.
- Harness chạy ngoài working tree, dùng HTTP/2 thật trên Kestrel loopback, gọi đúng controller và `MemoryService` hiện tại; DB dùng EF InMemory để cô lập lỗi parse request. Không dùng DB ứng dụng, tài khoản hay ảnh thật. Đây là repro giao thức/controller, không thay thế kết quả SQL Server của integration suite.
- Debugger: NetCoreDbg 3.2.0-1092, hai breakpoint tạm ở dòng 149/177 được verified và hit tổng cộng 4 lần (request lỗi + request đối chứng). Watch cho request lỗi: `Request.Protocol = "HTTP/2"`, `Request.ContentLength = null`, `favoriteRequest = null` cả trước guard và trước lời gọi service. Giá trị `TransferEncoding=False` và `CanHaveBody=True` do harness ghi từ HttpContext; evaluator không đọc được lời gọi `Headers.ContainsKey`, nên không ghi nhận nó như một watch thành công.
- Session debugger đã kết thúc; không thêm breakpoint, instrumentation hay thay đổi source sản phẩm trong repository.

### Hướng sửa tối thiểu và điều kiện đóng finding

1. Thay cách suy ra body từ riêng `Content-Length`/`Transfer-Encoding` bằng `HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody` (hoặc body model binding chuẩn hỗ trợ body tùy chọn). Giữ quy tắc không có body thì toggle; khi có body phải deserialize và áp dụng `isFavorite`. Server feature nhận biết body HTTP/2 qua framing, nên xử lý được request hợp lệ không có hai header hiện tại.
2. Bổ sung regression test bằng Kestrel HTTP/2 với `StreamContent` có `CanSeek = false`, không tự thêm Content-Length: gửi false khi đang false phải giữ false, gửi true khi đang true phải giữ true; JSON lỗi phải trả lỗi thay vì ghi trạng thái. Giữ case body rỗng toggle và case JSON có độ dài làm đối chứng.
3. Chạy lại regression và suite hiện hữu. Chỉ cập nhật review Đạt sau khi có evidence chứng minh case HTTP/2 trên đã sửa. Không cần đổi schema, migration, file authorization hay refactor service để xử lý finding này.

### Kiểm chứng lại baseline trong lượt review

- `dotnet build DatingWeb.sln --no-restore --nologo`: PASS, 0 warnings / 0 errors.
- `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo -v minimal`: PASS 122/122, 0 skipped.
- `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo -v quiet`, dùng cấu hình SQL Server test trong hướng dẫn trên: PASS 51/51, 0 skipped, DB cô lập theo fixture.
- `git diff --check`: PASS trước khi ghi tài liệu review.
- Số liệu trong 5 evidence bàn giao khớp báo cáo. Suite hiện hữu không bao phủ HTTP/2 body không có Content-Length, nên việc toàn bộ test pass không đóng được finding này.

**Kết luận:** G03 `NEEDS FIX`, review `CẦN SỬA (L1)`, 1 P2 còn mở. Chưa xác nhận sẵn sàng sang G04 theo gate hoàn tất G03. Không có finding khác đủ bằng chứng để báo lỗi trong phạm vi diff đã review.

---

## Khắc phục finding Codex L1 (`G03-L1-F01`) — Lượt 2 (2026-11-26, ICT)

### 1. Nguyên nhân và phạm vi sửa
- **Nguyên nhân:** Ở phiên bản Lượt 1, `MemoriesController.ToggleFavorite` (`src/DatingWeb.Api/Controllers/MemoriesController.cs:149`) chỉ kiểm tra `Request.ContentLength is > 0 || Request.Headers.ContainsKey("Transfer-Encoding")`. Với request HTTP/2 dùng body stream không biết trước độ dài (`ContentLength = null`, không có header `Transfer-Encoding`), server nhận framing body (`IHttpRequestBodyDetectionFeature.CanHaveBody = true`) nhưng điều kiện header-only đánh giá `false`, bỏ qua bước deserialize nên `favoriteRequest` giữ `null` tới lời gọi `_memoryService.ToggleFavoriteAsync` và thực hiện toggle thay vì áp dụng `isFavorite`.
- **Thay đổi trong code (`MemoriesController.cs`):**
  - Bổ sung `using Microsoft.AspNetCore.Http.Features;` tại `src/DatingWeb.Api/Controllers/MemoriesController.cs:8`.
  - Tại `src/DatingWeb.Api/Controllers/MemoriesController.cs:150–159`, ưu tiên đọc `HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()` (`bodyDetection.CanHaveBody`); chỉ fallback khi feature vắng mặt (unit `DefaultHttpContext`), bảo đảm `Request.ContentLength == 0` vẫn không đọc body và `Request.Body != Stream.Null && !Request.Body.CanSeek` vẫn được đọc.
  - Khi `canHaveBody == true`: giữ nguyên kiểm tra `Request.HasJsonContentType()` (`400 CommonInvalidRequest`), deserialize `FavoriteMemoryRequest` và bắt `JsonException` (`400 CommonInvalidRequest`, không gọi `_memoryService` -> không ghi DB). Khi `canHaveBody == false`: giữ `favoriteRequest = null` để `MemoryService.ToggleFavoriteAsync` (dòng `:187`) toggle `!oldFavorite` đúng contract.
  - Không thay đổi schema, migration, file storage, authorization hoặc `MemoryService`.

### 2. Regression tests đã bổ sung và kết quả trước/sau sửa
- **Unit regression (`tests/DatingWeb.UnitTests/MemoryAndFileUnitTests.cs:543–617`):**
  `MemoriesController_ToggleFavorite_UsesBodyDetectionFeatureForUnknownLengthBody` kiểm tra controller trực tiếp với `IHttpRequestBodyDetectionFeature` (`CanHaveBody = true`, `ContentLength = null`, không có `Transfer-Encoding`, `NonSeekableBodyStream`), JSON lỗi trả `400` không gọi service, và `CanHaveBody = false` thực hiện toggle.
- **Kestrel HTTP/2 + SQL Server regression (`tests/DatingWeb.IntegrationTests/G03_FavoriteHttp2RegressionTests.cs:60–376`):**
  Khởi chạy Kestrel HTTP/2 thật trên loopback (`HttpProtocols.Http2`), dùng `HttpClient` với `HttpVersion.Version20` + `HttpVersionPolicy.RequestVersionExact`, `StreamContent` bọc `NonSeekableStream` (`CanSeek == false`, không tự set `Content-Length`), xác nhận ở server từng request nhận `Protocol == "HTTP/2"`, `ContentLength == null` (đối với unknown-length stream), `HasTransferEncoding == false`, `CanHaveBody == true`, và **assert trực tiếp trạng thái `IsFavorite` đã lưu trong `[app].[Memories]` trên SQL Server (`DatingWeb_Test_{guid}`)** qua đủ 6 kịch bản:
  - **(a)** Đang `false`, gửi `{"isFavorite":false}` bằng `NonSeekableStream` -> vẫn `false`.
  - **(b)** Đang `true`, gửi `{"isFavorite":true}` bằng `NonSeekableStream` -> vẫn `true`.
  - **(c)** Lặp lại liên tiếp `false`/`false` và `true`/`true` explicit -> không toggle.
  - **(d)** JSON lỗi (`{invalid-json`, `{"isFavorite":"not-a-bool"}`, `{broken` khi `false`) và `Content-Type: text/plain` -> trả `400 CommonInvalidRequest`, dữ liệu trong DB không đổi.
  - **(e)** Request không có body (`req.Content = null`, server `CanHaveBody == false`) -> vẫn toggle (`true -> false -> true`).
  - **(f)** JSON có `Content-Length` (`ByteArrayContent`) -> tiếp tục áp dụng đúng giá trị explicit và không toggle khi lặp lại.
- **Chứng minh fail trên code cũ:** Chạy cùng 2 regression test khi `MemoriesController.cs` chưa sửa:
  - Unit test fail tại `MemoryAndFileUnitTests.cs:581` (`Expected: False, Actual: True`).
  - Kestrel HTTP/2 + SQL Server integration test fail tại `G03_FavoriteHttp2RegressionTests.cs:256` (`Expected: False, Actual: True`).
  - Evidence: [regression-before-fix.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/regression-before-fix.txt).
- **Chứng minh pass sau khi sửa:**
  - `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --filter "FullyQualifiedName~MemoriesController_ToggleFavorite_UsesBodyDetectionFeatureForUnknownLengthBody" --nologo -v normal`: `1/1 Passed`.
  - `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --filter "FullyQualifiedName~G03_FavoriteHttp2RegressionTests" --nologo -v normal`: `1/1 Passed`.
  - Evidence: [regression-after-fix.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/regression-after-fix.txt).

### 3. Kết quả kiểm thử lại toàn bộ sau sửa
- `dotnet build DatingWeb.sln --no-restore --nologo`: **PASS** (`0 Warning(s), 0 Error(s)`) — [build-memory-files.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/build-memory-files.txt).
- `dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --no-build --nologo -v normal`: **123/123 Passed** (`0 Failed, 0 Skipped`) — [unit-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/unit-test-results.txt).
- `dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --no-build --nologo -v normal` (với `TEST_SQL_CONNECTION_STRING`, DB cô lập `DatingWeb_Test_{guid}`): **52/52 Passed** (`0 Failed, 0 Skipped`) — [integration-test-results.txt](file:///D:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/AgentReport/evidence/G03/integration-test-results.txt).
- `git diff --check`: thoát mã `0`.
- Giữ nguyên toàn bộ evidence review L1 (`review-codex-l1.txt`) để đối chiếu; chờ Codex re-review L2.
