# DatingWeb Delivery Contract — Phase 1 & Phase 2

> **Phiên bản:** 1.5 (Reconciled G00-R5 / Baseline 23/11/2026)  
> **Chủ sản phẩm:** Tom  
> **Tech Lead, BA & QA Gate:** Codex  
> **Agent lập hợp đồng:** Gemini G00 (Senior BA / API Contract Engineer)  
> **Trạng thái:** SẴN SÀNG CHO CODEX REVIEW (READY FOR REVIEW - G00-R5)  
> **Căn cứ pháp lý kỹ thuật:** Thay thế các phần định hướng tương ứng trong `docs/api-contract-v1.md`, `docs/backend-business-rules-v1.md`, `docs/acceptance-criteria-v1.md` theo đúng [Approved Decisions Phase 1/2](approved-decisions-phase12.md) và đối chiếu trực tiếp mã nguồn controller, DTO, entity, EF mapping và SQL schema hiện hữu.

---

## 1. Mục tiêu và Tiêu chuẩn Kỹ thuật Toàn cục

### 1.1 Mục tiêu tài liệu
Tài liệu này là hợp đồng bàn giao kỹ thuật (delivery contract) duy nhất và chuẩn mực cho toàn bộ các agent từ **G01 đến G09**. Mọi mã nguồn backend (.NET 8), frontend adapter (React/TypeScript), kịch bản kiểm thử (API integration, concurrency race, boundary, E2E) và database schema migration phải tuân thủ nghiêm ngặt hợp đồng này.

Phân định rõ hai loại căn cứ:
- **Wire contract đang chạy (As-Is):** Xác minh trực tiếp từ controller, DTO, serializer và service hiện hữu trong `src/DatingWeb.Api`, `src/DatingWeb.Contracts`, `src/DatingWeb.Infrastructure`.
- **Business rule mục tiêu & Planned change (To-Be):** Theo approved decisions D01–D11, được ghi rõ trạng thái "Planned" và gán owner cụ thể.

### 1.2 Ranh giới kiến trúc và công nghệ
- **Nền tảng:** .NET 8 LTS, C# 12, ASP.NET Core Web API, Entity Framework Core 8, Microsoft SQL Server 2022.
- **Kiến trúc phân tầng (Clean 5 layers):**
  - `DatingWeb.Domain`: Entities, Enums, Value Objects, Domain Events.
  - `DatingWeb.Application`: Interfaces, Service Implementations, Options, Constants, ErrorCodes, DTO validation logic. (Giữ controller mỏng, không refactor toàn bộ sang MediatR/CQRS).
  - `DatingWeb.Infrastructure`: EF Core DbContext, Entity Type Configurations, Services (Auth, Storage, Clock, Mailer).
  - `DatingWeb.Api`: Controllers kế thừa `ControllerBase` hoặc `ApiControllerBase`, Middlewares, Filters, DI configuration.
  - `DatingWeb.Contracts`: Data Transfer Objects (Requests, Responses, Queries) dùng chung giữa API và client.
- **Envelope API chuẩn (R2-12, R4-02):** Toàn bộ API Phase 1 và Phase 2 duy trì cấu trúc envelope chuẩn `ApiResponse<T>` / `ApiError`. Tuyệt đối không thay đổi sang RFC 7807 ProblemDetails trong Phase 1/2 để bảo đảm toàn vẹn test và client hiện có:
  ```json
  {
    "success": true,
    "message": "OK",
    "data": { ... },
    "errors": []
  }
  ```
  Khi xảy ra lỗi (business error / validation error ở tầng application):
  ```json
  {
    "success": false,
    "message": "Request failed",
    "data": null,
    "errors": [
      {
        "code": "ERROR_CODE_NAME",
        "message": "Thông điệp an toàn cho người dùng",
        "field": "fieldNameOrNull",
        "details": null
      }
    ]
  }
  ```
  > **Ngoại lệ As-Is Model Binding (R4-02, R5-01, R5-02):** Trong runtime hiện tại (`src/DatingWeb.Api/Program.cs:31`), ASP.NET Core sử dụng cơ chế mặc định `ModelStateInvalidFilter` của `AddControllers()`. Khi request body thiếu hoặc có giá trị `null` đối với trường non-nullable bắt buộc (như `reason` trong `RespondToCoupleDisconnectionRequest`, `email` trong `ResendEmailVerificationRequest`), MVC pipeline sẽ chặn trước khi vào controller action và trả về HTTP 400 kiểu RFC 7807 `ValidationProblemDetails` (gồm `type`, `title`, `status: 400`, `errors: { ... }`, `traceId`) mà KHÔNG bọc trong envelope `ApiResponse<T>` của ứng dụng và không có `errors[].code`.
  > Khi chuỗi rỗng `""` hoặc toàn khoảng trắng `"   "` được gửi lên, nó vượt qua tầng model binding của MVC, đi vào xử lý nghiệp vụ của từng endpoint riêng biệt (tuyệt đối không suy diễn mã lỗi nghiệp vụ chỉ từ kiểu non-nullable của DTO hay khái quát mọi chuỗi rỗng thành một mã lỗi chung per R5-02):
  > - Đối với `reason` trong `CoupleService.ValidateReason` (`CoupleService.cs:214-225`): chuỗi sau trim có độ dài `< _disconnectionOptions.MinReasonLength` (cấu hình hiện tại trong repo là 10 ký tự, `appsettings.json:35`) được trả về mã lỗi `VALIDATION_MIN_LENGTH` (HTTP 400).
  > - Đối với `displayName` trong `AuthService.ValidateRegisterRequest` (`AuthService.cs:661`) hoặc `ProfileService.ValidateUpdateProfileRequest` (`ProfileService.cs:281`): chuỗi rỗng/khoảng trắng trả về mã lỗi `VALIDATION_REQUIRED` (HTTP 400, "Display name is required.").
  > - Đối với `login` hoặc `password` trong `AuthService.LoginAsync` (`AuthService.cs:389-392`): chuỗi rỗng/khoảng trắng trả về `401 Unauthorized` với mã lỗi `AUTH_INVALID_CREDENTIALS`.
  > - Đối với `email` trong `AuthService.ResendEmailVerificationAsync` (`AuthService.cs:308-315`): chuỗi rỗng/khoảng trắng hoặc sai định dạng trả về mã lỗi `VALIDATION_INVALID_FORMAT` (HTTP 400, không trả `VALIDATION_REQUIRED` per R5-03).
  > Đây là hành vi As-Is của runtime hiện hữu; ghi nhận ngoại lệ này vào hợp đồng bàn giao, không tự thêm middleware/filter để ép chuẩn hóa response.
- **Phân trang danh sách chuẩn (PagedResult<T>):**
  > **Quy chuẩn đồng bộ (F08):** Toàn bộ hệ thống sử dụng tên trường `totalItems` (khớp chính xác thuộc tính `PagedResult<T>.TotalItems` trong `DatingWeb.Contracts.Common.PagedResult`). Không dùng `totalCount`.
  ```json
  {
    "items": [ ... ],
    "pageNumber": 1,
    "pageSize": 20,
    "totalItems": 42,
    "totalPages": 3,
    "hasPreviousPage": false,
    "hasNextPage": true
  }
  ```
- **Tham số truy vấn danh sách chuẩn (Query Standard):**
  - `pageNumber`: Số nguyên dương >= 1 (mặc định: `1`).
  - `pageSize`: Số nguyên dương từ 1 đến 100 (mặc định: `20`).
  - `search`: Chuỗi tìm kiếm tự do, server trim khoảng trắng đầu cuối.
  - `sortBy`: Tên trường trong whitelist được phép sắp xếp của từng endpoint.
  - `sortDirection`: `"asc"` hoặc `"desc"` (mặc định tùy thuộc entity, thường là `"desc"` theo thời gian tạo).
  - `coupleId`: Guid tùy chọn (chỉ khả dụng ở các API đọc lịch sử). Nếu bỏ trống, ngầm định là active couple hiện tại của user. Nếu truyền, user phải từng là thành viên của couple đó; nếu không có quyền, trả `404 COUPLE_NOT_FOUND`.

### 1.3 Quy ước mã trạng thái HTTP (HTTP Status Conventions & Difference Handling - F09 / R2-08)
Bảng đối chiếu giữa **hành vi hiện tại của code (đã xác minh trực tiếp)** và **quy chuẩn mục tiêu**:

| HTTP Status | Sử dụng trong hệ thống | Hiện trạng code xác minh từ mã nguồn | Kế hoạch chuẩn hóa (Planned - G01/G09) |
|---|---|---|---|
| **200 OK** | Truy vấn hoặc thao tác mutation thành công có trả payload. | Dùng chuẩn cho Login, Refresh, Me, Profile, Invitations List/Accept/Reject/Cancel. | Duy trì. |
| **201 Created** | Tạo mới tài nguyên thành công. | `POST /api/auth/register`, `POST /api/couple-invitations` (`CoupleInvitationsController.cs:28`), và `POST /api/couples/current/disconnection-requests` (`CouplesController.cs:59`, `CoupleService.cs:104`) trả `201 Created`. | Duy trì cho Register, Invitation, Disconnection Request và các lệnh POST tạo mới tài nguyên (Memories, DatePlans, Goals, Transactions, Files). |
| **204 No Content** | Thao tác xóa mềm thành công không trả body. | Chưa có API dùng. | Áp dụng cho `DELETE /api/memories/{id}`, `DELETE /api/food-items/{id}`, v.v. |
| **400 Bad Request** | Request body sai cú pháp hoặc vi phạm validation ở các API hiện hữu. | `ApiControllerBase:42` ánh xạ `ApplicationResultStatus.ValidationError` thành `400 BadRequest`. | Các API Auth hiện hữu giữ nguyên `400` để bảo đảm tương thích test/FE hiện có. |
| **401 Unauthorized** | Thiếu Bearer token, token hết hạn, mã OTP không hợp lệ, hoặc tài khoản bị khóa. | `AuthService.VerifyEmailAsync` trả `401` cho mã OTP; `AuthService.LoginAsync` trả `401` cho `UserStatus.Locked` (`AUTH_USER_LOCKED`, `AuthService.cs:704`). | Giữ nguyên hành vi `401` của Auth API hiện hữu. |
| **403 Forbidden** | Thiếu quyền chức năng (Role/Policy), hoặc vi phạm quyền tác giả (sửa diary đối phương). | Dùng cho thiếu role/policy hoặc canManageUsers. | Áp dụng cho vi phạm quyền sở hữu tài nguyên hoặc cấm sửa content của partner (`DATE_PLAN_PARTNER_EDIT_DISABLED`, `DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`). |
| **404 Not Found** | Tài nguyên không tồn tại, HOẶC thuộc couple khác / private content của đối phương. | Dùng cho user/couple không tìm thấy. | **Quy tắc BOLA:** Trả `404` thay vì `403` để không làm lộ sự tồn tại của dữ liệu riêng tư (`DATE_PLAN_DIARY_NOTE_NOT_FOUND`, `FILE_NOT_FOUND`). |
| **409 Conflict** | Xung đột nghiệp vụ, trùng lặp, cooldown, tự mời chính mình, read-only sau disconnect, stale RowVersion. | `ResendEmailVerification` trả `409` khi gặp `AUTH_EMAIL_OTP_RESEND_TOO_SOON`. Duplicate email/username trả `409`. `CoupleInvitationService.cs:67` trả `409` cho tự mời chính mình (`COUPLE_CANNOT_INVITE_SELF`). | Duy trì `409` cho cooldown resend, tự mời chính mình và áp dụng `409` cho cooldown disconnect (`COUPLE_DISCONNECTION_COOLDOWN_ACTIVE`), stale RowVersion (`PIGGY_GOAL_CONCURRENCY_CONFLICT`). |
| **422 Unprocessable** | Dữ liệu đúng JSON nhưng vi phạm ràng buộc nghiệp vụ ở các API Phase 2 mới. | Chưa có API Phase 1 dùng (Phase 1 dùng 400). | Áp dụng cho validation các API mới của Phase 2 (như dải tọa độ không hợp lệ, budget thiếu cặp, sai extension/size). |
| **500 Server Error** | Lỗi máy chủ không mong muốn; tuyệt đối che giấu SQL trace, secret. | `ApplicationResultStatus.Error` trả 500. | Duy trì. |
| **503 Service Unavailable** | Dịch vụ ngoại vi tạm thời gián đoạn (SMTP mailer). | `AuthService.cs` trả `ApplicationResultStatus.ServiceUnavailable` trong 2 trường hợp: (1) `AUTH_EMAIL_SMTP_NOT_CONFIGURED` khi cấu hình SMTP bị thiếu/rỗng (`AuthService.cs:141, 309, 628-644`); (2) `AUTH_EMAIL_DELIVERY_UNAVAILABLE` khi gửi email SMTP gặp ngoại lệ (`AuthService.cs:171, 374`). Cả hai đều được `ApiControllerBase:49` ánh xạ thành HTTP `503 Service Unavailable`. | Duy trì phân biệt rõ hai mã lỗi 503 này cho cả đăng ký và gửi lại OTP. |

---

## 2. Bảng Đối chiếu Giới hạn Dữ liệu (Validation ↔ EF ↔ SQL - F10)

Bảng đối chiếu bắt buộc giữa ràng buộc API validation, EF Core mapping (`SchemaEntityConfigurations.cs`) và SQL Server schema (`DB_DATINGWEB_V1.sql`). **Quy tắc bất biến:** Input validation trên API không bao giờ được phép vượt quá độ dài lưu trữ tối đa của database nếu chưa có migration mở rộng được duyệt.

