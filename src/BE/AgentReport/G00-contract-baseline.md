# G00 Contract và BA baseline — Remediation G00-R5

## Thông tin bàn giao

- **Ngày/giờ và timezone:** 2026-11-23 18:35:00 (Asia/Ho_Chi_Minh / UTC+7)
- **Agent/task/lượt:** Gemini G00 / G00 Contract và BA baseline / Lượt 6 (Remediation G00-R5)
- **Branch/worktree:** `main` (BE Root: `D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE`)
- **Baseline commit và dependency đã review:** Baseline source `d4593dec663d234831daab73fe48f942f34f5291` cộng các chỉnh sửa uncommitted có sẵn (được bảo toàn 100%, không revert, không reset, không stash). Task G00 là bước khởi đầu (Đợt 0), không có dependency trước đó.
- **Commit của task hoặc đường dẫn/phạm vi working diff:**
  - `docs/implementation/delivery-contract-phase12.md` (Cập nhật phiên bản v1.5 xử lý toàn diện 3 findings R5-01..R5-03)
  - `docs/acceptance-criteria-v1.md` (Cập nhật v1.5: AC-AUTH-02A, AC-COUPLE-01, AC-COUPLE-02, AC-COUPLE-03)
  - `docs/backend-business-rules-v1.md` (Cập nhật v1.5: MinReasonLength=10 options, resend OTP guard không có VALIDATION_REQUIRED, phân định mã lỗi nghiệp vụ theo từng trường)
  - `docs/error-code-standard-v1.md` (Cập nhật v1.5: phân định rõ validation theo từng trường, giới hạn VALIDATION_MIN_LENGTH cho reason, chuẩn hóa guard resend OTP)
  - `AgentReport/evidence/G00/build-baseline.txt` (Bằng chứng biên dịch sạch 0 warning, 0 error)
  - `AgentReport/G00-contract-baseline.md` (Báo cáo bàn giao remediation G00-R5)
  - `AgentReport/INDEX.md` (Cập nhật tracking G00 sang Lượt 6 - R5)
- **Trạng thái thực hiện:** `READY FOR REVIEW` (SẴN SÀNG CHO CODEX REVIEW - G00-R5)
- **Review của Codex:** `CẦN SỬA` (tại Lượt 5 / G00-R4 với 3 findings R5-01..R5-03) ➔ Đang trình nộp Lượt 6 (G00-R5) sau khi đã xử lý chính xác và đồng bộ toàn diện cả 3 findings bằng căn cứ xác minh từ mã nguồn thực tế và options cấu hình repo. Agent không tự điền Đạt, không tự bàn giao G01.

---

## 1. Kết quả Remediation 3 Findings của Codex (R5-01 đến R5-03)

Bảng đối chiếu chi tiết kết quả xử lý toàn bộ 3 findings được Codex chỉ ra trong lần review G00-R4:

