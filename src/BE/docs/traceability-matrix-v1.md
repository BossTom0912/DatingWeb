# DatingWeb Traceability Matrix V1

> **THỨ TỰ ƯU TIÊN TÀI LIỆU (DOCUMENTATION PRECEDENCE RULE - G00 BASELINE):**
> 1. `docs/implementation/approved-decisions-phase12.md` (Các quyết định kiến trúc và nghiệp vụ đã duyệt D01–D11).
> 2. `docs/implementation/delivery-contract-phase12.md` (Hợp đồng chuyển giao chi tiết Phase 1/2, wire contracts hiện hữu, planned changes, ma trận phân quyền và DTOs).
> 3. Mã nguồn implementation thực tế trong `src/BE` (Controllers, DTOs, Services, EntityConfigurations).
> 4. `docs/api-contract-v1.md`, `docs/backend-business-rules-v1.md`, `docs/acceptance-criteria-v1.md`: Tài liệu đặc tả nền tảng. Khi có bất kỳ điểm khác biệt nào với `delivery-contract-phase12.md`, tài liệu `delivery-contract-phase12.md` giữ vai trò căn cứ pháp lý cao nhất để nghiệm thu và kiểm thử.

> **Cập nhật Baseline G00 (23/11/2026 - Remediation G00-R2):** Đồng bộ toàn diện 13 findings của Codex. Bổ sung AC-OPS-04 (F15), AC-PIGGY-10..11 (D06 options), AC-FILE-05 (File attachment & avatar isolation), cập nhật FoodItem.Name 150 chars, và liên kết chặt chẽ vào ma trận QA-01..QA-24.

> **Cập nhật Đối chiếu Code/Test Độc lập (28/11/2026 - G09 trên `g08-frontend-integration-tom` @ `4c5865d`):** Đồng bộ trạng thái implementation (G01–G08 đã có code/test) và kết quả QA độc lập thực tế: BE build 0W/0E, UnitTests 179/179 PASS, SQL IntegrationTests 75/77 PASS (2 FAIL tại `QA20_21` do hardcoded `DateTime.UtcNow` > `FakeTime = 2026-11-24`), FE lint/build PASS, G09 E2E (18 API/SQL + 11 Edge 2-session checks) PASS nhưng phát hiện `Program.cs` thiếu `.WithExposedHeaders("X-Cache-Lookup")`. SMTP Gmail thật giữ `NOT RUN / BLOCKED`. Các đợt `G00–G08` trên `INDEX.md` vẫn đang `READY FOR REVIEW` (chờ Codex Đạt). Phase 3 giữ nguyên Deferred Backlog.

Created date: 2026-07-12  
Last updated: 2026-11-28  
Owner: Tom / Codex / Gemini G00 / G09 Reconciliation  
Status: G09 Reconciled (Còn open QA findings & chờ Codex re-review — xem `AgentReport/G09-final-qa.md`)

---

## 1. Mục đích (Purpose)

Ma trận truy vết này liên kết các yêu cầu sản phẩm với Use Case (cả 2 hệ thống mã Word và Markdown), Endpoints API, Bảng dữ liệu cơ sở dữ liệu, Quy tắc nghiệp vụ, Tiêu chí nghiệm thu (Acceptance Criteria), và 24 kịch bản kiểm thử tích hợp (QA-01 đến QA-24).

---

## 2. Quy ước Trạng thái Triển khai và Kiểm chứng (Status Legend)

| Chiều đánh giá | Trạng thái | Ý nghĩa |
|---|---|---|
| **Triển khai Backend (Code)** | **Code Exists** (Đã có code) | Đã có Controller, Service, DTO và DbContext mapping trong mã nguồn backend. |
| | **Planned** (Đã chốt thiết kế) | Thuộc phạm vi Phase 1/2, đã có contract DTO/quy tắc chi tiết tại `delivery-contract-phase12.md` nhưng chưa có code controller/service. |
| | **Deferred** (Giữ Phase 3) | Chưa triển khai trong Phase 1/2 (Report, Support, Quản trị hệ thống đầy đủ). |
| **Kiểm chứng (Verification)** | **Build Only** | Mã nguồn biên dịch thành công (`dotnet build` 0 warning, 0 error); chưa có unit/integration test tự động. Không được coi là bằng chứng AC hoặc nghiệp vụ đã PASS. |
| | **E2E Script Exists** | Đã có script test E2E (PowerShell) nhưng chưa chạy kiểm chứng lại trên môi trường hiện tại. |
| | **Not Run / Pending** | Chưa có test tự động hoặc chưa được thực thi do API chưa triển khai. |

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

## 4. Ma trận Yêu cầu Sản phẩm Phase 1 & Phase 2 (MVP Matrix)