| Thực thể (Entity) | Thuộc tính (Property) | Wire Field (API DTO) | Giới hạn API Validation | Giới hạn EF Core Mapping | Kiểu dữ liệu SQL Server Schema | Ghi chú điều chỉnh (F10) |
|---|---|---|---|---|---|---|
| **DatePlanDiaryNote** | `Content` | `content` | String, 1–3000 ký tự | `HasMaxLength(3000)` | `NVARCHAR(3000) NOT NULL` | **Sửa F10:** Khóa tối đa 3000 ký tự (không dùng 4000). |
| **DatePlanDiaryNote** | `Mood` | `mood` | String?, max 30 ký tự | `HasMaxLength(30)` | `NVARCHAR(30) NULL` | **Sửa F10:** Khóa tối đa 30 ký tự (không dùng 50). |
| **DatePlanActivity** | `Title` | `title` | String, 1–180 ký tự | `HasMaxLength(180)` | `NVARCHAR(180) NOT NULL` | **Sửa F10:** Khóa tối đa 180 ký tự (không dùng 200). |
| **DatePlanActivity** | `Description` | `description` | String?, max 1000 ký tự | `HasMaxLength(1000)` | `NVARCHAR(1000) NULL` | Khớp hoàn toàn. |
| **DatePlanActivity** | `LocationName` | `locationName` | String?, max 250 ký tự | `HasMaxLength(250)` | `NVARCHAR(250) NULL` | Khớp hoàn toàn. |
| **DatePlanChecklistItem** | `Text` | `title` / `text` | String, 1–300 ký tự | `HasMaxLength(300)` | `NVARCHAR(300) NOT NULL` | Khớp hoàn toàn. |
| **DatePlan** | `Title` | `title` | String, 1–200 ký tự | `HasMaxLength(200)` | `NVARCHAR(200) NOT NULL` | Khớp hoàn toàn. |
| **DatePlan** | `Description` | `description` | String?, max 2000 ký tự | `HasMaxLength(2000)` | `NVARCHAR(2000) NULL` | Khớp hoàn toàn. |
| **DatePlan** | `LocationName` | `locationName` | String?, max 250 ký tự | `HasMaxLength(250)` | `NVARCHAR(250) NULL` | Khớp hoàn toàn. |
| **DatePlanLocation** | `Name` | `locations[]` | String, 1–250 ký tự / điểm dừng (G09) | `HasMaxLength(250)` | `NVARCHAR(250) NOT NULL` | **Bổ sung G09:** Danh sách đa điểm dừng cho Date Plan (`app.DatePlanLocations`). |
| **PiggyBankGoal** | `Name` | `name` | String, 1–200 ký tự (`PiggyBankGoal.MaxNameLength`) | `HasMaxLength(200)` | `NVARCHAR(200) NOT NULL` | **Đồng bộ G10 (Migration 08):** Mở rộng từ 180 lên 200 ký tự khớp với `DatePlan.Title`. |
| **CoupleInvitation** | `Message` | `message` | String?, max 200 ký tự | `HasMaxLength(200)` | `NVARCHAR(200) NULL` | **Đồng bộ Migration 09:** Lưu lời nhắn kèm lời mời ghép đôi và trả qua summary/notification. |
| **PiggyBankGoal** | `CurrencyCode` | `currencyCode` | String, đúng 3 ký tự hoa | `HasMaxLength(3).IsFixedLength()` | `CHAR(3) NOT NULL` | Khớp hoàn toàn (mặc định VND). |
| **PiggyBankTransaction** | `Note` | `note` | String?, max 500 ký tự (bắt buộc nếu Adjustment) | `HasMaxLength(500)` | `NVARCHAR(500) NULL` | Khớp hoàn toàn. |
| **Memory** | `Title` | `title` | String, 1–200 ký tự | `HasMaxLength(200)` | `NVARCHAR(200) NOT NULL` | Khớp hoàn toàn. |
| **Memory** | `LocationName` | `locationName` | String?, max 250 ký tự (tùy chọn theo D03) | `HasMaxLength(250).IsRequired(false)` *(Planned G03)* | `NVARCHAR(250) NULL` *(Planned G03)* | **Sửa F11:** SQL hiện tại là NOT NULL; Script 03 (G03) alter thành NULL. |
| **Memory** | `Description` | `note` / `description` | String?, max 2000 ký tự | `HasMaxLength(2000)` | `NVARCHAR(2000) NULL` | Khớp hoàn toàn. |
| **FoodItem** | `Name` | `name` | String, 1–150 ký tự | `HasMaxLength(150)` | `NVARCHAR(150) NOT NULL` | **Sửa R2-06:** Khóa tối đa 150 ký tự (khớp HasMaxLength(150) và SQL schema nvarchar(150)). |
| **FoodItem** | `Color` | `color` | String?, max 20 ký tự | `HasMaxLength(20)` | `NVARCHAR(20) NULL` | Khớp hoàn toàn. |
| **UserProfile** | `DisplayName` | `displayName` | As-Is: không rỗng (`!string.IsNullOrWhiteSpace`, AuthService.cs:661), độ dài sau trim <= 120 (ProfileService.cs:289). (Đề xuất min=2 chưa được duyệt; không thuộc nhiệm vụ G01 trong baseline hiện tại) | `HasMaxLength(120)` | `NVARCHAR(120) NOT NULL` | **Sửa R3-04:** Code As-Is chỉ kiểm tra IsNullOrWhiteSpace và trimmed <= 120; EF/SQL lưu trữ tối đa 120. Bỏ giới hạn min=2 khỏi nhiệm vụ G01. |
| **User** | `UserName` | `userName` | As-Is: không rỗng (`!string.IsNullOrWhiteSpace`, AuthService.cs:656). (Đề xuất 3–50 ký tự chưa được duyệt; không thuộc nhiệm vụ G01 trong baseline hiện tại) | `HasMaxLength(100)` | `NVARCHAR(100) NOT NULL` | **Sửa R3-04:** Code As-Is chỉ kiểm tra IsNullOrWhiteSpace; EF/SQL lưu trữ tối đa 100. Bỏ giới hạn 3–50 khỏi nhiệm vụ G01. |
| **UserProfile** | `Bio` | `bio` | String?, max 500 ký tự | `HasMaxLength(500)` | `NVARCHAR(500) NULL` | Khớp hoàn toàn. |
| **UserProfile** | `Gender` | `gender` | Byte?, nullable (F05) | `HasColumnType("tinyint")` | `TINYINT NULL` | **Sửa F05:** Wire type là `byte?`, không dùng string. |
| **CoupleDisconnectionRequest** | `RequestReason` | `reason` | String, 10–1000 ký tự sau trim (theo cấu hình options `MinReasonLength = 10`, `MaxReasonLength = 1000`, `appsettings.json:35-36`, `CoupleService.cs:214-225`) | `HasMaxLength(1000)` | `NVARCHAR(1000) NOT NULL` | **Sửa R5-01:** Khóa min 10 ký tự theo cấu hình repo (không dùng min=1). |
| **CoupleDisconnectionRequest** | `PartnerReason` | `reason` | String, 10–1000 ký tự sau trim (theo cấu hình options `MinReasonLength = 10`, `MaxReasonLength = 1000`; bắt buộc cho cả approve và reject, `CoupleService.cs:109`) | `HasMaxLength(1000)` | `NVARCHAR(1000) NULL` | **Sửa R5-01:** Khóa min 10 ký tự theo cấu hình repo (không dùng min=1); reason bắt buộc cả khi approve. |
| **CoupleDisconnectionRequest** | `AdminDecisionReason` | `reason` | String, 10–1000 ký tự sau trim (theo cấu hình options `MinReasonLength = 10`, `MaxReasonLength = 1000`, `CoupleService.cs:185, 214-225`) | `HasMaxLength(1000)` | `NVARCHAR(1000) NULL` | **Sửa R5-01:** Khóa min 10 ký tự theo cấu hình repo (không dùng min=1). |

---

## 3. Quy chuẩn Chuyển đổi Dữ liệu FE ↔ API (Adapters & Field Mappings)

| Chủ đề / Dữ liệu | Frontend (Mock / Vector / UI) | Backend API Contract | Entity Domain / Database | Quy chuẩn chuyển đổi (Adapter Rule) |
|---|---|---|---|---|
| **Memory Description** | `description?: string` | `note?: string` (API chấp nhận cả `note` và `description`) | `Memory.Description` (NVARCHAR(2000)) | API giữ field `note` theo contract V1 để tương thích, map vào `Memory.Description`. FE adapter gửi `note`. |
| **Checklist Text** | `text: string` | `title: string` (API chấp nhận cả `title` và `text`) | `DatePlanChecklistItem.Text` (NVARCHAR(300)) | API nhận `title` theo V1 contract hoặc `text`. Domain entity lưu `Text`. FE adapter map thuộc tính hiển thị `text`. |
| **Bản đồ X/Y vs GPS** | `coordinates: { x: number, y: number }` (tọa độ % vector 0..100) | `latitude?: decimal, longitude?: decimal` | `Memory.Latitude`, `Memory.Longitude` (DECIMAL(9,6), DECIMAL(9,6)) | **Tọa độ X/Y của FE là phần trăm trên vector SVG, KHÔNG PHẢI TỌA ĐỘ GPS.** Tuyệt đối không giả lập/tính toán GPS từ X/Y. `latitude` và `longitude` là tùy chọn; nếu truyền thì phải validate cặp: `-90 <= latitude <= 90` và `-180 <= longitude <= 180`. FE lưu X/Y ở local vector setting hoặc gửi riêng; backend chỉ lưu tọa độ địa lý thực. |
| **Thời gian Date Plan** | `date: string` (YYYY-MM-DD), `time: string` (HH:mm) | Plan: `plannedAt` (UTC ISO 8601). Activity: `startTime`, `endTime` (HH:mm:ss local time). | `DatePlan.PlannedAt` (DATETIME2 UTC). `DatePlanActivity.StartTime`, `EndTime` (TIME). | Plan `plannedAt` lưu UTC. Activity dùng `startTime`/`endTime` theo giờ địa phương của plan trong timezone cấu hình `Asia/Ho_Chi_Minh` (không vượt qua nửa đêm). **Quyết định D05 thay thế hoàn toàn `startAt`/`endAt` trong bản thảo cũ.** |
| **Ngân sách Date Plan** | Không có trên mock cũ | `budgetAmount?: decimal`, `currencyCode?: string` | `DatePlan.BudgetAmount` (DECIMAL(18,2)), `CurrencyCode` (NVARCHAR(3)) | Cả 2 trường cùng có giá trị hợp lệ (amount > 0, currency ISO 3 ký tự viết hoa) hoặc cùng `null`. Không được chỉ nhập 1 trong 2 trường. |
| **Quyền riêng tư Diary** | Mock hiển thị chung | `visibility: "CoupleOnly" \| "Private"` | `DatePlanDiaryNote.Visibility` (TINYINT: 1=CoupleOnly, 2=Private) | `Private`: Chỉ tác giả xem và sửa/xóa. `CoupleOnly`: Cả 2 thành viên trong couple được xem; chỉ tác giả mới có quyền sửa/xóa. |
| **Hướng Ledger Piggy** | Chỉ có `amount` dương | `amount: decimal` (> 0), `adjustmentDirection?: "Increase" \| "Decrease"`, `note: string` | `PiggyBankTransaction.Amount` (DECIMAL(18,2) dương), `AdjustmentDirection` (TINYINT: 1=Increase, 2=Decrease) | `Amount` đầu vào luôn là số dương. Giao dịch `Adjustment` bắt buộc có `adjustmentDirection` và `note` (lý do). Số dư tăng khi Increase/Contribution, giảm khi Decrease/Withdrawal. Không dùng số âm. |
| **RowVersion Concurrency** | Không có trên mock | `expectedRowVersion: string` (Base64) | `PiggyBankGoal.RowVersion` (ROWVERSION / byte[]) | Khi Update Goal, Archive Goal, hoặc Tạo Giao dịch Ledger, client bắt buộc gửi `expectedRowVersion`. Server kiểm tra concurrency; nếu lệch trả `409 PIGGY_GOAL_CONCURRENCY_CONFLICT`. Response trả về `rowVersion` mới. |

---

## 4. Danh mục Chi tiết các Endpoint API (Phase 1 & Phase 2)

### Nhóm 1: Auth & Session APIs (8 Endpoints)

#### 1.1 `POST /api/auth/register`
- **Trạng thái:** **Đã có code** (`AuthController.Register`). Kiểm chứng: Build đạt; chưa có integration test xác minh DB và fake SMTP.
- **Quyền hạn:** Anonymous (`[AllowAnonymous]`).
- **Request Body (F01 & R2-09):**
  ```json
  {
    "email": "user@example.com", // string, valid email format, max 256, required (VALIDATION_MAX_LENGTH nếu > 256)
    "userName": "tomnguyen", // string, required, không rỗng, max 100 sau trim (DB storage nvarchar(100))
    "password": "Password123!", // string, min 8 ký tự (_authOptions.PasswordMinLength), required (không tự thêm regex hoa/thường/ký tự đặc biệt)
    "displayName": "Tom Nguyen" // string, required, không rỗng, max 120 sau trim (DB storage nvarchar(120))
  }
  ```
- **Response Data (201 Created) (F07 & F09):** `ApiResponse<EmailVerificationDispatchResponse>`
  ```json
  {
    "success": true,
    "message": "OK",
    "data": {
      "email": "user@example.com",
      "verificationCodeExpiresAt": "2026-11-23T11:15:00Z"
    },
    "errors": []
  }
  ```
  *(Lưu ý F07: Tên trường chính xác là `verificationCodeExpiresAt`, không có trường `deliveryStatus`. Nếu guest quay lại đăng ký cùng email sau khi hết `ResendCooldownSeconds` [60s], server gửi lại OTP mới thay vì khóa suốt 10 phút; đồng thời bảo toàn `Users` chưa xác thực nếu SMTP lỗi).*
- **Lỗi thường gặp (R2-08, R4-05):** `USER_EMAIL_ALREADY_EXISTS` (409), `USER_USERNAME_ALREADY_EXISTS` (409), `AUTH_EMAIL_OTP_RESEND_TOO_SOON` (409 - trong cooldown 60s), `VALIDATION_REQUIRED` (400), `VALIDATION_MAX_LENGTH` (400), `VALIDATION_INVALID_FORMAT` (400), `VALIDATION_MIN_LENGTH` (400), `AUTH_EMAIL_SMTP_NOT_CONFIGURED` (503 - SMTP chưa cấu hình, AuthService.cs), `AUTH_EMAIL_DELIVERY_UNAVAILABLE` (503 - SMTP gửi mail thất bại, AuthService.cs).

#### 1.2 `POST /api/auth/verify-email`
- **Trạng thái:** **Đã có code** (`AuthController.VerifyEmail`).
- **Quyền hạn:** Anonymous.
- **Request Body:**
  ```json
  {
    "email": "user@example.com", // string, required
    "code": "123456" // string, 6 chữ số, required
  }
  ```
- **Response Data (200 OK):** `ApiResponse<AuthTokenResponse>`
  ```json
  {
    "accessToken": "ey...",
    "refreshToken": "guid-token-string",
    "expiresAt": "2026-11-23T11:30:00Z",
    "user": {
      "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "email": "user@example.com",
      "displayName": "Tom Nguyen",
      "roles": ["USER"]
    }
  }
  ```
- **Lỗi (F09):** `AUTH_EMAIL_OTP_INVALID` (401), `AUTH_EMAIL_OTP_EXPIRED` (401), `AUTH_EMAIL_OTP_TOO_MANY_ATTEMPTS` (401), `VALIDATION_REQUIRED` (400).

#### 1.3 `POST /api/auth/resend-email-verification`
- **Trạng thái:** **Đã có code** (`AuthController.ResendEmailVerification`).
- **Quyền hạn:** Anonymous.
- **Request Body:** `{ "email": "user@example.com" }`
- **Response Data (200 OK) (F07):** `ApiResponse<EmailVerificationDispatchResponse>` (`{ "email": "...", "verificationCodeExpiresAt": "..." }`)
- **Lỗi (F09, R2-08, R4-03, R4-05, R5-03):** Thứ tự guard trong `AuthService.cs:304-380`:
  1. Thiếu hoặc `null` email trong payload ➔ MVC chặn trước action trả HTTP `400 Bad Request` kiểu RFC 7807 `ValidationProblemDetails`. Nếu email gửi lên là chuỗi rỗng `""`, whitespace `"   "` hoặc sai định dạng ➔ action xử lý và `AuthService.ResendEmailVerificationAsync:308-315` trả HTTP `400 Bad Request` với mã lỗi `VALIDATION_INVALID_FORMAT` (bỏ `VALIDATION_REQUIRED` per R5-03).
  2. SMTP chưa được cấu hình ➔ `503 Service Unavailable` (`AUTH_EMAIL_SMTP_NOT_CONFIGURED`, AuthService.cs:309, 628-644).
  3. Pending registration không tồn tại hoặc đã hết hạn ➔ `401 Unauthorized` (`AUTH_EMAIL_OTP_EXPIRED`, AuthService.cs:337). Tuyệt đối KHÔNG trả `USER_NOT_FOUND` (404).
  4. Còn trong thời gian cooldown 60s ➔ `409 Conflict` (`AUTH_EMAIL_OTP_RESEND_TOO_SOON`, AuthService.cs:353).
  5. Ngoại lệ khi dispatch mail ➔ `503 Service Unavailable` (`AUTH_EMAIL_DELIVERY_UNAVAILABLE`, AuthService.cs:374).