| Finding ID | Nội dung Finding & Yêu cầu | Nguồn Căn cứ Xác minh | File và Mục Sửa đổi | Bằng chứng / Giải pháp Kỹ thuật | Trạng thái |
|---|---|---|---|---|:---:|
| **R5-01** | **Sai cấu hình MinReasonLength:** Contract đang ghi `MinReasonLength` mặc định 1, trong khi cấu hình repo là 10, `MaxReasonLength` là 1000. Đối chiếu cấu hình và `CoupleService.ValidateReason`. Mô tả giới hạn theo options; đồng bộ bảng validation, request example và AC liên quan. Không sửa cấu hình runtime để khớp tài liệu. | `appsettings.json:34-38`, `appsettings.Development.json:21-25`, `CoupleDisconnectionOptions.cs:7-8`, `CoupleService.cs:214-225` | `delivery-contract-phase12.md` Mục 1.2, Mục 2 (bảng dòng 128-130), Mục 4.3, Mục 4.4, Mục 4.8; `acceptance-criteria-v1.md` `AC-COUPLE-01..03`; `backend-business-rules-v1.md` Mục 3.2; `error-code-standard-v1.md` Mục 4 | Xác nhận `appsettings.json:35` cấu hình `"MinReasonLength": 10`, `"MaxReasonLength": 1000`. Sửa toàn bộ tài liệu mô tả giới hạn độ dài `reason` sau trim từ 10 đến 1000 ký tự (dưới 10 trả 400 `VALIDATION_MIN_LENGTH`). Sửa example request respond thành `"Dong y chia tay theo nguyen vong"` (độ dài >= 10 ký tự hợp lệ). Giữ nguyên 100% file cấu hình runtime. | **FIXED** |
| **R5-02** | **Khái quát sai mã lỗi chuỗi rỗng:** Error standard đang khái quát mọi chuỗi rỗng thành 400 `VALIDATION_MIN_LENGTH`. Giới hạn mô tả này vào `reason`/`ValidateReason`. Phân biệt: `displayName` rỗng => `VALIDATION_REQUIRED`; `login` rỗng => 401 `AUTH_INVALID_CREDENTIALS`. Không suy ra mã lỗi nghiệp vụ chỉ từ kiểu non-nullable của DTO. | `CoupleService.cs:214-225`, `AuthService.cs:661-664`, `ProfileService.cs:281-286`, `AuthService.cs:389-392`, `AuthService.cs:308-315` | `error-code-standard-v1.md` Mục 4; `delivery-contract-phase12.md` Mục 1.2; `backend-business-rules-v1.md` Mục 3.2, Mục 9 | Giới hạn mã lỗi `VALIDATION_MIN_LENGTH` chỉ áp dụng cho `reason`/`ValidateReason` (độ dài sau trim < 10). Tách biệt rõ ràng các trường khác: `displayName` rỗng/khoảng trắng trả 400 `VALIDATION_REQUIRED`; `login`/`password` rỗng/khoảng trắng trả 401 `AUTH_INVALID_CREDENTIALS`; `email` resend rỗng/sai format trả 400 `VALIDATION_INVALID_FORMAT`. Không suy diễn mã lỗi nghiệp vụ từ DTO non-nullable. | **FIXED** |
| **R5-03** | **Sai guard validation resend OTP:** `ResendEmailVerificationAsync` trả 400 `VALIDATION_INVALID_FORMAT` cho email rỗng, whitespace hoặc sai định dạng. Thiếu/null email => MVC trả 400 `ValidationProblemDetails`. Bỏ `VALIDATION_REQUIRED` khỏi guard resend trong contract và `AC-AUTH-02A`. | `AuthService.cs:308-315`, `ResendEmailVerificationRequest.cs:3`, `Program.cs:31` | `delivery-contract-phase12.md` Mục 1.3; `acceptance-criteria-v1.md` `AC-AUTH-02A`; `backend-business-rules-v1.md` Mục 9; `error-code-standard-v1.md` Mục 4 | Xác minh `AuthService.cs:308-315` kiểm tra `string.IsNullOrWhiteSpace(request.Email) || !IsValidEmail(request.Email)` chỉ trả `ErrorCodes.ValidationInvalidFormat`. Xóa hoàn toàn `VALIDATION_REQUIRED` khỏi guard resend. Phân biệt rõ: thiếu/null email bị MVC chặn trả 400 `ValidationProblemDetails`; email rỗng/whitespace/sai format đi vào action được service trả 400 `VALIDATION_INVALID_FORMAT` trong `ApiResponse<T>`. | **FIXED** |

---

## 2. Rà soát và Duy trì Toàn vẹn Các Sửa chữa Trước Đây (R1 đến R4)

Toàn bộ các kết quả đã chốt từ các vòng trước được bảo toàn nguyên vẹn 100%:

