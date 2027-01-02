# DatingWeb — Kế Hoạch Release Gate v1.0.1 (Đợt 3) & Lộ Trình Phase 4 / v2.0 (Đợt 4) — AGENT FE

> **TRẠNG THÁI**: **ĐỢT 3 (Release Gate v1.0.1 — `FE-P2-01..03` & `OPS-P2-01..04`) ĐÃ HOÀN TẤT 100% & ĐẠT KIỂM CHỨNG ĐỘC LẬP** trên baseline `main @ c4f4f9d` (**588 / 588 tests PASS**: **415/415** BE UnitTests, **125/125** SQL Server IntegrationTests, **31/31** FE Vitest UnitTests trên 6 files, **17/17** Isolated Playwright E2E trên 7 specs `0` skipped / `0` orphan DBs; **`0` npm vulnerabilities** với `vite@6.4.6`; Landing JS giảm còn **`383.36 kB`** nhờ lazy `vendor-signalr` `63.82 kB`; `3` local SVGs / `0` Google CDN URLs; `0` Critical/High prod NuGet CVEs).
>
> **ĐỢT 4 (Phase 4 / v2.0 — `C4-FE-01` & `C4-FE-02`)**: **CHƯA BẮT ĐẦU** (chờ merge Release Gate v1.0.1 vào `main` và xác nhận live CI Compose smoke + Staging SMTP).