#### 1.4 `POST /api/auth/login`
- **Trạng thái:** **Đã có code** (`AuthController.Login`).
- **Quyền hạn:** Anonymous.
- **Request Body (R4-01):**
  ```json
  {
    "login": "user@example.com", // string, required (LoginRequest.cs:3 - Wire field là "login", nhận email hoặc username; không dùng "emailOrUsername")
    "password": "Password123!" // string, required
  }
  ```
  *(Lưu ý R4-01: DTO `LoginRequest(string Login, string Password)` trong `LoginRequest.cs:3` khai báo thuộc tính `Login`, serializer mặc định ánh xạ thành wire field `"login"`, nhận email hoặc username. Payload gửi `"emailOrUsername"` khiến `Login = null` và MVC model validation tự động chặn trả 400 BadRequest. Request example phải dùng field `"login"`).*
- **Response Data (200 OK):** `ApiResponse<AuthTokenResponse>`
- **Lỗi (R2-08):** `AUTH_INVALID_CREDENTIALS` (401), `AUTH_USER_LOCKED` (401 - UserStatus.Locked trả 401 theo AuthService.cs:704), `AUTH_EMAIL_NOT_CONFIRMED` (403).

#### 1.5 `POST /api/auth/refresh`
- **Trạng thái:** **Đã có code** (`AuthController.Refresh`).
- **Quyền hạn:** Anonymous.
- **Request Body:** `{ "refreshToken": "string" }`
- **Response Data (200 OK):** `ApiResponse<AuthTokenResponse>`
- **Lỗi:** `AUTH_REFRESH_TOKEN_INVALID` (401), `AUTH_REFRESH_TOKEN_EXPIRED` (401), `AUTH_REFRESH_TOKEN_REUSED` (409 - thu hồi toàn bộ phiên user).

#### 1.6 `POST /api/auth/logout`
- **Trạng thái:** **Đã có code** (`AuthController.Logout`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanUseUserApp)]`, AuthController.cs:101. Policy yêu cầu claim `permission: "CanUseUserApp"` per AuthorizationExtensions.cs:71-83; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Request Body:** `{ "refreshToken": "string" }`
- **Response Data (200 OK):** `ApiResponse<LogoutResponse>` (`{ "loggedOut": true }`)

#### 1.7 `POST /api/auth/logout-all`
- **Trạng thái:** **Đã có code** (`AuthController.LogoutAll`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanUseUserApp)]`, AuthController.cs:120. Policy yêu cầu claim `permission: "CanUseUserApp"` per AuthorizationExtensions.cs:71-83; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Quy tắc bảo mật:** Thu hồi toàn bộ `RefreshTokens` đang hoạt động và xoay vòng `User.SecurityStamp`, làm mất hiệu lực tức thì mọi JWT access token đã phát hành trước đó (`JwtBearerEvents.OnTokenValidated` kiểm tra `security_stamp`, `!IsDeleted`, `Status == Active`).
- **Response Data (200 OK) (F07):** `ApiResponse<LogoutAllResponse>` (`{ "revokedTokenCount": 3 }`)

#### 1.8 `GET /api/auth/me`
- **Trạng thái:** **Đã có code** (`AuthController.Me`).
- **Quyền hạn:** Authenticated (`[Authorize]`).
- **Response Data (200 OK) (R4-04):** `ApiResponse<CurrentUserResponse>`
  ```json
  {
    "id": "guid",
    "email": "user@example.com",
    "userName": "tomnguyen",
    "roles": ["USER"],
    "permissions": ["CanUseUserApp", "CanManageOwnProfile", "CanManageOwnCouple"]
  }
  ```
  *(Lưu ý R4-04: Wire contract trường `permissions` trả về danh sách các claim quyền hạn thực tế được gán cho role [theo `AuthorizationPolicyNames`, ví dụ với role `USER` là `"CanUseUserApp"`, `"CanManageOwnProfile"`, `"CanManageOwnCouple"`]; KHÔNG dùng định dạng giả định `"couples:read"`/`"couples:write"`. Khi token thiếu permission cần thiết theo policy, runtime trả `403 Forbidden` với mã lỗi `AUTH_PERMISSION_REQUIRED`, AuthorizationExtensions.cs:58-64).*

---

### Nhóm 2: Profile & Aura ID APIs (4 Endpoints)

#### 2.1 `GET /api/me`
- **Trạng thái:** **Đã có code** (`MeController.Get`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnProfile)]`, MeController.cs:12. Policy yêu cầu claim `permission: "CanManageOwnProfile"` per AuthorizationExtensions.cs:71-83; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Response Data (200 OK) (F05 & F07):** `ApiResponse<CurrentProfileResponse>`
  ```json
  {
    "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6", // Guid (tên trường là id, không phải userId)
    "email": "user@example.com",
    "userName": "tomnguyen",
    "displayName": "Tom Nguyen",
    "bio": "Bio description",
    "birthDate": "2000-01-01", // DateOnly?
    "gender": 1, // byte? (F05: Wire type là byte?, không dùng string)
    "avatarFileId": "guid-or-null",
    "avatarUrl": "/api/files/guid/content",
    "auraId": "AURA-9821",
    "status": "Active",
    "activeCoupleId": "guid-or-null"
  }
  ```

#### 2.2 `PUT /api/me/profile`
- **Trạng thái:** **Đã có code** (`MeController.UpdateProfile`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnProfile)]`, MeController.cs:12. Policy yêu cầu claim `permission: "CanManageOwnProfile"`; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Request Body (F05 & R2-09):**
  ```json
  {
    "displayName": "Tom Nguyen", // string, required, không rỗng, độ dài sau trim tối đa 120 ký tự
    "bio": "New bio", // string?, độ dài sau trim tối đa 500 ký tự, optional
    "birthDate": "2000-01-01", // DateOnly?, <= ngày UTC hiện tại, optional
    "avatarFileId": "guid-or-null", // Guid?, optional
    "gender": 1 // byte?, null hoặc 1..3, optional (F05)
  }
  ```
- **Quy tắc Gắn Avatar (R2-02) & Realtime Sync:** Avatar là tài nguyên cá nhân của người dùng, **tuyệt đối không yêu cầu user phải có active couple** (user độc thân vẫn upload và gắn avatar cho chính mình). Chỉ yêu cầu `file.OwnerUserId == CurrentUserId` và `file.Purpose == Avatar`. Khi cập nhật làm thay đổi `DisplayName` hoặc `AvatarFileId` của thành viên đang có active couple, server phát realtime event `CoupleStateChanged` cho các thành viên active.
- **Lỗi (R3-05):** `PROFILE_AVATAR_INVALID_FILE` (400), `VALIDATION_REQUIRED` (400), `VALIDATION_MAX_LENGTH` (400), `VALIDATION_OUT_OF_RANGE` (400 - `birthDate` tương lai hoặc `gender` ngoài `1..3`).