1. **Wire field login (R4-01):** Duy trì request payload login dùng `"login": "user@example.com"`, khớp `LoginRequest.cs:3`.
2. **Two-Tier Validation (R4-02):** Duy trì mô tả cơ chế 2 tầng: tầng MVC model binding chặn thiếu/null non-nullable fields trả RFC 7807 `ValidationProblemDetails` (không bọc `ApiResponse<T>`, không có `errors[].code`); tầng service kiểm tra nghiệp vụ bọc trong `ApiResponse<T>`.
3. **Guard Resend OTP (R4-03, R4-05, R5-03):** Duy trì 5 guard chuẩn xác: format (400 `VALIDATION_INVALID_FORMAT`) ➔ SMTP (503 `AUTH_EMAIL_SMTP_NOT_CONFIGURED`) ➔ pending active (401 `AUTH_EMAIL_OTP_EXPIRED`, tuyệt đối không trả 404 `USER_NOT_FOUND`) ➔ cooldown 60s (409 `AUTH_EMAIL_OTP_RESEND_TOO_SOON`) ➔ delivery fail (503 `AUTH_EMAIL_DELIVERY_UNAVAILABLE`).
4. **Chính sách phân quyền AuthorizationPolicyNames (R4-04):** Duy trì `CanManageOwnProfile` cho MeController, `CanManageOwnCouple` cho Users/Invitations/CouplesController, `CanUseUserApp` cho Logout; thiếu quyền trả 403 `AUTH_PERMISSION_REQUIRED`; response `GET /api/auth/me` trả permissions là các policy name thực tế.
5. **As-Is Couple Invitation (R4-06):** Duy trì đúng code As-Is của `CoupleInvitationService.SendAsync:29`: chỉ kiểm tra `IsNullOrWhiteSpace(receiverAuraId)`, không có giới hạn 7–30 ký tự, thuộc tính `Message` không đọc, không validate 500 ký tự và không lưu DB.
6. **Ma trận Diary Note (R3-01):** Duy trì Partner Private trả 404, Partner CoupleOnly trả 403, Author trả 409 khi archived/disconnected; visibility check đi trước author-only và read-only check.
7. **Piggy Bank Target Completion & Guard (R3-02, R3-03):** Duy trì delta algorithm, tự động chuyển `Completed` khi `newBalance >= TargetAmount`, guard vượt target áp dụng cho cả `Contribution` và `Adjustment Increase`.
8. **Quyền sở hữu File nghiêm ngặt (R2-01, R2-02, R2-05):** Duy trì `file.OwnerUserId == CurrentUserId`, avatar độc thân không cần couple, file unattached chỉ uploader đọc được, thiếu quyền đọc trả `404 FILE_NOT_FOUND`.

---

## 3. Phân công Planned Changes và Owner Chuẩn hóa cho G01–G09

Kế hoạch giao việc cho G01–G09 được duy trì nhất quán:

1. **G01 (Core Platform, Auth, File Abstractions & Schema Base - Lượt 1):**
   - Script 01: Thêm cột `EventId` và `CorrelationId` vào `app.AuditLogs`; tạo bảng `app.IdempotencyRecords`; thêm cờ `EnableCoupleInvitations`, `EnableCoupleDisconnection` vào `app.NotificationSettings`.
   - Định nghĩa namespace `DatingWeb.Application.Files`: tạo `UploadedFileDto`, `FileDownloadResult`, `FilePurpose`, `IFileStorageService` (R2-13).
   - Duy trì envelope chuẩn `ApiResponse<T>` / `ApiError`, không chuyển đổi ProblemDetails (R2-12).
   - Thiết lập test harness xUnit/Testcontainers cho toàn bộ dự án.
2. **G02 (Couple Lifecycle, Disconnection & History - Lượt 2):**
   - Script 02: Thực hiện quy trình di chuyển 6 bước cho `IsOpen` (F16).
   - Triển khai 4 endpoint mới: `POST /current/disconnection-requests/{id}/withdraw`, `GET /api/couples/history`, `GET /api/couples/{coupleId}`, `GET /api/couples/{coupleId}/disconnection-requests`.
   - Duy trì `POST /api/couples/current/disconnection-requests` trả `201 Created`.
   - Áp dụng cấu hình options: `MinReasonLength = 10` và `MaxReasonLength = 1000` (R5-01).
   - Quản lý two-tier validation: Missing/null reason chặn bởi MVC trả RFC 7807 `ValidationProblemDetails` (400); rỗng/whitespace/<10 chặn bởi service trả `ApiResponse<T>` với `VALIDATION_MIN_LENGTH` (400) (R4-02, R5-01, R5-02).
   - Triển khai Background Expiry Worker (quét mỗi 5 phút, timeout 7 ngày) và Cooldown 7 ngày sau AdminReject.
3. **G03 (Memories, Files & Coordinate Integrity - Lượt 3):**
   - Script 03: Migration alter cột `LocationName` trong `app.Memories` sang `NULL` (F11); bổ sung CHECK constraint tọa độ khử UNKNOWN (F17).
   - Triển khai `FileStorageService` thực thi `IFileStorageService` từ G01; triển khai `POST /api/files` và `GET /api/files/{id}/content`.
   - Thực thi phân quyền gắn file nghiêm ngặt `file.OwnerUserId == CurrentUserId` (R2-01); avatar độc thân không cần couple (R2-02); đọc file unattached chỉ uploader; thiếu quyền đọc trả `404 FILE_NOT_FOUND` (R2-05).
   - Triển khai CRUD Memories, Favorite, Visibility isolation (Private vs CoupleOnly).
