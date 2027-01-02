# Báo Cáo Đánh Giá Bảo Mật & Rò Rỉ Dữ Liệu Trước Khi Deploy (Pre-Deploy Security Audit — v1.0.1)

- **Dự án**: DatingWeb — Aura of Intimacy (`.NET 8` + `SQL Server 2022` + `React 19 / Vite 6` + `Nginx` + `Docker Compose`)
- **Phiên bản đối chiếu**: Release Gate `v1.0.1` (`main` @ `9b7a180`)
- **Ngày đánh giá**: `2027-01-02`
- **Phương pháp**: Kiểm toán mã nguồn bảo mật chuyên sâu (Static Security Code Review & OWASP ASVS / Top 10 Threat Modeling) trên toàn bộ tầng Backend (`27` Controllers, `125` HTTP endpoints, `1` SignalR Hub, toàn bộ Services & Persistence), Frontend (`src/FE/aura-of-intimacy/src`), Reverse Proxy (`nginx.conf`), cấu hình Docker (`docker-compose.yml`, `Dockerfile`) và cấu hình bảo mật (`appsettings.json`).
- **Phạm vi an toàn**: Báo cáo chỉ phân tích cơ chế lỗi, tác động và khuyến nghị vá ở mức kiến trúc/mã nguồn (không thực thi tấn công trực tiếp lên hệ thống và không chứa payload khai thác).

---

## 1. Tóm Tắt Điều Hành (Executive Summary)

| Hạng mục kiểm toán | Kết luận | Số lượng vấn đề |
|---|---|---|
| **SQL Injection (Đăng ký, Đăng nhập & Toàn bộ DB Layer)** | **AN TOÀN (0 lỗ hổng SQLi)** | `0` CRITICAL / `0` HIGH *(có `1` MEDIUM về PII & độ dài lock key `sp_getapplock`)* |
| **Xác thực, Phiên đăng nhập & Khóa tài khoản** | **CẦN VÁ TRƯỚC PUBLIC** | `1` HIGH *(Username trùng Email gây DoS 500)*, `4` MEDIUM *(thiếu rate limit `change-password`, timing/enumeration, thiếu per-account lockout, thiếu max-length `Login`)* |
| **Rò rỉ Token & Dữ liệu nhạy cảm (Logs / Storage)** | **CẦN VÁ TRƯỚC PUBLIC** | `1` HIGH *(Nginx log nguyên `?access_token=<JWT>` trên `/hubs/`)*, `1` MEDIUM *(`refreshToken` 30 ngày trong `localStorage`)* |
| **Upload File, Path Traversal & Lưu trữ** | **TỐT (còn rủi ro cạn đĩa)** | `1` MEDIUM *(file mồ côi chưa gắn entity chưa có quota/cleanup)*, `1` LOW |
| **BOLA / IDOR & Phân quyền RBAC (27 Controllers)** | **TỐT (kiểm soát chặt)** | `0` CRITICAL / `0` HIGH / `0` MEDIUM, `2` LOW |
| **XSS, CSP, Deserialization, SSRF & CSV Export** | **TỐT (0 sink XSS/SSRF)** | `0` CRITICAL / `0` HIGH / `0` MEDIUM, `2` LOW *(CSV `\t`/`\r` prefix, siết CSP `img-src` & `AllowedHosts`)* |

### Tổng hợp mức độ nghiêm trọng & Trạng thái sau bản vá (`fix/security-audit-pre-deploy-v1.0.1`)
- **CRITICAL**: `0`
- **HIGH**: **`2 / 2 ĐÃ VÁ & XÁC THỰC`** (`SEC-H01`, `SEC-H02`)
- **MEDIUM**: **`5 / 7 ĐÃ VÁ & XÁC THỰC`** (`SEC-M01`, `SEC-M02`, `SEC-M03 Login`, `SEC-M06`, `SEC-M07`); còn `2` mục kiến trúc dài hạn (`SEC-M04` per-account lockout, `SEC-M05` `HttpOnly` cookie refresh token & `SEC-M03` background SMTP queue) giữ cho `v1.0.2 / v1.1`
- **LOW / Hardening**: **`2 / 6 ĐÃ VÁ & XÁC THỰC`** (`SEC-L01`, `SEC-L04` JWT `ValidAlgorithms` & Nginx `img-src` CSP); các mục còn lại là checklist cấu hình vận hành khi lên VPS Production (`AllowedHosts`, TLS termination, tắt `AdminBootstrap` sau lần khởi tạo đầu tiên) và hợp đồng giữ nguyên (`SEC-L03` `403 NOTIFICATION_NOT_OWNER` đang được test QA-20/21 ràng buộc).

> **Trạng thái kiểm chứng sau vá**: `dotnet build -c Release` `0W/0E` | BE UnitTests **`436 / 436 PASS`** (`+21` security regression tests trong `PreDeploySecurityAuditPatchTests.cs`) | BE SQL IntegrationTests **`125 / 125 PASS`** | FE Vitest **`31 / 31 PASS`** | Isolated Playwright E2E **`17 / 17 PASS`** -> **Tổng `609 / 609 PASS`**, `0` orphan SQL DBs.