#### 2.3 `POST /api/me/aura-id/regenerate`
- **Trạng thái:** **Đã có code** (`MeController.RegenerateAuraId`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnProfile)]`, MeController.cs:12. Policy yêu cầu claim `permission: "CanManageOwnProfile"`; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Quy tắc:** Bị chặn nếu user đang có lời mời couple ở trạng thái `Pending` (dù là người gửi hay người nhận).
- **Response Data (200 OK):** `ApiResponse<AuraIdResponse>` (`{ "auraId": "AURA-4312" }`)
- **Lỗi:** `PROFILE_AURA_ID_REGENERATE_BLOCKED` (409).

#### 2.4 `GET /api/users/by-aura/{auraId}`
- **Trạng thái:** **Đã có code** (`UsersController.LookupByAuraId`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, UsersController.cs:12. Policy yêu cầu claim `permission: "CanManageOwnCouple"`; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Response Data (200 OK) (F07):** `ApiResponse<AuraLookupResponse>`
  ```json
  {
    "auraId": "AURA-1122",
    "displayName": "Jerry Tran",
    "avatarUrl": "/api/files/guid/content"
  }
  ```
  *(Lưu ý F07: Tuyệt đối không tự thêm trường `userId` nhằm bảo vệ quyền riêng tư. Chỉ tra cứu các tài khoản `!IsDeleted && Status == Active`; tài khoản bị khóa hoặc xóa mềm trả `404 PROFILE_AURA_ID_NOT_FOUND`).*
- **Lỗi:** `PROFILE_AURA_ID_NOT_FOUND` (404).

---

### Nhóm 3: Couple Invitations APIs (5 Endpoints)

#### 3.1 `POST /api/couple-invitations`
- **Trạng thái:** **Đã có code** (`CoupleInvitationsController.Send`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CoupleInvitationsController.cs:12. Policy yêu cầu claim `permission: "CanManageOwnCouple"`; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Request Body (F02, Migration 09):**
  ```json
  {
    "receiverAuraId": "AURA-1122", // string, required, không rỗng
    "message": "Ket doi cung minh nhe!" // string?, optional, sau trim tối đa 200 ký tự (lưu vào app.CoupleInvitations.Message)
  }
  ```
- **Quy tắc (R2-08, Migration 09):**
  - `receiverAuraId`: bắt buộc không rỗng (`400 VALIDATION_REQUIRED`); người gửi và người nhận đều phải ở trạng thái `UserStatus.Active && !IsDeleted` (nếu receiver bị khóa/xóa trả `404 PROFILE_AURA_ID_NOT_FOUND`).
  - `message`: trim khoảng trắng; nếu vượt quá `200` ký tự trả `400 VALIDATION_MAX_LENGTH`. Giá trị được lưu DB, trả trong `CoupleInvitationSummaryResponse.message` và đính kèm trong notification `dataJson`.
  - Không tự mời chính mình (`COUPLE_CANNOT_INVITE_SELF` - 409 Conflict).
  - Không gửi khi đã có Active couple (`COUPLE_ALREADY_ACTIVE` - 409; tái kiểm tra bên trong transaction `Serializable` sau `AcquireUserPairLocksAsync`).
  - Không gửi trùng lời mời đang Pending đến cùng một người (`INVITATION_ALREADY_PENDING` - 409).
  - Nếu đối phương đã gửi lời mời đang Pending cho mình, từ chối (`INVITATION_REVERSE_PENDING_EXISTS` - 409).
- **Response Data (201 Created) (R2-08):** `ApiResponse<CoupleInvitationSummaryResponse>` (gồm trường `message?: string`).

#### 3.2 `GET /api/couple-invitations`
- **Trạng thái:** **Đã có code** (`CoupleInvitationsController.List`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CoupleInvitationsController.cs:12).
- **Query Params (F06 & F08):**
  - `box`: `"inbox"` | `"sent"` (default: `"inbox"`). *(F06: Giữ box theo CoupleInvitationQuery, không dùng direction).*
  - `status`: string? (`"Pending"`, `"Accepted"`, `"Rejected"`, `"Expired"`, `"Cancelled"`).
  - `pageNumber`: int (default 1).
  - `pageSize`: int (default 20).
- **Response Data (200 OK) (F08):** `ApiResponse<PagedResult<CoupleInvitationSummaryResponse>>` (dùng `totalItems`).

#### 3.3 `POST /api/couple-invitations/{id}/accept`
- **Trạng thái:** **Đã có code** (`CoupleInvitationsController.Accept`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CoupleInvitationsController.cs:12); chỉ người nhận mới được chấp nhận (`INVITATION_RECEIVER_ONLY` - 403).
- **Request Body (F02 / Section 3):**
  ```json
  {
    "relationshipStartDate": "2025-01-01" // DateOnly?, optional (nếu không truyền, mặc định lấy ngày hiện tại)
  }
  ```
- **Quy tắc:** Thực hiện trong DB Transaction với SERIALIZABLE lock. Nếu một trong hai người đã có active couple tại thời điểm commit, trả `COUPLE_ALREADY_ACTIVE` (409).
- **Response Data (200 OK):** `ApiResponse<CoupleSummaryResponse>`

#### 3.4 `POST /api/couple-invitations/{id}/reject`
- **Trạng thái:** **Đã có code** (`CoupleInvitationsController.Reject`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CoupleInvitationsController.cs:12); chỉ người nhận (`INVITATION_RECEIVER_ONLY` - 403).

#### 3.5 `POST /api/couple-invitations/{id}/cancel`
- **Trạng thái:** **Đã có code** (`CoupleInvitationsController.Cancel`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CoupleInvitationsController.cs:12); chỉ người gửi (`INVITATION_SENDER_ONLY` - 403).

---

### Nhóm 4: Couple Lifecycle, Disconnect & History APIs (11 Endpoints)

#### 4.1 `GET /api/couples/current`
- **Trạng thái:** **Đã có code** (`CouplesController.GetCurrent`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CouplesController.cs:12. Policy yêu cầu claim `permission: "CanManageOwnCouple"`; thiếu trả 403 `AUTH_PERMISSION_REQUIRED`).
- **Quy tắc:** Đọc active couple của user hiện tại. Nếu user không có active couple, trả lỗi `404 COUPLE_NOT_FOUND`.
- **Response Data (200 OK):** `ApiResponse<CurrentCoupleResponse>`

#### 4.2 `GET /api/couples/current/disconnection-request`
- **Trạng thái:** **Đã có code** (`CouplesController.GetCurrentDisconnectionRequest`). Planned metadata update (G02).
- **Quyền hạn:** Active member của current couple (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CouplesController.cs:12).
- **Response Data (200 OK):** `ApiResponse<CoupleDisconnectionRequestResponse>`
  ```json
  {
    "id": "guid",
    "coupleId": "guid",
    "requestedByUserId": "guid",
    "requestedByDisplayName": "Tom Nguyen",
    "requestReason": "Ly do chia tay",
    "respondedByUserId": null,
    "partnerReason": null,
    "adminReviewedByUserId": null,
    "adminDecisionReason": null,
    "status": "PendingPartnerApproval",
    "createdAt": "2026-11-23T10:00:00Z",
    "respondedAt": null,
    "adminReviewedAt": null,
    "partnerDeadlineAt": "2026-11-26T10:00:00Z", // 72 giờ từ CreatedAt
    "expiresAt": "2026-11-30T10:00:00Z", // 7 ngày từ CreatedAt (null nếu PendingAdminReview)
    "canWithdraw": true, // true nếu current user == requester và status in [PendingPartnerApproval, PartnerRejected, PendingAdminReview]
    "canEscalate": false, // true nếu current user == requester và (status == PartnerRejected HOẶC (status == PendingPartnerApproval và now >= partnerDeadlineAt))
    "rowVersion": "AAAAAAAAB9M="
  }
  ```

#### 4.3 `POST /api/couples/current/disconnection-requests`
- **Trạng thái:** **Đã có code** (`CouplesController.CreateDisconnectionRequest`). Planned cooldown/deadline update (G02).
- **Quyền hạn:** Active member của current couple (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CouplesController.cs:12).
- **Request Body (R5-01):** `{ "reason": "string, 10-1000 ký tự sau trim theo options, required" }`
- **Quy tắc D01 & Options (R5-01):**
  - Validation reason tuân thủ `CoupleService.ValidateReason` (`CoupleService.cs:79, 214-225`): độ dài sau trim phải từ `_disconnectionOptions.MinReasonLength` (10 ký tự per `appsettings.json:35`) đến `_disconnectionOptions.MaxReasonLength` (1000 ký tự per `appsettings.json:36`). Ngắn hơn 10 ký tự trả `400 VALIDATION_MIN_LENGTH`.
  - Nếu đã có request unresolved (`IsOpen = true`), trả `COUPLE_DISCONNECTION_REQUEST_ALREADY_PENDING` (409).
  - Kiểm tra Cooldown: Nếu requester từng bị AdminRejected trong couple này và chưa đủ 7 ngày kể từ `AdminReviewedAt`, trả `409 COUPLE_DISCONNECTION_COOLDOWN_ACTIVE` với `details.nextAllowedAt`.
  - Snapshot `partnerDeadlineAt = now.AddHours(72)` và `expiresAt = now.AddDays(7)`, gán `IsOpen = true`.
- **Response Data (201 Created) (R3-05):** `ApiResponse<CoupleDisconnectionRequestResponse>` (khớp `StatusCodes.Status201Created` trong `CouplesController.cs:59` và `ApplicationResultStatus.Created` trong `CoupleService.cs:104`).

#### 4.4 `POST /api/couples/current/disconnection-requests/{requestId}/respond`
- **Trạng thái:** **Đã có code** (`CouplesController.RespondToDisconnectionRequest`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CouplesController.cs:12); chỉ partner của requester trong cùng active couple (`COUPLE_DISCONNECTION_REQUEST_RESPONDER_ONLY` - 403).
- **Request Body (R3-06, R4-02, R5-01):**
  ```json
  {
    "approve": true, // boolean, required
    "reason": "Dong y chia tay theo nguyen vong" // string, 10-1000 ký tự sau trim theo options, required cho cả approve=true và approve=false (CoupleDisconnectionRequestContracts.cs:5, CoupleService.cs:109, appsettings.json:35-36)
  }
  ```
- **Quy tắc D01 & As-Is Two-Tier Validation (R3-06, R4-02, R5-01):**
  - **Reason là bắt buộc cho cả hai trường hợp approve=true và approve=false:** DTO `RespondToCoupleDisconnectionRequest(bool Approve, string Reason)` trong `CoupleDisconnectionRequestContracts.cs:5` khai báo `Reason` non-nullable.
  - **Tầng 1 — Model Binding (ASP.NET Core MVC) (R4-02):** Nếu payload JSON thiếu trường `reason` hoặc truyền `"reason": null`, cơ chế `ModelStateInvalidFilter` của MVC (`Program.cs:31`) sẽ chặn trước khi vào controller action, trả về HTTP `400 Bad Request` kiểu RFC 7807 `ValidationProblemDetails` (chứa `errors: { "Reason": ["The Reason field is required."] }`, `traceId`) mà KHÔNG có envelope `ApiResponse<T>` của ứng dụng và không có `errors[].code`.
  - **Tầng 2 — Nghiệp vụ ứng dụng (CoupleService.ValidateReason) (R4-02, R5-01):** Nếu payload truyền chuỗi rỗng `""`, toàn khoảng trắng `"   "`, hoặc chuỗi có độ dài sau trim ngắn hơn `_disconnectionOptions.MinReasonLength` (cấu hình hiện tại trong repo là 10 ký tự, `appsettings.json:35`), dữ liệu bind thành công qua MVC và đi vào `CoupleService.RespondToDisconnectionRequestAsync:109` gọi `ValidateReason(command.Reason)` (`CoupleService.cs:214-225`). Service trả về `ValidationError`, được `ApiControllerBase:44` bọc trong envelope ứng dụng `ApiResponse<T>` với mã lỗi `VALIDATION_MIN_LENGTH` (HTTP 400). Tương tự nếu dài hơn `_disconnectionOptions.MaxReasonLength` (1000 ký tự per `appsettings.json:36`), trả về envelope `ApiResponse<T>` với mã lỗi `VALIDATION_MAX_LENGTH` (HTTP 400).
  - Cả hai nhánh `approve = true` và `approve = false` đều phải tuân theo 2 tầng validation trên.
  - Nếu `approve == true` (và reason hợp lệ): Chuyển trạng thái sang `PartnerApproved`, `IsOpen = false`, chuyển `Couple` sang `Disconnected`, các thành viên chuyển sang `Left` (có `LeftAt = now`).
  - Nếu `approve == false` (và reason hợp lệ): Chuyển trạng thái sang `PartnerRejected`. Couple vẫn `Active`, `IsOpen` vẫn `true`. Request giữ `expiresAt` ban đầu để hết hạn sau 7 ngày nếu không escalate.

#### 4.5 `POST /api/couples/current/disconnection-requests/{requestId}/escalate`
- **Trạng thái:** **Đã có code** (`CouplesController.EscalateDisconnectionRequest`).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CouplesController.cs:12); chỉ requester (`COUPLE_DISCONNECTION_REQUEST_REQUESTER_ONLY` - 403).
- **Quy tắc D01:**
  - Chỉ được escalate khi: `Status == PartnerRejected` HOẶC (`Status == PendingPartnerApproval` và `now >= partnerDeadlineAt` [72 giờ]).
  - Khi chuyển sang `PendingAdminReview`: Bỏ `expiresAt` (gán thành `null`), `IsOpen` vẫn `true`.

#### 4.6 `POST /api/couples/current/disconnection-requests/{requestId}/withdraw` (Route mới chốt D01)
- **Trạng thái:** **Planned** (Owner: **G02**).
- **Quyền hạn:** Authenticated (`[Authorize(Policy = AuthPolicies.CanManageOwnCouple)]`, CouplesController.cs:12); chỉ requester (`COUPLE_DISCONNECTION_REQUEST_REQUESTER_ONLY` - 403).
- **Quy tắc D01:**
  - Cho phép rút đơn khi request đang ở một trong 3 trạng thái: `PendingPartnerApproval`, `PartnerRejected`, HOẶC `PendingAdminReview`.
  - Chuyển trạng thái sang `Withdrawn`, `IsOpen = false`. Couple vẫn giữ nguyên trạng thái `Active`.
  - Nếu đua trạng thái (race condition) với hành động Approve của Partner hoặc Admin: Giao dịch nào commit trước sẽ thắng; giao dịch sau bị từ chối với `409 COMMON_CONFLICT`.

#### 4.7 `GET /api/admin/couple-disconnection-requests/pending`
- **Trạng thái:** **Đã có code** (`AdminCoupleDisconnectionRequestsController.GetPending`).
- **Quyền hạn:** Quyền `CanManageUsers` (`[Authorize(Policy = "CanManageUsers")]`). Role `ADMIN` được cấp quyền này; `USER` và `MANAGER` thông thường bị chặn (`403`).
- **Response Data (200 OK):** `ApiResponse<IReadOnlyList<CoupleDisconnectionRequestResponse>>`

#### 4.8 `POST /api/admin/couple-disconnection-requests/{requestId}/decision`
- **Trạng thái:** **Đã có code** (`AdminCoupleDisconnectionRequestsController.Decide`).
- **Quyền hạn:** `CanManageUsers`.
- **Request Body (R5-01):** `{ "approve": true, "reason": "Admin xet duyet ly do hop le (10-1000 ký tự sau trim per CoupleService.cs:185, appsettings.json:35-36)" }`
- **Quy tắc D01:**
  - Nếu `approve == true`: Chuyển request sang `AdminApproved`, `IsOpen = false`, Couple sang `Disconnected`.
  - Nếu `approve == false`: Chuyển request sang `AdminRejected`, `IsOpen = false`. Kích hoạt cooldown 7 ngày tính từ `AdminReviewedAt` đối với requester của couple đó.

#### 4.9 `GET /api/couples/history` (Route mới chốt D01)
- **Trạng thái:** **Planned** (Owner: **G02**).
- **Quyền hạn:** Authenticated (`[Authorize]`).
- **Quy tắc D01/D02:** Truy vấn danh sách các couple đã kết thúc (`Status = Disconnected` hoặc `Archived`) mà user hiện tại từng là thành viên (`CoupleMember.UserId == CurrentUserId`).
- **Response Data (200 OK) (F08):** `ApiResponse<PagedResult<CoupleHistorySummaryResponse>>` (dùng `totalItems`).

#### 4.10 `GET /api/couples/{coupleId}` (Route mới chốt D01)
- **Trạng thái:** **Planned** (Owner: **G02**).
- **Quyền hạn:** User phải là thành viên hiện tại hoặc cựu thành viên của `coupleId`. Nếu không thuộc couple, trả `404 COUPLE_NOT_FOUND`.
- **Response Data (200 OK):** `ApiResponse<CoupleDetailResponse>`

#### 4.11 `GET /api/couples/{coupleId}/disconnection-requests` (Route mới chốt D01)
- **Trạng thái:** **Đã có code** (`CouplesController.GetDisconnectionRequests`).
- **Quyền hạn:** User phải là thành viên hoặc cựu thành viên của `coupleId`.
- **Response Data (200 OK) (F08):** `ApiResponse<PagedResult<CoupleDisconnectionRequestResponse>>` (dùng `totalItems`).

#### 4.12 G09 Home Hero Background & Partner Sync APIs (3 Endpoints)
- *(State retrieval)* `GET /api/dashboard`: Trả về `heroBackgroundUrl` và `pendingHeroSync` (`DashboardHeroSyncRequestResponse`) riêng của thành viên hiện tại (`CoupleMembers.HeroBackgroundFileId`) kèm yêu cầu đồng bộ `CoupleHeroSyncRequests` đang `Pending` (nếu có).
- `POST /api/couples/current/hero-background`: Body `{ "fileId": "guid" }` (`FilePurpose.CoupleHeroBackground`). Chỉ cập nhật ảnh nền cho phía người upload ngay lập tức, chuyển sang `Superseded` các yêu cầu sync cũ còn `Pending`, tạo bản ghi `CoupleHeroSyncRequests` mới gửi tới partner, bắn notification + SignalR `HeroBackgroundChanged`.
- `POST /api/couples/current/hero-background/sync-requests/{requestId}/respond`: Body `{ "approve": true|false }`. Chỉ `TargetUserId` mới được phản hồi (`403 COUPLE_HERO_SYNC_TARGET_ONLY`); chỉ áp dụng khi `Pending` (`409 COUPLE_HERO_SYNC_NOT_PENDING`). `approve: true` đồng bộ `HeroBackgroundFileId` sang partner; `approve: false` giữ nguyên ảnh hiện tại của partner.
- `DELETE /api/couples/current/hero-background`: Xóa ảnh nền riêng của người gọi về mặc định (`null`) mà không ghi đè ảnh của partner, đồng thời chuyển sang `Superseded` đề xuất sync đang mở do người gọi đề xuất.

---

### Nhóm 5: Dashboard API (1 Endpoint)

#### 5.1 `GET /api/dashboard`
- **Trạng thái:** **Planned** (Owner: **G07**).
- **Quyền hạn:** Authenticated (`[Authorize]`).
- **Quy tắc D08:**
  - **Trường hợp chưa ghép đôi (No Active Couple):** Trả `200 OK` với body chuẩn:
    ```json
    {
      "hasActiveCouple": false,
      "couple": null,
      "daysTogether": 0,
      "summaries": {
        "memoriesCount": 0,
        "datePlansCount": 0,
        "foodItemsCount": 0,
        "activePiggyGoalsCount": 0
      },
      "upcomingMilestones": []
    }
    ```
  - **Trường hợp có Active Couple:**
    - `daysTogether`: Tính theo cùng công thức UTC với current couple.
    - `summaries`:
      - `memoriesCount`: Chỉ đếm memory active, chưa xóa, được phép nhìn thấy (loại trừ Private của đối phương).
      - `datePlansCount`: Đếm các date plan không thuộc trạng thái `Archived` và chưa bị xóa mềm.
      - `foodItemsCount`: Đếm các món ăn active, chưa xóa thuộc couple.
      - `activePiggyGoalsCount`: Đếm các piggy goals ở trạng thái `Active`, chưa xóa.
    - `upcomingMilestones`: Lấy tối đa 5 milestone chưa hoàn thành, có `TargetDate` từ ngày UTC hiện tại đến 90 ngày tới, sắp xếp `TargetDate ASC`, `Id ASC`.

---

### Nhóm 6: File Storage APIs (2 Endpoints)

#### 6.1 `POST /api/files`
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quyền hạn:** Authenticated (`[Authorize]`).
- **Request:** `multipart/form-data`:
  - `file`: Stream file nhị phân.
  - `purpose`: `"Avatar"` (max 3 MB), `"MemoryImage"` (max 10 MB), `"DatePlanCover"` (max 10 MB).
- **Quy tắc D03 / F03 / F04:**
  - Validate: Extension (.jpg, .jpeg, .png, .webp), MIME type, magic bytes.
  - Lưu ngoài public webroot. Ghi bản ghi vào `app.Files` với `OwnerUserId = CurrentUserId`, `IsDeleted = 0`.
- **Response Data (201 Created):** `ApiResponse<UploadedFileDto>` (`{ "id": "guid", "originalFileName": "...", "contentType": "...", "fileSizeBytes": 1048576, "createdAt": "..." }`)

#### 6.2 `GET /api/files/{id}/content` (Route mới chốt D03)
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quyền hạn:** Authenticated (`[Authorize]`).
- **Quy tắc Phân quyền Đọc File (F03 & F04):**
  - **File chưa gắn thực thể (Unattached):** BẤT KỂ PURPOSE LÀ GÌ (KỂ CẢ AVATAR), CHỈ DUY NHẤT UPLOADER (`OwnerUserId == CurrentUserId`) MỚI ĐƯỢC PHÉP ĐỌC. Purpose không phải là điều kiện bypass authorization (F03).
  - **File đã thực sự được gắn làm Avatar (`UserProfile.AvatarFileId == file.Id`):** Mọi user đã xác thực trong hệ thống đều được phép đọc avatar của người khác (F03).
  - **File gắn với Memory:** Phân quyền theo thực thể Memory cha:
    - Nếu Memory là `Private`: Chỉ tác giả tạo memory mới được tải file.
    - Nếu Memory là `CoupleOnly`: Thành viên hiện tại hoặc cựu thành viên của couple đó được tải.
  - **File gắn với DatePlan (`DatePlan.CoverFileId`):** Thành viên hiện tại hoặc cựu thành viên của couple đó được tải.
  - **Không có quyền:** Trả `404 FILE_NOT_FOUND` (không trả 403 để tránh lộ ID).
- **Response:** Binary Stream (`FileStreamResult`).

---

### Nhóm 7: Memory Map APIs (6 Endpoints)

#### 7.1 `GET /api/memories`
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quyền hạn:** Authenticated. Mặc định active couple; có thể truyền `coupleId` để đọc lịch sử couple cũ.
- **Query Params (F08):** `pageNumber`, `pageSize`, `search`, `type` (Visited | Wishlist), `isFavorite` (bool?), `coupleId` (guid?).
- **Response Data (200 OK) (F08):** `ApiResponse<PagedResult<MemorySummaryResponse>>` (dùng `totalItems`). Chỉ trả về memory CoupleOnly hoặc Private của chính user.

#### 7.2 `POST /api/memories`
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quyền hạn:** Active member của active couple (chặn ghi nếu couple Disconnected: `409 COUPLE_DISCONNECTED_READONLY`).
- **Request Body (F10 & F11):**
  ```json
  {
    "title": "Chuyen di Da Lat", // string, 1-200 ký tự, required
    "locationName": "Ho Xuan Huong", // string?, max 250 ký tự, optional (F11: D03 quy định location là tùy chọn)
    "latitude": 11.940419, // decimal?, -90..90, optional
    "longitude": 108.458313, // decimal?, -180..180, optional
    "memoryDate": "2026-11-20", // DateOnly, required
    "type": "Visited", // Visited (1) | Wishlist (2), required
    "note": "Ky niem dep", // string?, max 2000 ký tự, optional (map entity Description)
    "visibility": "CoupleOnly", // CoupleOnly (1) | Private (2). Public (3) bị từ chối 422 MEMORY_PUBLIC_SHARING_NOT_ALLOWED
    "fileIds": ["guid1", "guid2"] // Guid[], tối đa 10 ảnh
  }
  ```
- **Quy tắc Gắn File (F04):**
  - Từng file trong `fileIds` phải thuộc sở hữu của uploader (`OwnerUserId == CurrentUserId`).
  - Purpose phải là `MemoryImage`.
  - File chưa từng được gắn vào memory khác, và không tái sử dụng file từ couple cũ (F04).
- **Response Data (201 Created):** `ApiResponse<MemoryDetailResponse>`

#### 7.3 `GET /api/memories/{id}`
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quyền hạn:** User phải thuộc couple của memory. Nếu memory `Private` và user không phải tác giả -> trả `404 MEMORY_NOT_FOUND`.

#### 7.4 `PUT /api/memories/{id}`
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quyền hạn:**
  - Nếu memory `Private`: Chỉ tác giả mới được sửa.
  - Nếu memory `CoupleOnly`: Tác giả luôn được sửa; partner chỉ được sửa nếu `CoupleSettings.AllowPartnerEditMemory == true`.
  - Nếu couple đã Disconnected -> trả `409 COUPLE_DISCONNECTED_READONLY`.

#### 7.5 `DELETE /api/memories/{id}`
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quyền hạn:** Tác giả (hoặc partner nếu setting cho phép). Xóa mềm (`IsDeleted = true`, `DeletedAt = now`).

#### 7.6 `POST /api/memories/{id}/favorite`
- **Trạng thái:** **Planned** (Owner: **G03**).
- **Quy tắc D03:** Cả hai thành viên active đều có thể toggle favorite (`IsFavorite = !IsFavorite`). Bị chặn nếu couple Disconnected (`409`).

---

### Nhóm 8: Food Roulette APIs (7 Endpoints)

#### 8.1 `GET /api/food-categories` (Route mới chốt D04)
- **Trạng thái:** **Planned** (Owner: **G04**).
- **Response Data (200 OK):** `ApiResponse<IReadOnlyList<FoodCategoryResponse>>` (danh mục đang `IsActive = true`).

#### 8.2 `GET /api/food-items`
- **Trạng thái:** **Planned** (Owner: **G04**).
- **Query Params:** `categoryId` (guid?), `isActive` (bool?), `coupleId` (guid? để đọc lịch sử).
- **Response Data (200 OK):** `ApiResponse<IReadOnlyList<FoodItemResponse>>`

#### 8.3 `POST /api/food-items`
- **Trạng thái:** **Planned** (Owner: **G04**).
- **Request Body (F10 & R2-06):**
  ```json
  {
    "name": "Pho Bo", // string, 1-150 ký tự, required (R2-06: khớp HasMaxLength(150) và SQL nvarchar(150))
    "color": "#FF5733", // string?, max 20 ký tự, optional
    "categoryId": "guid" // Guid?, optional (phải active)
  }
  ```
- **Quy tắc D04:** Tên món trim, không phân biệt hoa thường. Không trùng tên món chưa xóa trong cùng couple (`409 FOOD_ITEM_DUPLICATE_NAME`).
- **Response Data (201 Created):** `ApiResponse<FoodItemResponse>`

#### 8.4 `PUT /api/food-items/{id}`
- **Trạng thái:** **Planned** (Owner: **G04**).
- **Quy tắc:** Cập nhật name (max 150 - R2-06), color (max 20), categoryId, isActive. Chặn trùng tên và chặn khi couple Disconnected (`409`).

#### 8.5 `DELETE /api/food-items/{id}`
- **Trạng thái:** **Planned** (Owner: **G04**).
- **Quy tắc:** Xóa mềm (`IsDeleted = true`). Không xóa vật lý.

#### 8.6 `POST /api/food-roulette/spins`
- **Trạng thái:** **Planned** (Owner: **G04**).
- **Header bắt buộc:** `Idempotency-Key: <UUID>` (theo D07).
- **Request Body:** `{ "categoryId": "guid?", "note": "string? (max 500)" }`
- **Quy tắc D04 & D07:**
  - Lọc món: `CoupleId == ActiveCoupleId`, `IsActive == true`, `IsDeleted == false` (và đúng category nếu có).
  - Nếu rỗng: Trả `409 FOOD_ROULETTE_EMPTY`, **tuyệt đối không ghi spin**.
  - Server chọn đều một món; lưu vào `app.FoodRouletteSpins`: `SelectedFoodItemId`, `SelectedFoodItemNameSnapshot` (snapshot tên món), `SpunByUserId`, `ResultAt`, `Note`. Commit đồng thời với IdempotencyRecord và AuditLog.
- **Response Data (200 OK):** `ApiResponse<FoodRouletteSpinResultResponse>`

#### 8.7 `GET /api/food-roulette/spins` (Route mới chốt D04)
- **Trạng thái:** **Planned** (Owner: **G04**).
- **Response Data (200 OK) (F08):** `ApiResponse<PagedResult<FoodRouletteSpinHistoryResponse>>` (dùng `totalItems`).

---

### Nhóm 9: Date Planner APIs (17 Endpoints)

#### 9.1 Ma trận Phân quyền & Vòng đời Date Plan (F12, F13, R2-03, R2-04, R2-05, R2-10)

Bảng đối chiếu toàn diện giữa Actor, Thao tác, Cài đặt `AllowPartnerEditDatePlan` và Trạng thái Plan:

| Thao tác (Operation) | Actor | Trạng thái `Draft` / `Planned` | Trạng thái `Done` | Trạng thái `Cancelled` | Trạng thái `Archived` | Couple `Disconnected` |
|---|---|---|---|---|---|---|
| **Cập nhật DatePlan** (`PUT /date-plans/{id}`) | Creator<br>Partner (`Allow=true`)<br>Partner (`Allow=false`) | Cho phép<br>Cho phép<br>Bị chặn `403 DATE_PLAN_PARTNER_EDIT_DISABLED` | Bị chặn `409`<br>Bị chặn `409`<br>Bị chặn `403` | Bị chặn `409`<br>Bị chặn `409`<br>Bị chặn `403` | Bị chặn `409`<br>Bị chặn `409`<br>Bị chặn `403` | Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly` |
| **Chuyển Status** (`POST /status` - **R2-03 & R2-04**) | Creator<br>Partner (`Allow=true`)<br>Partner (`Allow=false`) | Theo State Machine D05<br>Theo State Machine D05<br>Bị chặn `403 DATE_PLAN_PARTNER_EDIT_DISABLED` | Cho phép ➔ Archived<br>Cho phép ➔ Archived<br>Bị chặn `403` | Cho phép ➔ Archived (R2-04)<br>Cho phép ➔ Archived (R2-04)<br>Bị chặn `403` | Terminal (bị chặn 409)<br>Terminal (bị chặn 409)<br>Bị chặn `403` | Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly` |
| **Thêm/Sửa/Xóa Activity** | Creator<br>Partner (`Allow=true`)<br>Partner (`Allow=false`) | Cho phép<br>Cho phép<br>Bị chặn `403 DATE_PLAN_PARTNER_EDIT_DISABLED` | Bị chặn `409`<br>Bị chặn `409`<br>Bị chặn `403` | Bị chặn `409`<br>Bị chặn `409`<br>Bị chặn `403` | Bị chặn `409`<br>Bị chặn `409`<br>Bị chặn `403` | Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly` |
| **Checklist Mutation** (Thêm/Sửa/Xóa/Complete - **F12 & R2-10**) | Creator<br>Partner (`Allow=true`)<br>Partner (`Allow=false`) | Cho phép<br>Cho phép<br>Bị chặn `403 DATE_PLAN_PARTNER_EDIT_DISABLED` | **BỊ CHẶN 409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED**<br>**BỊ CHẶN 409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED**<br>Bị chặn `403` | **BỊ CHẶN 409**<br>**BỊ CHẶN 409**<br>Bị chặn `403` | **BỊ CHẶN 409**<br>**BỊ CHẶN 409**<br>Bị chặn `403` | Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly`<br>Bị chặn `409 Readonly` |
| **Tạo Diary Note** (`POST /diary-notes`) | Member (Tác giả) | Bị chặn `409` (chưa Done) | **CHO PHÉP** | Bị chặn `409` | Bị chặn `409` | Bị chặn `409 Readonly` |
| **Sửa/Xóa Diary Note** | Author | Bị chặn `409` | Cho phép | Bị chặn `409 DATE_PLAN_DIARY_NOTE_READONLY` | Bị chặn `409 DATE_PLAN_DIARY_NOTE_READONLY` | Bị chặn `409 DATE_PLAN_DIARY_NOTE_READONLY` |
| | Partner (đối với note `Private` - **R3-01**) | **TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** | **TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** | **TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** | **TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** | **TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** |
| | Partner (đối với note `CoupleOnly` - **R3-01**) | Bị chặn `409` | **BỊ CHẶN 403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY** | **BỊ CHẶN 403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY** | **BỊ CHẶN 403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY** | **BỊ CHẶN 403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY** |
| **Đọc Diary Note** (`Private` - **R2-05 & R2-10**) | Author<br>Partner | Bị chặn `404`<br>Bị chặn `404` | Cho phép<br>**TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** | Cho phép<br>**TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** | Cho phép<br>**TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** | Cho phép<br>**TRẢ 404 DATE_PLAN_DIARY_NOTE_NOT_FOUND** |
| **Đọc Diary Note** (`CoupleOnly`) | Cả 2 thành viên | Bị chặn `404` | Cho phép | Cho phép | Cho phép | Cho phép (lịch sử) |

> **Thứ tự kiểm tra quyền Diary Note (Visibility First - R3-01):**  
> 1. **Kiểm tra Visibility trước tiên (BOLA Prevention):** Bất kể hành động là `GET`, `PUT`, hay `DELETE`, và bất kể trạng thái Date Plan (`Draft`, `Planned`, `Done`, `Cancelled`, `Archived`) hay trạng thái Couple (`Active`, `Disconnected`): Nếu note là `Private` của đối phương, server LUÔN TRẢ `404 DATE_PLAN_DIARY_NOTE_NOT_FOUND`. Tuyệt đối không trả 403 (lộ quyền) hay 409 (lộ trạng thái).  
> 2. **Kiểm tra Quyền Tác giả (Author-Only):** Nếu note là `CoupleOnly` (partner được xem), nhưng partner gọi `PUT` hoặc `DELETE`, server trả `403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`.  
> 3. **Kiểm tra Trạng thái Read-Only:** Nếu người gọi chính là tác giả, nhưng plan ở trạng thái `Archived` hoặc couple `Disconnected`, server trả `409 DATE_PLAN_DIARY_NOTE_READONLY`.  
>  
> **Ràng buộc quan hệ Cha - Con (Parent-Child Authorization - F13):**  
> Khi thao tác trên Activity (`activityId`), Checklist Item (`itemId`), hoặc Diary Note (`noteId`), backend BẮT BUỘC kiểm tra quan hệ phân cấp:  
> `child.DatePlanId == plan.Id` VÀ `plan.CoupleId == couple.Id`.  
> Nếu ID con không thuộc plan hoặc plan không thuộc couple của user, lập tức trả `404 Not Found` tương ứng.

#### 9.2 Danh mục Endpoints Date Planner (bao gồm G09 Multi-Locations & G10 Piggy Sync)
- `GET /api/date-plans`: Query phân trang (`totalItems`), lọc status, coupleId. Trả thêm `locations: string[]` và `linkedPiggyGoal?: LinkedPiggyGoalSummary`.
- `POST /api/date-plans`: Tạo plan với `title` (max 200), `description` (max 2000), `plannedAt` (UTC), `locationName` (max 250), `locations` (danh sách điểm dừng `DatePlanLocations`, max 250 ký tự/mục), `budgetAmount` (decimal > 0) và `currencyCode` (char(3)) cùng có hoặc cùng null, status là `Draft` hoặc `Planned`. Khi có `budgetAmount` + `currencyCode`, tự động tạo `PiggyBankGoal` đồng bộ liên kết (`DatePlanId = plan.Id`, `TargetAmount = budgetAmount`, `TargetDate = localDate`).
- `GET /api/date-plans/{id}`: Trả full plan, activities, checklist, diary notes hợp lệ theo quyền, `locations`, và `linkedPiggyGoal`.
- `PUT /api/date-plans/{id}`: Sửa plan (chỉ ở Draft/Planned). Partner bị chặn `403 DATE_PLAN_PARTNER_EDIT_DISABLED` nếu setting tắt. Đồng bộ cập nhật `locations` và `linkedPiggyGoal` (`Name`, `TargetAmount`, `TargetDate`, mở lại `Completed -> Active` nếu tăng `budgetAmount > CurrentAmount`). Từ chối `409 PIGGY_GOAL_CURRENCY_LOCKED` nếu đổi currency khi đã có giao dịch; `409 PIGGY_GOAL_HAS_TRANSACTIONS` nếu xóa budget khi đã có số dư/giao dịch; `409 DATE_PLAN_BUDGET_BELOW_PIGGY_CURRENT_AMOUNT` nếu hạ `budgetAmount < linkedGoal.CurrentAmount`.
- `POST /api/date-plans/{id}/status`: Chuyển trạng thái theo đúng State Machine D05 (R2-03 & R2-04):
  - Draft ➔ Planned, Cancelled, Archived.
  - Planned ➔ Done, Cancelled, Archived.
  - Done ➔ Archived.
  - Cancelled ➔ Archived (R2-04: Cho phép đóng lưu trữ kế hoạch đã hủy; giữ nguyên `CancelledAt` để mở khóa hoàn tiền trên Piggy Goal liên kết).
  - Archived ➔ Không thể chuyển tiếp (Terminal state: trả `409 DATE_PLAN_INVALID_STATUS_TRANSITION`).
  - Partner chuyển status phải kiểm tra setting: nếu `CoupleSettings.AllowPartnerEditDatePlan == false` ➔ trả `403 DATE_PLAN_PARTNER_EDIT_DISABLED` (R2-03).
- `POST /api/date-plans/{id}/activities`: Thêm activity với `startTime` (HH:mm:ss), `endTime` (HH:mm:ss, >= startTime, không qua đêm), `title` (max 180 - F10), `description` (max 1000), `locationName` (max 250). Partner kiểm tra setting (403 nếu tắt).
- `PUT /api/date-plans/{id}/activities/{activityId}`: Sửa activity.
- `DELETE /api/date-plans/{id}/activities/{activityId}`: Xóa activity.
- `POST /api/date-plans/{id}/checklist-items`: Thêm checklist với `title` / `text` (max 300). Khóa mutation khi plan ở Done, Cancelled, Archived (`409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED` - R2-10).
- `PUT /api/date-plans/{id}/checklist-items/{itemId}`: Sửa checklist text (max 300). Khóa mutation khi plan ở Done, Cancelled, Archived (`409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED`).
- `DELETE /api/date-plans/{id}/checklist-items/{itemId}`: Xóa checklist item. Khóa mutation khi plan ở Done, Cancelled, Archived (`409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED`).
- `POST /api/date-plans/{id}/checklist-items/{itemId}/complete`: Toggle hoàn thành (CHỈ CHO PHÉP Ở DRAFT VÀ PLANNED - F12). Server tự tính lại `progressPercent`. Khi plan ở Done/Cancelled/Archived trả `409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED`.
- `GET /api/date-plans/{id}/diary-notes`: Danh sách diary notes (chỉ trả note CoupleOnly hoặc Private của chính user).
- `GET /api/date-plans/{id}/diary-notes/{noteId}`: Chi tiết diary note. Nếu note là `Private` của partner ➔ trả `404 DATE_PLAN_DIARY_NOTE_NOT_FOUND` (kiểm tra visibility trước - R2-05, R3-01).
- `POST /api/date-plans/{id}/diary-notes`: Tạo diary note khi plan `Done` với `content` (max 3000 - F10), `mood` (max 30 - F10), `visibility` (CoupleOnly | Private).
- `PUT /api/date-plans/{id}/diary-notes/{noteId}`: Sửa diary note (CHỈ TÁC GIẢ - F13, R3-01). Pipeline kiểm tra:
  1. Visibility check: Nếu note là `Private` của partner ➔ trả `404 DATE_PLAN_DIARY_NOTE_NOT_FOUND` (kiểm tra đầu tiên, BOLA prevention).
  2. Author-only check: Nếu note là `CoupleOnly` nhưng do partner tạo ➔ trả `403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`.
  3. Read-only check: Nếu là tác giả nhưng plan `Archived` hoặc couple `Disconnected` ➔ trả `409 DATE_PLAN_DIARY_NOTE_READONLY`.
- `DELETE /api/date-plans/{id}/diary-notes/{noteId}`: Xóa mềm diary note (CHỈ TÁC GIẢ - F13, R3-01). Áp dụng cùng pipeline: Private của partner trả `404`, CoupleOnly của partner trả `403`, tác giả khi `Archived`/`Disconnected` trả `409`.

---

### Nhóm 10: Piggy Bank APIs (7 Endpoints)

#### 10.1 `GET /api/piggy-bank/goals`
- **Trạng thái:** **Planned** (Owner: **G06**).
- **Response Data (200 OK):** `ApiResponse<IReadOnlyList<PiggyBankGoalSummaryResponse>>`

#### 10.2 `GET /api/piggy-bank/goals/{id}` (Route mới chốt D06)
- **Trạng thái:** **Planned** (Owner: **G06**).
- **Response Data (200 OK):** `ApiResponse<PiggyBankGoalDetailResponse>` (kèm `rowVersion` Base64, và nếu liên kết DatePlan thì kèm `datePlanId`, `datePlanTitle`, `datePlanStatus`, `datePlanCancelledAt` chuẩn UTC `'Z'`).

#### 10.3 `POST /api/piggy-bank/goals`
- **Trạng thái:** **Đã có code** (`PiggyBankController.CreateGoal`).
- **Request Body (G10):**
  ```json
  {
    "name": "Tiet kiem mua xe", // string, 1-200 ký tự (PiggyBankGoal.MaxNameLength = 200), required
    "targetAmount": 50000000.00, // decimal, > 0, required
    "currencyCode": "VND", // string, đúng 3 ký tự hoa, required
    "targetDate": "2027-01-01" // DateOnly?, optional
  }
  ```
- **Response Data (201 Created):** `ApiResponse<PiggyBankGoalDetailResponse>` (`CurrentAmount = 0`, `Status = Active`, kèm `datePlanId`, `datePlanTitle`, `datePlanStatus`, `datePlanCancelledAt`).

#### 10.4 `PUT /api/piggy-bank/goals/{id}`
- **Trạng thái:** **Đã có code** (`PiggyBankController.UpdateGoal`).
- **Request Body (G10 & F14):**
  ```json
  {
    "name": "Tiet kiem mua xe moi", // string, 1-200 ký tự, required
    "targetAmount": 60000000.00, // decimal, > 0, required (>= CurrentAmount)
    "currencyCode": "VND", // string, đúng 3 ký tự hoa, optional/required (F14)
    "targetDate": "2027-06-01", // DateOnly?, optional
    "expectedRowVersion": "AAAAAAAAB9M=" // string Base64, required
  }
  ```
- **Quy tắc Đổi Currency, Target & Liên kết DatePlan (F14 & G10):**
  - **Single Source of Truth (G10):** Nếu goal đang liên kết với DatePlan ở trạng thái `Draft` hoặc `Planned`, từ chối sửa/archive trực tiếp với `409 PIGGY_GOAL_LINKED_TO_ACTIVE_DATE_PLAN`.
  - **Chặn hạ target dưới số dư:** Nếu `targetAmount < CurrentAmount`, từ chối với `409 PIGGY_TARGET_BELOW_CURRENT_AMOUNT`.
  - **Khi sổ ledger chưa có giao dịch nào (`Transactions.Count == 0`):** Cho phép cập nhật `currencyCode` (F14).
  - **Khi sổ ledger đã có ít nhất 1 giao dịch (`Transactions.Count > 0`):** `currencyCode` bị KHÓA BẤT BIẾN. Mọi hành vi cố tình đổi currency bị từ chối với `409 PIGGY_GOAL_CURRENCY_LOCKED` (F14).
  - Kiểm tra `expectedRowVersion`. Lệch trả `409 PIGGY_GOAL_CONCURRENCY_CONFLICT`.

#### 10.5 `POST /api/piggy-bank/goals/{id}/archive`
- **Trạng thái:** **Planned** (Owner: **G06**).
- **Request Body:** `{ "expectedRowVersion": "AAAAAAAAB9M=" }`
- **Quy tắc:** Chuyển `Status = Archived`. Không được thêm giao dịch vào goal đã Archived.

#### 10.6 `GET /api/piggy-bank/goals/{id}/transactions`
- **Trạng thái:** **Planned** (Owner: **G06**).
- **Response Data (200 OK) (F08):** `ApiResponse<PagedResult<PiggyBankTransactionResponse>>` (dùng `totalItems`).

#### 10.7 `POST /api/piggy-bank/goals/{id}/transactions`
- **Trạng thái:** **Planned** (Owner: **G06**).
- **Header bắt buộc:** `Idempotency-Key: <UUID>` (D07).
- **Request Body (F10 & F17):**
  ```json
  {
    "amount": 500000.00, // decimal, > 0 bắt buộc
    "type": "Contribution", // "Contribution" | "Withdrawal" | "Adjustment", required
    "adjustmentDirection": null, // "Increase" | "Decrease" (BẮT BUỘC nếu type == "Adjustment")
    "note": "Tiet kiem tuan 1", // string?, max 500 ký tự (BẮT BUỘC và không rỗng nếu type == "Adjustment")
    "expectedRowVersion": "AAAAAAAAB9M=" // string Base64, required
  }
  ```
- **Quy tắc D06, D07, R2-07, R3-02, R3-03 (Thực hiện trong 1 Database Transaction):**
  - **Khóa dòng & Concurrency:** Khóa dòng Goal, kiểm tra `expectedRowVersion`. Lệch trả `409 PIGGY_GOAL_CONCURRENCY_CONFLICT`.
  - **Kiểm tra Goal Lưu trữ:** Nếu Goal `Archived` ➔ trả `409 PIGGY_GOAL_ARCHIVED`.
  - **Quy tắc Option `AllowCompletedGoalTransaction` (mặc định: `false`):**
    - Nếu `false`: Chặn mọi giao dịch trên Goal đã `Completed` với lỗi `409 PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED` — **ngoại trừ** giao dịch giảm (`Withdrawal` hoặc `Adjustment Decrease`) trên goal liên kết với DatePlan có trạng thái `Cancelled` hoặc `Archived` nhưng từng bị hủy (`CancelledAt != null`) để cho phép rút hoàn tiền.
    - Nếu `true`: Cho phép tiếp tục giao dịch trên Goal đã `Completed`.
  - **Thuật toán Tính toán Delta và Số dư Mới (`newBalance = CurrentAmount + delta`):**
    - `Contribution`: `delta = +amount` (`amount > 0`).
    - `Withdrawal`: `delta = -amount` (`amount > 0`).
    - `Adjustment` (`adjustmentDirection == "Increase"`): `delta = +amount` (bắt buộc `note` không rỗng sau trim).
    - `Adjustment` (`adjustmentDirection == "Decrease"`): `delta = -amount` (bắt buộc `note` không rỗng sau trim).
  - **Kiểm soát Số dư Không âm (Guard Negative Balance):**
    - Với mọi giao dịch giảm (`delta < 0`: Withdrawal hoặc Adjustment Decrease), nếu `newBalance < 0` ➔ từ chối với `409 PIGGY_CURRENT_AMOUNT_NEGATIVE`.
  - **Kiểm soát Vượt Target (Guard Over-Target - R3-03):**
    - Áp dụng cho mọi giao dịch tăng (`delta > 0`: `Contribution` HOẶC `Adjustment Increase`):
      - Nếu `newBalance > TargetAmount` VÀ `AllowOverTargetContribution == false` (mặc định) ➔ từ chối với `409 PIGGY_AMOUNT_EXCEEDS_TARGET`. Giao dịch bị từ chối tuyệt đối không lưu ledger, không cập nhật balance, không đổi status.
      - Nếu `AllowOverTargetContribution == true` ➔ cho phép giao dịch vượt đích.
  - **Chuyển Trạng thái sang `Completed` (R3-02):**
    - Sau khi giao dịch tăng (`delta > 0`: Contribution hoặc Adjustment Increase) được xác thực hợp lệ:
      - Nếu Goal đang ở trạng thái `Active` VÀ `newBalance >= TargetAmount`:
        **Goal tự động chuyển trạng thái sang `Completed`** trong cùng database transaction.
      - *(Lưu ý R3-02: Dưới cấu hình mặc định `AllowOverTargetContribution = false`, trường hợp `newBalance > TargetAmount` đã bị chặn trước đó; do đó khi `newBalance == TargetAmount` [ví dụ: CurrentAmount=800, target=1000, contribution=200 ➔ newBalance=1000], Goal chuyển sang `Completed`. Khi option `true`, `newBalance >= TargetAmount` [ví dụ: 800 + 300 = 1100] cũng chuyển sang `Completed`).*
  - **Bảo toàn Trạng thái khi Rút tiền (Status Preservation on Withdrawal - R2-07):**
    - Khi Goal đã ở trạng thái `Completed`, nếu phát sinh giao dịch giảm (`delta < 0`: Withdrawal hoặc Adjustment Decrease hợp lệ) làm `newBalance < TargetAmount`, trạng thái Goal **VẪN GIỮ NGUYÊN LÀ `Completed`** (ghi nhận milestone đã từng đạt được), tuyệt đối **không tự động revert về `Active`**.
  - **Commit Đồng thời:** Insert Transaction + Cập nhật Goal (`CurrentAmount`, `Status`, `RowVersion`) + AuditLog + IdempotencyRecord trong 1 Database Transaction duy nhất.
- **Response Data (201 Created):** `ApiResponse<PiggyBankTransactionResultResponse>` (trả về `rowVersion` mới).

---

### Nhóm 11: Notifications & Settings APIs (5 Endpoints)

#### 11.1 `GET /api/notifications`
- **Trạng thái:** **Planned** (Owner: **G07**).
- **Query Params (F08):** `pageNumber`, `pageSize`, `isRead` (bool?).
- **Response Data (200 OK) (F08):** `ApiResponse<PagedResult<NotificationResponse>>` (dùng `totalItems`).

#### 11.2 `POST /api/notifications/{id}/read`
- **Trạng thái:** **Planned** (Owner: **G07**).
- **Quy tắc:** Chỉ đánh dấu thông báo của chính mình. Gọi lặp lại giữ nguyên `ReadAt` đầu tiên.

#### 11.3 `POST /api/notifications/read-all`
- **Trạng thái:** **Planned** (Owner: **G07**).
- **Quy tắc:** Cập nhật `ReadAt = now` cho toàn bộ thông báo chưa đọc hiện hữu của user tại thời điểm gọi.

#### 11.4 `GET /api/me/notification-settings` (Route mới chốt D09)
- **Trạng thái:** **Planned** (Owner: **G07**).
- **Response Data (200 OK):**
  ```json
  {
    "enableCoupleInvitations": true,
    "enableCoupleDisconnection": true,
    "enableAnniversaryReminder": true,
    "enableDatePlanReminder": true,
    "enablePiggyBankReminder": true,
    "reminderTime": "09:00:00"
  }
  ```

#### 11.5 `PUT /api/me/notification-settings` (Route mới chốt D09)
- **Trạng thái:** **Planned** (Owner: **G07**).
- **Request Body:** Cập nhật các cờ boolean trên. Thay đổi chỉ có hiệu lực với các sự kiện phát sinh sau đó.

---

### Nhóm 12: System Health API (1 Endpoint)
- `GET /api/health`: **Đã có code** (`HealthController.Get`). Trả `200 OK` (F07):
  ```json
  {
    "success": true,
    "message": "OK",
    "data": {
      "applicationAssembly": "DatingWeb.Api, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
      "serverTimeUtc": "2026-11-23T11:00:00.0000000+00:00"
    },
    "errors": []
  }
  ```

---

## 5. Đặc tả Cơ chế Idempotency, Replay và Concurrency (D06, D07)

### 5.1 Phạm vi áp dụng (Scope)
Áp dụng bắt buộc qua Header `Idempotency-Key` (chuẩn UUID v4) cho 2 mutation endpoints nhạy cảm nhất:
1. `POST /api/food-roulette/spins`
2. `POST /api/piggy-bank/goals/{id}/transactions`

### 5.2 Định dạng Key Scope và Hashing Canonical Payload
- **Key Scope:** `{ActorUserId}:{OperationName}:{ResourceIdOrCoupleId}:{IdempotencyKey}`
- **Canonical Payload Hash:** Chuẩn hóa JSON body (sort key A-Z, trim chuỗi, chuẩn hóa số thập phân) rồi tính mã băm SHA-256 (chuỗi HEX 64 ký tự).

### 5.3 Xử lý Replay và Conflict
1. **Kiểm tra khóa trước khi xử lý:**
   - Tra cứu bản ghi trong `app.IdempotencyRecords` theo `Scope`.
   - **Trùng Key + Trùng Payload Hash:**
     - Đã có bản ghi đã commit.
     - **Tái kiểm tra quyền (Permission Re-check):** Xác minh actor hiện tại vẫn có quyền truy cập tài nguyên và couple chưa bị Disconnected. Nếu couple đã Disconnected sau lần gọi đầu, **từ chối replay write và trả `409 COUPLE_DISCONNECTED_READONLY`**.
     - Nếu quyền hợp lệ: Trả lại snapshot kết quả đã commit trước đó (`ResponseStatusCode` và `ResponseBody`) với header `X-Cache-Lookup: HIT-IDEMPOTENT`. Không sinh thêm bất kỳ transaction hay spin record nào.
   - **Trùng Key + Khác Payload Hash:**
     - Trả lỗi ngay lập tức `409 COMMON_CONFLICT` (hoặc `COMMON_IDEMPOTENCY_KEY_REUSE_PAYLOAD_MISMATCH`).
   - **Chưa tồn tại Key:** Tiến hành thực thi nghiệp vụ bình thường.

- **CORS Header:** `FrontendCorsPolicy` expose header `X-Cache-Lookup` để FE đọc được trạng thái `HIT-IDEMPOTENT` khi chạy cross-origin.
- **Audit HTTP Metadata:** `AuditWriter` tự động lấy `CorrelationId`, `RequestPath`, `HttpMethod`, `IpAddress`, `UserAgent` từ `IHttpContextAccessor` nếu caller không truyền thủ công.

---

## 6. Đặc tả Notification & Audit Log Baseline (D09, F15)

### 6.1 Bảng sự kiện và người nhận thông báo (Notification Matrix)
- `Invitation.Sent` -> Receiver (Setting: `EnableCoupleInvitations`). DataJson: `{"invitationId":"..."}`.
- `Invitation.Cancelled` -> Receiver (Setting: `EnableCoupleInvitations`).
- `Invitation.Accepted` -> Sender (Setting: `EnableCoupleInvitations`). DataJson: `{"coupleId":"..."}`.
- `Invitation.Rejected` -> Sender (Setting: `EnableCoupleInvitations`).
- `Invitation.Expired` -> Cả Sender và Receiver (Setting: `EnableCoupleInvitations`).
- `Disconnect.Requested` -> Partner của requester (Setting: `EnableCoupleDisconnection`).
- `Disconnect.Escalated` -> Partner của requester (Setting: `EnableCoupleDisconnection`).
- `Disconnect.Withdrawn` -> Partner của requester (Setting: `EnableCoupleDisconnection`).
- `Disconnect.PartnerResponded` -> Requester (Setting: `EnableCoupleDisconnection`).
- `Disconnect.AdminDecided` -> Cả hai thành viên (Setting: `EnableCoupleDisconnection`).
- `Disconnect.Expired` -> Cả hai thành viên (Setting: `EnableCoupleDisconnection`).

### 6.2 Chống trùng lặp thông báo (Deduplication)
- Mỗi sự kiện phát sinh một `EventId` (GUID) duy nhất. Bảng `app.Notifications` có filtered unique index:
  `CREATE UNIQUE INDEX UX_Notifications_Event_Recipient ON app.Notifications(EventId, UserId) WHERE EventId IS NOT NULL;`

### 6.3 Phân biệt Audit EventId và CorrelationId (F15)
- **`EventId` (Guid?, nullable) (F15):** Định danh duy nhất của sự kiện nghiệp vụ miền (Domain Event), khớp chính xác với `Notification.EventId` nếu sự kiện đó phát sinh thông báo. Cho phép liên kết trực tiếp giữa bản ghi audit và notification được gửi đi.
- **`CorrelationId` (Guid?, nullable) (F15):** Định danh của phiên request HTTP hoặc worker context để theo dõi luồng xử lý xuyên suốt các tầng.
- Bảng `app.AuditLogs` ghi nhận: `ActorUserId`, `Action`, `EntityName`, `EntityId`, `OldValueJson`, `NewValueJson` (đã che secret, password, OTP, token), `EventId`, `CorrelationId`, `RequestPath`, `HttpMethod`, `IpAddress`, `UserAgent`, `CreatedAt`.

---

## 7. Giao diện Đính kèm & Đọc File (File Storage Interface & Types - F03, F04, R2-01, R2-02, R2-13)

Toàn bộ hợp đồng kiểu dữ liệu đính kèm file được đặt tại namespace chuẩn `DatingWeb.Application.Files` trong project `DatingWeb.Application`, do **G01** khởi tạo trong Foundation (Lượt 1) để **G03** và **G05** sử dụng chung (R2-13):

```csharp
namespace DatingWeb.Application.Files;