| Req ID | Mô tả yêu cầu sản phẩm | Word UC | Markdown UC | Nhóm API | Bảng CSDL chính | Acceptance Criteria (AC) | Trạng thái Code | Kiểm chứng |
|---|---|---|---|---|---|---|---|---|
| **REQ-AUTH-01** | Đăng ký tài khoản, gửi OTP email, verify tạo tài khoản | UC-01 | UC-01 | Auth | Users, UserProfiles, UserRoles, NotificationSettings, PendingRegistrations | AC-AUTH-01, AC-AUTH-02, AC-AUTH-10, AC-AUTH-11 | Code Exists | QA-01 HTTP/SQL/Fake-SMTP PASS; real Gmail SMTP NOT RUN / BLOCKED |
| **REQ-AUTH-02** | Đăng nhập bằng email/username + password | UC-02 | UC-02 | Auth | Users, RefreshTokens | AC-AUTH-03, AC-AUTH-03A, AC-AUTH-04, AC-AUTH-05 | Code Exists | Unit + SQL + G09 E2E PASS (Locked/Deleted blocked) |
| **REQ-AUTH-03** | Refresh token rotation và phát hiện reuse token | UC-02 | UC-03 | Auth | RefreshTokens | AC-AUTH-06, AC-AUTH-07 | Code Exists | QA01 SQL + G09 409 reuse + FE single-flight refresh PASS |
| **REQ-AUTH-04** | Đăng xuất phiên hiện tại và đăng xuất toàn bộ thiết bị | UC-02 | UC-04 | Auth | RefreshTokens | AC-AUTH-08, AC-AUTH-09 | Code Exists | QA01 SQL + G09 logout-all SQL/Browser E2E PASS |
| **REQ-PROFILE-01** | Xem và cập nhật thông tin cá nhân (Profile, Avatar không cần couple) | UC-03 | UC-05 | Profile | UserProfiles, Files | AC-PROFILE-01, AC-FILE-05 | Code Exists | QA12 Unit/SQL avatar isolation + G09 E2E PASS |
| **REQ-PROFILE-02** | Aura ID duy nhất, tra cứu partner, đổi Aura ID an toàn | UC-03 | UC-01, UC-06 | Profile | UserProfiles, CoupleInvitations | AC-PROFILE-01, AC-PROFILE-02, AC-PROFILE-03, AC-PROFILE-04, AC-PROFILE-05 | Code Exists | Unit/SQL + G09 E2E lookup/pairing PASS |
| **REQ-INV-01** | Gửi lời mời kết đôi bằng Aura ID, chặn tự mời (409) và trùng lặp | UC-04 | UC-07 | Invitation | CoupleInvitations, Notifications | AC-INV-01, AC-INV-02, AC-INV-03, AC-INV-04 | Code Exists | QA02 SQL + G09 2-session E2E PASS |
| **REQ-INV-02** | Chấp nhận lời mời kết đôi an toàn concurrency, tạo Couple | UC-05 | UC-08 | Invitation | CoupleInvitations, Couples, CoupleMembers, CoupleSettings | AC-INV-05, AC-INV-06, AC-INV-07, AC-INV-08 | Code Exists | QA02/QA03 concurrent accept SQL + G09 2-session E2E PASS |
| **REQ-INV-03** | Từ chối hoặc hủy lời mời kết đôi | UC-05 | UC-08 | Invitation | CoupleInvitations | AC-INV-09, AC-INV-10 | Code Exists | QA02 SQL + Unit PASS (lazy expiry) |
| **REQ-COUPLE-01** | Hủy kết đôi có đồng thuận (Partner approval) hoặc Admin review | UC-06 | UC-09 | Couple | Couples, CoupleMembers, CoupleDisconnectionRequests, AuditLogs, Notifications | AC-COUPLE-01 đến AC-COUPLE-08 | Code Exists | QA04/07 SQL + G09 RBAC + 2-session PartnerApproved PASS |
| **REQ-COUPLE-02** | Rút đơn hủy kết đôi (Withdraw) ở các trạng thái unresolved | UC-06 | UC-09 | Couple | CoupleDisconnectionRequests, AuditLogs | AC-COUPLE-09 (D01) | Code Exists (G02) | Unit + QA05 SQL + race barrier PASS |
| **REQ-COUPLE-03** | Tự động hết hạn request (7 ngày) và Cooldown 7 ngày sau AdminReject | UC-06 | UC-09 | Couple | CoupleDisconnectionRequests, AuditLogs | AC-COUPLE-10, AC-COUPLE-11 (D01) | Code Exists (G02) | Unit + QA05/06 SQL (FakeTimeProvider) PASS |
| **REQ-COUPLE-04** | Xem lịch sử couple cũ, chi tiết và request history của former member | UC-06 | UC-09 | Couple | Couples, CoupleMembers, CoupleDisconnectionRequests | AC-COUPLE-12 (D01/D02) | Code Exists (G02 + G08) | QA08 SQL + G09 History read-only & Reconnect E2E PASS |
| **REQ-DASH-01** | Dashboard tổng hợp: hasActiveCouple=false khi chưa ghép đôi; count và milestones 90 ngày | Mục 15.2 | UC-10 | Dashboard | Couples, CoupleMembers, Memories, DatePlans, FoodItems, PiggyBankGoals, CoupleMilestones | AC-DASH-01 đến AC-DASH-04 (D08) | Code Exists (G07 + G08) | Unit PASS; **QA20_21 SQL FAIL** (PairUsersAsync UtcNow > FakeTime) |
| **REQ-MEM-01** | Quản lý Kỷ niệm: CRUD, Favorite, Visibility (Private/CoupleOnly), Read-only, Coordinates | UC-07 | UC-11 | Memory | Memories, MemoryImages, Files | AC-MEM-01 đến AC-MEM-07 (D03) | Code Exists (G03 + G08) | Unit + QA09/10/11/18/19 SQL + G09 E2E PASS |
| **REQ-FILE-01** | Upload file an toàn (Avatar, MemoryImage, DateCover), stream nội dung và gắn file theo ownership | UC-07 | UC-11 | Files | Files | AC-FILE-01 đến AC-FILE-05 (D03, R2-01, R2-02) | Code Exists (G03 + G08) | Unit + QA12 SQL + G09 spoof check & AuthImage blob PASS |
| **REQ-FOOD-01** | Quản lý danh mục và món ăn (tên tối đa 150 ký tự), chặn trùng tên món | UC-08 | UC-12 | Food | FoodCategories, FoodItems | AC-FOOD-01, AC-FOOD-02 (D04, R2-06) | Code Exists (G04 + G08) | Unit + QA09/13 Unicode pad SQL + G09 E2E PASS |
| **REQ-FOOD-02** | Quay món ngẫu nhiên đều, snapshot tên món (150 ký tự), Idempotency replay | UC-08 | UC-12 | Food | FoodItems, FoodRouletteSpins, IdempotencyRecords | AC-FOOD-03 đến AC-FOOD-06 (D04/D07, R2-06) | Code Exists (G04 + G08) | BE SQL race/replay PASS; **Finding `F-CORS-EXPOSE-HEADER`** |
| **REQ-DATE-01** | Quản lý Date Plan: vòng đời hợp lệ (Cancelled -> Archived), ngân sách, checklist freeze, setting | UC-09 | UC-13 | Date Plan | DatePlans, DatePlanActivities, DatePlanChecklistItems | AC-DATE-01 đến AC-DATE-07, AC-DATE-09 (D05, R2-03, R2-04, R2-10) | Code Exists (G05 + G08) | Unit + QA09/15/18/19 SQL + G09 E2E PASS |
| **REQ-DATE-02** | Diary Notes sau khi Done: Private (404 cho partner), CoupleOnly (author-only 403) | UC-09 | UC-13 | Date Plan | DatePlanDiaryNotes | AC-DATE-05, AC-DATE-08 (D05, R2-05, R2-10) | Code Exists (G05 + G08) | QA10/11 SQL + G09 2-session Private isolation E2E PASS |
| **REQ-PIGGY-01** | Quản lý mục tiêu Heo đất: CRUD, RowVersion concurrency, archive, currency lock, options | UC-10 | UC-14 | Piggy Bank | PiggyBankGoals | AC-PIGGY-01, AC-PIGGY-05, AC-PIGGY-06, AC-PIGGY-09, AC-PIGGY-10, AC-PIGGY-11 (D06, R2-07) | Code Exists (G06 + G08) | Unit + QA09/16/17 SQL + G09 409 confirm E2E PASS |
| **REQ-PIGGY-02** | Sổ giao dịch (Ledger) chỉ thêm, Adjustment có direction/lý do, Idempotency | UC-10 | UC-14 | Piggy Bank | PiggyBankGoals, PiggyBankTransactions, IdempotencyRecords | AC-PIGGY-02 đến AC-PIGGY-04, AC-PIGGY-07, AC-PIGGY-08 (D06/D07) | Code Exists (G06 + G08) | BE SQL ledger/rollback PASS; **Finding `F-CORS-EXPOSE-HEADER`** |
| **REQ-NOTI-01** | Thông báo trong DB theo ma trận sự kiện, deduplication `(EventId, UserId)`, mark-read | Mục 15.4.1 | UC-15 | Notification | Notifications, NotificationSettings | AC-NOTI-01 đến AC-NOTI-05 (D09) | Code Exists (G07 + G08) | QA21 AtomicRollback (6/6) + G09 E2E PASS; **QA20_21 FAIL** (`FakeTime`) |
| **REQ-OPS-01** | Nền tảng phân quyền USER/MANAGER/ADMIN, Policy constants, AuditLog (EventId) | UC-13 | UC-18 | Ops | Roles, Permissions, RolePermissions, AppSettings, AuditLogs | AC-OPS-01 đến AC-OPS-04 (D09, F15, R2-11) | Code Exists (G01–G07) | QA23 + RBAC 403/404 + atomic audit SQL PASS |

