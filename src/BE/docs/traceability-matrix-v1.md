# DatingWeb Traceability Matrix V1

> **THỨ TỰ ƯU TIÊN TÀI LIỆU (DOCUMENTATION PRECEDENCE RULE - G00 BASELINE):**
> 1. `docs/implementation/approved-decisions-phase12.md` (Các quyết định kiến trúc và nghiệp vụ đã duyệt D01–D11).
> 2. `docs/implementation/delivery-contract-phase12.md` (Hợp đồng chuyển giao chi tiết Phase 1/2, wire contracts hiện hữu, planned changes, ma trận phân quyền và DTOs).
> 3. Mã nguồn implementation thực tế trong `src/BE` (Controllers, DTOs, Services, EntityConfigurations).
> 4. `docs/api-contract-v1.md`, `docs/backend-business-rules-v1.md`, `docs/acceptance-criteria-v1.md`: Tài liệu đặc tả nền tảng. Khi có bất kỳ điểm khác biệt nào với `delivery-contract-phase12.md`, tài liệu `delivery-contract-phase12.md` giữ vai trò căn cứ pháp lý cao nhất để nghiệm thu và kiểm thử.

> **Cập nhật Baseline v1.0.1 — Release Gate Complete (02/01/2027 — baseline `main @ c4f4f9d` + `OPS-P2-01..04` & `FE-P2-01..03`):** Toàn bộ Phase 1, Phase 2, Phase 3, Phase 5 Go-Live Hardening, **Hotfix v1.0.1** (`fix/hotfix-v1.0.1-be-ops @ 83ac564` + `fix/hotfix-v1.0.1-fe @ 7efb043`) và toàn bộ **Release Gate v1.0.1 (`OPS-P2-01..04` & `FE-P2-01..03`)** (15 SQL scripts / Migration 12 `UX_RefreshTokens_TokenHash` & `UX_Reports_OpenTargetPerReporter`, `0` EF/SQL schema drifts trên `44/44` tables / `74/74` indexes / `18/18` CHECKs / `76/76` FKs, rate limit `CoupleInvitations` `10 req / 3600s`, purpose-level RBAC `POST /api/files`, BOLA guard `Report.User`, `PasswordMaxLength = 128`, 5 mã `*_CONCURRENCY_CONFLICT` mới, Kestrel `2 MiB` + `/api/files` động, Nginx non-root `8080` + CSP + `location = /swagger` & `location ^~ /swagger/` `404` Prod, SQL login `datingweb_app`, `MailKit 5.2.1` + `SmtpTimeoutSeconds = 15` clamped `1..120` + che PII/secret xuyên suốt `SmtpEmailSender`/`AuthService`, Clean Architecture decoupling, CI 5 jobs gồm `docker-compose-smoke` + `npm run test:unit` + blocking prod/migrator CVE gate, FE lazy `vendor-signalr` `63.82 kB` / Landing JS **`383.36 kB`**, `3` local SVGs / `0` Google CDN, `0` npm vulnerabilities với `vite@6.4.6`) đã hoàn thành và kiểm chứng độc lập với **588 / 588 tests PASS**: **`0W/0E` Release Build, `415/415` BE UnitTests, `125/125` SQL IntegrationTests, `31/31` FE Vitest UnitTests (6 files), `17/17` Isolated Playwright E2E (7 specs, `0` skipped, `0` orphan DBs)**, **`0` Critical/High prod NuGet CVEs**, và **`0` npm vulns** (`local Docker CLI` & `staging SMTP` live smoke ghi nhận `BLOCKED` trung thực).
>
> **Cập nhật Baseline Phase 3 (06/12/2026):** Toàn bộ Phase 1, Phase 2 và Phase 3 (User Reports/Support Tickets UC-16, Manager Operations Console UC-17, Admin Governance Console UC-18, Migration 09–10) đã được triển khai đầy đủ Backend + Frontend và kiểm chứng tự động (`206/206 UnitTests PASS`, `83/83 SQL IntegrationTests PASS`, FE `tsc` & `vite build` 0 errors).

Created date: 2026-07-12
Last updated: 2027-01-02
Owner: Tom / Codex / Antigravity
Status: v1.0.1 Release Gate Complete (`main @ c4f4f9d` + `OPS-P2-01..04` & `FE-P2-01..03` -> 588/588 PASS)

---

## 1. Mục đích (Purpose)

Ma trận truy vết này liên kết các yêu cầu sản phẩm với Use Case (cả 2 hệ thống mã Word và Markdown), Endpoints API, Bảng dữ liệu cơ sở dữ liệu, Quy tắc nghiệp vụ, Tiêu chí nghiệm thu (Acceptance Criteria), và 26 kịch bản kiểm thử tích hợp (QA-01 đến QA-26).

---

## 2. Quy ước Trạng thái Triển khai và Kiểm chứng (Status Legend)