> **Dành riêng cho**: **Agent Frontend (`src/FE/aura-of-intimacy`)**  
> **Ngày lập**: 2027-01-02 (`Asia/Ho_Chi_Minh`)  
> **Baseline**: Nhánh `main` @ commit `7efb043` (đã merge `fix/hotfix-v1.0.1-be-ops` @ `83ac564` và `fix/hotfix-v1.0.1-fe` @ `7efb043`)  
> **Tình trạng trước đó**: ĐỢT 1 (`[FE-P0-01]..[FE-P0-03]`) & ĐỢT 2 (`[FE-P1-01]..[FE-P1-07]`) đã **ĐẠT 100%** (`tsc --noEmit` strict `0E`, `vite build` `0E` / max chunk `193.81 kB`, Isolated Playwright E2E `11/11 PASS`).  
> **Nguyên tắc thực thi**: Làm đúng thứ tự **từ trên xuống dưới** trong **ĐỢT 3** trước. **KHÔNG nhảy sang ĐỢT 4 (`C4-FE-01` / `../new ux ui/` hoặc `C4-FE-02`)** khi Đợt 3 chưa được Reviewer xác nhận `ĐẠT`. Sau khi hoàn tất, **bắt buộc tạo file báo cáo `.md`** theo mẫu ở [Mục 4](#4-quy-chuẩn-tạo-report-md-bắt-buộc) ở trạng thái `READY FOR REVIEW` (**KHÔNG tự `git commit` / `git push`**).

---

## 0. BE -> FE Contract Handoff Từ Hotfix v1.0.1 (Đã Merge Vào `main @ 83ac564`)

Agent FE cần nắm chính xác các cập nhật hợp đồng từ Backend sau Hotfix v1.0.1 để xử lý mượt ở Đợt 3:

1. **5 mã lỗi Concurrency Conflict tách riêng theo aggregate (HTTP `409 Conflict`)**:
   - `COUPLE_CONCURRENCY_CONFLICT`
   - `DATE_PLAN_CONCURRENCY_CONFLICT`
   - `FOOD_ITEM_CONCURRENCY_CONFLICT`
   - `MEMORY_CONCURRENCY_CONFLICT`
   - `FILE_CONCURRENCY_CONFLICT`
   - *(Các mã đã có vẫn giữ nguyên: `PIGGY_GOAL_CONCURRENCY_CONFLICT`, `REPORT_CONCURRENCY_CONFLICT`, `SUPPORT_TICKET_CONCURRENCY_CONFLICT`, `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`.)*
2. **Rate Limit mới trên lời mời ghép đôi**:
   - `POST /api/couple-invitations` trả HTTP `429 Too Many Requests` (`COMMON_RATE_LIMITED` + header `Retry-After` + `details.retryAfterSeconds`, mặc định 10 req / 3600s).
3. **RBAC theo `FilePurpose` trên `POST /api/files`**:
   - Trả HTTP `403 Forbidden` (`AUTH_PERMISSION_REQUIRED`) nếu người dùng không có quyền ứng với mục đích file (`Avatar`, `MemoryImage`, `DatePlanCover`, `CoupleHeroBackground`, `SupportAttachment`).
4. **BOLA Guard trên `POST /api/reports` (`TargetType = User`)**:
   - Trả HTTP `404 Not Found` (`REPORT_TARGET_NOT_FOUND`) nếu người bị báo cáo không phải đối tác hiện tại/cũ hoặc người có tương tác lời mời ghép đôi.
5. **Giới hạn độ dài mật khẩu (`PasswordMaxLength = 128`)**:
   - `POST /api/auth/register` trả `400` (`VALIDATION_MAX_LENGTH`), `POST /api/auth/login` trả `401`, `POST /api/auth/change-password` trả `400` (`AUTH_CURRENT_PASSWORD_INVALID` / `VALIDATION_MAX_LENGTH`).

---

## 1. Ranh Giới Sở Hữu File (Bắt Buộc Tuân Thủ)

- **Được phép sửa / tạo mới**:
  - `src/FE/aura-of-intimacy/src/**`
  - `src/FE/aura-of-intimacy/public/**` *(cho asset cục bộ thay URL ảnh tạm)*
  - `src/FE/aura-of-intimacy/e2e/**`, `src/FE/aura-of-intimacy/playwright.config.ts`
  - `src/FE/aura-of-intimacy/tsconfig.json`, `vite.config.ts`, `package.json`, `package-lock.json`
  - `src/FE/aura-of-intimacy/README.md`, `src/FE/aura-of-intimacy/.env.example`
  - Báo cáo bàn giao tại `src/FE/AgentReport/*.md`
- **CẤM đụng chạm**:
  - `src/BE/**`
  - `docker-compose.yml`, `.env.example` (root), `.github/workflows/ci.yml`
  - `src/FE/aura-of-intimacy/nginx.conf`, `Dockerfile`, `.dockerignore`
  - `../new ux ui/**` *(chỉ đọc khi sang Đợt 4 `C4-FE-01`)*
- **Bảo toàn bắt buộc**:
  - Giữ `"strict": true` với `0` lỗi TypeScript (`npm run lint`).
  - Giữ `0` chunk `> 500 kB`, giữ nguyên `AdminConsole`/`ManagerConsole` chunk isolation cho `USER` thường, và giữ nguyên Guest Demo `0` request `/api/*` & `/hubs/*`.
  - Tuyệt đối không dùng `test.skip()`, `test.only()` hay mock auth production trong Playwright E2E.

---

## 2. Thứ Tự Công Việc Từ Trên Xuống Dưới

### ĐỢT 3 — P2 ĐỒNG BỘ CONTRACT v1.0.1, MỞ RỘNG E2E/UNIT TESTS & DỌN LỖI MINOR (Thực hiện Lượt 2)

#### [FE-P2-01] [MEDIUM] Đồng bộ Contract Handoff v1.0.1 (5 mã `*_CONCURRENCY_CONFLICT`, `PasswordMaxLength`, defensive guard)
- **File & dòng**:
  - `src/FE/aura-of-intimacy/src/api/adapters.ts:18-86` (`formatApiErrorMessage`)
  - `src/FE/aura-of-intimacy/src/components/LandingScreen.tsx` & `src/components/ChangePasswordModal.tsx`
  - `src/FE/aura-of-intimacy/src/components/manager/ManagerSupportTicketsView.tsx:327-353`
- **Yêu cầu cụ thể**:
  1. Trong `adapters.ts` (`formatApiErrorMessage`), bổ sung mapping tiếng Việt rõ ràng, thân thiện kèm hướng dẫn tải lại dữ liệu mới nhất cho toàn bộ các mã concurrency conflict mới & cũ:
     - `COUPLE_CONCURRENCY_CONFLICT`, `DATE_PLAN_CONCURRENCY_CONFLICT`, `FOOD_ITEM_CONCURRENCY_CONFLICT`, `MEMORY_CONCURRENCY_CONFLICT`, `FILE_CONCURRENCY_CONFLICT`, `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`, `REPORT_CONCURRENCY_CONFLICT`, `SUPPORT_TICKET_CONCURRENCY_CONFLICT`.
     - Bổ sung mapping thân thiện cho `AUTH_PERMISSION_REQUIRED` (403 upload/action) và `REPORT_TARGET_NOT_FOUND` (404 report user).
     - **Lưu ý bảo toàn E2E**: giữ nguyên chuỗi/hành vi hiện có của `PIGGY_GOAL_CONCURRENCY_CONFLICT` trong `PiggyBankScreen.tsx` và các test E2E `04-conflict-and-readonly-guards.spec.ts`.
  2. Gắn `maxLength={128}` (khớp BE `PasswordMaxLength = 128`) trên các ô nhập mật khẩu ở Đăng ký, Đặt lại mật khẩu và Đổi mật khẩu (`LandingScreen.tsx`, `ChangePasswordModal.tsx`).
  3. Tại `ManagerSupportTicketsView.tsx:330-332` và `:350-352`: bổ sung `setIsLoadingDetail(false);` ngay cạnh `loadSeqRef.current += 1;` để phòng thủ tuyệt đối không bao giờ treo spinner nếu một lượt tải detail đang bay đúng lúc đổi filter có bản nháp.
- **DoD**: Mọi mã lỗi mới từ Hotfix v1.0.1 hiển thị tiếng Việt tự nhiên, không rơi xuống thông báo tiếng Anh thô; không làm hỏng bất kỳ selector E2E nào.

#### [FE-P2-02] [HIGH — RELEASE GATE] Mở rộng Playwright E2E (Tablet `768x1024`, Deep-Link RBAC, HTTP `429`, `ChunkErrorBoundary`) & Unit Tests Core (Vitest)
- **File trọng tâm**:
  - `src/FE/aura-of-intimacy/e2e/06-bundle-and-responsive.spec.ts`
  - `src/FE/aura-of-intimacy/e2e/05-ops-rbac-and-governance.spec.ts`
  - Tạo mới (nếu cần): `src/FE/aura-of-intimacy/e2e/07-rate-limit-and-resilience.spec.ts`
  - Unit tests (khuyến nghị mạnh): `vitest` + `src/FE/aura-of-intimacy/src/**/*.test.ts` (`npm run test:unit`)
- **Yêu cầu cụ thể**:
  1. **Tablet `768x1024` (`e2e/06-bundle-and-responsive.spec.ts`)**:
     - Thêm kịch bản viewport iPad `768x1024` kiểm tra `0` tràn ngang (`scrollWidth <= clientWidth + 1`) và xác minh thanh điều hướng dưới cùng không che mất phần tử tương tác ở đáy viewport (đóng trọn `ADV-C3Q1-06`).
  2. **Deep-Link RBAC & Hash Sync (`e2e/05-ops-rbac-and-governance.spec.ts`)**:
     - Kiểm thử `USER` thường cold-load thẳng `/#/admin`, `/#/admin/users`, `/#/manager/reports` -> bị chặn hoàn toàn (không tải `AdminConsole`/`ManagerConsole` chunk, hash tự chuẩn hóa về `#/app/...`).
     - Kiểm thử `ADMIN` chuyển qua `#/admin/users` & `#/admin/roles` bằng hash trực tiếp và kiểm chứng khi gõ hash sub-tab không hợp lệ (`#/admin/khong-ton-tai`) thì hash tự quay về tab hợp lệ, không drift khỏi UI.
  3. **HTTP `429 Too Many Requests` (`Retry-After`) & `ChunkErrorBoundary` (`e2e/07-rate-limit-and-resilience.spec.ts`)**:
     - Kiểm thử giao diện khi nhận phản hồi `429` (`COMMON_RATE_LIMITED` + `Retry-After`) trên luồng thật hoặc controlled route test cho UI (không mock auth production; ưu tiên test endpoint rate-limit thật hoặc route-intercept có kiểm soát chỉ cho case 429/chunk-error và ghi rõ cách làm trong report) -> hiển thị thông báo tiếng Việt có số giây chờ, không văng màn hình trắng.
     - Kiểm thử `ChunkErrorBoundary` hiển thị fallback UI an toàn kèm nút tải lại khi dynamic import một lazy chunk gặp lỗi mạng.
  4. **Unit Tests Core (Vitest)**:
     - Cài `vitest` (chỉ trong `devDependencies`), thêm script `"test:unit": "vitest run"` vào `package.json`.
     - Viết unit tests cho logic cốt lõi đã từng có bug P0/P1:
       - `sessionManager.ts`: `runSingleFlightRefresh` dùng `authEpoch` (không bỏ `RT_2` khi `invalidateContext()` nổ), `isPasswordChangeInFlight()` trì hoãn thu hồi phiên, đọc lại `localStorage` bên trong lock.
       - `adapters.ts`: `formatApiErrorMessage` cho `429` (`Retry-After`) và toàn bộ 5 mã `*_CONCURRENCY_CONFLICT` mới.
       - `permissions.ts`: `parseWorkspaceHash`, `resolveDefaultWorkspace`, `canAccessAdminConsole`/`canAccessManagerConsole`.
- **DoD**: Toàn bộ Playwright E2E (từ 11 tăng lên >= 14–15 test cases) chạy `npm run test:e2e:isolated` PASS 100%, `0` skip, `DatingWebDb` nguyên vẹn; `npm run test:unit` PASS 100%.

#### [FE-P2-03] [MEDIUM] Dọn 10 lỗi Minor, Tối ưu Bundle Landing & Vệ sinh Repo FE
- **File & dòng đã kiểm chứng trên `main @ 7efb043`**:
  1. **CSV/JSON Blob revoke delay** (`src/components/admin/AdminAuditLogsView.tsx:99`): đổi `URL.revokeObjectURL(url);` thành `window.setTimeout(() => URL.revokeObjectURL(url), 1000);`.
  2. **Lazy-load `realtimeClient` / `@microsoft/signalr`** (`src/api/realtimeClient.ts` & `src/App.tsx`): chuyển sang nạp động `@microsoft/signalr` chỉ khi `connect` / có phiên đăng nhập thực sự để khách xem Landing & Guest Demo không phải tải sẵn `vendor-signalr` (`63.52 kB`).
  3. **Xóa gọi trùng `profileApi.getMe()`** (`src/App.tsx:446, 542`): tái sử dụng `meProfile` đã tải ở bước restore phiên thay vì gọi `GET /api/me` lần 2 ngay sau đó.
  4. **Ổn định `setInterval` OTP countdown** (`src/components/LandingScreen.tsx:396, 406`): không đặt state countdown trực tiếp vào dependency gây tạo/hủy `setInterval` lại mỗi giây (chỉ bật timer theo boolean `cooldown > 0` và giảm bằng functional updater `prev => Math.max(0, prev - 1)`).
  5. **Hardening `createConfetti`** (`src/components/FoodRouletteScreen.tsx:416-445`): thêm `el.style.pointerEvents = 'none'`, bỏ qua nếu `prefers-reduced-motion: reduce`, và lưu danh sách timeout/DOM nodes vào ref để cleanup sạch khi component unmount.
  6. **Bỏ hardcode `index === 1`** (`src/components/DatePlannerScreen.tsx:1010, 1615, 1642`): thay logic giả định hoạt động thứ 2 luôn là bước ăn uống/đang chọn bằng trạng thái/dữ liệu ngữ nghĩa thực của activity.
  7. **Rà soát `formatDateOnlyDisplay`** (`src/components/DashboardScreen.tsx:393`, `src/utils/dateTime.ts:19`): đảm bảo hiển thị ổn định cả khi `relationshipStartDate` rỗng/chưa ghép hoặc ở định dạng ISO/YYYY-MM-DD.
  8. **Nạp danh sách Role filter động** (`src/components/admin/AdminUsersView.tsx:289`): lấy danh sách role từ `adminApi.getRolesMatrix()` (khi user có quyền `CanManageRoles`, fallback danh sách mặc định nếu không) để lọc được cả Custom Roles do Admin tạo.
  9. **Phím tắt `J`/`K` tôn trọng modifier keys** (`src/components/manager/ManagerReportsQueueView.tsx:219-231`): bỏ qua sự kiện nếu `e.ctrlKey || e.metaKey || e.altKey` là `true`.
  10. **Vệ sinh cấu hình & thay 3 URL ảnh tạm Google CDN**:
      - `src/FE/aura-of-intimacy/package.json:26`: xóa `"vite": "^6.2.3"` bị trùng trong `dependencies` (giữ trong `devDependencies` và chạy `npm install --package-lock-only` hoặc cập nhật lockfile sạch).
      - `src/FE/aura-of-intimacy/.env.example`: xóa biến mẫu thừa `GEMINI_API_KEY` và `APP_URL`, chỉ giữ `VITE_API_BASE_URL` kèm chú thích chính xác cho Local & Docker.
      - `src/FE/aura-of-intimacy/README.md`: xóa chữ "prototype", đồng bộ kiến trúc, lệnh `lint`, `build`, `test:unit`, `test:e2e:isolated` của bản `v1.0.1`.
      - `src/App.tsx:216, 218` và `src/components/LandingScreen.tsx:1368`: thay 3 URL tạm `https://lh3.googleusercontent.com/aida-public/...` (có nguy cơ hết hạn/403 và bị ảnh hưởng CSP) bằng asset SVG/ảnh tĩnh lưu trực tiếp trong `src/FE/aura-of-intimacy/public/` (hoặc gradient CSS nghệ thuật nội bộ không phụ thuộc CDN ngoài).
- **DoD**: Cả 10 mục đều được xử lý sạch; `npm run lint` (`strict: true`) `0E`, `npm run build` `0E` / `0` chunk `> 500 kB`, bundle Landing giảm kích thước ban đầu nhờ lazy SignalR.

---

### ĐỢT 4 — PHASE 4 / v2.0 (CHỈ KÍCH HOẠT SAU KHI ĐỢT 3 ĐẠT & RELEASE v1.0.1)

- **[C4-FE-01] Áp dụng Gói UI/UX v2 (`../new ux ui/`) & Tái Cấu Trúc Modular (Strangler Fig)**:
  1. Design Tokens Bright Love-Themed chuẩn WCAG 2.2 AA (`#FFF8F9` / `#FFFFFF` / `#C81E4E`, contrast >= 4.5:1).
  2. Thay toàn bộ **5 `window.confirm()`** (`DatePlannerScreen`, `MemoryMapScreen`, `PiggyBankScreen`, `AdminRolesMatrixView`, `ManagerSupportTicketsView`) bằng `ConfirmDialog` chuẩn accessibility.
  3. Chuẩn hóa toàn bộ Modal/Drawer có `role="dialog"`, `aria-modal="true"`, Escape-to-close, focus trap; nối `htmlFor`/`id` cho `FieldLabel`; thêm `aria-label` cho mọi nút icon-only; đổi `<div>`/`<tr>` tương tác thành `<button>`.
  4. Việt hóa 100% UI: xóa `(Phase sau)` ở `NotificationsPanel.tsx`, xóa thuật ngữ/enum kỹ thuật hiển thị thô (`Idempotency-Key`, `Asia/Ho_Chi_Minh`, `CoupleOnly`, `Private`, `Draft`/`Planned`, tiền tố `[ERROR_CODE]`), cập nhật đồng bộ selector E2E.
  5. Tách cuốn chiếu từng file monolith sang `src/features/<module>/` (giữ E2E xanh sau từng bước): `LandingScreen.tsx` -> `DatePlannerScreen.tsx` -> `App.tsx` (gom 5 khối session teardown trùng lặp) -> `PiggyBankScreen.tsx` -> `FoodRouletteScreen.tsx` -> `DashboardScreen.tsx`.
  6. Gắn Sentry / Web Vitals vào `main.tsx` và `ChunkErrorBoundary.tsx`.
- **[C4-FE-02] UI Phase 4 Monetization** *(phụ thuộc `[C4-BE-01]` ĐẠT)*: Bảng giá `Plans`, hiển thị Quota Free/Premium, luồng thanh toán và quản lý gói `UserSubscriptions`.

---

## 3. Lệnh Kiểm Chứng Bắt Buộc (Agent FE Tự Chạy Trước Khi Nộp Report)

```powershell
Push-Location src/FE/aura-of-intimacy
npm run lint                  # Bắt buộc 0 Error với "strict": true
npm run test:unit             # Bắt buộc 100% PASS (Vitest unit tests)
npm run build                 # Bắt buộc 0 Error, 0 chunk > 500 kB
npm run test:e2e:isolated     # Bắt buộc 100% PASS (tất cả spec), 0 skip, DatingWebDb nguyên vẹn
Pop-Location
```

---

## 4. Quy Chuẩn Tạo Report `.md` Bắt Buộc

Sau khi hoàn tất **ĐỢT 3**, Agent FE **BẮT BUỘC** tạo báo cáo tại:
- `src/FE/AgentReport/RELEASE-GATE-v1.0.1-fe.md`

*(Khi sang Đợt 4 sau này: `src/FE/AgentReport/C4-FE-01-uiux-v2-migration.md` và `src/FE/AgentReport/C4-FE-02-monetization-fe.md`)*

### Mẫu cấu trúc bắt buộc của file Report `.md`
```markdown
# [RELEASE-GATE-v1.0.1] Báo Cáo Bàn Giao — AGENT FE

- Ngày/giờ (UTC+07:00): YYYY-MM-DD HH:mm
- Baseline commit (`HEAD`): 7efb043
- Trạng thái: READY FOR REVIEW
- Commit / Push: KHÔNG thực hiện (giữ nguyên working tree để Reviewer kiểm tra)

## 1. Bảng Trạng Thái Từng Đầu Việc
| Mã Task | Mức độ | File & Dòng đã sửa | Trạng thái (DONE / BLOCKED) | Tóm tắt nguyên nhân & cách sửa |
|---|---|---|---|---|

## 2. Kiểm Chứng Hợp Đồng & Hiệu Năng Bundle
- Đồng bộ 5 mã `*_CONCURRENCY_CONFLICT` + `PasswordMaxLength`: PASS
- Lazy-load `vendor-signalr` (không tải trên Landing / Guest Demo): PASS (ghi kích thước entry & chunk)
- Guest Demo `0` call `/api/*` & `/hubs/*` + Bundle chunk isolation (`0` chunk `> 500 kB`): PASS

## 3. Kết Quả Lint, Unit Test, Build & Playwright E2E Thực Tế (Copy nguyên số liệu thật)
- `npm run lint`: ...
- `npm run test:unit`: X / X Passed
- `npm run build`: ... (liệt kê kích thước entry & max chunk)
- `npm run test:e2e:isolated`: Y / Y Passed (+N test mới), 0 Failed, 0 Skipped, thời lượng, trạng thái `DatingWebDb`

## 4. Rủi Ro Còn Tồn / Mục BLOCKED (ghi trung thực)
...
```

---

## 5. Prompt Copy-Paste Giao Việc Cho Agent FE

### Prompt Lượt 2 (ĐỢT 3 — Release Gate v1.0.1, Mở Rộng E2E/Unit & Dọn Lỗi Minor)
```text
BẠN LÀ AGENT FRONTEND CHO DỰ ÁN DATINGWEB (src/FE/aura-of-intimacy).
Baseline hiện tại là nhánh main @ 7efb043 (Hotfix v1.0.1 BE/Ops & FE đã merge đầy đủ).
Đọc toàn bộ file: docs/next-phase-action-plan/FE_Action_Plan_Release_Gate_v1.0.1_and_Phase4.md (chú ý Mục 0: BE -> FE Contract Handoff).

PHẠM VI LƯỢT NÀY: Chỉ thực hiện ĐỢT 3 ([FE-P2-01], [FE-P2-02], [FE-P2-03]) đúng theo thứ tự từ trên xuống dưới. CHƯA làm ĐỢT 4 (CHƯA áp dụng ../new ux ui/ hay tách monolith lớn).

QUY TẮC BẮT BUỘC:
1. Tuân thủ tuyệt đối ranh giới file ở Mục 1 (KHÔNG sửa src/BE/**, docker-compose.yml, nginx.conf, Dockerfile, .dockerignore, ../new ux ui/**).
2. Giữ nguyên tsconfig "strict": true (0E), 0 chunk > 500 kB, AdminConsole/ManagerConsole chunk isolation, và Guest Demo zero-network.
3. Trong [FE-P2-02], mở rộng Playwright E2E (viewport 768x1024, deep-link RBAC #/admin/users & #/manager/reports, UI 429 Retry-After, ChunkErrorBoundary) và bổ sung Vitest unit tests (npm run test:unit) cho sessionManager, adapters, permissions. Không dùng test.skip()/test.only().
4. Tự chạy đầy đủ lệnh kiểm chứng ở Mục 3: npm run lint, npm run test:unit, npm run build, và npm run test:e2e:isolated (100% PASS, DatingWebDb ONLINE & 0 orphan DB).
5. Tạo báo cáo đầy đủ theo đúng mẫu Mục 4 tại: src/FE/AgentReport/RELEASE-GATE-v1.0.1-fe.md ở trạng thái READY FOR REVIEW để gửi Reviewer kiểm tra. TUYỆT ĐỐI KHÔNG tự git commit / git push.
```