---

## 5. Ma trận Chi tiết Toàn bộ API Phase 1 & Phase 2 (API To Requirement Matrix)

| Endpoint API | Phương thức | Yêu cầu liên quan | Markdown UC | Word UC | Trạng thái Code | Kiểm chứng thực tế |
|---|---|---|---|---|---|---|
| `/api/auth/register` | POST | REQ-AUTH-01 | UC-01 | UC-01 | **Code Exists** | QA01 SQL + G09 Fake-SMTP PASS (real Gmail SMTP BLOCKED) |
| `/api/auth/verify-email` | POST | REQ-AUTH-01 | UC-01 | UC-01 | **Code Exists** | QA01 SQL + G09 OTP wrong/lockout/valid PASS |
| `/api/auth/resend-email-verification` | POST | REQ-AUTH-01 | UC-01 | UC-01 | **Code Exists** | Unit + G09 60s cooldown (409) PASS |
| `/api/auth/login` | POST | REQ-AUTH-02 | UC-02 | UC-02 | **Code Exists** | QA01 SQL + G09 wrong pwd/Locked/Deleted PASS |
| `/api/auth/refresh` | POST | REQ-AUTH-03 | UC-03 | UC-02 | **Code Exists** | QA01 SQL + G09 reuse 409 + FE single-flight PASS |
| `/api/auth/logout` | POST | REQ-AUTH-04 | UC-04 | UC-02 | **Code Exists** | QA01 SQL + G09 E2E PASS |
| `/api/auth/logout-all` | POST | REQ-AUTH-04 | UC-04 | UC-02 | **Code Exists** | G09 API 409 revoked verification PASS |
| `/api/auth/me` | GET | REQ-AUTH-02 | UC-02 | UC-02 | **Code Exists** | QA01 SQL + FE restore PASS |
| `/api/me` | GET | REQ-PROFILE-01 | UC-05 | UC-03 | **Code Exists** | Unit + SQL + G09 E2E PASS |
| `/api/me/profile` | PUT | REQ-PROFILE-01 | UC-05 | UC-03 | **Code Exists** | QA12 SQL avatar isolation (no couple needed) PASS |
| `/api/me/aura-id/regenerate` | POST | REQ-PROFILE-02 | UC-06 | UC-03 | **Code Exists** | Unit + SQL PASS |
| `/api/users/by-aura/{auraId}` | GET | REQ-PROFILE-02 | UC-06 | UC-03 | **Code Exists** | Unit + SQL PASS |
| `/api/couple-invitations` | POST | REQ-INV-01 | UC-07 | UC-04 | **Code Exists** | QA02 SQL + G09 E2E PASS |
| `/api/couple-invitations` | GET | REQ-INV-01 | UC-07 | UC-04 | **Code Exists** | QA02 SQL + G09 E2E PASS |
| `/api/couple-invitations/{id}/accept` | POST | REQ-INV-02 | UC-08 | UC-05 | **Code Exists** | QA02/03 concurrent accept SQL + G09 E2E PASS |
| `/api/couple-invitations/{id}/reject` | POST | REQ-INV-03 | UC-08 | UC-05 | **Code Exists** | QA02 SQL PASS |
| `/api/couple-invitations/{id}/cancel` | POST | REQ-INV-03 | UC-08 | UC-05 | **Code Exists** | QA02 SQL PASS |
| `/api/couples/current` | GET | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | QA02/08 SQL + G09 E2E PASS |
| `/api/couples/current/disconnection-request` | GET | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | QA04/05/race SQL PASS |
| `/api/couples/current/disconnection-requests` | POST | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | QA04/06/07 SQL + G09 E2E PASS |
| `/api/couples/current/disconnection-requests/{id}/respond` | POST | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | QA04/race SQL + G09 E2E PASS |
| `/api/couples/current/disconnection-requests/{id}/escalate` | POST | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | QA04 (72h FakeTime) + race SQL PASS |
| `/api/admin/couple-disconnection-requests/pending` | GET | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | QA04/RBAC SQL PASS |
| `/api/admin/couple-disconnection-requests/{id}/decision` | POST | REQ-COUPLE-01 | UC-09 | UC-06 | **Code Exists** | QA04/06/RBAC (403 USER/MANAGER) + G09 API PASS |
| `/api/couples/current/disconnection-requests/{id}/withdraw` | POST | REQ-COUPLE-02 | UC-09 | UC-06 | **Code Exists (G02)** | QA05 + visibility (404/403/200) SQL PASS |
| `/api/couples/history` | GET | REQ-COUPLE-04 | UC-09 | UC-06 | **Code Exists (G02)** | QA08 SQL + G09 E2E History selector PASS |
| `/api/couples/{coupleId}` | GET | REQ-COUPLE-04 | UC-09 | UC-06 | **Code Exists (G02)** | QA08 SQL + G09 BOLA 404 + E2E PASS |
| `/api/couples/{coupleId}/disconnection-requests` | GET | REQ-COUPLE-04 | UC-09 | UC-06 | **Code Exists (G02)** | QA08 + outsider 404 SQL PASS |
| `/api/dashboard` | GET | REQ-DASH-01 | UC-10 | Mục 15.2 | **Code Exists (G07)** | Unit + QA11 auth PASS; **QA20_21 FAIL** (`FakeTime`) |
| `/api/files` | POST | REQ-FILE-01 | UC-11 | UC-07 | **Code Exists (G03)** | Unit + QA12 spoof/size SQL + G09 API/E2E PASS |
| `/api/files/{id}/content` | GET | REQ-FILE-01 | UC-11 | UC-07 | **Code Exists (G03)** | QA12 SQL + G09 `AuthImage` blob URL PASS |
| `/api/memories` | GET | REQ-MEM-01 | UC-11 | UC-07 | **Code Exists (G03)** | QA09/10/11 SQL + G09 2-session Private isolation PASS |
| `/api/memories` | POST | REQ-MEM-01 | UC-11 | UC-07 | **Code Exists (G03)** | QA09/18/19 SQL + G09 E2E PASS |
| `/api/memories/{id}` | GET | REQ-MEM-01 | UC-11 | UC-07 | **Code Exists (G03)** | QA10/11 SQL (404 cross-couple/Private) PASS |
| `/api/memories/{id}` | PUT | REQ-MEM-01 | UC-11 | UC-07 | **Code Exists (G03)** | QA09/18/19 SQL PASS |
| `/api/memories/{id}` | DELETE | REQ-MEM-01 | UC-11 | UC-07 | **Code Exists (G03)** | QA09/18 SQL PASS |
| `/api/memories/{id}/favorite` | POST | REQ-MEM-01 | UC-11 | UC-07 | **Code Exists (G03)** | HTTP/2 regression + QA18/19 SQL PASS |
| `/api/food-categories` | GET | REQ-FOOD-01 | UC-12 | UC-08 | **Code Exists (G04)** | Unit + QA09/13 SQL PASS |
| `/api/food-items` | GET | REQ-FOOD-01 | UC-12 | UC-08 | **Code Exists (G04)** | QA09/13/UTC SQL PASS |
| `/api/food-items` | POST | REQ-FOOD-01 | UC-12 | UC-08 | **Code Exists (G04)** | QA13 unicode pad + concurrent race SQL PASS |
| `/api/food-items/{id}` | PUT | REQ-FOOD-01 | UC-12 | UC-08 | **Code Exists (G04)** | QA09/13/18 SQL PASS |
| `/api/food-items/{id}` | DELETE | REQ-FOOD-01 | UC-12 | UC-08 | **Code Exists (G04)** | QA09/18 SQL PASS |
| `/api/food-roulette/spins` | POST | REQ-FOOD-02 | UC-12 | UC-08 | **Code Exists (G04)** | QA14/19 SQL + G09 E2E PASS (**Finding `F-CORS-EXPOSE-HEADER`**) |
| `/api/food-roulette/spins` | GET | REQ-FOOD-02 | UC-12 | UC-08 | **Code Exists (G04)** | QA13/overflow paging SQL + G09 E2E PASS |
| `/api/date-plans` | GET | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA09/15/10 SQL + G09 BOLA/E2E PASS |
| `/api/date-plans` | POST | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA09/15 SQL + G09 E2E empty-state create PASS |
| `/api/date-plans/{id}` | GET | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA10/11 SQL + G09 BOLA 404 PASS |
| `/api/date-plans/{id}` | PUT | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA09/18/19/partner setting SQL PASS |
| `/api/date-plans/{id}/status` | POST | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | Unit state machine + QA15 SQL + G09 E2E PASS |
| `/api/date-plans/{id}/activities` | POST | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA15 HH:mm:ss local SQL + G09 E2E PASS |
| `/api/date-plans/{id}/activities/{activityId}` | PUT | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA10/15 SQL PASS |
| `/api/date-plans/{id}/activities/{activityId}` | DELETE | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA10/15 SQL PASS |
| `/api/date-plans/{id}/checklist-items` | POST | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA15 freeze + G09 E2E PASS |
| `/api/date-plans/{id}/checklist-items/{itemId}` | PUT | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA10/15 SQL PASS |
| `/api/date-plans/{id}/checklist-items/{itemId}` | DELETE | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA10/15 SQL PASS |
| `/api/date-plans/{id}/checklist-items/{itemId}/complete` | POST | REQ-DATE-01 | UC-13 | UC-09 | **Code Exists (G05)** | QA15 concurrent tick SQL + G09 50% E2E PASS |
| `/api/date-plans/{id}/diary-notes` | GET | REQ-DATE-02 | UC-13 | UC-09 | **Code Exists (G05)** | QA11 SQL + G09 2-session Private isolation PASS |
| `/api/date-plans/{id}/diary-notes/{noteId}` | GET | REQ-DATE-02 | UC-13 | UC-09 | **Code Exists (G05)** | QA11 (Private 404 partner) SQL PASS |
| `/api/date-plans/{id}/diary-notes` | POST | REQ-DATE-02 | UC-13 | UC-09 | **Code Exists (G05)** | QA15/18 SQL + G09 E2E PASS |
| `/api/date-plans/{id}/diary-notes/{noteId}` | PUT | REQ-DATE-02 | UC-13 | UC-09 | **Code Exists (G05)** | QA11 (Author-only 403 CoupleOnly) SQL PASS |
| `/api/date-plans/{id}/diary-notes/{noteId}` | DELETE | REQ-DATE-02 | UC-13 | UC-09 | **Code Exists (G05)** | QA11/18 SQL PASS |
| `/api/piggy-bank/goals` | GET | REQ-PIGGY-01 | UC-14 | UC-10 | **Code Exists (G06)** | QA09/10 SQL + G09 E2E PASS |
| `/api/piggy-bank/goals/{id}` | GET | REQ-PIGGY-01 | UC-14 | UC-10 | **Code Exists (G06)** | QA10 SQL + G09 BOLA 404 PASS |
| `/api/piggy-bank/goals` | POST | REQ-PIGGY-01 | UC-14 | UC-10 | **Code Exists (G06)** | QA09 SQL + G09 E2E PASS |
| `/api/piggy-bank/goals/{id}` | PUT | REQ-PIGGY-01 | UC-14 | UC-10 | **Code Exists (G06)** | QA16/18 SQL + G09 disconnect 409 PASS |
| `/api/piggy-bank/goals/{id}/archive` | POST | REQ-PIGGY-01 | UC-14 | UC-10 | **Code Exists (G06)** | QA16/18 SQL PASS |
| `/api/piggy-bank/goals/{id}/transactions` | GET | REQ-PIGGY-02 | UC-14 | UC-10 | **Code Exists (G06)** | QA09/10/16 SQL PASS |
| `/api/piggy-bank/goals/{id}/transactions` | POST | REQ-PIGGY-02 | UC-14 | UC-10 | **Code Exists (G06)** | QA14/16/17 SQL + G09 409 confirm E2E PASS (**Finding `F-CORS-EXPOSE-HEADER`**) |
| `/api/notifications` | GET | REQ-NOTI-01 | UC-15 | Mục 15.4.1 | **Code Exists (G07)** | Unit + G09 E2E PASS; **QA20_21 FAIL** (`FakeTime`) |
| `/api/notifications/{id}/read` | POST | REQ-NOTI-01 | UC-15 | Mục 15.4.1 | **Code Exists (G07)** | Unit PASS; **QA20_21 FAIL** (`FakeTime`) |
| `/api/notifications/read-all` | POST | REQ-NOTI-01 | UC-15 | Mục 15.4.1 | **Code Exists (G07)** | Unit + G09 E2E PASS; **QA20_21 FAIL** (`FakeTime`) |
| `/api/me/notification-settings` | GET | REQ-NOTI-01 | UC-15 | Mục 15.4.1 | **Code Exists (G07)** | Unit + G09 E2E PASS (`CanManageOwnProfile`) |
| `/api/me/notification-settings` | PUT | REQ-NOTI-01 | UC-15 | Mục 15.4.1 | **Code Exists (G07)** | Unit + G09 E2E PASS; **QA20_21 FAIL** (`FakeTime`) |
| `/api/health` | GET | REQ-OPS-01 | — | — | **Code Exists** | Unit + G09 live API 200 OK PASS |