| Chiều đánh giá | Trạng thái | Ý nghĩa |
|---|---|---|
| **Triển khai Backend/Frontend (Code)** | **Code Exists** (Đã có code) | Đã có Controller, Service, DTO, DbContext mapping và giao diện React tương ứng trong mã nguồn. |
| | **Planned** (Đã chốt thiết kế) | Thuộc phạm vi Phase 4 / v2.0 (Monetization/Subscription, Cloud Storage S3/R2, Redis Backplane, OpenTelemetry/Sentry, Reminder Scheduler, UI/UX v2). |
| | **Deferred** (Giữ Phase sau) | Chủ động giữ lại cho Phase 4 / v2.0 ngoài phạm vi v1.0.1. |
| **Kiểm chứng (Verification)** | **SQL-Verified (PASS)** | Đã có UnitTest + IntegrationTest chạy thật trên SQL Server (**`415/415` BE UnitTests** + **`125/125` SQL IntegrationTests PASS**, `0W/0E` Release build, `0` Critical/High CVEs trên 6 project production/migrator). |
| | **FE Build, Unit & E2E PASS** | Frontend biên dịch TypeScript (`"strict": true`, `tsc --noEmit` 0E), `vite v6.4.6` build 0E (max chunk `vendor-react` `193.81 kB`, initial Landing JS `383.36 kB` nhờ lazy `vendor-signalr` `63.82 kB`, `0` npm vulns), **`31/31` Vitest UnitTests** (`6` files) và **`17/17` Isolated Playwright E2E** (`7` specs, `0` skipped, `0` orphan DBs) — `FE-P2-01..03` DONE. |
| | **Not Run / Pending / Blocked** | Chưa triển khai (Phase 4 / v2.0), hoặc `BLOCKED` môi trường cục bộ (local Docker CLI unavailable -> CI `docker-compose-smoke`; staging SMTP credentials unavailable -> Staging Runbook). |

---

## 3. Bảng Đối chiếu Mã Use Case: Word (.docx) ↔ Markdown (.md)

| Word UC (Tài liệu Word) | Markdown UC (Tài liệu Markdown) | Tên Use Case | Nhóm chức năng |
|---|---|---|---|
| **UC-01** | **UC-01** | Đăng ký tài khoản & OTP xác thực | Auth |
| **UC-02** | **UC-02**<br>**UC-03**<br>**UC-04** | Đăng nhập<br>Refresh Token rotation<br>Đăng xuất hiện tại / toàn bộ | Auth |
| **UC-03** | **UC-05**<br>**UC-06** | Xem và cập nhật hồ sơ cá nhân<br>Tái tạo mã định danh Aura ID | Profile |
| **UC-04** | **UC-07** | Gửi lời mời kết đôi bằng Aura ID | Couple Invitation |
| **UC-05** | **UC-08** | Phản hồi lời mời kết đôi (Chấp nhận, Từ chối, Hủy) | Couple Invitation |
| **UC-06** | **UC-09** | Yêu cầu hủy kết đôi, Đồng thuận/Kháng nghị Admin, Rút đơn, Xem lịch sử | Couple Lifecycle & History |
| *(Mục 15.2 Word)* | **UC-10** | Xem Dashboard tổng hợp (Active couple, ngày bên nhau, counts, milestones) | Dashboard |
| **UC-07** | **UC-11** | Quản lý Kỷ niệm (Memory Map) & Tệp tin đính kèm | Memories & Files |
| **UC-08** | **UC-12** | Vòng quay món ăn (Food Roulette) & Lịch sử quay | Food Roulette |
| **UC-09** | **UC-13** | Lập kế hoạch hẹn hò (Date Plan), Hoạt động, Checklist & Nhật ký | Date Planner |
| **UC-10** | **UC-14** | Heo đất tiết kiệm (Piggy Bank Goals & Ledger Transactions) | Piggy Bank |
| *(Mục 15.4.1 Word)*| **UC-15** | Quản lý thông báo trong ứng dụng & Cài đặt thông báo | Notifications |
| **UC-11** | **UC-16** | Người dùng tạo Ticket hỗ trợ hoặc Báo cáo vi phạm (Phase 3) | Support & Report (Phase 3) |
| **UC-12** | **UC-17** | Manager xử lý Queue báo cáo và hỗ trợ (Phase 3) | Staff Support (Phase 3) |
| **UC-13** | **UC-18** | Quản trị Người dùng, Cấu hình và Nhật ký Audit (Phase 3) | Admin Management (Phase 3) |

---

## 4. Ma trận Yêu cầu Sản phẩm Phase 1, Phase 2 & Phase 3