public sealed record UploadedFileDto(
    Guid Id,
    string OriginalFileName,
    string ContentType,
    long FileSizeBytes,
    DateTime CreatedAt);

public sealed record FileDownloadResult(
    Stream Stream,
    string ContentType,
    string FileName);

public enum FilePurpose : byte
{
    Avatar = 1,
    MemoryImage = 2,
    DatePlanCover = 3,
    CoupleHeroBackground = 4
}

public interface IFileStorageService
{
    Task<UploadedFileDto> UploadAsync(
        Stream contentStream, 
        string originalFileName, 
        string contentType, 
        FilePurpose purpose, 
        Guid ownerUserId, 
        CancellationToken cancellationToken = default);

    Task<FileDownloadResult?> GetContentAsync(
        Guid fileId, 
        Guid currentUserId, 
        CancellationToken cancellationToken = default);

    Task ValidateFileOwnershipAndPurposeAsync(
        Guid fileId, 
        FilePurpose expectedPurpose, 
        Guid expectedOwnerUserId, 
        CancellationToken cancellationToken = default);
}
```

### Ranh giới Quyền Gắn File & Đọc File (F03, F04, R2-01, R2-02, R2-05)
1. **Quyền Gắn File (F04 & R2-01 & R2-02):** Để gắn `fileId` vào Memory, DatePlan hay Profile:
   - **Bắt buộc kiểm tra quyền sở hữu uploader:** `file.OwnerUserId == CurrentUserId`. Cùng couple hoặc biết `fileId` **tuyệt đối không thay thế ownership** và không có quyền gắn file của người khác (R2-01).
   - **Purpose phù hợp:** Purpose phải khớp với thực thể cần gắn (`MemoryImage`, `DatePlanCover`, `Avatar`).
   - **Trạng thái & Provenance:** File phải unattached (chưa gắn vào entity khác), chưa bị xóa mềm, và **không được tái sử dụng file từ couple cũ sang couple mới**.
   - **Tách biệt Avatar và Couple Data (R2-02):** Gắn Avatar cho Profile cá nhân **không yêu cầu user phải có active couple** (user độc thân vẫn upload và gắn avatar cho chính mình). Ngược lại, gắn file vào Memory hoặc DatePlan bắt buộc user phải là active member của couple.
2. **Quyền Đọc File (F03 & R2-05):**
   - **File chưa gắn (Unattached):** BẤT KỂ PURPOSE LÀ GÌ (KỂ CẢ AVATAR), CHỈ DUY NHẤT UPLOADER (`OwnerUserId == CurrentUserId`) MỚI ĐƯỢC PHÉP ĐỌC. Purpose không phải là điều kiện bypass authorization.
   - **File đã thực sự gắn làm Avatar (`UserProfile.AvatarFileId == file.Id`):** Mọi user đã xác thực trong hệ thống đều được phép đọc avatar của người khác.
   - **File gắn với Memory/DatePlan:** Tuân theo membership và visibility của thực thể cha (Memory Private chỉ tác giả đọc; CoupleOnly thì cả 2 thành viên đọc).
   - **Không có quyền:** Luôn trả `404 FILE_NOT_FOUND` (kiểm tra visibility trước để chống BOLA, tuyệt đối không trả 403 làm lộ ID - R2-05).
3. **Ranh giới Kiểm thử:** G05 được phép dùng Test Double / Mock của `IFileStorageService` trong unit test DatePlan, nhưng kiểm thử tích hợp gate G09 bắt buộc dùng storage đĩa thật.

---

## 8. Danh mục Thay đổi Schema Duy nhất theo Thứ tự (Schema Change Inventory - F11, F15, F16, F17, R2-06)

| Thứ tự | Tên File Script Migration | Owner | Chi tiết Thay đổi & Ràng buộc Kỹ thuật |
|---|---|---|---|
| **01** | `docs/DB/migrations/2026-11-20-01-g01-core-idempotency-audit-settings.sql` | **G01** | - Tạo bảng `app.IdempotencyRecords`.<br>- Bổ sung vào `app.AuditLogs`: `EventId UNIQUEIDENTIFIER NULL` (F15), `CorrelationId UNIQUEIDENTIFIER NULL` (F15), `RequestPath NVARCHAR(500) NULL`, `HttpMethod NVARCHAR(10) NULL`, `UserAgent NVARCHAR(500) NULL` (AC-OPS-04).<br>- Bổ sung vào `app.NotificationSettings`: `EnableCoupleInvitations BIT NOT NULL DEFAULT 1`, `EnableCoupleDisconnection BIT NOT NULL DEFAULT 1`.<br>- Bổ sung vào `app.Notifications`: `EventId UNIQUEIDENTIFIER NULL`, index `UX_Notifications_Event_Recipient`. |
| **02** | `docs/DB/migrations/2026-11-20-02-g02-couple-lifecycle.sql` | **G02** | **Quy trình Backfill & Index IsOpen (F16):**<br>1. Thêm cột: `IsOpen BIT NULL`, `PartnerDeadlineAt DATETIME2 NULL`, `ExpiresAt DATETIME2 NULL`.<br>2. Preflight duplicate unresolved: kiểm tra nếu tồn tại couple có >1 request có Status IN (1, 3, 4) thì throw lỗi dừng migration, tuyệt đối không tự xóa dữ liệu.<br>3. Backfill `IsOpen = CASE WHEN Status IN (1, 3, 4) THEN 1 ELSE 0 END`.<br>4. Backfill `PartnerDeadlineAt` (+72h) và `ExpiresAt` (+7d cho 1,3; null cho 4).<br>5. Đổi `IsOpen` thành `BIT NOT NULL DEFAULT 0`.<br>6. Tạo filtered unique index: `UX_CoupleDisconnectionRequests_Couple_IsOpen` trên `(CoupleId) WHERE IsOpen = 1`. |
| **03** | `docs/DB/migrations/2026-11-20-03-g03-files-memory.sql` | **G03** | - Bổ sung vào `app.Files`: `Purpose TINYINT NOT NULL DEFAULT 1`, `Sha256Hash NVARCHAR(64) NULL`.<br>- **Sửa F11:** `ALTER TABLE app.Memories ALTER COLUMN LocationName NVARCHAR(250) NULL;` (chuyển cột hiện hữu từ NOT NULL sang NULL để hỗ trợ location tùy chọn theo D03).<br>- **Sửa F17 (Check Coordinates loại trừ UNKNOWN):**<br>```sql<br>CONSTRAINT CK_Memories_Coordinates CHECK (<br>    CASE <br>        WHEN Latitude IS NULL AND Longitude IS NULL THEN 1<br>        WHEN Latitude IS NOT NULL AND Longitude IS NOT NULL <br>             AND Latitude >= -90.000000 AND Latitude <= 90.000000 <br>             AND Longitude >= -180.000000 AND Longitude <= 180.000000 THEN 1<br>        ELSE 0<br>    END = 1<br>)<br>``` |
| **04** | `docs/DB/migrations/2026-11-20-04-g04-food-roulette.sql` | **G04** | **Quy trình Migration Script 04 (R2-06):**<br>1. Thêm cột: `ALTER TABLE app.FoodRouletteSpins ADD SelectedFoodItemNameSnapshot NVARCHAR(150) NULL;`<br>2. Preflight backfill snapshot: `UPDATE s SET s.SelectedFoodItemNameSnapshot = f.Name FROM app.FoodRouletteSpins s INNER JOIN app.FoodItems f ON s.SelectedFoodItemId = f.Id WHERE s.SelectedFoodItemNameSnapshot IS NULL;`<br>3. Alter NOT NULL: `ALTER TABLE app.FoodRouletteSpins ALTER COLUMN SelectedFoodItemNameSnapshot NVARCHAR(150) NOT NULL;`<br>4. Thêm filtered unique index trên `app.FoodItems`: `UX_FoodItems_Couple_Name` trên `(CoupleId, Name) WHERE IsDeleted = 0` (case-insensitive, max length 150 - R2-06). |
| **05** | `docs/DB/migrations/2026-11-20-05-g05-date-planner.sql` | **G05** | - Bổ sung vào `app.DatePlans`: `BudgetAmount DECIMAL(18,2) NULL`, `CurrencyCode NVARCHAR(3) NULL`.<br>- **Sửa F17 (Check Budget loại trừ UNKNOWN):**<br>```sql<br>CONSTRAINT CK_DatePlans_Budget CHECK (<br>    CASE <br>        WHEN BudgetAmount IS NULL AND CurrencyCode IS NULL THEN 1<br>        WHEN BudgetAmount IS NOT NULL AND CurrencyCode IS NOT NULL <br>             AND BudgetAmount > 0 AND LEN(TRIM(CurrencyCode)) = 3 THEN 1<br>        ELSE 0<br>    END = 1<br>)<br>``` |
| **06** | `docs/DB/migrations/2026-11-20-06-g06-piggy-bank.sql` | **G06** | - Bổ sung vào `app.PiggyBankTransactions`: `AdjustmentDirection TINYINT NULL`.<br>- **Sửa F17 (Check Adjustment loại trừ UNKNOWN):**<br>```sql<br>CONSTRAINT CK_PiggyBankTransactions_Adjustment CHECK (<br>    CASE <br>        WHEN Type = 3 THEN <br>            CASE <br>                WHEN AdjustmentDirection IN (1, 2) <br>                     AND Note IS NOT NULL <br>                     AND LEN(LTRIM(RTRIM(Note))) > 0 THEN 1 <br>                ELSE 0 <br>            END<br>        ELSE <br>            CASE <br>                WHEN AdjustmentDirection IS NULL THEN 1 <br>                ELSE 0 <br>            END<br>    END = 1<br>)<br>``` |
| **07** | `docs/DB/migrations/2026-11-29-07-g09-hero-sync-and-dateplan-locations.sql` | **G09** | - Bổ sung `HeroBackgroundFileId` vào `app.CoupleMembers` + FK `FK_CoupleMembers_HeroBackgroundFile`.<br>- Tạo bảng `app.CoupleHeroSyncRequests` + filtered unique index `UX_CoupleHeroSyncRequests_Couple_Pending` (`Status = 1`).<br>- Tạo bảng `app.DatePlanLocations` + backfill từ `app.DatePlans.LocationName`. |
| **08** | `docs/DB/migrations/2026-11-29-08-g10-piggy-dateplan-sync.sql` | **G10** | - Mở rộng `app.PiggyBankGoals.Name` thành `NVARCHAR(200) NOT NULL` (khớp `PiggyBankGoal.MaxNameLength = 200`).<br>- Bổ sung `DatePlanId UNIQUEIDENTIFIER NULL` vào `app.PiggyBankGoals` + FK `FK_PiggyBankGoals_DatePlans` + filtered unique index `UX_PiggyBankGoals_DatePlanId`. |
| **09** | `docs/DB/migrations/2026-12-05-09-security-stamp-invitation-message-dateplan-cancelled.sql` | **BE Fix** | - Bổ sung `SecurityStamp NVARCHAR(64) NOT NULL` (default GUID hex) vào `app.Users`.<br>- Bổ sung `Message NVARCHAR(200) NULL` vào `app.CoupleInvitations`.<br>- Bổ sung `CancelledAt DATETIME2 NULL` vào `app.DatePlans` + backfill cho các plan `Status = 4`. |

> **Phân định trách nhiệm G01 vs G07:** Toàn bộ cột cài đặt thông báo (`EnableCoupleInvitations`, `EnableCoupleDisconnection`) và bảng thông báo/audit mở rộng do **G01** tạo ở Script 01. **G07 không tạo thêm script trùng lặp**.

---

## 9. Ma trận Truy vết Toàn diện (QA-01..24 ↔ Decision ↔ Use Case ↔ Endpoint ↔ AC ↔ Owner - F18)

Bảng đối chiếu toàn diện bao phủ toàn bộ 24 kịch bản review checklist, 11 quyết định approved decisions, ánh xạ giữa Use Case Word (.docx) và Markdown (.md), endpoints API, Acceptance Criteria đã được định nghĩa đầy đủ, owner và mức độ kiểm chứng thực tế:

| QA ID | Quyết định (Decision) | Word UC | Markdown UC | Endpoint / Flow | Acceptance Criteria (AC) | Owner chính | Trạng thái Code | Mức độ Kiểm chứng Thực tế |
|---|---|---|---|---|---|---|---|---|
| **QA-01** | D09 (Auth & Audit) | UC-01<br>UC-02 | UC-01<br>UC-02..04 | `POST /api/auth/register`<br>`POST /api/auth/verify-email`<br>`POST /api/auth/resend-email-verification`<br>`POST /api/auth/login`<br>`POST /api/auth/refresh`<br>`POST /api/auth/logout`<br>`POST /api/auth/logout-all`<br>`GET /api/auth/me` | AC-AUTH-01<br>AC-AUTH-02<br>AC-AUTH-03..03A<br>AC-AUTH-04..09<br>AC-AUTH-10..11<br>AC-OPS-04 | **G01 / G09** | **Đã có code** | Build đạt (0 warning, 0 error). Chưa chạy test tự động với SQL Server / SMTP test. |
| **QA-02** | D01 (Couple Pairing) | UC-04<br>UC-05 | UC-07<br>UC-08 | `POST /api/couple-invitations`<br>`GET /api/couple-invitations`<br>`POST /api/couple-invitations/{id}/accept`<br>`POST /api/couple-invitations/{id}/reject`<br>`POST /api/couple-invitations/{id}/cancel` | AC-INV-01..05<br>AC-INV-06..07<br>AC-INV-09..10 | **G02** | **Đã có code** | Build đạt; có kịch bản script PowerShell E2E happy path (chưa chạy trong đợt này). |
| **QA-03** | D01 / D07 (Race Accept) | UC-05 | UC-08 | `POST /api/couple-invitations/{id}/accept` | AC-INV-08 | **G02** | **Đã có code** | Chưa kiểm thử race concurrent accept bằng kết nối song song. |
| **QA-04** | D01 (Disconnection Branches) | UC-06 | UC-09 | `GET /api/couples/current`<br>`GET /current/disconnection-request`<br>`POST /current/disconnection-requests`<br>`POST /current/.../respond`<br>`POST /current/.../escalate`<br>`GET /api/admin/.../pending`<br>`POST /api/admin/.../decision` | AC-COUPLE-01..05<br>AC-COUPLE-06..08 | **G02** | **Đã có code** | Build đạt; E2E script happy path có sẵn; chưa test escalate trước/sau 72h bằng fake clock. |
| **QA-05** | D01 (Withdraw & Expiry) | UC-06 | UC-09 | `POST /current/.../withdraw`<br>Background Expiry Worker (5 phút) | AC-COUPLE-09<br>AC-COUPLE-10 | **G02** | **Planned** *(D01)* | Chưa có code controller/service; chưa kiểm thử. |
| **QA-06** | D01 (AdminReject Cooldown) | UC-06 | UC-09 | `POST /current/disconnection-requests` (kiểm tra cooldown 7 ngày) | AC-COUPLE-11 | **G02** | **Planned** *(D01)* | Chưa có code service xử lý cooldown; chưa kiểm thử. |
| **QA-07** | D01 / D07 (Disconnect Race) | UC-06 | UC-09 | Đua trạng thái Respond / Withdraw / Expiry / Escalate / Decision | AC-COUPLE-01..05<br>AC-COUPLE-09..10 | **G02** | **Một phần** (7 API có code, withdraw planned) | Chưa kiểm thử race condition trên SQL Server test độc lập. |
| **QA-08** | D01 / D02 (History Scoping) | UC-06 | UC-09 | `GET /api/couples/history`<br>`GET /api/couples/{coupleId}`<br>`GET /api/couples/{coupleId}/disconnection-requests` | AC-COUPLE-12<br>AC-COUPLE-08 | **G02 / G09** | **Planned** *(D01)* | Chưa có code controller/service; chưa kiểm thử. |
| **QA-09** | D02 / D03..06 (Shared Data Persistence) | UC-07..10 | UC-11..14 | CRUD Memories, Food, Date Plans, Piggy Goals giữa hai thành viên | AC-MEM-01..02<br>AC-FOOD-01<br>AC-DATE-01..03<br>AC-PIGGY-01..02 | **G03–G08** | **Planned** *(D03–D06)* | Có entity/mapping; chưa có API/service; chưa kiểm thử. |
| **QA-10** | D02 (BOLA Cross-Couple Access) | UC-07..10 | UC-11..14 | Trao đổi chéo ID resource, parent-child giữa 2 couple khác nhau | AC-MEM-03<br>AC-DATE-09<br>AC-FILE-04 | **G03–G09** | **Planned** *(D02)* | Chưa có service/test kiểm tra BOLA. |
| **QA-11** | D02 / D03 / D05 (Privacy Isolation) | UC-07<br>UC-09 | UC-11<br>UC-13 | Memory Private, Diary Note Private không lộ qua list/detail/count/notification | AC-MEM-01<br>AC-DATE-08<br>AC-DASH-04 | **G03 / G05 / G07** | **Planned** *(D02/D03/D05)* | Chưa có code service; chưa kiểm thử. |
| **QA-12** | D03 (File Security & Read) | UC-07 | UC-11 | `POST /api/files`<br>`GET /api/files/{id}/content` | AC-FILE-01..05 | **G03** | **Planned** *(D03)* | Có entity UploadedFile; chưa có controller/service lưu file. |
| **QA-13** | D04 (Food Spin & Snapshot) | UC-08 | UC-12 | `GET /api/food-categories`<br>`GET/POST /api/food-items`<br>`POST/GET /api/food-roulette/spins` | AC-FOOD-01..06 | **G04** | **Planned** *(D04)* | Có entity/mapping; chưa có API/service; chưa kiểm thử. |
| **QA-14** | D07 (Idempotency Replay) | UC-08<br>UC-10 | UC-12<br>UC-14 | `Idempotency-Key` replay trên POST spins và POST transactions | AC-FOOD-06<br>AC-PIGGY-08 | **G01 / G04 / G06** | **Planned** *(D07)* | Chưa có bảng/service Idempotency; chưa kiểm thử. |
| **QA-15** | D05 (Date Plan Lifecycle & Time) | UC-09 | UC-13 | Plan CRUD, activity local time (HH:mm:ss), checklist, progressPercent | AC-DATE-01..04<br>AC-DATE-06..07<br>AC-DATE-09 | **G05 / G08** | **Planned** *(D05)* | Có entity/mapping; chưa có API/service; chưa kiểm thử. |
| **QA-16** | D06 (Piggy Ledger & Directions) | UC-10 | UC-14 | Goal CRUD, Contribution, Withdrawal, Adjustment direction, non-negative balance | AC-PIGGY-01..04<br>AC-PIGGY-06..07<br>AC-PIGGY-09..11 | **G06** | **Planned** *(D06)* | Có entity/mapping; chưa có API/service; chưa kiểm thử. |
| **QA-17** | D06 (Piggy RowVersion Race) | UC-10 | UC-14 | Hai update/transaction đồng thời tranh chấp RowVersion, rollback atomic | AC-PIGGY-05<br>AC-PIGGY-08 | **G06** | **Planned** *(D06)* | Chưa kiểm thử race RowVersion trên SQL Server test. |
| **QA-18** | D02 (Post-Disconnect Write Block) | UC-06..10 | UC-09..14 | Chặn mọi shared write sau disconnect (favorite, spin, checklist, diary, ledger) | AC-COUPLE-06<br>AC-COUPLE-12 | **G02–G09** | **Planned** *(D02)* | Chưa kiểm thử chặn write sau disconnect. |
| **QA-19** | D01 / D02 (Write Racing Disconnect) | UC-06..10 | UC-09..14 | Ghi shared data đua lệnh Approve disconnect (khóa couple row tuần tự hóa) | AC-COUPLE-06<br>AC-COUPLE-02 | **G01 / G02 / G09** | **Planned** *(D01/D02)* | Chưa kiểm thử transaction lock order giữa write và disconnect. |
| **QA-20** | D08 (Dashboard Summary & Window) | Mục 15.2 | UC-10 | `GET /api/dashboard`: hasActiveCouple=false khi chưa ghép đôi; milestones 90 ngày | AC-DASH-01..04 | **G07** | **Planned** *(D08)* | Chưa có code controller/service; chưa kiểm thử. |
| **QA-21** | D09 (Notification Dispatch & Dedupe) | Mục 15.4.1 | UC-15 | `GET /api/notifications`<br>`POST /notifications/{id}/read`<br>`POST /notifications/read-all`<br>`GET/PUT /api/me/notification-settings` | AC-NOTI-01..05 | **G01 / G02 / G07** | **Planned** *(D09)* | Có entity/mapping; chưa có controller/service; chưa kiểm thử. |
| **QA-22** | D11 (FE Session & Blob Isolation) | — | — | Tích hợp giao diện React, chuyển đổi user/couple, giải phóng blob URL | AC-FILE-04 | **G08 / G09** | **Planned** *(D11)* | FE hiện vẫn lưu shared state trong localStorage; chưa tích hợp API. |
| **QA-23** | D10 (Fresh Schema & Upgrade) | — | — | Chạy SQL runner tuần tự từ Script 01 đến 06 trên database test độc lập | AC-OPS-01..04 | **G01 / G09** | **Planned** *(D10)* | Chưa có runner SQL; chưa kiểm chứng khởi tạo fresh DB. |
| **QA-24** | D11 (Phase 3 Backlog & Scope Boundary) | UC-11..13 | UC-16..18 | Báo cáo vi phạm (Reports) và Hỗ trợ (Support Tickets) giữ ở Phase 3 | Phase 3 ACs | **G00 / G09** | **Deferred** *(Phase 3)* | **PASS** (Đã lập backlog đầy đủ tại Section 10; không làm blocker Phase 2). |

---

## 10. Danh mục Backlog Phase 3 (Report, Support & Quản trị Vận hành)

Các nội dung dưới đây thuộc **Phase 3**, được ghi nhận vào backlog thiết kế để bảo đảm tính mở rộng trong tương lai, nhưng **TUYỆT ĐỐI KHÔNG TRIỂN KHAI VÀ KHÔNG LÀM BLOCKER CHO G01–G09**:

### 10.1 Endpoints Dự kiến cho USER (Phase 3)
- `POST /api/reports`: Báo cáo vi phạm nội dung (Memory, Diary, User).
- `GET /api/reports/my`: Danh sách các báo cáo do chính mình tạo.
- `GET /api/reports/my/{id}`: Chi tiết báo cáo của mình.
- `POST /api/support-tickets`: Tạo yêu cầu hỗ trợ kèm tin nhắn ban đầu.
- `GET /api/support-tickets/my`: Danh sách ticket của mình.
- `GET /api/support-tickets/my/{id}`: Chi tiết ticket và các trao đổi.
- `POST /api/support-tickets/my/{id}/reply`: Người dùng gửi thêm tin nhắn phản hồi.

### 10.2 Endpoints Dự kiến cho MANAGER / STAFF (Phase 3)
- `GET /api/manager/reports`: Queue báo cáo cần duyệt (lọc Pending, Reviewing).
- `GET /api/manager/reports/{id}`: Xem chi tiết báo cáo và evidence.
- `POST /api/manager/reports/{id}/assign`: Tiếp nhận xử lý case.
- `POST /api/manager/reports/{id}/status`: Chuyển trạng thái (Resolved / Rejected) kèm quyết định.
- `POST /api/manager/reports/{id}/notes`: Ghi chú nội bộ vận hành (**Internal Note - tuyệt đối không hiển thị cho user**).
- `GET /api/manager/support-tickets`: Queue ticket cần hỗ trợ.
- `GET /api/manager/support-tickets/{id}`: Xem ticket.
- `POST /api/manager/support-tickets/{id}/assign`: Nhận xử lý ticket.
- `POST /api/manager/support-tickets/{id}/reply`: Phản hồi chính thức cho khách hàng.
- `POST /api/manager/support-tickets/{id}/status`: Chuyển trạng thái (InProgress, Resolved, Closed).

### 10.3 Ranh giới Quyền hạn và Audit Phase 3
- User không được phép xem ticket/report của người khác.
- Quyền Manager truy cập evidence/nội dung case phải giới hạn theo phạm vi công việc.
- Toàn bộ hành vi đổi trạng thái, assign, note và reply của staff đều phải được ghi AuditLog.
- Các quyết định về chính sách Assignment, Reopen/Close case, và cơ chế cấp quyền xem evidence sẽ được trình duyệt ở đợt bàn giao Phase 3 riêng biệt.

---

## 11. Hướng dẫn Tuân thủ và Tiêu chí Bàn giao cho G01–G09

1. **G01 (Foundation):** Triển khai Script 01, cấu hình EF Type Configurations, hoàn thiện `ErrorCodes`, triển khai `IdempotencyService`, `AuditService` (ghi cả EventId và CorrelationId), `CurrentUserService`, và cập nhật `NotificationSetting` logic.
2. **G02 (Couple Lifecycle):** Triển khai Script 02 (thực hiện đúng thứ tự backfill `IsOpen`, preflight duplicate unresolved, và index filtered `IsOpen = 1`), hoàn thiện 4 route mới (`/history`, `/{coupleId}`, `/{coupleId}/disconnection-requests`, `withdraw`), xử lý logic Cooldown 7 ngày và Expiry Worker (5 phút).
3. **G03 (Memory & File):** Triển khai Script 03 (alter `LocationName` sang NULL, thêm constraint tọa độ loại trừ UNKNOWN), triển khai `FileStorageService`, upload validation, `GET /api/files/{id}/content` (phân quyền avatar và unattached file an toàn), memory CRUD, favorite, và parent authorization.
4. **G04 (Food Roulette):** Triển khai Script 04 (thêm snapshot tên món), CRUD món ăn, filter category, server uniform spin với snapshot tên món và Idempotency replay.
5. **G05 (Date Planner):** Triển khai Script 05 (budget columns và check constraint loại trừ UNKNOWN), CRUD plan, budget validation, activity local time (HH:mm:ss), checklist tiến độ (khóa mutation khi Done), diary visibility (Private/CoupleOnly), và author-only edit.
6. **G06 (Piggy Bank):** Triển khai Script 06 (adjustment direction và check constraint loại trừ UNKNOWN), Goal CRUD, khóa currency sau khi có transaction, RowVersion optimistic locking, atomic ledger creation, direction adjustment, Idempotency replay, và kiểm soát số dư không âm.
7. **G07 (Dashboard & Notifications):** Sử dụng schema do G01 cung cấp. Triển khai `GET /api/dashboard` (hasActiveCouple=false handling, 90-day milestone window, count aggregations), notification list/read/read-all và notification settings.
8. **G08 (Frontend Integration):** Tích hợp UI vào các endpoint trên, gỡ bỏ mock/localStorage cho authenticated flows, áp dụng các adapter X/Y vs GPS, note->Description, title->Text.
9. **G09 (Integration & QA):** Lượt A tích hợp merge BE; Lượt B chạy toàn bộ test matrix (QA-01 đến QA-24) trên SQL Server test độc lập, xác thực concurrency, transaction boundaries, và bàn giao nghiệm thu.