---

## 6. Ma trận Truy vết Toàn diện QA-01..QA-24 (Decision ↔ UC ↔ Endpoint ↔ AC ↔ Owner ↔ Verification Status)

| QA ID | Quyết định (Decision) | Word UC | Markdown UC | Endpoint / Flow | Acceptance Criteria (AC) | Owner chính | Trạng thái Code | Mức độ Kiểm chứng Thực tế |
|---|---|---|---|---|---|---|---|---|
| **QA-01** | D09 (Auth & Audit) | UC-01<br>UC-02 | UC-01<br>UC-02..04 | `POST /api/auth/register`<br>`POST /api/auth/verify-email`<br>`POST /api/auth/resend-email-verification`<br>`POST /api/auth/login`<br>`POST /api/auth/refresh`<br>`POST /api/auth/logout`<br>`POST /api/auth/logout-all`<br>`GET /api/auth/me` | AC-AUTH-01..05<br>AC-AUTH-06..09<br>AC-AUTH-10..11<br>AC-OPS-04 | **G01 / G09** | **Đã có code (G01)** | **PARTIAL / BLOCKED (SMTP)**: Build + `QA01` SQL + G09 HTTP/Fake-SMTP (OTP wrong/cooldown/lockout, locked/deleted user, refresh reuse 409, logout-all) PASS. `AuthService.cs` dùng `DateTime.UtcNow` thay `TimeProvider`. Real Gmail SMTP giữ `NOT RUN / BLOCKED`. |
| **QA-02** | D01 (Couple Pairing) | UC-04<br>UC-05 | UC-07<br>UC-08 | `POST /api/couple-invitations`<br>`GET /api/couple-invitations`<br>`POST /api/couple-invitations/{id}/accept`<br>`POST /api/couple-invitations/{id}/reject`<br>`POST /api/couple-invitations/{id}/cancel` | AC-INV-01..05<br>AC-INV-06..07<br>AC-INV-09..10 | **G02** | **Đã có code (G02)** | **PASS**: Unit + `QA02_PairingLifecycle` SQL + G09 2-session E2E PASS (`CoupleInvitationService` vẫn lazy expiry). |
| **QA-03** | D01 / D07 (Race Accept) | UC-05 | UC-08 | `POST /api/couple-invitations/{id}/accept` | AC-INV-08 | **G02** | **Đã có code (G02)** | **PASS**: `QA03_ConcurrentAccept` SQL concurrency race PASS. |
| **QA-04** | D01 (Disconnection Branches) | UC-06 | UC-09 | `GET /api/couples/current`<br>`GET /current/disconnection-request`<br>`POST /current/disconnection-requests`<br>`POST /current/.../respond`<br>`POST /current/.../escalate`<br>`GET /api/admin/.../pending`<br>`POST /api/admin/.../decision` | AC-COUPLE-01..05<br>AC-COUPLE-06..08 | **G02** | **Đã có code (G02)** | **PASS**: `QA04` SQL (`FakeTimeProvider` 72h) + RBAC (`403` USER/MANAGER, `200` ADMIN) + G09 API/E2E PASS (`CoupleService` dùng literal event strings). |
| **QA-05** | D01 (Withdraw & Expiry) | UC-06 | UC-09 | `POST /current/.../withdraw`<br>Background Expiry Worker (5 phút) | AC-COUPLE-09<br>AC-COUPLE-10 | **G02** | **Đã có code (G02)** | **PASS**: Unit + `QA05` SQL (`CoupleDisconnectionExpiryWorker` 5 phút) PASS. |
| **QA-06** | D01 (AdminReject Cooldown) | UC-06 | UC-09 | `POST /current/disconnection-requests` (kiểm tra cooldown 7 ngày) | AC-COUPLE-11 | **G02** | **Đã có code (G02)** | **PASS**: Unit + `QA06` SQL (`FakeTimeProvider` 7d cooldown) + G09 RBAC PASS. |
| **QA-07** | D01 / D07 (Disconnect Race) | UC-06 | UC-09 | Đua trạng thái Respond / Withdraw / Expiry / Escalate / Decision | AC-COUPLE-01..05<br>AC-COUPLE-09..10 | **G02** | **Đã có code (G02)** | **PASS**: `QA07` filtered unique index `2601` + 6+ barrier race tests SQL PASS. |
| **QA-08** | D01 / D02 (History Scoping) | UC-06 | UC-09 | `GET /api/couples/history`<br>`GET /api/couples/{coupleId}`<br>`GET /api/couples/{coupleId}/disconnection-requests` | AC-COUPLE-12<br>AC-COUPLE-08 | **G02 / G09** | **Đã có code (G02 + G08)** | **PASS**: `QA08` SQL + G09 2-session Edge E2E (History dropdown, read-only, Reconnect clean Couple 2) PASS. |
| **QA-09** | D02 / D03..06 (Shared Data Persistence) | UC-07..10 | UC-11..14 | CRUD Memories, Food, Date Plans, Piggy Goals giữa hai thành viên | AC-MEM-01..02<br>AC-FOOD-01<br>AC-DATE-01..03<br>AC-PIGGY-01..02 | **G03–G08** | **Đã có code (G03–G08)** | **PASS**: Unit + SQL integration tests + G09 2-session Edge E2E PASS across reload/partner sessions. |
| **QA-10** | D02 (BOLA Cross-Couple Access) | UC-07..10 | UC-11..14 | Trao đổi chéo ID resource, parent-child giữa 2 couple khác nhau | AC-MEM-03<br>AC-DATE-09<br>AC-FILE-04..05 | **G03–G09** | **Đã có code (G03–G07)** | **PASS (với note QA20_21)**: SQL integration (`G03–G06`) + G09 API BOLA (`C/ADMIN/MANAGER` -> `404`) PASS; `QA20_QA10` SQL test fail ở helper `PairUsersAsync` (xem QA-20). |
| **QA-11** | D02 / D03 / D05 (Privacy Isolation) | UC-07<br>UC-09 | UC-11<br>UC-13 | Memory Private, Diary Note Private không lộ qua list/detail/count/notification | AC-MEM-01<br>AC-DATE-08<br>AC-DASH-04 | **G03 / G05 / G07** | **Đã có code (G03/G05/G07)** | **PASS**: `G03/G05` SQL + `QA11_DashboardAndNotifications` + G09 2-session E2E (`bSeesPrivateMem=false`, `bSeesPrivateDiary=false`) PASS. |
| **QA-12** | D03 (File Security & Read) | UC-07 | UC-11 | `POST /api/files`<br>`GET /api/files/{id}/content` | AC-FILE-01..05 | **G03 / G08** | **Đã có code (G03 + G08)** | **PASS**: `LocalFileContentStore` + G03↔G05 real `IFileStorageService` wiring, `QA12` SQL + G09 spoofed file & `AuthImage` `blob:` URL PASS. |
| **QA-13** | D04 (Food Spin & Snapshot) | UC-08 | UC-12 | `GET /api/food-categories`<br>`GET/POST /api/food-items`<br>`POST/GET /api/food-roulette/spins` | AC-FOOD-01..05 | **G04 / G08** | **Đã có code (G04 + G08)** | **PASS**: Crypto randomizer, whitespace normalization, UTC, overflow paging SQL tests + G09 Browser E2E PASS. |
| **QA-14** | D07 (Idempotency Replay) | UC-08<br>UC-10 | UC-12<br>UC-14 | `Idempotency-Key` replay trên POST spins và POST transactions | AC-FOOD-06<br>AC-PIGGY-08 | **G01 / G04 / G06 / G08** | **Đã có code (G01/G04/G06/G08)** | **PARTIAL (Finding CORS)**: BE/SQL replay/race/mismatch PASS; **Finding `F-CORS-EXPOSE-HEADER`**: `Program.cs` thiếu `.WithExposedHeaders("X-Cache-Lookup")` khiến browser cross-origin đọc `null` dù server gửi header. |
| **QA-15** | D05 (Date Plan Lifecycle & Time) | UC-09 | UC-13 | Plan CRUD, activity local time (HH:mm:ss), checklist freeze, setting | AC-DATE-01..04<br>AC-DATE-06..07<br>AC-DATE-09 | **G05 / G08** | **Đã có code (G05 + G08)** | **PASS**: `QA09_15` + concurrent checklist SQL + G09 Browser E2E PASS. |
| **QA-16** | D06 (Piggy Ledger, Options & Direction) | UC-10 | UC-14 | Goal CRUD, Contribution, Withdrawal, Adjustment, options, non-negative balance | AC-PIGGY-01..04<br>AC-PIGGY-06..07<br>AC-PIGGY-09..11 | **G06 / G08** | **Đã có code (G06 + G08)** | **PASS**: Default/Exception options SQL tests + DB ledger reconciliation PASS. |
| **QA-17** | D06 (Piggy RowVersion Race) | UC-10 | UC-14 | Hai update/transaction đồng thời tranh chấp RowVersion, rollback atomic | AC-PIGGY-05<br>AC-PIGGY-08 | **G06 / G08** | **Đã có code (G06 + G08)** | **PASS**: SQL `QA17` race/fault rollback + G09 2-session 409 reload & explicit confirm UI PASS. |
| **QA-18** | D02 (Post-Disconnect Write Block) | UC-06..10 | UC-09..14 | Chặn mọi shared write sau disconnect (favorite, spin, checklist, diary, ledger) | AC-COUPLE-06<br>AC-COUPLE-12 | **G02–G09** | **Đã có code (G02–G08)** | **PASS**: SQL `QA18` across G02–G06 + G09 direct API & FE read-only history PASS. |
| **QA-19** | D01 / D02 (Write Racing Disconnect) | UC-06..10 | UC-09..14 | Ghi shared data đua lệnh Approve disconnect (khóa couple row tuần tự hóa) | AC-COUPLE-06<br>AC-COUPLE-02 | **G01 / G02 / G09** | **Đã có code (G01–G06)** | **PASS**: SQL `QA19` barriers (`UPDLOCK, ROWLOCK`) across Memory/Food/Date/Piggy PASS. |
| **QA-20** | D08 (Dashboard Summary & Window) | Mục 15.2 | UC-10 | `GET /api/dashboard`: hasActiveCouple=false khi chưa ghép đôi; milestones 90 ngày | AC-DASH-01..04 | **G07 / G08** | **Đã có code (G07 + G08)** | **FAIL (Integration test)**: UnitTests PASS; `QA20_QA10` SQL test FAIL (`BadRequest` tại `PairUsersAsync` vì dùng `DateTime.UtcNow` > `FakeTime = 2026-11-24`). Finding giao G07. |
| **QA-21** | D09 (Notification Dispatch & Dedupe) | Mục 15.4.1 | UC-15 | `GET /api/notifications`<br>`POST /notifications/{id}/read`<br>`POST /notifications/read-all`<br>`GET/PUT /api/me/notification-settings` | AC-NOTI-01..05<br>AC-OPS-04 | **G01 / G02 / G07 / G08** | **Đã có code (G01/G02/G07/G08)** | **FAIL (1 SQL suite) / PASS (E2E & Atomic)**: `QA21_NotificationAndAtomicRollbackTests` (6/6) & G09 E2E PASS; `QA21_Notifications_...` trong `QA20_21` FAIL cùng nguyên nhân `FakeTime` ở helper `PairUsersAsync`. Finding giao G07. |
| **QA-22** | D11 (FE Session & Blob Isolation) | — | — | Tích hợp giao diện React, chuyển đổi user/couple, giải phóng blob URL | AC-FILE-04..05 | **G08 / G09** | **Đã có code (G08)** | **PASS**: G09 2-session Edge E2E (reload, switch user, history/reconnect, late-response abort, single-flight refresh, zero raw `/api/files/` `<img>`, clean console) PASS (note: legacy purge chỉ chạy on mount). |
| **QA-23** | D10 (Fresh Schema & Upgrade) | — | — | Chạy SQL runner tuần tự từ Script 01 đến 06 trên database test độc lập | AC-OPS-01..03 | **G01 / G09** | **Đã có code (G01–G06)** | **PASS**: `QA23` (10/10 tests) + G09 `G09DbTool` fresh init + idempotent rerun PASS, `0` test DB sót lại. |
| **QA-24** | D11 (Phase 3 Backlog & Scope Boundary) | UC-11..13 | UC-16..18 | Báo cáo vi phạm (Reports) và Hỗ trợ (Support Tickets) giữ ở Phase 3 | Phase 3 ACs | **G00 / G09** | **Deferred** *(Phase 3)* | **PASS**: Đã kiểm chứng API `/api/reports` & `/api/support-tickets` trả 404 và FE không chứa UI Phase 3. |

