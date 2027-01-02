# DatingWeb — Kế Hoạch Release Gate v1.0.1 (Đợt 3) & Lộ Trình Phase 4 / v2.0 (Đợt 4) — AGENT BE / DEVOPS

> **TRẠNG THÁI**: **ĐỢT 3 (Release Gate v1.0.1 — `OPS-P2-01..04` & `FE-P2-01..03`) ĐÃ HOÀN TẤT 100% & ĐẠT KIỂM CHỨNG ĐỘC LẬP** trên baseline `main @ c4f4f9d` (**588 / 588 tests PASS**: **415/415** BE UnitTests `0W/0E` Release Build, **125/125** SQL Server IntegrationTests, **31/31** FE Vitest UnitTests trên 6 files, **17/17** Isolated Playwright E2E trên 7 specs; **`0` Critical/High prod NuGet CVEs** qua Python JSON gate; **`0` npm vulnerabilities**; **`0` EF/SQL drifts** trên `44/44` tables / `74/74` indexes / `18/18` CHECKs / `76/76` FKs). Chỉ còn 2 bước phụ thuộc môi trường ngoài (`local Docker CLI` & `Staging SMTP` live credentials — đã phủ bởi CI `docker-compose-smoke` & Staging Runbook).
>
> **ĐỢT 4 (Phase 4 / v2.0 — `C4-BE-01`)**: **CHƯA BẮT ĐẦU** (chờ merge Release Gate v1.0.1 vào `main` và xác nhận live CI Compose smoke + Staging SMTP).