4. **G04 (Food Roulette & Snapshot 150 - Lượt 3):**
   - Script 04: Thêm cột `SelectedFoodItemNameSnapshot NVARCHAR(150) NOT NULL` kèm preflight backfill từ `FoodItems.Name` (R2-06); unique filtered index `UX_FoodItems_Couple_Name` (max length 150).
   - Triển khai `GET /api/food-categories`, CRUD `FoodItems` (name 1-150 ký tự), `POST/GET /api/food-roulette/spins` kèm snapshot tên món và Idempotency key replay.
5. **G05 (Date Planner, Checklist Freeze & Partner Permissions - Lượt 3):**
   - Script 05: CHECK constraints ngân sách (`BudgetAmount` và `CurrencyCode` cùng có hoặc cùng null).
   - Tiêu thụ `IFileStorageService` từ G01 (dùng Test Double/Mock cho unit test).
   - Triển khai CRUD DatePlan, Activity local time (HH:mm:ss, timezone `Asia/Ho_Chi_Minh`), Checklist items.
   - Chuyển status `POST /status`: cho phép `Cancelled ➔ Archived` (R2-04); kiểm tra `AllowPartnerEditDatePlan` chặn partner `403 DATE_PLAN_PARTNER_EDIT_DISABLED` khi tắt (R2-03).
   - Khóa checklist mutation khi plan ở `Done`, `Cancelled`, `Archived` trả `409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED` (F12, R2-10).
   - Diary Notes: Pipeline kiểm tra visibility trước tiên (partner truy cập hoặc cố sửa/xóa private note trả `404 DATE_PLAN_DIARY_NOTE_NOT_FOUND`); partner sửa note couple-only trả `403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`; tác giả sửa sau archived/disconnected trả `409 DATE_PLAN_DIARY_NOTE_READONLY`.
6. **G06 (Piggy Bank, Optimistic Concurrency & Options - Lượt 3):**
   - Script 06: CHECK constraints `CurrentAmount >= 0`, `TargetAmount > 0`, `Adjustment` (Direction hợp lệ, Note IS NOT NULL và trim không rỗng - F17).
   - Triển khai CRUD Goal, `expectedRowVersion` optimistic concurrency.
   - Triển khai Ledger transactions (Contribution, Withdrawal, Adjustment) và khóa vĩnh viễn currency sau khi có transaction (F14).
   - Thực thi options: `AllowOverTargetContribution` và `AllowCompletedGoalTransaction` (R2-07); guard vượt target áp dụng cho cả `Contribution` và `Adjustment Increase` (R3-03); tự động chuyển `Completed` khi đạt đúng hoặc vượt target (`newBalance >= TargetAmount`) (R3-02); bảo toàn trạng thái `Completed` khi withdrawal làm số dư giảm dưới target.
7. **G07 (Dashboard & Notifications - Lượt 4):**
   - Triển khai `GET /api/dashboard`: trả `200 OK` khi chưa có couple (`hasActiveCouple=false`), window milestone 90 ngày (D08).
   - Triển khai Notification APIs: ma trận 11 sự kiện, deduplication bằng filtered unique index `(EventId, UserId)`, notification settings (D09).
8. **G08 (Frontend Integration - Lượt 5):**
   - Tích hợp React client với API backend; chuyển đổi dữ liệu lưu tạm trong `localStorage` sang API thật.
   - Áp dụng các adapter X/Y vs GPS, note->Description, title->Text.
   - Quản lý authenticated blob URL cho ảnh private/avatar, giải phóng bộ nhớ khi unmount (D11).
9. **G09 (Integration & QA - Lượt 4A & 6):**
   - Lượt A: Merge và tích hợp toàn bộ backend code.
   - Lượt B: Thực thi kiểm thử tự động toàn diện ma trận QA-01 đến QA-24 trên SQL Server test độc lập.

---

## 4. Danh sách File Thay đổi Trong Đợt G00-R5