| Req ID | Mô tả yêu cầu sản phẩm | Word UC | Markdown UC | Nhóm API | Bảng CSDL chính | Acceptance Criteria (AC) | Trạng thái Code | Kiểm chứng |
|---|---|---|---|---|---|---|---|---|
| **REQ-AUTH-01** | Đăng ký tài khoản, gửi OTP email, verify tạo tài khoản | UC-01 | UC-01 | Auth | Users, UserProfiles, UserRoles, NotificationSettings, PendingRegistrations | AC-AUTH-01, AC-AUTH-02, AC-AUTH-10, AC-AUTH-11 | Code Exists | SQL-Verified (PASS) |
| **REQ-AUTH-02** | Đăng nhập bằng email/username + password (`PasswordMaxLength = 128` chặn DoS PBKDF2) | UC-02 | UC-02 | Auth | Users, RefreshTokens | AC-AUTH-03, AC-AUTH-03A, AC-AUTH-04, AC-AUTH-05 | Code Exists | SQL-Verified (PASS) |
| **REQ-AUTH-03** | Refresh token rotation (`UX_RefreshTokens_TokenHash`), phát hiện reuse token -> rotate `SecurityStamp` + `SessionRevoked` | UC-02 | UC-03 | Auth | RefreshTokens, Users | AC-AUTH-06, AC-AUTH-07 | Code Exists | SQL-Verified (PASS) |
| **REQ-AUTH-04** | Đăng xuất phiên hiện tại và đăng xuất toàn bộ thiết bị | UC-02 | UC-04 | Auth | RefreshTokens | AC-AUTH-08, AC-AUTH-09 | Code Exists | SQL-Verified (PASS) |
| **REQ-AUTH-05** | Quên mật khẩu (OTP anti-enumeration), đặt lại & đổi mật khẩu 3 vai trò + SignalR `SessionRevoked` (Phase 5 / Migration 11) | UC-02 | UC-02..04 | Auth | PasswordResetTokens, Users, RefreshTokens | C1-BE-01 / QA26 | Code Exists | SQL-Verified (PASS) |
| **REQ-PROFILE-01** | Xem và cập nhật thông tin cá nhân (Profile, Avatar không cần couple) | UC-03 | UC-05 | Profile | UserProfiles, Files | AC-PROFILE-01, AC-FILE-05 | Code Exists | SQL-Verified (PASS) |
| **REQ-PROFILE-02** | Aura ID duy nhất, tra cứu partner, đổi Aura ID an toàn | UC-03 | UC-01, UC-06 | Profile | UserProfiles, CoupleInvitations | AC-PROFILE-01, AC-PROFILE-02, AC-PROFILE-03, AC-PROFILE-04, AC-PROFILE-05 | Code Exists | SQL-Verified (PASS) |
| **REQ-INV-01** | Gửi lời mời kết đôi bằng Aura ID, chặn tự mời (409), trùng lặp & rate limit `10 req / 3600s` (`429`) | UC-04 | UC-07 | Invitation | CoupleInvitations, Notifications | AC-INV-01..04, v1.0.1 Rate Limit | Code Exists | SQL-Verified (PASS) |
| **REQ-INV-02** | Chấp nhận lời mời kết đôi an toàn concurrency, tạo Couple | UC-05 | UC-08 | Invitation | CoupleInvitations, Couples, CoupleMembers, CoupleSettings | AC-INV-05, AC-INV-06, AC-INV-07, AC-INV-08 | Code Exists | SQL-Verified (PASS) |
| **REQ-INV-03** | Từ chối hoặc hủy lời mời kết đôi | UC-05 | UC-08 | Invitation | CoupleInvitations | AC-INV-09, AC-INV-10 | Code Exists | SQL-Verified (PASS) |
| **REQ-COUPLE-01** | Hủy kết đôi có đồng thuận (Partner approval) hoặc Admin/Manager review | UC-06 | UC-09 | Couple | Couples, CoupleMembers, CoupleDisconnectionRequests, AuditLogs, Notifications | AC-COUPLE-01 đến AC-COUPLE-08 | Code Exists | SQL-Verified (PASS) |
| **REQ-COUPLE-02** | Rút đơn hủy kết đôi (Withdraw) ở các trạng thái unresolved | UC-06 | UC-09 | Couple | CoupleDisconnectionRequests, AuditLogs | AC-COUPLE-09 (D01) | Code Exists | SQL-Verified (PASS) |
| **REQ-COUPLE-03** | Tự động hết hạn request (7 ngày) và Cooldown 7 ngày sau AdminReject | UC-06 | UC-09 | Couple | CoupleDisconnectionRequests, AuditLogs | AC-COUPLE-10, AC-COUPLE-11 (D01) | Code Exists | SQL-Verified (PASS) |
| **REQ-COUPLE-04** | Xem lịch sử couple cũ, chi tiết và request history của former member | UC-06 | UC-09 | Couple | Couples, CoupleMembers, CoupleDisconnectionRequests | AC-COUPLE-12 (D01/D02) | Code Exists | SQL-Verified (PASS) |
| **REQ-DASH-01** | Dashboard tổng hợp (`CanUseUserApp`): hasActiveCouple=false khi chưa ghép đôi; count và milestones 90 ngày | Mục 15.2 | UC-10 | Dashboard | Couples, CoupleMembers, Memories, DatePlans, FoodItems, PiggyBankGoals, CoupleMilestones | AC-DASH-01 đến AC-DASH-04 (D08) | Code Exists | SQL-Verified (PASS) |
| **REQ-MEM-01** | Quản lý Kỷ niệm: CRUD, Favorite, Visibility (Private/CoupleOnly), Read-only, Coordinates, `MEMORY_CONCURRENCY_CONFLICT` | UC-07 | UC-11 | Memory | Memories, MemoryImages, Files | AC-MEM-01 đến AC-MEM-07 (D03) | Code Exists | SQL-Verified (PASS) |
| **REQ-FILE-01** | Upload file an toàn (purpose-level RBAC `403`, streaming temp validation, Kestrel `2 MiB` + `/api/files` động), stream nội dung & staff evidence scoping, `FILE_CONCURRENCY_CONFLICT` | UC-07 / UC-11 | UC-11 / UC-16 | Files | Files, Reports, SupportTickets | AC-FILE-01 đến AC-FILE-05 (D03, R2-01, R2-02, Phase 3, v1.0.1) | Code Exists | SQL-Verified (PASS) |
| **REQ-FOOD-01** | Quản lý danh mục và món ăn (tên tối đa 150 ký tự), chặn trùng tên món, `FOOD_ITEM_CONCURRENCY_CONFLICT` | UC-08 | UC-12 | Food | FoodCategories, FoodItems | AC-FOOD-01, AC-FOOD-02 (D04, R2-06) | Code Exists | SQL-Verified (PASS) |
| **REQ-FOOD-02** | Quay món ngẫu nhiên đều, snapshot tên món (150 ký tự), Idempotency replay | UC-08 | UC-12 | Food | FoodItems, FoodRouletteSpins, IdempotencyRecords | AC-FOOD-03 đến AC-FOOD-06 (D04/D07, R2-06) | Code Exists | SQL-Verified (PASS) |
| **REQ-DATE-01** | Quản lý Date Plan: vòng đời hợp lệ (Cancelled -> Archived), ngân sách, checklist freeze, `IAppSettingReader`, `DATE_PLAN_CONCURRENCY_CONFLICT` | UC-09 | UC-13 | Date Plan | DatePlans, DatePlanActivities, DatePlanChecklistItems | AC-DATE-01 đến AC-DATE-07, AC-DATE-09 (D05, R2-03, R2-04, R2-10) | Code Exists | SQL-Verified (PASS) |
| **REQ-DATE-02** | Diary Notes sau khi Done: Private (404 cho partner), CoupleOnly (author-only 403) | UC-09 | UC-13 | Date Plan | DatePlanDiaryNotes | AC-DATE-05, AC-DATE-08 (D05, R2-05, R2-10) | Code Exists | SQL-Verified (PASS) |
| **REQ-PIGGY-01** | Quản lý mục tiêu Heo đất: CRUD, RowVersion concurrency, archive, currency lock, `IAppSettingReader` | UC-10 | UC-14 | Piggy Bank | PiggyBankGoals | AC-PIGGY-01, AC-PIGGY-05, AC-PIGGY-06, AC-PIGGY-09, AC-PIGGY-10, AC-PIGGY-11 (D06, R2-07) | Code Exists | SQL-Verified (PASS) |
| **REQ-PIGGY-02** | Sổ giao dịch (Ledger) chỉ thêm, Adjustment có direction/lý do, Idempotency | UC-10 | UC-14 | Piggy Bank | PiggyBankGoals, PiggyBankTransactions, IdempotencyRecords | AC-PIGGY-02 đến AC-PIGGY-04, AC-PIGGY-07, AC-PIGGY-08 (D06/D07) | Code Exists | SQL-Verified (PASS) |
| **REQ-NOTI-01** | Thông báo trong DB theo ma trận sự kiện, deduplication `(EventId, UserId)`, mark-read + SignalR realtime | Mục 15.4.1 | UC-15 | Notification | Notifications, NotificationSettings | AC-NOTI-01 đến AC-NOTI-05 (D09) | Code Exists | SQL-Verified (PASS) |
| **REQ-SUP-01** | Người dùng gửi Báo cáo vi phạm (`Reports` + BOLA guard `Report.User` + `UX_Reports_OpenTargetPerReporter` Migration 12), Ticket hỗ trợ (`SupportTickets`) và trao đổi tin nhắn 2 chiều (Phase 3) | UC-11 | UC-16 | Reports & Support | Reports, SupportTickets, SupportTicketMessages, Files | Phase 3 UC-16, v1.0.1 | Code Exists | SQL-Verified (PASS) |
| **REQ-MGR-01** | Manager vận hành Queue Báo cáo (`assign`/`notes`/`status`/`moderate-target`), Support Tickets (`assign`/`messages`/`PATCH`), KPI Dashboard & Content Templates (`food-categories`, `milestones`) (Phase 3) | UC-12 | UC-17 | Manager | Reports, ReportNotes, SupportTickets, SupportTicketMessages, FoodCategories, MilestoneTemplates, AuditLogs | Phase 3 UC-17 | Code Exists | SQL-Verified (PASS) |
| **REQ-OPS-01** | Admin quản trị Overview, Users (`lock`/`unlock`/`delete`/`force-logout`/`force-regenerate-aura-id`, set-diff `roles` + `AdminGovernance` lock, self/last-admin protection), Couple Disconnection Requests, RBAC Roles/Permissions, `Int32`-validated AppSettings, AuditLogs + CSV/JSON Export, Security Hardening & Observability (Phase 3 + Phase 5 + v1.0.1) | UC-13 | UC-18 | Admin / Ops | Users, Roles, UserRoles, Permissions, RolePermissions, RefreshTokens, Couples, CoupleDisconnectionRequests, AppSettings, AuditLogs | AC-OPS-01..04, QA26..29, v1.0.1 | Code Exists | SQL-Verified (PASS) |