> **Dành riêng cho**: **Agent BE / DevOps**  
> **Ngày lập**: 2027-01-02 (`Asia/Ho_Chi_Minh`)  
> **Baseline**: Nhánh `main` @ commit `7efb043` (đã merge `fix/hotfix-v1.0.1-be-ops` @ `83ac564` và `fix/hotfix-v1.0.1-fe` @ `7efb043`)  
> **Tình trạng trước đó**: ĐỢT 1 (`[BE-P0-01]..[BE-P0-03]`) & ĐỢT 2 (`[BE-P1-01]..[BE-P1-09]`) đã **ĐẠT 100%** (Release `0W/0E`, Unit `370/370`, SQL Integration `125/125`, Isolated E2E `11/11`).  
> **Nguyên tắc thực thi**: Làm đúng thứ tự **từ trên xuống dưới** trong **ĐỢT 3** trước. **KHÔNG nhảy sang ĐỢT 4 (`C4-BE-01`)** khi Đợt 3 chưa được Reviewer xác nhận `ĐẠT`. Sau khi hoàn tất, **bắt buộc tạo file báo cáo `.md`** theo mẫu ở [Mục 4](#4-quy-chuẩn-tạo-report-md-bắt-buộc) ở trạng thái `READY FOR REVIEW` (**KHÔNG tự `git commit` / `git push`**).

---

## 1. Ranh Giới Sở Hữu File (Bắt Buộc Tuân Thủ)

- **Được phép sửa / tạo mới**:
  - `src/BE/**` (`src/`, `tests/`, `docs/`, `Dockerfile`, `.dockerignore`, `README.md`)
  - `.github/workflows/ci.yml`, `docker-compose.yml`, `.env.example`, `.gitignore`
  - `src/FE/aura-of-intimacy/nginx.conf`, `src/FE/aura-of-intimacy/Dockerfile`, `src/FE/aura-of-intimacy/.dockerignore` *(chỉ cấu hình container/proxy nếu cần trong smoke test)*
  - `docs/*.docx`, `README.md` *(đồng bộ tài liệu ở `[OPS-P2-04]`)*
  - Báo cáo bàn giao tại `src/BE/AgentReport/*.md`
- **CẤM đụng chạm**:
  - `src/FE/aura-of-intimacy/src/**`
  - `src/FE/aura-of-intimacy/e2e/**`, `src/FE/aura-of-intimacy/playwright.config.ts`
  - `src/FE/aura-of-intimacy/package.json`, `package-lock.json`, `tsconfig.json`, `vite.config.ts`
  - `../new ux ui/**`
- **Bảo toàn hợp đồng bắt buộc**:
  - Không phá vỡ bất kỳ DTO, route, HTTP status hoặc `ErrorCode` nào đang chạy xanh ở `370` Unit Tests, `125` Integration Tests và `11` Playwright E2E tests.
  - Nếu có thay đổi nhẹ về schema/config/CI, bắt buộc ghi rõ trong mục **Contract & Ops Handoff** của báo cáo.

---

## 2. Thứ Tự Công Việc Từ Trên Xuống Dưới

### ĐỢT 3 — P2 RELEASE GATE v1.0.1, CI/DOCKER SMOKE, CLEAN ARCHITECTURE & ĐỒNG BỘ TÀI LIỆU (Thực hiện Lượt 2)

#### [OPS-P2-01] [HIGH — RELEASE GATE] Kiểm chứng Live Docker Compose & Bổ sung CI Compose Smoke Test + Vulnerability Scan
- **File trọng tâm**:
  - `.github/workflows/ci.yml`
  - `docker-compose.yml`, `.env.example`, `src/BE/Dockerfile`, `src/FE/aura-of-intimacy/Dockerfile`, `src/FE/aura-of-intimacy/nginx.conf`
- **Mục tiêu**: Đóng trọn bộ kiểm thử vận hành thực tế `ADV-C2O1-01..08` và khóa cổng CI cho bản phát hành `v1.0.1`.
- **Yêu cầu cụ thể**:
  1. Trong `.github/workflows/ci.yml`:
     - Đồng bộ tag SQL Server trong job `backend-sql-integration` (dòng 43) từ `mcr.microsoft.com/mssql/server:2022-latest` sang đúng phiên bản đã pin ở `docker-compose.yml`: `mcr.microsoft.com/mssql/server:2022-CU23-ubuntu-22.04`.
     - Bổ sung bước quét lỗ hổng NuGet trong `backend-unit-and-build`: `dotnet list src/BE/DatingWeb.sln package --vulnerable --include-transitive` (ghi log rõ ràng; nếu có CVE mức Critical/High thì báo cáo rõ trong report).
     - Bổ sung job **`docker-compose-smoke`** chạy trên `ubuntu-latest` (nơi có sẵn Docker Engine & Compose v2):
       1. Sinh file `.env` tạm với giá trị mạnh dành riêng cho CI (không chứa secret thật, không lưu artifact).
       2. Chạy `docker compose config -q` kiểm tra cú pháp Compose.
       3. Chạy `docker compose up -d --build` và chờ toàn bộ stack healthy (`sqlserver` -> `migrator` exit 0 -> `db-init` exit 0 -> `api` healthy -> `web` healthy).
       4. Xác minh tự động bằng `curl` & `docker exec`:
          - Container `api` và `web` chạy **non-root** (`id -u` != `0`, `web` lắng nghe port `8080`).
          - `GET http://127.0.0.1:8080/` trả `200` kèm đủ HTTP Security Headers (`X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy`, `Permissions-Policy`, `Content-Security-Policy`).
          - `GET http://127.0.0.1:8080/api/health` và `/api/health/ready` trả `200` kèm header `X-Correlation-Id`.
          - `GET http://127.0.0.1:8080/swagger/index.html` trả `404` (Swagger tắt hoàn toàn ở Production).
          - `POST http://127.0.0.1:8080/api/auth/login` (body > 2 MB) bị Nginx chặn `413` trong khi route `POST /api/files` chấp nhận giới hạn upload cấu hình.
          - Login `datingweb_app` trên SQL Server **không** có quyền DDL (`CREATE TABLE` bị từ chối) và **chỉ** có quyền DML trên schema `app`.
          - Khởi động lại `docker compose restart api` và kiểm tra persistent volumes + `/api/health/ready` vẫn `200`.
       5. Luôn dọn sạch bằng `if: always()` -> `docker compose down -v`.
  2. **Kiểm chứng cục bộ**: Nếu máy local có Docker CLI, chạy trực tiếp các bước trên và dán output thật vào report. Nếu máy local **không có Docker CLI**, ghi trung thực `BLOCKED (local Docker CLI unavailable — verified via CI workflow & static audit)` và không giả lập kết quả.
- **DoD**: `ci.yml` hợp lệ YAML, đủ 5 job (hoặc tích hợp sạch trong `docker-build-check` + `docker-compose-smoke`), không hardcode secret thật, mọi check đều có `if: always()` cleanup.

#### [OPS-P2-02] [MEDIUM — SECURITY/OPS] Nâng cấp SMTP (`SmtpEmailSender`) & Xóa rò rỉ PII email trong log lỗi
- **File trọng tâm**:
  - `src/BE/src/DatingWeb.Infrastructure/Auth/SmtpEmailSender.cs`
  - `src/BE/src/DatingWeb.Infrastructure/Auth/EmailVerificationOptions.cs`
  - `src/BE/src/DatingWeb.Infrastructure/DatingWeb.Infrastructure.csproj`
  - `src/BE/tests/DatingWeb.UnitTests/` (unit test cho masking PII & timeout/config)
- **Mục tiêu**: Đóng dứt điểm lưu ý P3 từ `C3-BE-01` (rò rỉ `{RecipientEmail}` khi SMTP gửi lỗi) và sẵn sàng kết nối SMTP thực tế (STARTTLS 587 & implicit TLS 465).
- **Yêu cầu cụ thể**:
  1. Xóa log nguyên văn `{RecipientEmail}` trong `SmtpEmailSender.cs` (dòng ~111); thay bằng hàm mask an toàn (ví dụ `u***@domain.com` hoặc chỉ log domain) để tuân thủ tuyệt đối chuẩn bảo mật log không PII.
  2. Đánh giá & nâng cấp (khuyến nghị) từ `System.Net.Mail.SmtpClient` (obsolete trong .NET 8, không hỗ trợ implicit SSL port `465`) sang `MailKit` (`MailKit` NuGet tương thích .NET 8) với hỗ trợ `CancellationToken` thật và timeout cấu hình qua `EmailVerificationOptions.SmtpTimeoutSeconds` (mặc định `15s`). *(Nếu giữ `SmtpClient` vì ràng buộc offline restore, phải giải thích rõ lý do và vẫn xử lý trọn vẹn mask PII + timeout + unit test.)*
  3. Viết mục **Staging SMTP Smoke Runbook** ngắn gọn (hướng dẫn test gửi OTP Đăng ký & Quên mật khẩu trên môi trường staging thật). Nếu không có tài khoản SMTP staging cục bộ, đánh dấu bước smoke live là `BLOCKED (requires staging SMTP credentials)` trong report.
- **DoD**: `SmtpEmailSender` không bao giờ ghi raw email/password/OTP ra log; Unit Tests cho email masking & SMTP error handling PASS 100%; Release build `0W/0E`.

#### [OPS-P2-03] [MEDIUM — ARCHITECTURE & DB] Dọn EF/SQL Schema Drift & Hoàn thiện Clean Architecture
- **File trọng tâm**:
  - `src/BE/src/DatingWeb.Application/DatingWeb.Application.csproj:9`
  - `src/BE/src/DatingWeb.Infrastructure/Manager/ManagerContentService.cs:20-21`
  - `src/BE/src/DatingWeb.Api/Services/ReadinessHealthService.cs:5-8, 72-135`
  - `src/BE/src/DatingWeb.Api/Controllers/AuthController.cs:14`
  - `src/BE/src/DatingWeb.Infrastructure/Persistence/Configurations/SchemaEntityConfigurations.cs`
  - `src/BE/src/DatingWeb.Infrastructure/DependencyInjection.cs`
- **Yêu cầu cụ thể**:
  1. **`DatingWeb.Application.csproj`**: Gỡ `<FrameworkReference Include="Microsoft.AspNetCore.App" />`, thay bằng gói nhẹ `Microsoft.Extensions.DependencyInjection.Abstractions` (và chỉ các abstraction tối thiểu thực sự cần) để tầng `Application` không kéo toàn bộ ASP.NET Core runtime.
  2. **`ManagerContentService.cs`**: Chuyển constructor từ nhận concrete `ReportService` & `SupportTicketService` sang inject `IReportService` & `ISupportTicketService` (cập nhật DI và unit tests tương ứng nếu cần).
  3. **`ReadinessHealthService.cs`**: Tách phần probe database (`DatingWebDbContext` / `SqlConnection`) xuống một interface `IDatabaseReadinessProbe` ở `Application` + implementation tại `Infrastructure` để tầng `Api` không import trực tiếp `Microsoft.Data.SqlClient` và `DatingWebDbContext`.
  4. **`AuthController.cs`**: Kế thừa `ApiControllerBase` (thay vì `ControllerBase`) để dùng chung `ToActionResult(...)` và bỏ code mapping HTTP status trùng lặp.
  5. **Đối chiếu EF/SQL Drift**: Rà soát toàn bộ index & FK giữa `SchemaEntityConfigurations.cs` và SQL scripts (`DB_DATINGWEB_V1.sql` + Migrations 01–12). Đồng bộ Fluent API cho khớp 100% với schema SQL Server thực tế (KHÔNG tạo migration thừa nếu DB thực đã đủ index; chỉ sửa Fluent API metadata cho nhất quán).
- **DoD**: Toàn bộ 5 mục Clean Architecture + EF metadata sync sạch sẽ; `dotnet build -c Release` đạt `0W/0E`; toàn bộ Unit + SQL Integration tests hiện có PASS 100%.

#### [OPS-P2-04] [MEDIUM — DOCS] Đồng bộ Bộ Tài Liệu SRS, Traceability, README & 2 File `.docx` Tiến Độ
- **File trọng tâm**:
  - `src/BE/docs/traceability-matrix-v1.md`
  - `src/BE/docs/mvp-scope-v1.md`
  - `src/BE/docs/non-functional-requirements-v1.md`
  - `src/BE/README.md`
  - `README.md` (root — chỉ cập nhật mục số lượng migration/test/port Docker nếu đã thay đổi ở v1.0.1)
  - `src/BE/docs/requirement/DatingWeb_Requirement_Document_V1.docx`
  - `docs/DatingWeb_Overall_Progress_Report_FE_BE.docx`
  - `docs/DatingWeb_Execution_Playbook_v1_BE_FE.docx`
- **Yêu cầu cụ thể**:
  1. Cập nhật số liệu thực tế bản **v1.0.1** đồng nhất trên toàn bộ tài liệu:
     - `15` SQL scripts (gồm Migration 12 `2027-01-01-12-refresh-token-hash-index-and-report-guard.sql` với `UX_RefreshTokens_TokenHash` & `UX_Reports_OpenTargetPerReporter`).
     - Bảo mật & vận hành mới: `CoupleInvitations` rate limit (`10 req / 3600s`), purpose-level RBAC trên `POST /api/files`, BOLA guard `Report.User`, `PasswordMaxLength = 128`, 5 mã `*_CONCURRENCY_CONFLICT` tách riêng theo aggregate, Kestrel `2 MiB` + `/api/files` động, Nginx non-root `8080` + CSP, SQL login quyền tối thiểu `datingweb_app`.
     - Số liệu test thực tế mới nhất (`370+` Unit Tests, `125+` SQL Integration Tests, `11+` Isolated Playwright E2E).
     - Nhánh & commit đã merge trên `main`: `fix/hotfix-v1.0.1-be-ops` (`83ac564`) và `fix/hotfix-v1.0.1-fe` (`7efb043`).
  2. Dọn mọi mâu thuẫn nhỏ giữa `DatingWeb_Overall_Progress_Report_FE_BE.docx` và `DatingWeb_Execution_Playbook_v1_BE_FE.docx` (ví dụ trạng thái Chặng 1–3, danh sách hotfix đã đóng, lộ trình Release Gate v1.0.1 -> Phase 4 / v2.0).
  3. Kiểm tra mở lại file `.docx` bằng script Python (`python-docx`) để bảo đảm file không lỗi XML/formatting, không còn tệp khóa tạm `~$*.docx`.
- **DoD**: Tài liệu khớp 100% thực trạng `main` bản `v1.0.1`, không còn số liệu lỗi thời từ thời điểm trước Hotfix.

---

### ĐỢT 4 — PHASE 4 / v2.0 (CHỈ KÍCH HOẠT SAU KHI ĐỢT 3 ĐẠT & RELEASE v1.0.1)

- **[C4-BE-01] Phase 4 Monetization & Horizontal Scale**:
  1. **Monetization**: Contracts, Domain/Infrastructure Services, Controllers & SQL Migration 13 cho `Plans`, `UserSubscriptions`, Quota Free/Premium (giới hạn dung lượng ảnh/kỷ niệm/mục tiêu theo gói), Cổng thanh toán (PayOS / VNPay / MoMo / Stripe) + Webhook verify chữ ký HMAC + Idempotency.
  2. **Horizontal Scale**: Triển khai Cloud Storage `IFileContentStore` (AWS S3 / Cloudflare R2 / Azure Blob), SignalR Redis Backplane, Distributed Cache (`IDistributedCache` / Redis) & Distributed Rate Limiting.
  3. **Observability & Lifecycle**: Tích hợp OpenTelemetry/Sentry, Reminder Scheduler đọc `NotificationSettings` & tạo/seed `CoupleMilestones`, Background Cleanup Job (expired refresh tokens, expired pending registrations, old idempotency records, orphan uploaded files) và kịch bản backup/restore tự động cho SQL Server + Uploads + DataProtectionKeys.

---

## 3. Lệnh Kiểm Chứng Bắt Buộc (Agent BE Tự Chạy Trước Khi Nộp Report)

```powershell
# 1. Build Release + Unit Tests + SQL Integration Tests
Push-Location src/BE
$env:TEST_SQL_CONNECTION_STRING = "Server=localhost;Database=master;Trusted_Connection=True;TrustServerCertificate=True;"
dotnet build DatingWeb.sln --configuration Release --nologo
dotnet test tests/DatingWeb.UnitTests/DatingWeb.UnitTests.csproj --configuration Release --no-build --verbosity minimal
dotnet test tests/DatingWeb.IntegrationTests/DatingWeb.IntegrationTests.csproj --configuration Release --no-build --verbosity minimal
dotnet list DatingWeb.sln package --vulnerable --include-transitive
Pop-Location

# 2. (Nếu máy có Docker CLI) Kiểm chứng Docker Compose thực tế
# docker compose --env-file .env.example config -q
```

---

## 4. Quy Chuẩn Tạo Report `.md` Bắt Buộc

Sau khi hoàn tất **ĐỢT 3**, Agent BE **BẮT BUỘC** tạo báo cáo tại:
- `src/BE/AgentReport/RELEASE-GATE-v1.0.1-be-ops.md`

*(Khi sang Đợt 4 sau này: `src/BE/AgentReport/C4-BE-01-monetization-scale-be.md`)*

### Mẫu cấu trúc bắt buộc của file Report `.md`
```markdown
# [RELEASE-GATE-v1.0.1] Báo Cáo Bàn Giao — AGENT BE / DEVOPS

- Ngày/giờ (UTC+07:00): YYYY-MM-DD HH:mm
- Baseline commit (`HEAD`): 7efb043
- Trạng thái: READY FOR REVIEW
- Commit / Push: KHÔNG thực hiện (giữ nguyên working tree để Reviewer kiểm tra)

## 1. Bảng Trạng Thái Từng Đầu Việc
| Mã Task | Mức độ | File & Dòng đã sửa | Trạng thái (DONE / BLOCKED) | Tóm tắt nguyên nhân & cách sửa |
|---|---|---|---|---|

## 2. Contract & Ops Handoff (Ảnh hưởng CI / Docker / Docs / FE nếu có)
- Thay đổi CI / Docker / Env: ...
- Thay đổi API / DI / Architecture: ...
- Tài liệu & `.docx` đã đồng bộ: ...

## 3. Kết Quả Build, Test & Vulnerability Scan Thực Tế (Copy nguyên số liệu thật)
- `dotnet build DatingWeb.sln -c Release`: ... Warning(s), ... Error(s)
- `DatingWeb.UnitTests`: X / X Passed (+N test mới)
- `DatingWeb.IntegrationTests`: Y / Y Passed (+M test mới)
- `dotnet list DatingWeb.sln package --vulnerable --include-transitive`: ...
- Docker Compose live smoke test: PASS hoặc BLOCKED (nêu rõ lý do)

## 4. Rủi Ro Còn Tồn / Mục BLOCKED (ghi trung thực)
...
```

---

## 5. Prompt Copy-Paste Giao Việc Cho Agent BE / DevOps

### Prompt Lượt 2 (ĐỢT 3 — Release Gate v1.0.1 & Sync Tài Liệu)
```text
BẠN LÀ AGENT BACKEND / DEVOPS CHO DỰ ÁN DATINGWEB.
Baseline hiện tại là nhánh main @ 7efb043 (Hotfix v1.0.1 BE/Ops & FE đã merge đầy đủ).
Đọc toàn bộ file: docs/next-phase-action-plan/BE_Action_Plan_Release_Gate_v1.0.1_and_Phase4.md.

PHẠM VI LƯỢT NÀY: Chỉ thực hiện ĐỢT 3 ([OPS-P2-01], [OPS-P2-02], [OPS-P2-03], [OPS-P2-04]) đúng theo thứ tự từ trên xuống dưới. CHƯA làm ĐỢT 4 (C4-BE-01 Monetization / S3 / Redis).

QUY TẮC BẮT BUỘC:
1. Tuân thủ tuyệt đối ranh giới file ở Mục 1 (KHÔNG sửa src/FE/aura-of-intimacy/src/**, e2e/**, package.json, tsconfig.json).
2. Không làm vỡ bất kỳ hợp đồng API / ErrorCode / Migration nào đang hoạt động (370 UnitTests, 125 IntegrationTests, 11 E2E).
3. Nếu máy local không có Docker CLI hoặc không có tài khoản SMTP staging, ghi trung thực trạng thái BLOCKED kèm CI/runbook kiểm chứng — tuyệt đối không giả lập kết quả hoặc hardcode secret thật.
4. Tự chạy đầy đủ lệnh kiểm chứng ở Mục 3: Release build (0W/0E), toàn bộ UnitTests & SQL IntegrationTests PASS 100%, và dotnet list package --vulnerable.
5. Tạo báo cáo đầy đủ theo đúng mẫu Mục 4 tại: src/BE/AgentReport/RELEASE-GATE-v1.0.1-be-ops.md ở trạng thái READY FOR REVIEW để gửi Reviewer kiểm tra. TUYỆT ĐỐI KHÔNG tự git commit / git push.
```