| File | Hành động | Mục đích & Nội dung Thay đổi |
|---|---|---|
| `docs/implementation/delivery-contract-phase12.md` | **Cập nhật v1.5** | - Section 1.2: Mô tả phân biệt validation theo từng trường nghiệp vụ; giải thích `reason` < 10 trả `VALIDATION_MIN_LENGTH`, `displayName` rỗng trả `VALIDATION_REQUIRED`, `login` rỗng trả 401, `email` resend rỗng trả `VALIDATION_INVALID_FORMAT` (R5-02).<br>- Section 2: Khóa giới hạn API validation của `reason` là 10–1000 ký tự sau trim theo cấu hình options `MinReasonLength = 10`, `MaxReasonLength = 1000` (R5-01).<br>- Section 1.3: Chuẩn hóa guard resend OTP, bỏ `VALIDATION_REQUIRED`, xác định email thiếu/null trả MVC ProblemDetails, email rỗng/sai format trả 400 `VALIDATION_INVALID_FORMAT` (R5-03).<br>- Section 4.3, 4.4, 4.8: Cập nhật request body và mô tả rule reason theo options 10-1000 chars; example respond dùng chuỗi >= 10 ký tự (R5-01). |
| `docs/acceptance-criteria-v1.md` | **Cập nhật v1.5** | - `AC-AUTH-02A`: Bỏ `VALIDATION_REQUIRED` khỏi guard resend OTP; email thiếu/null trả MVC ValidationProblemDetails, rỗng/sai format trả `VALIDATION_INVALID_FORMAT` (R5-03).<br>- `AC-COUPLE-01`: Cập nhật reason 10-1000 ký tự sau trim (R5-01).<br>- `AC-COUPLE-02..03`: Cập nhật reason 10-1000 ký tự theo options cấu hình `MinReasonLength = 10`, `MaxReasonLength = 1000` (R5-01). |
| `docs/backend-business-rules-v1.md` | **Cập nhật v1.5** | - Mục 3.2: Chuẩn hóa `MinReasonLength = 10` và `MaxReasonLength = 1000` theo options cấu hình repo (R5-01).<br>- Mục 9: Chuẩn hóa guard resend OTP bỏ `VALIDATION_REQUIRED` (R5-03). |
| `docs/error-code-standard-v1.md` | **Cập nhật v1.5** | - Mục 4: Giới hạn `VALIDATION_MIN_LENGTH` cho `reason`/`ValidateReason`; phân biệt `displayName` rỗng trả `VALIDATION_REQUIRED`, `login` rỗng trả 401 `AUTH_INVALID_CREDENTIALS`, `email` resend rỗng trả `VALIDATION_INVALID_FORMAT` (R5-02); chuẩn hóa guard resend OTP bỏ `VALIDATION_REQUIRED` (R5-03). |
| `AgentReport/INDEX.md` | **Cập nhật** | Chuyển tracking row G00 sang Lượt 6 - R5 (`READY FOR REVIEW`). |
| `AgentReport/evidence/G00/build-baseline.txt` | **Cập nhật** | Bằng chứng biên dịch `dotnet build` đạt 0 warning, 0 error. |
| `AgentReport/G00-contract-baseline.md` | **Cập nhật** | Báo cáo chi tiết bàn giao G00-R5. |

---

## 5. Kiểm thử và Kiểm chứng Kỹ thuật

| Scenario ID | Lệnh / Bước Tái lập | Kết quả Kỳ vọng | Kết quả Thực tế | Trạng thái | Evidence |
|---|---|---|---|:---:|---|
| **G00-COMPILE-BASELINE** | `dotnet build DatingWeb.sln --no-restore --nologo` | Solution .NET biên dịch thành công 100%, 0 warning, 0 error. | `Build succeeded. 0 Warning(s), 0 Error(s).` | **PASS** | `AgentReport/evidence/G00/build-baseline.txt` |
| **G00-NO-CODE-MODIFIED** | `git status --short src/BE` | Không có file mã nguồn C# nào bị chỉnh sửa trong task G00. | Chỉ sửa đổi các file tài liệu trong `docs/` và `AgentReport/`. Toàn bộ mã nguồn C# và file cấu hình JSON giữ nguyên vẹn 100%. | **PASS** | `git status --short` output |
| **G00-R5-VERIFICATION** | Rà soát 3 findings R5-01..R5-03 đối chiếu với mã nguồn, options cấu hình và approved decisions | 3/3 findings được khắc phục chính xác, đồng bộ giữa contract, AC, business rules và error catalog. | Toàn bộ 3 findings đã được xử lý triệt để, không còn câu chữ mâu thuẫn giữa các bảng, mục hay file tài liệu. | **PASS (Remediation)** | `delivery-contract-phase12.md` |
| **QA-01 đến QA-23** | Kịch bản kiểm thử nghiệp vụ, concurrency, SQL locks, SMTP, token rotation, E2E | Phải được thực thi trên môi trường test thật bởi các feature agent và integration agent. | Chưa chạy vì task G00 chỉ lập và chuẩn hóa tài liệu hợp đồng, không viết code feature hay test integration. | **NOT RUN / PENDING** | Phân công cho G01–G09 |
| **QA-24** | Rà soát phân định scope Phase 2 và Phase 3 | Phase 3 được giữ ở backlog; không làm blocker Phase 2. | Bàn giao đầy đủ backlog tại Section 10 của delivery contract. | **PASS** | `delivery-contract-phase12.md#10` |