---

## 5. Ma trận Chi tiết Toàn bộ API Phase 1, Phase 2 & Phase 3 (API To Requirement Matrix)

### 5A. API Phase 1 & Phase 2 (Core Auth, Profile, Couple & Shared Features)

| Endpoint API | Phương thức | Yêu cầu liên quan | Markdown UC | Word UC | Trạng thái Code | Kiểm chứng thực tế |
|---|---|---|---|---|---|---|
| `/api/auth/register` | POST | REQ-AUTH-01 | UC-01 | UC-01 | **Code Exists** | SQL-Verified (PASS) |
| `/api/auth/verify-email` | POST | REQ-AUTH-01 | UC-01 | UC-01 | **Code Exists** | SQL-Verified (PASS) |
| `/api/auth/resend-email-verification` | POST | REQ-AUTH-01 | UC-01 | UC-01 | **Code Exists** | SQL-Verified (PASS) |
| `/api/auth/login` | POST | REQ-AUTH-02 | UC-02 | UC-02 | **Code Exists** | SQL-Verified (PASS) |
| `/api/auth/refresh` | POST | REQ-AUTH-03 | UC-03 | UC-02 | **Code Exists** | SQL-Verified (PASS) |
| `/api/auth/logout` | POST | REQ-AUTH-04 | UC-04 | UC-02 | **Code Exists** | SQL-Verified (PASS) |
| `/api/auth/logout-all` | POST | REQ-AUTH-04 | UC-04 | UC-02 | **Code Exists** | SQL-Verified (PASS) |
| `/api/auth/forgot-password`, `/reset-password`, `/change-password` | POST | REQ-AUTH-05 | UC-02..04 | UC-02 | **Code Exists** | SQL-Verified (PASS — QA26) |
| `/api/auth/me` | GET | REQ-AUTH-02 | UC-02 | UC-02 | **Code Exists** | SQL-Verified (PASS) |
| `/api/me` | GET | REQ-PROFILE-01 | UC-05 | UC-03 | **Code Exists** | SQL-Verified (PASS) |
| `/api/me/profile` | PUT | REQ-PROFILE-01 | UC-05 | UC-03 | **Code Exists** | SQL-Verified (PASS) |
| `/api/me/aura-id/regenerate` | POST | REQ-PROFILE-02 | UC-06 | UC-03 | **Code Exists** | SQL-Verified (PASS) |
| `/api/users/by-aura/{auraId}` | GET | REQ-PROFILE-02 | UC-06 | UC-03 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couple-invitations` | POST / GET | REQ-INV-01 | UC-07 | UC-04 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couple-invitations/{id}/accept` | POST | REQ-INV-02 | UC-08 | UC-05 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couple-invitations/{id}/reject` | POST | REQ-INV-03 | UC-08 | UC-05 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couple-invitations/{id}/cancel` | POST | REQ-INV-03 | UC-08 | UC-05 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/current` | GET | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/current/disconnection-request` | GET | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/current/disconnection-requests` | POST | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/current/disconnection-requests/{id}/respond` | POST | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/current/disconnection-requests/{id}/escalate` | POST | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/current/disconnection-requests/{id}/withdraw` | POST | REQ-COUPLE-02 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/history` | GET | REQ-COUPLE-04 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/{coupleId}` | GET | REQ-COUPLE-04 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/couples/{coupleId}/disconnection-requests` | GET | REQ-COUPLE-04 | UC-09 | UC-06 | **Code Exists** | SQL-Verified (PASS) |
| `/api/dashboard` | GET | REQ-DASH-01 | UC-10 | Mục 15.2 | **Code Exists** | SQL-Verified (PASS) |
| `/api/files` | POST | REQ-FILE-01 | UC-11 / UC-16 | UC-07 / UC-11 | **Code Exists** | SQL-Verified (PASS) |
| `/api/files/{id}/content` | GET | REQ-FILE-01 | UC-11 / UC-16 | UC-07 / UC-11 | **Code Exists** | SQL-Verified (PASS) |
| `/api/memories` & `/api/memories/{id}` & `/favorite` | GET/POST/PUT/DELETE | REQ-MEM-01 | UC-11 | UC-07 | **Code Exists** | SQL-Verified (PASS) |
| `/api/food-categories`, `/api/food-items`, `/api/food-roulette/spins` | GET/POST/PUT/DELETE | REQ-FOOD-01..02 | UC-12 | UC-08 | **Code Exists** | SQL-Verified (PASS) |
| `/api/date-plans` & activities / checklist-items / diary-notes / status | GET/POST/PUT/DELETE | REQ-DATE-01..02 | UC-13 | UC-09 | **Code Exists** | SQL-Verified (PASS) |
| `/api/piggy-bank/goals` & `/archive` & `/transactions` | GET/POST/PUT | REQ-PIGGY-01..02 | UC-14 | UC-10 | **Code Exists** | SQL-Verified (PASS) |
| `/api/notifications`, `/{id}/read`, `/read-all`, `/api/me/notification-settings` | GET/POST/PUT | REQ-NOTI-01 | UC-15 | Mục 15.4.1 | **Code Exists** | SQL-Verified (PASS) |
| `/api/health` & `/api/health/ready` | GET | REQ-OPS-01 | — | — | **Code Exists** | SQL-Verified (PASS — QA27) |

### 5B. API Phase 3 (User Reports & Support Tickets, Manager Operations, Admin Governance)

| Endpoint API | Phương thức | Yêu cầu liên quan | Markdown UC | Word UC | Trạng thái Code | Kiểm chứng thực tế |
|---|---|---|---|---|---|---|
| `/api/reports`, `/api/reports/my`, `/api/reports/my/{id}` | POST / GET | REQ-SUP-01 | UC-16 | UC-11 | **Code Exists** | SQL-Verified (PASS — QA-25) |
| `/api/support-tickets`, `/my`, `/my/{id}`, `/my/{id}/messages`, `/my/{id}/close` | POST / GET | REQ-SUP-01 | UC-16 | UC-11 | **Code Exists** | SQL-Verified (PASS — QA-25) |
| `/api/manager/dashboard` | GET | REQ-MGR-01 | UC-17 | UC-12 | **Code Exists** | SQL-Verified (PASS — QA-25) |
| `/api/manager/reports`, `/{id}`, `/{id}/assign`, `/{id}/notes`, `/{id}/status`, `/{id}/moderate-target` | GET / POST / PATCH | REQ-MGR-01 | UC-17 | UC-12 | **Code Exists** | SQL-Verified (PASS — QA-25) |
| `/api/manager/support-tickets`, `/{id}`, `/{id}/assign`, `/{id}/messages`, `/{id}` | GET / POST / PATCH | REQ-MGR-01 | UC-17 | UC-12 | **Code Exists** | SQL-Verified (PASS — QA-25) |
| `/api/manager/templates/food-categories`, `/{id}` & `/api/manager/templates/milestones`, `/{id}` | GET / POST / PUT | REQ-MGR-01 | UC-17 | UC-12 | **Code Exists** | SQL-Verified (PASS — QA-25) |
| `/api/admin/overview` | GET | REQ-OPS-01 | UC-18 | UC-13 | **Code Exists** | SQL-Verified (PASS — QA-26) |
| `/api/admin/users`, `/{id}`, `/{id}/lock`, `/{id}/unlock`, `/{id}/force-logout`, `/{id}` (`DELETE`), `/{id}/force-regenerate-aura-id`, `/{id}/roles` | GET / POST / PUT / DELETE | REQ-OPS-01 | UC-18 | UC-13 | **Code Exists** | SQL-Verified (PASS — QA-26) |
| `/api/admin/roles`, `/{id}/permissions`, `/{id}` | GET / POST / PUT / DELETE | REQ-OPS-01 | UC-18 | UC-13 | **Code Exists** | SQL-Verified (PASS — QA-26) |
| `/api/admin/couple-disconnection-requests`, `/pending`, `/{requestId}/decision` | GET / POST | REQ-OPS-01 | UC-09 / UC-18 | UC-06 / UC-13 | **Code Exists** | SQL-Verified (PASS — QA-04/QA-25) |
| `/api/admin/settings` & `/api/admin/settings/{key}` | GET / PUT | REQ-OPS-01 | UC-18 | UC-13 | **Code Exists** | SQL-Verified (PASS — QA-26) |
| `/api/admin/audit-logs` & `/api/admin/audit-logs/export` | GET | REQ-OPS-01 | UC-18 | UC-13 | **Code Exists** | SQL-Verified (PASS — QA-26) |

*(Ghi chú đối chiếu nguồn: Arbitration đơn hủy kết đôi nằm tại `/api/admin/couple-disconnection-requests` thuộc `AdminCoupleDisconnectionRequestsController`; thông tin metadata couple cho Admin được hiển thị tích hợp qua `/api/admin/overview`, `/api/admin/users/{id}` và `/api/admin/couple-disconnection-requests`, không tách controller `/api/admin/couples` riêng.)*

---

## 6. Ma trận Truy vết Toàn diện QA-01..QA-26 (Decision ↔ UC ↔ Endpoint ↔ AC ↔ Owner ↔ Verification Status)

| QA ID | Quyết định (Decision) | Word UC | Markdown UC | Endpoint / Flow | Acceptance Criteria (AC) | Owner chính | Trạng thái Code | Mức độ Kiểm chứng Thực tế |
|---|---|---|---|---|---|---|---|---|
| **QA-01** | D09 (Auth & Audit) | UC-01<br>UC-02 | UC-01<br>UC-02..04 | `POST /api/auth/register`, `verify-email`, `resend`, `login`, `refresh`, `logout`, `logout-all`, `GET /api/auth/me` | AC-AUTH-01..11<br>AC-OPS-04 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — UnitTests & SQL IntegrationTests PASS. |
| **QA-02** | D01 (Couple Pairing) | UC-04<br>UC-05 | UC-07<br>UC-08 | `POST/GET /api/couple-invitations`, `accept`, `reject`, `cancel` | AC-INV-01..07<br>AC-INV-09..10 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — UnitTests & SQL IntegrationTests PASS. |
| **QA-03** | D01 / D07 (Race Accept) | UC-05 | UC-08 | `POST /api/couple-invitations/{id}/accept` | AC-INV-08 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — Concurrency SQL IntegrationTest PASS. |
| **QA-04** | D01 (Disconnection Branches) | UC-06 | UC-09 | `GET /api/couples/current`, `disconnection-requests`, `respond`, `escalate`, `admin/manager decision` | AC-COUPLE-01..08 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-05** | D01 (Withdraw & Expiry) | UC-06 | UC-09 | `POST /current/.../withdraw` & Background Expiry Worker | AC-COUPLE-09..10 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-06** | D01 (AdminReject Cooldown) | UC-06 | UC-09 | `POST /current/disconnection-requests` (cooldown 7 ngày) | AC-COUPLE-11 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-07** | D01 / D07 (Disconnect Race) | UC-06 | UC-09 | Đua trạng thái Respond / Withdraw / Expiry / Escalate / Decision | AC-COUPLE-01..05<br>AC-COUPLE-09..10 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-08** | D01 / D02 (History Scoping) | UC-06 | UC-09 | `GET /api/couples/history`, `/{coupleId}`, `/{coupleId}/disconnection-requests` | AC-COUPLE-12<br>AC-COUPLE-08 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-09** | D02 / D03..06 (Shared Data Persistence) | UC-07..10 | UC-11..14 | CRUD Memories, Food, Date Plans, Piggy Goals giữa hai thành viên | AC-MEM/FOOD/DATE/PIGGY | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-10** | D02 (BOLA Cross-Couple Access) | UC-07..10 | UC-11..14 | Trao đổi chéo ID resource, parent-child giữa 2 couple khác nhau | AC-MEM-03<br>AC-DATE-09<br>AC-FILE-04..05 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-11** | D02 / D03 / D05 (Privacy Isolation) | UC-07<br>UC-09 | UC-11<br>UC-13 | Memory Private, Diary Note Private không lộ qua list/detail/count/notification | AC-MEM-01<br>AC-DATE-08<br>AC-DASH-04 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-12** | D03 (File Security & Read) | UC-07 / UC-11 | UC-11 / UC-16 | `POST /api/files`, `GET /api/files/{id}/content` (gồm SupportAttachment staff evidence read) | AC-FILE-01..05 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-13** | D04 (Food Spin & Snapshot) | UC-08 | UC-12 | `GET /api/food-categories`, `food-items`, `food-roulette/spins` | AC-FOOD-01..05 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-14** | D07 (Idempotency Replay) | UC-08<br>UC-10 | UC-12<br>UC-14 | `Idempotency-Key` replay trên POST spins và POST transactions | AC-FOOD-06<br>AC-PIGGY-08 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-15** | D05 (Date Plan Lifecycle & Time) | UC-09 | UC-13 | Plan CRUD, activity local time, checklist freeze, setting | AC-DATE-01..09 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-16** | D06 (Piggy Ledger, Options & Direction) | UC-10 | UC-14 | Goal CRUD, Contribution, Withdrawal, Adjustment, options, non-negative balance | AC-PIGGY-01..11 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-17** | D06 (Piggy RowVersion Race) | UC-10 | UC-14 | Hai update/transaction đồng thời tranh chấp RowVersion, rollback atomic | AC-PIGGY-05<br>AC-PIGGY-08 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-18** | D02 (Post-Disconnect Write Block) | UC-06..10 | UC-09..14 | Chặn mọi shared write sau disconnect | AC-COUPLE-06<br>AC-COUPLE-12 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-19** | D01 / D02 (Write Racing Disconnect) | UC-06..10 | UC-09..14 | Ghi shared data đua lệnh Approve disconnect | AC-COUPLE-06<br>AC-COUPLE-02 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-20** | D08 (Dashboard Summary & Window) | Mục 15.2 | UC-10 | `GET /api/dashboard`: hasActiveCouple=false khi chưa ghép đôi; milestones 90 ngày | AC-DASH-01..04 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-21** | D09 (Notification Dispatch & Dedupe) | Mục 15.4.1 | UC-15 | `GET /api/notifications`, `read`, `read-all`, `notification-settings` | AC-NOTI-01..05<br>AC-OPS-04 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests PASS. |
| **QA-22** | D11 / FE-P2 (FE Session, Blob, Bundle & Unit/E2E) | — | — | Tích hợp giao diện React 19 đầy đủ API (`authEpoch` + `navigator.locks`, giải phóng blob URL, lazy `vendor-signalr` `63.82 kB`, Landing JS `383.36 kB`, `3` local SVGs, `0` npm vulns, Vitest & Playwright E2E) | AC-FILE-04..05, FE-P2-01..03 | **FE** | **Code Exists** | **FE Build, Unit & E2E PASS** — `tsc` strict `0E`, `vite v6.4.6` `0E`, `npm audit` `0` vulns, **31/31 Vitest** (`6` files) & **17/17 Isolated Playwright E2E** (`7` specs) PASS. |
| **QA-23** | D10 (Fresh Schema & Upgrade) | — | — | Chạy SQL runner tuần tự Script 01 → 15 (Fresh & Upgrade V1 → Migration 12) | AC-OPS-01..03 | **BE** | **Code Exists** | **SQL-Verified (PASS)** — Fresh & Upgrade V1→M12 SQL tests PASS. |
| **QA-24** | D11 (Phase 3 Scope & Role Matrix) | UC-11..13 | UC-16..18 | Phân quyền RBAC 3 vai trò `USER` / `MANAGER` / `ADMIN` & không để USER vào console staff | Phase 3 ACs | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — SQL IntegrationTests + E2E PASS. |
| **QA-25** | Phase 3 (User Support/Report & Manager Ops) | UC-11<br>UC-12 | UC-16<br>UC-17 | User tạo Report/Ticket (`/my`, BOLA `Report.User` + `UX_Reports_OpenTargetPerReporter`) + Staff evidence file access + Manager reports (`assign`/`notes`/`status`/`moderate-target`), support tickets (`assign`/`messages`/`PATCH`), templates (`food-categories`/`milestones`) | Phase 3 UC-16, UC-17 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — `QA25_Phase3ManagerAdminIntegrationTests` PASS. |
| **QA-26** | Phase 3 & Phase 5 (Admin Governance & Password Flows) | UC-13<br>UC-02 | UC-18<br>UC-02..04 | Admin `/overview`, user lock/unlock/delete/force-logout/force-regenerate-aura-id, set-diff role/permission governance, `AdminGovernance` lock, `Int32` AppSettings, AuditLogs + CSV/JSON Export, CoupleDisconnectionRequests + Forgot/Reset/Change Password (`PasswordMaxLength=128`) | Phase 3 UC-18 & C1-BE-01 | **BE/FE** | **Code Exists** | **SQL-Verified (PASS)** — QA26 + Unit + E2E PASS. |
| **QA-27..29** | Phase 5 & Release Gate v1.0.1 (`OPS-P2-01..04` & `FE-P2-01..03`) | — | — | 5 Rate Limits (gồm `CoupleInvitations` `10/3600s`), `ForwardedHeaders`, Kestrel `2 MiB` + `/api/files` động, purpose RBAC `POST /api/files`, Production Migrator CLI, Serilog JSON + `X-Correlation-Id`, 5 `*_CONCURRENCY_CONFLICT` mới, `MailKit 5.2.1` + `SmtpTimeoutSeconds = 15` (`1..120`, `.ValidateOnStart()`) + end-to-end PII/secret scrubbing (`SmtpEmailSender` & `AuthService`), `IDatabaseReadinessProbe`, `AuthController : ApiControllerBase`, EF/SQL metadata sync (`44/44` tables / `74/74` indexes / `18/18` CHECKs / `76/76` FKs, `0` drifts), CI 5 jobs (`docker-compose-smoke` + `npm run test:unit` + blocking prod/migrator CVE gate), FE contract/bundle/Vitest/E2E (`FE-P2-01..03`) | C1-BE-02, C2-BE-01, C3-BE-01, v1.0.1, OPS-P2-01..04, FE-P2-01..03 | **BE/FE** | **Code Exists** | **SQL + FE Verified (PASS — 588/588)** — `415/415` BE Unit (`0W/0E`), `125/125` SQL Int., `31/31` FE Vitest (`6` files), `17/17` E2E (`7` specs), `0` prod NuGet CVEs, `0` npm vulns. |

---

## 7. Ma trận Yêu cầu ↔ Cơ sở Dữ liệu (Database Table Matrix)

| Yêu cầu sản phẩm | Bảng CSDL lưu trữ chính | Cột / Ràng buộc chính |
|---|---|---|
| REQ-AUTH-01..05 | `app.Users`, `app.UserProfiles`, `app.RefreshTokens`, `app.PendingRegistrations`, `app.PasswordResetTokens` *(Migration 11)* | PasswordHash, SecurityStamp, Status, TokenHash (`UX_RefreshTokens_TokenHash` *Migration 12*), ExpiresAt, RevokedAt |
| REQ-PROFILE-01..02 | `app.UserProfiles` | AuraId (Unique Index), DisplayName, AvatarFileId |
| REQ-INV-01..03 | `app.CoupleInvitations` | SenderUserId, ReceiverUserId, Status (Pending, Accepted, Rejected, Expired, Cancelled) |
| REQ-COUPLE-01..04 | `app.Couples`, `app.CoupleMembers`, `app.CoupleDisconnectionRequests` | CoupleId, Status, RequestedByUserId, PartnerDeadlineAt, ExpiresAt, IsOpen, RowVersion |
| REQ-DASH-01 | Aggregation từ `Couples`, `Memories`, `DatePlans`, `FoodItems`, `PiggyBankGoals`, `CoupleMilestones` | Đọc count và milestones 90 ngày |
| REQ-MEM-01 / REQ-FILE-01 | `app.Memories`, `app.MemoryImages`, `app.Files` | Visibility (CoupleOnly, Private), Latitude, Longitude, Purpose (`Avatar`, `MemoryImage`, `DatePlanCover`, `CoupleHeroBackground`, `SupportAttachment`), StoragePath |
| REQ-FOOD-01..02 | `app.FoodCategories`, `app.FoodItems`, `app.FoodRouletteSpins` | SelectedFoodItemNameSnapshot (150 chars), UX_FoodItems_Couple_Name (filtered unique) |
| REQ-DATE-01..02 | `app.DatePlans`, `app.DatePlanLocations`, `app.DatePlanActivities`, `app.DatePlanChecklistItems`, `app.DatePlanDiaryNotes` | PlannedAt (UTC), BudgetAmount, CurrencyCode, StartTime, EndTime, ProgressPercent, Visibility |
| REQ-PIGGY-01..02 | `app.PiggyBankGoals`, `app.PiggyBankTransactions` | TargetAmount, CurrentAmount, RowVersion, AdjustmentDirection (1=Increase, 2=Decrease) |
| REQ-NOTI-01 | `app.Notifications`, `app.NotificationSettings` | EventId, UserId (UX_Notifications_Event_Recipient), EnableCoupleInvitations, EnableCoupleDisconnection |
| REQ-SUP-01 / REQ-MGR-01 | `app.Reports`, `app.SupportTickets`, `app.SupportTicketMessages` *(Migration 10)* | ReportCode/TicketCode (Unique), `UX_Reports_OpenTargetPerReporter` *(Migration 12: `Status IN (1, 2)`)*, Category, Priority, Status, AssignedToUserId, AttachmentFileId, IsInternalNote, RowVersion |
| REQ-OPS-01 / IDEMPOTENCY | `app.Roles`, `app.UserRoles`, `app.Permissions`, `app.RolePermissions`, `app.AppSettings`, `app.AuditLogs`, `app.IdempotencyRecords`, `app.SchemaVersions` | Scope, RequestHash, ResponseStatusCode, ResponseBody, CorrelationId, EventId, `Migration 09–12`, Docker SQL runtime login `datingweb_app` (DML on `app` schema only) |

---

## 8. Quy tắc Thay đổi Tài liệu (Documentation Change Rule)

Khi có bất kỳ thay đổi nào về yêu cầu hoặc thiết kế:
1. Phải được Tech Lead / BA duyệt trong `approved-decisions`.
2. Đồng bộ cập nhật ma trận này (`traceability-matrix-v1.md`).
3. Cập nhật `delivery-contract-phase12.md`.
4. Cập nhật mã Use Case và Acceptance Criteria tương ứng.
5. Cập nhật script SQL schema có gắn phiên bản.