---

## 2. Đánh Giá Chuyên Sâu: SQL Injection (Form Đăng Ký, Đăng Nhập & Toàn Bộ Tầng Dữ Liệu)

### Kết luận tổng thể: **KHÔNG PHÁT HIỆN LỖ HỔNG SQL INJECTION (`0` SQLi)**

Toàn bộ luồng nhập liệu của khách hàng ở màn hình **Đăng ký** (`POST /api/auth/register`), **Xác thực OTP** (`POST /api/auth/verify-email`), **Đăng nhập** (`POST /api/auth/login`), **Quên mật khẩu** (`POST /api/auth/forgot-password`), **Đặt lại mật khẩu** (`POST /api/auth/reset-password`), **Đổi mật khẩu** (`POST /api/auth/change-password`) và toàn bộ 125 endpoint API đều không nối chuỗi input người dùng vào câu lệnh SQL.

### Bảng truy vết toàn bộ điểm truy cập SQL trong mã nguồn

| Nhóm truy vấn | File & Dòng | Cơ chế bảo vệ đã xác thực | Kết quả |
|---|---|---|---|
| **Đăng ký / Đăng nhập / OTP / Reset / Refresh** | `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs` (`L142-191`, `L383-468`, `L776-782`, `L819-848`, `L1087-1105`, `L1264-1310`) | 100% EF Core LINQ (`==`, `.Contains()`, `SingleOrDefaultAsync`) biên dịch thành truy vấn tham số hóa (`@__normalizedLogin_0`, ...). Ký tự cú pháp SQL trong `Email`, `UserName`, `DisplayName`, `Login`, `Password` đều bị SQL Server xử lý như giá trị chuỗi thuần. | **PASS** |
| **App Lock đăng ký & quên mật khẩu (`sp_getapplock`)** | `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:1751-1759` | Dùng `ExecuteSqlRawAsync(sql, [key], ct)` với placeholder `{0}` -> tham số hóa thành `@p0`. Không thể thoát chuỗi SQL. *(Lưu ý: vẫn có vấn đề về PII & độ dài `> 255` ký tự — xem mục `SEC-M01`.)* | **PASS (SQLi)** / **MEDIUM (PII & Length)** |
| **Row-Level Locks (`UPDLOCK, ROWLOCK`)** | `AuthService.cs:1769-1784`, `TransactionLockHelper.cs:23-54`, `CoupleInvitationService.cs:1124-1138`, `DatePlanService.cs:1669-1686`, `PiggyBankService.cs:1337-1341` | Tất cả dùng `SqlQueryRaw` / `FromSqlRaw` với tham số ràng buộc `@p0` / `{0}` kiểu `Guid` hoặc `tokenHash` (hex SHA-256). | **PASS** |
| **Admin Governance Lock & Readiness Probe** | `AdminService.cs:1823-1828`, `DatabaseReadinessProbe.cs:50` | Chuỗi SQL hằng tĩnh (`'AdminGovernance'`, `"SELECT 1;"`), không nhận dữ liệu người dùng. | **PASS** |
| **Sắp xếp & Tìm kiếm động (`sortBy`, `search`)** | `MemoryService.cs:28-34`, `DatePlanService.cs:2531-2546`, `FoodService.cs:1112-1134`, `PiggyBankService.cs:1451-1491`, `AdminService.cs:1627-1669` | Mọi tham số `sortBy` đều kiểm tra whitelist cố định và rẽ nhánh bằng biểu thức LINQ tĩnh; không dùng `System.Linq.Dynamic`. | **PASS** |
| **Production Migration CLI** | `ProductionSqlMigrationService.cs:343-397` | Chỉ chạy ở tiến trình `migrator` trước khi API khởi động (không tiếp xúc HTTP). `DB_ID(@dbName)` dùng `SqlParameter`; `CREATE DATABASE` dùng `ValidateDatabaseName` + `EscapeSqlIdentifier`. | **PASS** |
| **Phân quyền DB tài khoản ứng dụng** | `docker-compose.yml:61-104`, `docker-compose.yml:132` | Container `api` kết nối bằng user `datingweb_app` chỉ có quyền **DML** (`SELECT, INSERT, UPDATE, DELETE` trên schema `[app]`), bị từ chối mọi lệnh `DDL` (`CREATE/DROP/ALTER`) và không có quyền `sa`. | **PASS** |

---

## 3. Chi Tiết Các Lỗ Hổng & Điểm Rò Rỉ Phát Hiện Được

### Mức HIGH — Cần vá trước khi phát hành Public Production