---

## 6. Vấn đề Còn Mở và Rủi ro Thực tế

| Severity | Vấn đề | Tác động | Owner | Giải pháp Đã thống nhất |
|---|---|---|---|---|
| **P2** | Chưa có test project xUnit/Testcontainers trong repository BE (`tests/` hiện chỉ có script PowerShell). | Các agent G01–G09 cần test suite tự động để chứng minh nghiệm thu theo checklist. | **G01** | G01 sẽ khởi tạo test projects và fixture chung theo prompt G01 trong Lượt 1. |
| **P2** | Script generator Word `docs/build_requirement_docx.py` không chạy được do host thiếu Python (`Python was not found`). | Tài liệu `.docx` chưa thể render lại tự động từ generator trên máy hiện tại. | **Tom / Admin** | Cần cài đặt Python runtime hoặc thực hiện build docx trên máy có Python; contract chuẩn mực duy nhất Phase 1/2 hiện là `delivery-contract-phase12.md`. |
| **P3** | FE hiện tại đang lưu một phần dữ liệu demo/shared trong `localStorage`. | FE khi authenticated phải chuyển sang gọi trực tiếp API backend và quản lý authenticated blob cho ảnh private. | **G08** | G08 sẽ triển khai theo delivery contract và adapter rules trong Lượt 5. |

---

## 7. Hướng dẫn Reviewer (Codex) Tái kiểm tra

1. **Kiểm tra 3 finding R5-01..R5-03:**
   - **R5-01:** Xem [docs/implementation/delivery-contract-phase12.md](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/implementation/delivery-contract-phase12.md#L128-L132) Mục 2 (bảng giới hạn validation: 10–1000 ký tự sau trim), [Mục 4.3](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/implementation/delivery-contract-phase12.md#L417-L425), [Mục 4.4](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/implementation/delivery-contract-phase12.md#L430-L445) (example respond: `"Dong y chia tay theo nguyen vong"`, Tầng 2: `_disconnectionOptions.MinReasonLength` là 10 ký tự per `appsettings.json:35`), và `AC-COUPLE-01..03`. Đối chiếu với `src/DatingWeb.Api/appsettings.json:35` (`"MinReasonLength": 10`) và `CoupleService.cs:214-225`.
   - **R5-02:** Xem [docs/error-code-standard-v1.md](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/error-code-standard-v1.md#L108-L125) Mục 4 và [delivery-contract-phase12.md](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/implementation/delivery-contract-phase12.md#L54-L65) Mục 1.2: Mô tả cụ thể theo từng trường: `reason` < 10 trả `VALIDATION_MIN_LENGTH`, `displayName` rỗng trả `VALIDATION_REQUIRED` (`AuthService.cs:661`), `login`/`password` rỗng trả `401 AUTH_INVALID_CREDENTIALS` (`AuthService.cs:389-392`), `email` resend rỗng/sai format trả `VALIDATION_INVALID_FORMAT` (`AuthService.cs:308-315`). Không khái quát chung cho mọi chuỗi rỗng.
   - **R5-03:** Xem [docs/implementation/delivery-contract-phase12.md](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/implementation/delivery-contract-phase12.md#L210-L218) Mục 1.3 và [acceptance-criteria-v1.md](file:///d:/Project/.NET/Self_Project/DatingWeb/DatingWeb/src/BE/docs/acceptance-criteria-v1.md#L62-L75) `AC-AUTH-02A`: Đã xóa hoàn toàn `VALIDATION_REQUIRED` khỏi guard resend OTP. Email thiếu/null bị MVC chặn trả 400 `ValidationProblemDetails`; email rỗng/whitespace/sai format đi vào action được `AuthService.ResendEmailVerificationAsync:308-315` trả 400 `VALIDATION_INVALID_FORMAT`.
2. **Kiểm tra trạng thái biên dịch:**
   ```powershell
   dotnet build DatingWeb.sln --no-restore --nologo
   ```
   Xác nhận build thành công 100%, 0 warning, 0 error.
3. **Kiểm tra an toàn workspace:**
   ```powershell
   git status --short
   ```
   Xác nhận không có code backend/frontend nào bị sửa đổi; các file cấu hình json và mã nguồn C# được bảo toàn nguyên vẹn 100%.
