# DatingWeb — Kế Hoạch Sửa Lỗi Ưu Tiên (v1.0.1) & Lộ Trình Phase Tiếp Theo — AGENT FE

> **TRẠNG THÁI**: **ĐỢT 1 & ĐỢT 2 ĐÃ HOÀN TẤT 100% & MERGE VÀO `main` (`4639ea9` -> `7efb043`)**.  
> **Kế hoạch hoạt động hiện tại (Đợt 3 Release Gate v1.0.1 & Đợt 4 Phase 4 / v2.0)**: Chuyển sang [FE_Action_Plan_Release_Gate_v1.0.1_and_Phase4.md](./FE_Action_Plan_Release_Gate_v1.0.1_and_Phase4.md).

> **Dành riêng cho**: **Agent Frontend (`src/FE/aura-of-intimacy`)**  
> **Ngày lập**: 2027-01-01 (`Asia/Ho_Chi_Minh`)  
> **Baseline**: Nhánh `main` @ commit `9f13849` (sau Whole-Project `/code-reviewer` Audit)  
> **Nguyên tắc thực thi**: Làm đúng thứ tự **từ trên xuống dưới** (ưu tiên sửa hết lỗi Auth/Realtime/UI trước, **tuyệt đối không nhảy sang Đợt 4 / UI/UX v2 `../new ux ui/`** khi Đợt 1 & Đợt 2 chưa được Reviewer xác nhận `ĐẠT`). Sau mỗi đợt, **bắt buộc tạo file báo cáo `.md`** theo mẫu ở [Mục 4](#4-quy-chuẩn-tạo-report-md-bắt-buộc-sau-mỗi-đợt) và dừng ở trạng thái `READY FOR REVIEW` (**KHÔNG tự `git commit` / `git push`**).

---

## 1. Ranh Giới Sở Hữu File (Bắt Buộc Tuân Thủ)

- **Được phép sửa / tạo mới**:
  - `src/FE/aura-of-intimacy/src/**`
  - `src/FE/aura-of-intimacy/e2e/**`, `src/FE/aura-of-intimacy/playwright.config.ts`
  - `src/FE/aura-of-intimacy/tsconfig.json`, `vite.config.ts`, `package.json`, `package-lock.json`
  - `src/FE/aura-of-intimacy/README.md`, `src/FE/aura-of-intimacy/.env.example`
  - Báo cáo bàn giao tại `src/FE/AgentReport/*.md`
- **CẤM đụng chạm**:
  - `src/BE/**`
  - `docker-compose.yml`, `.env.example` (root), `.github/workflows/ci.yml`
  - `src/FE/aura-of-intimacy/nginx.conf`, `Dockerfile`, `.dockerignore` *(thuộc Agent BE / DevOps ở đợt này để tránh xung đột)*
  - `../new ux ui/**` *(chỉ đọc khi sang Đợt 4 `C4-FE-01`, không bao giờ sửa)*
- **Bảo toàn bắt buộc**:
  - Giữ nguyên 100% cơ chế Guest Demo isolation (`0` call `/api/*` & `/hubs/*`), `0` chunk `> 500 kB`, và `AdminConsole`/`ManagerConsole` không tải cho `USER` thường.
  - Không dùng `test.skip()` / `test.only()` hay hardcode mật khẩu/email thật trong `e2e/`.

---

## 2. Thứ Tự Công Việc Từ Trên Xuống Dưới

### ĐỢT 1 — P0 HOTFIX AUTH & SESSION (Làm đầu tiên — 3 HIGH lõi mất phiên)

#### [FE-P0-01] [HIGH] Sửa Race Condition mất Refresh Token mới (`RT_2`) trong `sessionManager.runSingleFlightRefresh`
- **File & dòng**:
  - `src/FE/aura-of-intimacy/src/api/sessionManager.ts:86-91, 315-345`
  - `src/FE/aura-of-intimacy/src/App.tsx:681, 864`
- **Root Cause**: `runSingleFlightRefresh` chống trùng refresh (`:315`) và kiểm tra trước khi lưu token mới (`:329`) bằng `this.generation`. Tuy nhiên `this.generation` tăng cả trên các thao tác **không phải đổi tài khoản** (`CoupleStateChanged` SignalR ở `App.tsx:681`, chuyển dropdown Lịch sử cặp đôi ở `App.tsx:864`, `setCoupleScopeKey` ở `sessionManager.ts:89`). Khi `invalidateContext()` nổ giữa lúc `POST /api/auth/refresh` đang bay: (1) request mới có thể bắn thêm 1 refresh trùng `RT_1`; (2) khi refresh đầu thành công (BE đã xoay `RT_1 → RT_2`), dòng 329 ném `AbortError` và **vứt bỏ `RT_2`**, để lại `RT_1` đã bị tiêu thụ trong `localStorage` → request tiếp theo kích hoạt reuse detection thu hồi cả phiên.
- **Yêu cầu sửa**:
  1. Đổi khóa single-flight (`refreshPromise` / `refreshAuthEpoch`) và kiểm tra hậu-refresh sang **`this.authEpoch`** + `currentAfter.user.id === capturedUserId` (chỉ tăng khi logout / đổi user, không bị ảnh hưởng bởi `invalidateContext()`).
  2. Sửa luôn lỗi TS strict `TS2454` tại `sessionManager.ts:337` (khai báo `let promise: Promise<StoredAuthSession>;` trước khi gán IIFE để tránh TDZ nếu `performRefresh` ném lỗi đồng bộ).
- **DoD**: Khi `invalidateContext()` chạy song song với refresh, token mới `RT_2` vẫn được lưu sạch sẽ và không bắn request refresh trùng.

#### [FE-P0-02] [HIGH] Bảo vệ request `changePassword` không bị hủy ngang bởi background request nhận 401
- **File & dòng**:
  - `src/FE/aura-of-intimacy/src/api/client.ts:184-191, 312-319, 410-412`
  - `src/FE/aura-of-intimacy/src/api/sessionManager.ts:49-72, 138, 196-214`
  - `src/FE/aura-of-intimacy/src/components/ChangePasswordModal.tsx:130-151`
- **Root Cause**: `sessionManager.isPasswordChangeInFlight()` hiện chỉ được kiểm trong SignalR handler (`App.tsx:775`), **không** được kiểm trong `client.ts` hay `sessionManager.clearAuthSession()`. Trong khi `createTrackedAbortController` luôn đưa controller vào `this.authControllers` (`:138`) và `clearAuthSession()` abort sạch `authControllers`. Nếu một request nền (ví dụ `refreshUnreadCount` hoặc load ảnh) nhận `401` đúng lúc BE vừa rotate `SecurityStamp` cho `changePassword`, refresh fail sẽ gọi `clearAuthSession()` và **abort luôn HTTP 200 của `changePassword`**, làm văng lỗi thay vì luồng đổi mật khẩu thành công.
- **Yêu cầu sửa**: Kiểm tra `sessionManager.isPasswordChangeInFlight()` trong các nhánh 401/refresh-fail của `client.ts` (và/hoặc ngay trong `clearAuthSession()`): khi đang đổi mật khẩu, hoãn việc dọn phiên sang `deferSessionRevoke` và tuyệt đối không abort request `changePassword`.
- **DoD**: Request nền nhận 401 giữa lúc `changePassword` đang bay không thể cắt ngang phản hồi 200 của `changePassword`.

#### [FE-P0-03] [HIGH] Xóa trạng thái đăng nhập nửa vời (zombie token) & fallback `permissions: []`
- **File & dòng**:
  - `src/FE/aura-of-intimacy/src/components/LandingScreen.tsx:666-679`
  - `src/FE/aura-of-intimacy/src/App.tsx:617-656`
- **Root Cause**:
  1. `LandingScreen.completeAuthentication` gọi `sessionManager.setAuthSession(tokens)` (ghi `aura_auth_session_v1` vào `localStorage`) **trước** khi `await profileApi.getMe()` xong → nếu `getMe()` lỗi (5xx/429/mạng), UI vẫn ở màn hình Login nhưng `localStorage` bị kẹt token mồ côi (khóa luôn cả Demo mode).
  2. `App.handleAuthenticated` bắt lỗi `authApi.me()` bằng cách set `permissions: []` rồi vẫn bật `isAuthenticated = true` → cả `canUseUserApp`, `canAccessManagerConsole`, `canAccessAdminConsole` đều `false`, nhốt user ở shell rỗng không có nút thử lại.
- **Yêu cầu sửa**:
  1. Trong `completeAuthentication`: nếu `profileApi.getMe()` thất bại → rollback `sessionManager.clearAuthSession()` và hiển thị thông báo lỗi rõ ràng để user thử lại.
  2. Trong `handleAuthenticated`: nếu `authApi.me()` thất bại → không set `permissions: []`; chuyển sang trạng thái `restoreError` có nút **"Thử tải lại"** và **"Đăng xuất"**.
- **DoD**: Không bao giờ tồn tại token mồ côi trong `localStorage` hoặc shell rỗng khi `/api/me` hay `/api/auth/me` lỗi.

---

### ĐỢT 2 — P1 REALTIME, MULTI-TAB, CHỐNG RACE UI, PAGINATION, RESPONSIVE & STRICT TS

#### [FE-P1-01] [HIGH] Kích hoạt lại `reconnectListeners` khi SignalR phục hồi sau `onclose` (> 26.5 giây)
- **File & dòng**: `src/FE/aura-of-intimacy/src/api/realtimeClient.ts:34-35, 161-192`
- **Root Cause**: `this.reconnectListeners` chỉ gọi trong `hubConnection.onreconnected` (chỉ chạy trong 26.5s retry mặc định). Khi mất mạng `> 26.5s`, SignalR rơi vào `onclose` → `scheduleInitialRetry` → `startInternal` dựng `HubConnection` mới và `start()` thành công nhưng **không bao giờ báo `reconnectListeners`** → mất đồng bộ vĩnh viễn cho đến khi bấm F5.
- **Yêu cầu sửa**: Giữ cờ `hadPriorDisconnect` (đặt `true` khi `onclose` kích hoạt retry); khi `hubConnection.start()` thành công ở `startInternal` với `hadPriorDisconnect === true`, đặt lại cờ và gọi tất cả `this.reconnectListeners`.

#### [FE-P1-02] [HIGH] Đồng bộ đổi tài khoản đa tab & khóa Refresh đa tab (`navigator.locks`)
- **File & dòng**:
  - `src/FE/aura-of-intimacy/src/App.tsx:846-850`
  - `src/FE/aura-of-intimacy/src/api/sessionManager.ts:164-194, 291-346`
- **Yêu cầu sửa**:
  1. Trong `handleStorage` (`App.tsx:847`), không chỉ kiểm `event.newValue === null`; parse `event.newValue` và nếu `user.id` khác `currentAuthUserId` thì buộc reset state React + nạp lại phiên user mới.
  2. Bọc `runSingleFlightRefresh` trong `navigator.locks.request('aura_auth_refresh', ...)` (có fallback nếu browser không hỗ trợ) và đọc lại `localStorage` bên trong lock trước khi gọi `/api/auth/refresh` để tránh 2 tab gửi trùng 1 `refreshToken`.

#### [FE-P1-03] [MEDIUM] Gắn `AbortController` + Sequence Guard chống Stale Response trên 7 màn hình
- **File & dòng**:
  - `src/components/PiggyBankScreen.tsx:176-212, 358-361` (`loadGoalDetailAndTransactions`)
  - `src/components/DatePlannerScreen.tsx:203-226` (`loadPlanDetail`)
  - `src/components/NotificationsPanel.tsx:90-133` (`loadNotifications`, `loadSettings`)
  - `src/components/SupportCenterScreen.tsx:105-122` (`loadTicketDetail`)
  - `src/components/admin/AdminUsersView.tsx:84-98` (`loadDetail`)
  - `src/components/manager/ManagerReportsQueueView.tsx:94-110` (`loadDetail`)
  - `src/components/manager/ManagerSupportTicketsView.tsx:81-94` (`loadDetail`)
- **Yêu cầu sửa**: Chuẩn hóa cùng pattern `AbortController` + `loadSeqRef` như `MemoryMapScreen.tsx`: hủy request cũ khi đổi item/filter hoặc unmount, chỉ `setState` khi `seq === loadSeqRef.current` (ngăn bấm nhanh Item A → Item B bị response cũ của A đè lên form B).

#### [FE-P1-04] [MEDIUM] Bổ sung Pagination cho 4 hàng đợi Ops/Support & sửa vòng lặp re-fetch `SupportCenterScreen`
- **File & dòng**:
  - `src/components/SupportCenterScreen.tsx:86-103, 129, 140-166`
  - `src/components/manager/ManagerReportsQueueView.tsx:74-75`
  - `src/components/manager/ManagerSupportTicketsView.tsx:60-61`
  - `src/components/admin/AdminDisconnectionQueueView.tsx:30-31`
- **Yêu cầu sửa**:
  1. Bỏ `selectedTicketId` khỏi dependency array của `loadTickets` (`SupportCenterScreen.tsx:103`, dùng ref hoặc functional setter) để không gọi thừa `GET /api/support-tickets/my` và không teardown/re-subscribe SignalR mỗi lần click ticket.
  2. Thay `pageNumber: 1` cố định bằng state phân trang + UI điều hướng (`Trước / Sau` hoặc `Tải thêm`) đọc đúng `totalPages` / `hasNextPage` giống `AdminUsersView` & `AdminAuditLogsView`.

#### [FE-P1-05] [MEDIUM] Vá đồng bộ Ops Console (Notification jump, SignalR queue, 409 reload, `hashchange`, Mobile Ops Switcher & `LandingScreen` dep)
- **File & dòng**:
  - `src/App.tsx:963-972, 1142-1146, 1551-1644`
  - `src/components/manager/ManagerConsole.tsx:51-54` & `src/components/admin/AdminConsole.tsx`
  - `src/components/manager/ManagerReportsQueueView.tsx:147-230` & `ManagerSupportTicketsView.tsx:121-158`
  - `src/components/admin/AdminOverviewView.tsx:127, 140, 153` & `AdminDisconnectionQueueView.tsx`
  - `src/components/LandingScreen.tsx:544-572`
- **Yêu cầu sửa**:
  1. Sync `initialSubTab` qua `useEffect` (kèm nonce nếu click lặp) trong `ManagerConsole` & `AdminConsole` để click thông báo ticket nhảy đúng tab.
  2. Subscribe `realtimeClient` cho `ReportUpdated`, `SupportTicketUpdated`, `AdminQueueChanged` trong các hàng đợi Manager/Admin.
  3. Khi Manager gặp `409 Conflict` khi cập nhật Report/Ticket → tự reload `detail` lấy `rowVersion` mới nhất + hiển thị cảnh báo rõ ràng (không kẹt trên `rowVersion` cũ).
  4. Kiểm tra quyền trong `handleSwitchWorkspace` (`App.tsx:963`) và thẻ KPI `AdminOverviewView` (không cho bấm sang tab không có quyền); gắn `window.addEventListener('hashchange', ...)`; thêm nút chuyển `Manager` / `Admin Console` vào mobile drawer (`App.tsx:1551-1644`).
  5. Thêm `currentUserId` vào dependency array ở `LandingScreen.tsx:572` để listener `InvitationChanged` luôn kích hoạt khi `profile` về sau `isAuthenticated`.

#### [FE-P1-06] [MEDIUM] Sửa lỗi cắt đáy Tablet (`768px–1023px`) & chiều cao Mobile `MemoryMapScreen`
- **File & dòng**:
  - `src/FE/aura-of-intimacy/src/App.tsx:1416, 1647, 1668`
  - `src/FE/aura-of-intimacy/src/components/ops/OpsShell.tsx:108, 197`
  - `src/FE/aura-of-intimacy/src/components/MemoryMapScreen.tsx:545`
- **Yêu cầu sửa**:
  1. Sửa `App.tsx:1647`: `pb-28 md:pb-12` → `pb-28 lg:pb-12` (khớp `lg:hidden` ở `:1668`, chấm dứt cắt ~64px đáy màn hình trên iPad/tablet `768px–1023px`); đổi `h-screen` → `h-dvh` tại `App.tsx:1416` và `OpsShell.tsx:108`.
  2. Sửa `MemoryMapScreen.tsx:545`: bỏ `h-[620px]` cứng trên mobile, dùng `lg:h-[620px]` và bố cục dọc thoải mái dưới `1024px`.
  3. Sửa `OpsShell.tsx:197`: mobile drawer luôn hiện đủ nhãn chữ bất kể `collapsed === true` ở desktop.

#### [FE-P1-07] [MEDIUM] Bật `"strict": true` trong `tsconfig.json` + sửa mất ảnh multi-upload & dirty state RBAC
- **File & dòng**:
  - `src/FE/aura-of-intimacy/tsconfig.json:1-26` → thêm `"strict": true`.
  - `src/FE/aura-of-intimacy/src/api/client.ts:105` → sửa lỗi `TS7053` trên `rawJson.errors`.
  - `src/FE/aura-of-intimacy/src/components/MemoryFormModal.tsx:130-140` → append từng ảnh vào state ngay khi mỗi ảnh upload xong (không làm mất ảnh 1 nếu ảnh 2 lỗi).
  - `src/FE/aura-of-intimacy/src/components/admin/AdminRolesMatrixView.tsx:99-104` → gọi `await load()` trong `finally` để đồng bộ lại trạng thái sau partial failure.

---

### ĐỢT 3 — P2 MỞ RỘNG E2E & DỌN LỖI MINOR v1.0.1 (Làm sau khi Đợt 1 & 2 ĐẠT)

- **[FE-P2-01] Mở rộng Playwright E2E & Unit Tests**:
  1. Bổ sung viewport **iPad `768x1024`** trong `e2e/06-bundle-and-responsive.spec.ts` (assert `0` tràn ngang và không bị bottom nav che khuất — chốt `ADV-C3Q1-06`).
  2. Bổ sung test truy cập trực tiếp `#/admin/users`, `#/admin/roles`, `#/manager/reports` và cold-load `#/admin` cho `USER` thường trong `e2e/05-ops-rbac-and-governance.spec.ts`.
  3. Bổ sung test giao diện HTTP `429` (`Retry-After`) và `ChunkErrorBoundary` fallback; cân nhắc thêm unit test (Vitest) cho `sessionManager.ts`, `client.ts`, `adapters.ts`, `permissions.ts`.
- **[FE-P2-02] Dọn lỗi Minor & Vệ sinh FE**:
  1. Trì hoãn `URL.revokeObjectURL(url)` 1 giây trong `AdminAuditLogsView.tsx:92-99`.
  2. Lazy-load `realtimeClient` chỉ khi đã đăng nhập (bỏ preload `vendor-signalr` 63.5 kB ở màn hình Landing khách).
  3. Xóa gọi trùng `profileApi.getMe()` lần 2 (`App.tsx:516, 534`); sửa dependency `setInterval` mỗi giây (`LandingScreen.tsx:393-411`); thêm `pointerEvents = 'none'` + cleanup timeout & `prefers-reduced-motion` cho `createConfetti` (`FoodRouletteScreen.tsx:416-443`); bỏ hardcode `index === 1` (`DatePlannerScreen.tsx:975`); sửa `formatDateOnlyDisplay` tại `DashboardScreen.tsx:138`; bỏ hardcode danh sách role filter trong `AdminUsersView.tsx:249-253`; bỏ qua phím tắt `J`/`K` khi giữ `Ctrl`/`Meta`/`Alt` (`ManagerReportsQueueView.tsx:130-142`).
  4. Xóa `"vite"` bị trùng trong `dependencies` của `package.json`, xóa `GEMINI_API_KEY`/`APP_URL` thừa trong `src/FE/aura-of-intimacy/.env.example`, cập nhật `src/FE/aura-of-intimacy/README.md` (xóa chữ "prototype"), thay thế URL ảnh tạm `lh3.googleusercontent.com/aida-public/...` (`App.tsx:214-216`, `LandingScreen.tsx:1355`).

---

### ĐỢT 4 — PHASE TIẾP THEO (CHẶNG 4 / v2.0 — CHỈ KÍCH HOẠT SAU RELEASE v1.0.1)

- **[C4-FE-01] Áp dụng Gói UI/UX v2 (`../new ux ui/`) & Tái Cấu Trúc Modular (Strangler Fig)**:
  1. Design Tokens Bright Love-Themed WCAG 2.2 AA (`#FFF8F9` / `#FFFFFF` / `#C81E4E`, contrast >= 4.5:1).
  2. Thay toàn bộ **5 `window.confirm()`** (`DatePlannerScreen.tsx:828`, `MemoryMapScreen.tsx:450`, `PiggyBankScreen.tsx:487`, `AdminRolesMatrixView.tsx:137`, `ManagerSupportTicketsView.tsx:111`) bằng `ConfirmDialog` chuẩn accessibility.
  3. Chuẩn hóa toàn bộ Modal/Drawer có `role="dialog"`, `aria-modal="true"`, Escape-to-close, focus trap; nối `htmlFor`/`id` cho `FieldLabel`; thêm `aria-label` cho mọi nút icon-only; đổi `<div>`/`<tr>` tương tác thành `<button>`.
  4. Việt hóa 100%: xóa `(Phase sau)` ở `NotificationsPanel.tsx:487-489`, xóa thuật ngữ/enum kỹ thuật (`Idempotency-Key`, `Asia/Ho_Chi_Minh`, `CoupleOnly`, `Private`, `Draft`/`Planned`, `[ERROR_CODE]` — nhớ cập nhật song song selector E2E).
  5. Tách cuốn chiếu từng file monolith sang `features/<module>/` (giữ Playwright E2E xanh sau từng bước): `LandingScreen.tsx` (2.569L) → `DatePlannerScreen.tsx` (2.277L) → `App.tsx` (1.787L, gom 5 khối session teardown trùng lặp) → `PiggyBankScreen.tsx` (1.536L) → `FoodRouletteScreen.tsx` (1.156L) → `DashboardScreen.tsx` (1.041L).
  6. Gắn Sentry / Web Vitals vào `main.tsx` và `ChunkErrorBoundary.tsx:82`.
- **[C4-FE-02] UI Phase 4 Monetization** *(phụ thuộc `C4-BE-01` ĐẠT)*: Bảng giá `Plans`, hạn mức Quota Free/Premium, checkout thanh toán và quản lý gói `UserSubscriptions`.

---

## 3. Lệnh Kiểm Chứng Bắt Buộc (Agent FE Tự Chạy Trước Khi Nộp Report)

```powershell
cd src/FE/aura-of-intimacy
npm run lint                  # Bắt buộc 0 Error với "strict": true
npm run build                 # Bắt buộc 0 Error, 0 chunk > 500 kB
npm run test:e2e:isolated     # Bắt buộc 100% PASS (6 specs), 0 skip, DatingWebDb nguyên vẹn
```

---

## 4. Quy Chuẩn Tạo Report `.md` Bắt Buộc Sau Mỗi Đợt

Mỗi khi hoàn tất 1 đợt, Agent FE **BẮT BUỘC** tạo 1 file báo cáo Markdown theo đúng đường dẫn:
- Xong Đợt 1 + Đợt 2 (Hotfix v1.0.1): `src/FE/AgentReport/HOTFIX-v1.0.1-fe.md`
- Xong Đợt 3 (Release Gate v1.0.1): `src/FE/AgentReport/RELEASE-GATE-v1.0.1-fe.md`
- Xong Đợt 4 (`C4-FE-01`): `src/FE/AgentReport/C4-FE-01-uiux-v2-migration.md`
- Xong Đợt 4 (`C4-FE-02`): `src/FE/AgentReport/C4-FE-02-monetization-fe.md`

### Mẫu cấu trúc bắt buộc của file Report `.md`
```markdown
# [<MÃ-ĐỢT>] Báo Cáo Bàn Giao — AGENT FE

- Ngày/giờ (UTC+07:00): YYYY-MM-DD HH:mm
- Baseline commit (`HEAD`): <hash>
- Trạng thái: READY FOR REVIEW
- Commit / Push: KHÔNG thực hiện (giữ nguyên working tree để Reviewer kiểm tra)

## 1. Bảng Trạng Thái Từng Đầu Việc
| Mã Task | Mức độ | File & Dòng đã sửa | Trạng thái (DONE / BLOCKED) | Tóm tắt nguyên nhân & cách sửa |
|---|---|---|---|---|

## 2. Kiểm Chứng Hợp Đồng & Không Regression
- `tsconfig.json` `"strict": true`: PASS / lỗi đã sửa
- Guest Demo `0` call `/api/*` & `/hubs/*`: PASS
- Bundle chunk isolation (`AdminConsole`/`ManagerConsole` không tải cho `USER`, `0` chunk `> 500 kB`): PASS (ghi max chunk kB)
- Ghi chú phụ thuộc BE (nếu có): ...

## 3. Kết Quả Lint, Build & Playwright E2E Thực Tế (Copy nguyên số liệu thật)
- `npm run lint`: ...
- `npm run build`: ... (kích thước entry & max chunk)
- `npm run test:e2e:isolated`: X / X Passed, 0 Failed, 0 Skipped, thời lượng, trạng thái `DatingWebDb`

## 4. Rủi Ro Còn Tồn / Mục BLOCKED (nếu có, ghi trung thực)
...
```

---

## 5. Prompt Copy-Paste Giao Việc Cho Agent FE

### Prompt Lượt 1 (Đợt 1 + Đợt 2 — Hotfix v1.0.1)
```text
BẠN LÀ AGENT FRONTEND CHO DỰ ÁN DATINGWEB (src/FE/aura-of-intimacy).
Đọc toàn bộ file: docs/next-phase-action-plan/FE_Action_Plan_Hotfix_v1.0.1_and_Next_Phase.md.

PHẠM VI LƯỢT NÀY: Chỉ thực hiện ĐỢT 1 ([FE-P0-01]..[FE-P0-03]) và ĐỢT 2 ([FE-P1-01]..[FE-P1-07]) đúng theo thứ tự từ trên xuống dưới. CHƯA làm Đợt 3 và Đợt 4 (CHƯA áp dụng ../new ux ui/).

QUY TẮC BẮT BUỘC:
1. Sửa dứt điểm Đợt 1 (P0 Auth/Session) trước rồi mới sang Đợt 2 (P1 Realtime, Multi-Tab, AbortController, Pagination, Ops Console, Tablet Responsive, Strict TS).
2. Tuân thủ tuyệt đối ranh giới file ở Mục 1 (KHÔNG sửa src/BE/**, docker-compose.yml, nginx.conf, Dockerfile, .dockerignore).
3. Giữ nguyên 0 chunk > 500 kB, AdminConsole/ManagerConsole chunk isolation, và Guest Demo zero-network.
4. Tự chạy đầy đủ lệnh kiểm chứng ở Mục 3: npm run lint (0E với strict: true), npm run build (0E, 0W > 500 kB), và npm run test:e2e:isolated (100% PASS, 0 skip).
5. Tạo báo cáo đầy đủ theo đúng mẫu Mục 4 tại: src/FE/AgentReport/HOTFIX-v1.0.1-fe.md ở trạng thái READY FOR REVIEW để gửi Reviewer kiểm tra. TUYỆT ĐỐI KHÔNG tự git commit / git push.
```