#### `[SEC-H01]` Khóa đăng nhập nạn nhân (Targeted Account DoS -> HTTP 500) do `UserName` cho phép chứa địa chỉ email (`@`)
- **File & Dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:2240-2252` (`ValidateRegisterRequest`)
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:142-168` (`RegisterAsync`)
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:776-782` (`LoginAsync`)
- **Cơ chế lỗi**:
  1. `ValidateRegisterRequest` chỉ kiểm tra `UserName` không rỗng và `<= 100` ký tự, **không cấm ký tự `@`** và không giới hạn tập ký tự hợp lệ.
  2. `RegisterAsync` kiểm tra trùng `NormalizedEmail` với cột `NormalizedEmail`, và trùng `NormalizedUserName` với cột `NormalizedUserName`, nhưng **không kiểm tra chéo** `UserName` mới có trùng `Email` của người dùng khác hay không.
  3. Khi đăng nhập, `LoginAsync` dùng:
     ```csharp
     var user = await _dbContext.Users.SingleOrDefaultAsync(
         candidate => !candidate.IsDeleted
             && (candidate.NormalizedEmail == normalizedLogin || candidate.NormalizedUserName == normalizedLogin),
         cancellationToken);
     ```
- **Tác động cụ thể**:
  - Nếu một tài khoản mới đăng ký với `UserName` trùng khớp địa chỉ email của một tài khoản hợp lệ đã tồn tại (sử dụng một email khác thuộc quyền kiểm soát để xác thực OTP), bảng `app.Users` sẽ chứa đồng thời 2 bản ghi khớp `normalizedLogin`: một bản ghi khớp `NormalizedEmail` (nạn nhân) và một bản ghi khớp `NormalizedUserName` (tài khoản mới).
  - Mỗi lần nạn nhân cố đăng nhập bằng email của mình trên `POST /api/auth/login`, `SingleOrDefaultAsync` ném `InvalidOperationException: Sequence contains more than one element` -> trả về **HTTP `500 Internal Server Error`**. Nạn nhân bị chặn hoàn toàn khỏi đăng nhập bằng email (cả tài khoản `USER`, `MANAGER` hoặc `ADMIN` nếu kẻ tấn công biết email).
- **Khuyến nghị khắc phục**:
  1. Trong `ValidateRegisterRequest`, chỉ cho phép `UserName` theo quy tắc nghiêm ngặt (ví dụ `^[A-Za-z0-9._-]{3,50}$`, cấm tuyệt đối `@` và khoảng trắng).
  2. Trong `RegisterAsync` và `VerifyEmailAsync`, kiểm tra chéo không cho `NormalizedUserName` trùng `NormalizedEmail` của người dùng khác (và ngược lại).
  3. Trong `LoginAsync`, tách nhánh truy vấn theo định dạng: nếu `normalizedLogin.Contains('@')` chỉ truy vấn theo `NormalizedEmail`, ngược lại chỉ truy vấn theo `NormalizedUserName`.
  4. Bổ sung unit/integration test xác nhận `UserName` chứa `@` bị từ chối `400 VALIDATION_INVALID_FORMAT`.

#### `[SEC-H02]` Rò rỉ JWT Access Token dạng plaintext trong Nginx Access Logs qua SignalR WebSocket Query String
- **File & Dòng**:
  - `src/BE/src/DatingWeb.Api/Extensions/AuthorizationExtensions.cs:44-52`
  - `src/FE/aura-of-intimacy/src/api/realtimeClient.ts:211-218`
  - `src/FE/aura-of-intimacy/nginx.conf:77-93` (`location /hubs/`)
- **Cơ chế rò rỉ**:
  - Do chuẩn WebSocket của trình duyệt không hỗ trợ gửi header `Authorization`, SignalR client truyền JWT Access Token qua query string (`?access_token=...`) khi kết nối tới `/hubs/couple-sync`, và `AuthorizationExtensions.cs` đọc token này ở `OnMessageReceived`.
  - Trong `nginx.conf`, block `location /hubs/` sử dụng cấu hình `access_log` mặc định (`main` format chứa biến `$request` gồm cả query string). Do đó, mỗi lần người dùng kết nối hoặc reconnect SignalR, toàn bộ chuỗi JWT còn hiệu lực bị ghi trực tiếp ra stdout của container `web` và mọi hệ thống thu thập log tập trung.
- **Tác động cụ thể**:
  - Bất kỳ cá nhân, dịch vụ giám sát hoặc tác nhân nào đọc được log Nginx/Docker đều thu thập được **Bearer JWT Access Token sống (hiệu lực 15 phút)** của người dùng (bao gồm cả `MANAGER` và `ADMIN`), dẫn đến chiếm đoạt phiên và thực thi API trái phép.
- **Khuyến nghị khắc phục**:
  1. Định nghĩa `log_format` riêng trong cấu hình Nginx (`http` context hoặc qua `map`) loại bỏ `$args` (chỉ ghi `$request_method $uri $server_protocol`) hoặc thay thế giá trị `access_token` bằng `[REDACTED]`.
  2. Hoặc tắt `access_log off;` riêng cho `location /hubs/` (giữ log có cấu trúc phía Backend qua Serilog — vốn chỉ ghi `httpContext.Request.Path.Value` không bao gồm query string).
  3. Rà soát cấu hình bất kỳ reverse proxy/CDN tuyến ngoài nào (Cloudflare, Nginx host, AWS ALB) để đảm bảo không ghi log query string của đường dẫn `/hubs/*`.

---

### Mức MEDIUM — Khuyến nghị khắc phục trước / ngay sát mốc Go-Live

#### `[SEC-M01]` Lộ PII email trong SQL Server lock metadata và vượt giới hạn `NVARCHAR(255)` của `sp_getapplock`
- **File & Dòng**: `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:23, 1751-1759, 2118-2120`
- **Cơ chế lỗi**: `GetEmailLockKey` (`auth:reg:email:{normalizedEmail}`) và `GetPasswordResetEmailLockKey` (`auth:pwdreset:email:{normalizedEmail}`) truyền nguyên địa chỉ email dạng thô (tối đa `256` ký tự + prefix `20` = `276` ký tự) vào tham số `@Resource` của `sp_getapplock` (kiểu `NVARCHAR(255)` trong SQL Server).
- **Tác động**:
  - Địa chỉ email người dùng bị ghi dạng văn bản rõ trong `sys.dm_tran_locks`, báo cáo deadlock và nhật ký DBA.
  - Email dài hơn `235` ký tự vượt giới hạn 255 ký tự của `@Resource`, có thể gây cắt khóa (tăng nguy cơ va chạm khóa) hoặc lỗi SQL tùy cấu hình phiên.
- **Khuyến nghị khắc phục**: Thay giá trị thô bằng mã băm SHA-256 hex (64 ký tự cố định): `$"auth:reg:email:{Sha256Hex(normalizedEmail)}"` (tổng độ dài luôn `<= 85` ký tự, không chứa PII).

#### `[SEC-M02]` Thiếu Rate Limiting & giới hạn thử sai trên `POST /api/auth/change-password`
- **File & Dòng**:
  - `src/BE/src/DatingWeb.Api/Controllers/AuthController.cs:178-198`
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:1459-1519`
- **Cơ chế lỗi**: Toàn bộ endpoint đăng nhập/OTP công khai đều đã gắn `[EnableRateLimiting]`, nhưng `POST /api/auth/change-password` chưa có `[EnableRateLimiting]` và không giới hạn số lần nhập sai `CurrentPassword`.
- **Tác động**:
  - Người sở hữu phiên tạm thời (ví dụ thiết bị mở khóa không có chủ nhân hoặc token bị lộ) có thể thử sai `CurrentPassword` với tốc độ không bị giới hạn để chiếm đoạt vĩnh viễn tài khoản bằng mật khẩu mới.
  - Gửi đồng thời nhiều yêu cầu `change-password` kích hoạt liên tục hàm băm `PBKDF2` (100.000 vòng lặp/lần) gây tiêu hao CPU máy chủ API.
- **Khuyến nghị khắc phục**: Gắn `[EnableRateLimiting(RateLimitingPolicies.AuthLogin)]` (hoặc tạo policy riêng phân vùng theo `UserId`, ví dụ 5–10 lượt / 5 phút) trên `ChangePassword` và cân nhắc buộc đăng xuất/khóa tạm khi nhập sai `CurrentPassword` nhiều lần liên tiếp.

#### `[SEC-M03]` Rò rỉ thông tin tồn tại tài khoản (Account Enumeration) qua phản hồi và kênh thời gian (Timing / SMTP Oracle)
- **File & Dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:145-200` (`RegisterAsync`)
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:783-792` (`LoginAsync`)
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:1093-1217` (`ForgotPasswordAsync`)
- **Cơ chế rò rỉ**:
  1. `LoginAsync`: khi `user is null`, hàm trả `401` ngay lập tức mà **không chạy PBKDF2** (`_passwordHashService.VerifyPassword`), trong khi tài khoản tồn tại nhưng sai mật khẩu phải chạy PBKDF2 (~15–50 ms), tạo khác biệt thời gian đo được.
  2. `ForgotPasswordAsync`: dù phản hồi `200 OK` đã trung tính, nhánh không tồn tại kết thúc trong ~2 ms, còn nhánh tồn tại phải chờ giao dịch SMTP đồng bộ (`300–3000 ms`) hoặc trả `503 AUTH_EMAIL_DELIVERY_UNAVAILABLE` nếu SMTP lỗi.
  3. `RegisterAsync`: trả mã lỗi chi tiết `409 USER_EMAIL_ALREADY_EXISTS` / `USER_USERNAME_ALREADY_EXISTS` / trạng thái đang chờ xác thực OTP (đánh đổi UX quen thuộc nhưng vẫn cho phép dò email/username trong giới hạn `AuthOtp` 5 lượt/phút/IP).
- **Tác động**: Kẻ tấn công có thể xác nhận danh sách email đang hoạt động trên hệ thống để nhắm mục tiêu credential stuffing hoặc phishing.
- **Khuyến nghị khắc phục**:
  1. Trong `LoginAsync`, thực hiện một phép `VerifyPassword` giả (dummy hash cố định) khi `user is null` để cân bằng thời gian phản hồi.
  2. Chuyển việc gửi email quên mật khẩu sang hàng đợi xử lý nền (Background Worker / Channel) để `ForgotPasswordAsync` trả `200 OK` với độ trễ đồng đều.
  3. Bổ sung CAPTCHA/Turnstile cho các endpoint công khai nhạy cảm nếu hệ thống mở rộng lưu lượng công cộng.

#### `[SEC-M04]` Chưa có cơ chế khóa tạm theo từng tài khoản (Per-Account Lockout) chống dò mật khẩu phân tán
- **File & Dòng**:
  - `src/BE/src/DatingWeb.Api/Extensions/SecurityHardeningExtensions.cs:202-206`
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:762-801`
- **Cơ chế lỗi**: Rate limiting `AuthLogin` (`10 req / 60s`) chỉ tính theo địa chỉ IP (`ip:{ip}`). Hệ thống chưa lưu bộ đếm thất bại theo từng `User` (`FailedLoginCount` / `LockoutUntil`).
- **Tác động**: Nếu kẻ tấn công sử dụng nhiều địa chỉ IP khác nhau (proxy pool / botnet) để thử mật khẩu vào một tài khoản cụ thể (đặc biệt là `ADMIN` hoặc `MANAGER`), giới hạn theo IP không ngăn được việc dò mật khẩu kéo dài.
- **Khuyến nghị khắc phục**: Áp dụng thêm phân vùng rate-limit/backoff theo `normalizedLogin` hoặc lưu `FailedLoginAttempts` + `TemporaryLockoutUntil` (ví dụ khóa tạm 10–15 phút sau 5–10 lần đăng nhập sai liên tiếp, không khóa vĩnh viễn để tránh bị lạm dụng khóa tài khoản).

#### `[SEC-M05]` Lưu `refreshToken` dài hạn (30 ngày) trong `localStorage` của trình duyệt
- **File & Dòng**:
  - `src/FE/aura-of-intimacy/src/api/sessionManager.ts:168, 194`
  - `src/BE/src/DatingWeb.Api/appsettings.json:10` (`RefreshTokenDays: 30`)
- **Cơ chế rò rỉ**: Phiên đăng nhập gồm `accessToken` và `refreshToken` được lưu trong `localStorage` dạng JSON, có thể bị đọc bởi bất kỳ mã JavaScript nào chạy trong cùng origin.
- **Giảm nhẹ hiện có**: Mã FE hiện sạch `0` sink `dangerouslySetInnerHTML`/`innerHTML`/`eval`, Nginx áp CSP `script-src 'self'`, và BE có cơ chế phát hiện tái sử dụng token (`RefreshTokenReused`).
- **Tác động**: Nếu trong tương lai phát sinh lỗi XSS từ thư viện bên thứ ba hoặc tiện ích trình duyệt độc hại trên máy người dùng, kẻ tấn công có thể lấy được `refreshToken` 30 ngày thay vì chỉ bị giới hạn bởi `accessToken` ngắn hạn.
- **Khuyến nghị khắc phục**: Ở lộ trình bảo mật tiếp theo (`v1.1` / `v2.0`), chuyển `refreshToken` sang cookie `HttpOnly; Secure; SameSite=Strict` kèm bảo vệ CSRF (`Origin`/`Referer` + Double-Submit Cookie), và chỉ giữ `accessToken` trong bộ nhớ RAM của ứng dụng React.

#### `[SEC-M06]` Nguy cơ cạn dung lượng đĩa (Storage Exhaustion DoS) từ tệp upload mồ côi chưa gắn entity
- **File & Dòng**:
  - `src/BE/src/DatingWeb.Api/Controllers/FilesController.cs:41-100`
  - `src/BE/src/DatingWeb.Infrastructure/Files/FileStorageService.cs:160-280`
  - `src/BE/src/DatingWeb.Api/appsettings.json:50-55, 88-91`
- **Cơ chế lỗi**: Tài khoản `USER` hợp lệ được phép upload `20 tệp/phút`, mỗi tệp tối đa `10 MB` (hoặc tới `50 MB` nếu Admin cấu hình tăng `FileMaxUploadSizeMb`). Các tệp đã upload nhưng không bao giờ gắn vào Memory/DatePlan/SupportTicket vẫn tồn tại vĩnh viễn trong `App_Data/Uploads` vì chưa có quota người dùng và chưa triển khai Orphan File Cleanup Worker (thuộc Phase 4 `C4-BE-01`).
- **Tác động**: Một tài khoản đơn lẻ có thể tiêu thụ ~200 MB/phút (~12 GB/giờ), làm đầy ổ đĩa máy chủ single-node VPS, dẫn đến `/api/health/ready` thất bại (`503`) và làm gián đoạn toàn hệ thống (kể cả SQL Server nếu chung phân vùng đĩa).
- **Khuyến nghị khắc phục**:
  1. Trong `FileStorageService.UploadAsync`, giới hạn số lượng tệp chưa gắn (`BoundEntityId == null && OwnerUserId == ownerUserId`, ví dụ tối đa 15 tệp đang chờ) và tổng dung lượng lưu trữ mỗi user/couple.
  2. Triển khai sớm background worker dọn các tệp mồ côi chưa gắn quá 24 giờ trên cả DB lẫn disk.
  3. Tách riêng dung lượng/quota volume cho `app_uploads` khỏi phân vùng `sql_data` trên VPS Production.

#### `[SEC-M07]` Thiếu giới hạn độ dài tối đa trường `Login` ở `LoginAsync` (và `auraId` ở `LookupByAuraIdAsync`)
- **File & Dòng**:
  - `src/BE/src/DatingWeb.Infrastructure/Auth/AuthService.cs:768-781`
  - `src/BE/src/DatingWeb.Infrastructure/Profile/ProfileService.cs:250-282`
- **Cơ chế lỗi**: `LoginAsync` đã chặn `Password.Length > 128`, nhưng không giới hạn độ dài `request.Login` trước khi gọi `Trim().ToUpperInvariant()` và truy vấn SQL Server (trong khi giới hạn body mặc định của Kestrel là `2 MiB`).
- **Tác động**: Gửi chuỗi `Login` gần `2 MB` gây cấp phát chuỗi lớn trên heap .NET và đẩy tham số `NVARCHAR(MAX)` xuống SQL Server, tăng tải CPU/RAM bất thường.
- **Khuyến nghị khắc phục**: Thêm điều kiện `request.Login.Trim().Length > MaxEmailLength` (`256`) trả về `InvalidCredentials()` ngay đầu `LoginAsync`, và giới hạn `auraId.Trim().Length > 64` trong `LookupByAuraIdAsync`.

---

### Mức LOW & Khuyến nghị siết cấu hình Production (Defense-in-Depth)

| Mã | Vị trí | Mô tả & Rủi ro | Khuyến nghị khắc phục |
|---|---|---|---|
| **`SEC-L01`** | `src/BE/src/DatingWeb.Infrastructure/Admin/AdminService.cs:2001-2010` | `CsvEscape` đã chặn ký tự đầu `=`, `+`, `-`, `@` khi export Audit Logs, nhưng chưa xử lý ký tự `\t`, `\r` hoặc khoảng trắng dẫn đầu theo sau bởi `=+-@` (OWASP CSV Formula Injection). | Kiểm tra sau khi bỏ khoảng trắng/tab/CR dẫn đầu (`TrimStart`), nếu bắt đầu bằng `=`, `+`, `-`, `@`, `\t`, `\r` thì thêm tiền tố `'`. |
| **`SEC-L02`** | `src/BE/src/DatingWeb.Infrastructure/Files/FileStorageService.cs:575-590, 640-658` | (1) Avatar của tài khoản đang bị `Locked` vẫn có thể đọc nếu biết GUID (mới chỉ chặn `Deleted`); (2) Manager có quyền `CanManageReports` vẫn xem được ảnh Memory riêng tư nếu từng tồn tại Report (kể cả khi Report đã đóng), dù đã ghi AuditLog `"Moderation.EvidenceFile.Viewed"`. | Thu hẹp đọc avatar với user `Locked` nếu chính sách yêu cầu; cân nhắc chỉ cấp quyền xem evidence Memory/Diary cho Manager khi tồn tại Report ở trạng thái `Pending`/`Reviewing` (hoặc giữ audit chặt hiện tại). |
| **`SEC-L03`** | `src/BE/src/DatingWeb.Infrastructure/Notifications/NotificationService.cs:81-98` | `POST /api/notifications/{id}/read` trả `404` khi GUID không tồn tại và `403` khi thuộc user khác — lộ sự tồn tại GUID so với quy chuẩn `404` thống nhất của hệ thống. | Gộp điều kiện `n.Id == notificationId && n.UserId == userId` và trả thống nhất `404 NOTIFICATION_NOT_FOUND`. |
| **`SEC-L04`** | `appsettings.json:143`, `nginx.conf:2-5, 29`, `AuthorizationExtensions.cs:29-41`, `docker-compose.yml:132, 159` | (1) `AllowedHosts` đang là `*`; (2) `nginx.conf` tin `X-Forwarded-Proto` từ client nếu đứng ngoài cùng chưa có TLS proxy; (3) CSP `img-src` vẫn cho `https:` dù không còn dùng ảnh ngoài; (4) `TokenValidationParameters` chưa pin tường minh `ValidAlgorithms = [HmacSha256]`; (5) DataProtection keys lưu không mã hóa tại chỗ trên volume. | Khi deploy Production: đặt `AllowedHosts` theo domain thật; cấu hình TLS termination chuẩn (HTTPS + HSTS); thu hẹp `img-src 'self' blob: data:`; pin `ValidAlgorithms`; đặt quyền file tối thiểu (`0700`) cho volume `dataprotection_keys` và cân nhắc bảo vệ khóa bằng certificate/KMS. |
| **`SEC-L05`** | `AuthService.cs:971-996`, `appsettings.json:9` | `POST /api/auth/logout` đơn thiết bị thu hồi Refresh Token nhưng Access Token JWT vẫn hợp lệ tối đa `15` phút (thiết kế stateless để không ngắt phiên thiết bị khác; `logout-all` đã xoay `SecurityStamp`). | Giữ nguyên cho MVP v1.0.1 hoặc giảm `AccessTokenMinutes` xuống `5–10` phút; cân nhắc `jti` denylist trên Redis khi chuyển sang kiến trúc phân tán ở v2.0. |
| **`SEC-L06`** | `docker-compose.yml:144-148`, `AdminBootstrapHostedService.cs:69-114` | Nếu giữ `ADMIN_BOOTSTRAP_ENABLED=true` và `ADMIN_BOOTSTRAP_PASSWORD` trong `.env` trên VPS sau lần chạy đầu tiên, mật khẩu Admin lưu dạng plaintext trên tệp `.env` (dù service đã bỏ qua khi đã có Admin active). | Sau khi tạo thành công tài khoản Admin đầu tiên, lập tức đặt `ADMIN_BOOTSTRAP_ENABLED=false` và xóa `ADMIN_BOOTSTRAP_PASSWORD` khỏi `.env`, đồng thời đổi mật khẩu Admin qua giao diện. |

---

## 4. Các Cơ Chế Phòng Thủ Đã Kiểm Chứng Tốt (Verified Security Controls)

1. **Chống XSS & Script Injection (FE + Nginx)**:
   - Quét toàn bộ `src/FE/aura-of-intimacy/src/**/*.{ts,tsx}`: **`0`** sử dụng `dangerouslySetInnerHTML`, `innerHTML`, `outerHTML`, `document.write`, `eval`, `new Function`, dynamic `href={...}` hoặc `window.open(...)`.
   - `nginx.conf` áp đủ 5 security headers (`X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy`, `Permissions-Policy`, `Content-Security-Policy` với `script-src 'self'; object-src 'none'; frame-ancestors 'none'`).
2. **Bảo mật Upload File & Chống Path Traversal**:
   - `FileValidationHelper.cs` chỉ cho phép ảnh `JPEG`, `PNG`, `WebP` (cấm tuyệt đối `.svg`, `.html`, `.js`, double extension, null byte, ký tự điều khiển, `..`, `/`, `\`, `:`), kiểm tra khớp 3 tầng: đuôi tệp + MIME khai báo + Magic Bytes nhị phân thực tế.
   - `LocalFileContentStore.cs` buộc lưu tệp ngoài `wwwroot`, sinh tên tệp bằng `Guid`, kiểm tra `Path.GetFullPath(...).StartsWith(_rootDirectoryWithSep)` chống thoát thư mục.
   - `FilesController.cs` kiểm tra phân quyền theo từng `Purpose` khi upload và trả `X-Content-Type-Options: nosniff`, `Cache-Control: private, no-store` khi tải nội dung.
3. **Phân quyền RBAC & Chống BOLA / IDOR**:
   - Toàn bộ 27 Controller (125 endpoints) được bảo vệ bởi `[Authorize]` / Policy chi tiết theo 19 quyền (`AuthPolicies`); chỉ 7 endpoint Auth công khai (đều có Rate Limiting) và 2 endpoint `/api/health*` là `[AllowAnonymous]`.
   - `CoupleAccessGuard`, `MemoryService`, `DatePlanService`, `FoodService`, `PiggyBankService`, `ReportService`, `SupportTicketService` và `FileStorageService` đều kiểm soát sở hữu chặt chẽ và trả `404` đối với người ngoài (không làm lộ tồn tại tài nguyên).
   - Nhật ký `Private` không bị ghi nội dung thô vào `AuditLogs` (`DatePlanService.cs:1358-1361`).
   - Khi Admin khóa tài khoản, đổi role hoặc giảm quyền role, `AdminService` xoay `SecurityStamp`, xóa cache `UserSessionSecurityValidator` và phát sự kiện SignalR `SessionRevoked`.
4. **Bảo mật Phiên, Mật khẩu & OTP**:
   - Mật khẩu băm bằng ASP.NET Core Identity `PasswordHasher<User>` (PBKDF2), giới hạn độ dài `8–128` ký tự trên cả BE và FE (`maxLength={128}`) chống DoS băm mật khẩu quá dài.
   - Refresh Token sinh bằng 64 byte CSPRNG, chỉ lưu mã băm `SHA-256` kèm unique index `UX_RefreshTokens_TokenHash`, xoay vòng 1 lần dùng và tự động thu hồi toàn bộ phiên + xoay `SecurityStamp` khi phát hiện tái sử dụng (`RefreshTokenReused`).
   - OTP đăng ký & đặt lại mật khẩu lưu dạng băm `PasswordHasher`, có cooldown `60s`, hết hạn `10/15` phút và khóa sau `5` lần nhập sai.
5. **Chống Rò Rỉ Thông Tin Lỗi, Log & Cấu Hình**:
   - `UseExceptionHandler` ở Production chỉ trả thông báo chung `An unexpected error occurred.`, không lộ stack trace hay câu lỗi SQL.
   - `SmtpEmailSender` & `AuthService` che toàn bộ email gốc (`u***@domain.com`), mật khẩu SMTP và mã OTP kể cả khi ngoại lệ xảy ra hoặc lúc ngắt kết nối.
   - `AuditWriter` che toàn bộ 38+ khóa nhạy cảm (`password`, `token`, `otp`, `secret`, `signingkey`, ...).
   - Swagger chỉ bật khi `IsDevelopment()`, còn ở Production Nginx proxy `/swagger` và `/swagger/` trả `404`.
   - `ForwardedHeadersMiddleware` khóa chặt `KnownNetworks` (`172.28.0.0/24`) + `ForwardLimit = 1`, chống giả mạo `X-Forwarded-For` để vượt qua Rate Limiter.
   - Không sử dụng bộ deserialize không an toàn (`0` `BinaryFormatter`/`TypeNameHandling`) và không có `HttpClient` nhận URL từ người dùng (`0` bề mặt SSRF).

---

## 5. Kết Quả Vá Bảo Mật Đã Triển Khai & Lộ Trình Còn Lại

### Đã vá & kiểm chứng bằng 21 unit test hồi quy (`PreDeploySecurityAuditPatchTests.cs`)
- **[ĐÃ VÁ] `[SEC-H01]`** (`AuthService.cs`): Chặn ký tự `@`, khoảng trắng và ký tự ngoài `[A-Za-z0-9._-]` trong `UserName` khi đăng ký; tách nhánh truy vấn `LoginAsync` theo `normalizedLogin.Contains('@')` để loại bỏ hoàn toàn nguy cơ va chạm `SingleOrDefaultAsync` -> HTTP 500.
- **[ĐÃ VÁ] `[SEC-H02]`** (`nginx.conf`): Thêm `access_log off;` trong `location /hubs/` để tuyệt đối không ghi `?access_token=<JWT>` ra Nginx stdout/access log.
- **[ĐÃ VÁ] `[SEC-M01]`** (`AuthService.cs`): Băm `SHA-256` cho toàn bộ khóa `sp_getapplock` (`GetEmailLockKey`, `GetUserNameLockKey`, `GetPasswordResetEmailLockKey`), bảo đảm độ dài cố định `<= 85` ký tự (`< 255`) và `0` PII email trong SQL lock metadata.
- **[ĐÃ VÁ] `[SEC-M02]`** (`AuthController.cs`): Gắn `[EnableRateLimiting(RateLimitingPolicies.AuthLogin)]` cho `POST /api/auth/change-password`.
- **[ĐÃ VÁ] `[SEC-M03 Login]`** (`AuthService.cs`): Bổ sung dummy PBKDF2 `VerifyPassword` khi `user is null` trong `LoginAsync` để cân bằng thời gian phản hồi.
- **[ĐÃ VÁ] `[SEC-M06]`** (`FileStorageOptions.cs`, `FileStorageService.cs`, `appsettings.json`): Áp hạn mức `MaxUnattachedFilesPerUser = 30` ngăn một tài khoản spam upload tệp mồ côi làm đầy ổ đĩa VPS.
- **[ĐÃ VÁ] `[SEC-M07]`** (`AuthService.cs`, `ProfileService.cs`): Giới hạn độ dài đầu vào sớm `Login <= 256` ký tự trước khi băm/truy vấn SQL và `auraId <= 64` ký tự.
- **[ĐÃ VÁ] `[SEC-L01]`** (`AdminService.cs`): Siết `CsvEscape` chặn cả ký tự dẫn đầu `\t`, `\r` và khoảng trắng trước `=`, `+`, `-`, `@`.
- **[ĐÃ VÁ] `[SEC-L04 code/nginx]`** (`AuthorizationExtensions.cs`, `nginx.conf`): Pin tường minh `ValidAlgorithms = [SecurityAlgorithms.HmacSha256]` cho JWT Bearer; thu hẹp CSP `img-src` từ wildcard `https:` về `'self' blob: data: https://images.unsplash.com`.