---

## 7. Ma trận Yêu cầu ↔ Cơ sở Dữ liệu (Database Table Matrix)

| Yêu cầu sản phẩm | Bảng CSDL lưu trữ chính | Cột / Ràng buộc chính |
|---|---|---|
| REQ-AUTH-01..04 | `app.Users`, `app.UserProfiles`, `app.RefreshTokens`, `app.PendingRegistrations` | PasswordHash, Status, TokenHash, ExpiresAt, RevokedAt |
| REQ-PROFILE-01..02 | `app.UserProfiles` | AuraId (Unique Index), DisplayName, AvatarFileId |
| REQ-INV-01..03 | `app.CoupleInvitations` | SenderUserId, ReceiverUserId, Status (Pending, Accepted, Rejected, Expired, Cancelled) |
| REQ-COUPLE-01..04 | `app.Couples`, `app.CoupleMembers`, `app.CoupleDisconnectionRequests` | CoupleId, Status, RequestedByUserId, PartnerDeadlineAt, ExpiresAt, IsOpen, RowVersion |
| REQ-DASH-01 | Aggregation từ `Couples`, `Memories`, `DatePlans`, `FoodItems`, `PiggyBankGoals`, `CoupleMilestones` | Đọc count và milestones 90 ngày |
| REQ-MEM-01 / REQ-FILE-01 | `app.Memories`, `app.MemoryImages`, `app.Files` | Visibility (CoupleOnly, Private), Latitude, Longitude, Purpose, StoragePath |
| REQ-FOOD-01..02 | `app.FoodCategories`, `app.FoodItems`, `app.FoodRouletteSpins` | SelectedFoodItemNameSnapshot (150 chars), UX_FoodItems_Couple_Name (filtered unique) |
| REQ-DATE-01..02 | `app.DatePlans`, `app.DatePlanActivities`, `app.DatePlanChecklistItems`, `app.DatePlanDiaryNotes` | PlannedAt (UTC), BudgetAmount, CurrencyCode, StartTime, EndTime, ProgressPercent, Visibility |
| REQ-PIGGY-01..02 | `app.PiggyBankGoals`, `app.PiggyBankTransactions` | TargetAmount, CurrentAmount, RowVersion, AdjustmentDirection (1=Increase, 2=Decrease) |
| REQ-NOTI-01 | `app.Notifications`, `app.NotificationSettings` | EventId, UserId (UX_Notifications_Event_Recipient), EnableCoupleInvitations, EnableCoupleDisconnection |
| REQ-OPS-01 / IDEMPOTENCY | `app.AuditLogs`, `app.IdempotencyRecords` | Scope, RequestHash, ResponseStatusCode, ResponseBody, CorrelationId, EventId |

---

## 8. Quy tắc Thay đổi Tài liệu (Documentation Change Rule)

Khi có bất kỳ thay đổi nào về yêu cầu hoặc thiết kế:
1. Phải được Tech Lead / BA duyệt trong `approved-decisions`.
2. Đồng bộ cập nhật ma trận này (`traceability-matrix-v1.md`).
3. Cập nhật `delivery-contract-phase12.md`.
4. Cập nhật mã Use Case và Acceptance Criteria tương ứng.
5. Cập nhật script SQL schema có gắn phiên bản.