### Hạng mục vận hành khi Deploy & Lộ trình dài hạn (`v1.0.2 / v1.1 / v2.0`)
1. **Checklist cấu hình trên VPS Production khi Deploy**:
   - Đặt `AllowedHosts` đúng domain thật; đặt TLS termination (HTTPS + HSTS) trước Nginx; đặt quyền `0700` cho volume `dataprotection_keys`.
   - Sau khi tạo xong tài khoản `ADMIN` đầu tiên, lập tức tắt `ADMIN_BOOTSTRAP_ENABLED=false` và xóa `ADMIN_BOOTSTRAP_PASSWORD` khỏi `.env` (`SEC-L06`).
2. **Lộ trình bảo mật nâng cao (`v1.0.2 / v1.1 / v2.0`)**:
   - **`[SEC-M04]`**: Bổ sung khóa tạm theo từng tài khoản (`FailedLoginAttempts` / `LockoutUntil`).
   - **`[SEC-M03 ForgotPassword]`**: Đưa gửi email quên mật khẩu sang hàng đợi nền (background queue) + CAPTCHA/Turnstile khi public rộng rãi.
   - **`[SEC-M05]`**: Chuyển `refreshToken` từ `localStorage` sang `HttpOnly; Secure; SameSite=Strict` cookie kèm CSRF token.
   - **`[SEC-M06 worker]`**: Bổ sung Orphan File Cleanup Worker định kỳ 24h (và chuyển sang S3/R2 ở Phase 4 `C4-BE-01`).
