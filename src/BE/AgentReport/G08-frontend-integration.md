# G08 Tích hợp Frontend (FE Integration)

## Thông tin bàn giao

- Ngày/giờ và timezone: 28/11/2026 16:05 (Asia/Ho_Chi_Minh, UTC+7)
- Agent/task/lượt: Antigravity / G08 FE / Lượt 1
- Branch/worktree: `g08-frontend-integration-tom` (tạo từ `g07-dashboard-notifications-tom` @ `8feef01`)
- Baseline commit và dependency đã review:
  - Commit baseline hiện tại: `8feef01` (`feat(be): implement G07 Dashboard and Notification API`), trước đó `e0ec374` (`G06 Piggy Bank`), `5a9c2f3` (`G05 Date Planner` + workspace `G03`/`G04`).
  - Lưu ý trạng thái dependency trong `AgentReport/INDEX.md`: `G00`–`G05` đang ở `CẦN SỬA ➔ Chờ re-review`, `G06` và `G07` đang ở `READY FOR REVIEW / Chưa review`. Agent tiếp tục G08 theo `/goal` prompt trên nền API đã commit ở `g07-dashboard-notifications-tom` và ghi rõ các phát hiện dependency tại mục **Vấn đề còn mở**.
- Commit của task hoặc đường dẫn/phạm vi working diff: Thay đổi ở `src/FE/aura-of-intimacy/` + report/evidence `src/BE/AgentReport/` trên nhánh `g08-frontend-integration-tom`.
- Trạng thái thực hiện: READY FOR REVIEW
- Review của Codex: Chưa review. Agent không tự điền Đạt.

## Kết quả và phạm vi

- Đã tích hợp toàn bộ frontend React/Vite (`src/FE/aura-of-intimacy`) với API backend Phase 1 & Phase 2 (`Auth`, `Profile / Aura ID`, `Couple Invitations`, `Couple Lifecycle / Disconnection / History`, `Dashboard`, `Files`, `Memory Map`, `Food Roulette`, `Date Planner`, `Piggy Bank`, `Notifications & Notification Settings`) mà không thay đổi ngôn ngữ thiết kế hay layout gốc.
- Người dùng cuối có thể: đăng nhập/đăng ký, tìm Aura ID, gửi/hủy/nhận/từ chối lời mời ghép đôi, yêu cầu hủy ghép đôi (xem deadline 72 giờ, hết hạn 7 ngày, rút yêu cầu, escalate sau quá hạn/từ chối, cooldown 7 ngày `nextAllowedAt`), chuyển phạm vi xem cặp đôi lịch sử ở chế độ chỉ đọc (`#couple-history-selector`), quản lý hồ sơ & ảnh riêng tư (`blob:` URL qua Bearer fetch), xem Dashboard & cột mốc thực từ server, quản lý kỷ niệm `Visited`/`Wishlist` với quyền `CoupleOnly`/`Private`, quay Food Roulette lấy kết quả từ server trước khi animation, quản lý nhiều kế hoạch hẹn hò từ empty state đến `Done` + nhật ký đa ghi chú, theo dõi nhiều hũ Heo Đất với `Contribution`/`Withdrawal`/`Adjustment` và xử lý xung đột `409 RowVersion`, cũng như nhận/đọc/cấu hình thông báo.
- Phase 3 (`Report` / `SupportTicket` / `Admin` / `Manager`) không triển khai trong FE User App, giữ đúng phạm vi Phase 1–2.

| Requirement/decision/UC/AC | API/flow | Đã làm | Chưa làm/sai lệch |
|---|---|---|---|
| D01 / Auth & Single-flight Refresh | `POST /api/auth/login`, `register`, `verify-email`, `logout`, `logout-all`, `refresh`, `GET /api/auth/me` | Tách `sessionManager` + single-flight `runSingleFlightRefresh` chống gọi song song làm `409 AUTH_REFRESH_TOKEN_REUSED`; kiểm tra đồng thời `/api/auth/me` & `/api/me` khi khôi phục phiên. | Browser E2E không chạy SMTP thật; đăng ký/OTP dùng tài khoản test đã confirm email từ fixture DB cô lập. |
| D02 / Couple Lifecycle, Disconnection & History | `GET /api/couples/current`, `/history`, `/{id}`, `disconnection-requests`, `withdraw`, `respond`, `escalate` | `GET /api/couples/current` quyết định `isConnected`; nút quay lại màn ghép đôi chỉ điều hướng; hiển thị hạn phản hồi 72h, hạn 7 ngày, `canWithdraw`, `canEscalate`, cooldown `nextAllowedAt`, danh sách lịch sử và chế độ chỉ đọc `#couple-history-selector`. | Escalate sau 72h quá hạn và Admin review cooldown được phủ ở BE integration (`G02`); browser E2E chạy theo đồng hồ thực nên test trực tiếp bước short-reason 400, withdraw và mutual approve. |
| D03 / Private Files & Memory Map | `POST /api/files`, `GET /api/files/{id}/content`, `GET/POST/PUT/DELETE /api/memories`, `favorite` | Upload file theo purpose (`Avatar`, `MemoryImage`, `DatePlanCover`); component `AuthImage` + hook `useAuthBlobUrl` dùng `acquireBlobSlot` an toàn với React 19 StrictMode & unmount để fetch `blob:` URL kèm Bearer token và tự revoke khi đổi ngữ cảnh/unmount; memory không có GPS hiển thị `"Chưa có GPS (Unknown)"` và chỉ tính tọa độ SVG trang trí khi hiển thị pin, tuyệt đối không bịa lat/lon gửi server. | Không phát hiện sai lệch FE. |
| D04 / Food Roulette Server-First & Idempotency | `GET /api/food-categories`, `GET/POST/PUT/DELETE /api/food-items`, `POST/GET /api/food-roulette/spins` | Loại bỏ `Math.random()` ở auth mode; gọi `POST /api/food-roulette/spins` trước khi xoay wheel (`wheelCanvas`), hỗ trợ lọc theo category + note, lưu `Idempotency-Key` UUID v4 khi gặp lỗi mạng/5xx để user bấm `"Thử lại cùng lượt quay"` (không tự động retry). | Vì BE CORS `Program.cs` chưa khai báo `.WithExposedHeaders("X-Cache-Lookup")`, FE cross-origin đọc header replay là `null` nên hiển thị kết quả đúng từ payload replay nhưng badge `"Kết quả khôi phục theo Idempotency-Key"` chỉ hiện khi same-origin hoặc CORS expose header (xem mục Vấn đề còn mở). |
| D05 / Date Planner Empty State, Multi-Plan, Checklist & Diary | `GET/POST/PUT /api/date-plans`, `/status`, `/activities`, `/checklist-items`, `/diary-notes` | Bổ sung nút tạo ở empty state (`#btn-empty-create-date-plan`), thanh chọn/lọc nhiều plan, budget + currency pair, giờ `HH:mm:ss` theo `Asia/Ho_Chi_Minh`, `DatePlanCover` upload, checklist CRUD hiển thị `progressPercent` từ server, chuyển trạng thái D05 và nhật ký đa ghi chú `CoupleOnly`/`Private` (chỉ tác giả thấy nút sửa/xóa khi `Done`). | Không phát hiện sai lệch FE. |
| D06 / Piggy Bank Multi-Goal, Ledger & 409 Conflict | `GET/POST/PUT /api/piggy-bank/goals`, `/archive`, `GET/POST .../transactions` | Hỗ trợ đa mục tiêu, khóa sửa tiền tệ sau khi phát sinh giao dịch, `Contribution`/`Withdrawal`/`Adjustment` + `adjustmentDirection` + `note` bắt buộc; giữ `Idempotency-Key` trên lỗi mơ hồ; khi `409 PIGGY_GOAL_CONCURRENCY_CONFLICT` tải lại cả danh sách + chi tiết goal và hiển thị hộp cảnh báo + nút `#btn-confirm-piggy-conflict` bắt buộc user xác nhận, tuyệt đối không auto-retry với `rowVersion` mới. | Cũng chịu ảnh hưởng BE CORS `X-Cache-Lookup` như D04 đối với badge thông báo replay trên response header. |
| D07 / Dashboard & Notifications | `GET /api/dashboard`, `GET /api/notifications`, `mark-read`, `read-all`, `GET/PUT /api/me/notification-settings` | Hiển thị `daysTogether`, `summaries`, `upcomingMilestones` (trạng thái rỗng `"Chưa có cột mốc nào trong 90 ngày tới."` khi `[]`), drawer Thông báo có lọc `Tất cả`/`Chưa đọc`/`Đã đọc`, phân trang, đọc từng tin / đọc tất cả, tab Cài đặt thông báo (`reminderTime` `HH:mm:ss`). | G07 backend integration tests còn 2/3 fail do lệch `FakeTime` (xem mục Vấn đề còn mở). |
| Demo Isolation & Context Switch Guard | `sessionManager`, `App.tsx`, các screen | Purge toàn bộ key `aura_*` cũ ngoài 3 key v1 hợp lệ; user thật tuyệt đối không ghi shared couple data hoặc ảnh binary vào `localStorage`; Demo mode dùng key tách biệt `aura_demo_mode_v1` + `aura_demo_state_v1` (tự dọn khi login tài khoản thật); đổi user/couple/logout tăng `contextGeneration`, abort request in-flight, revoke `blob:` URL và chặn late `setState`. | Không phát hiện sai lệch FE. |

## Thay đổi code và contract

| File | Lý do | File dùng chung? |
|---|---|---|
| `src/FE/aura-of-intimacy/src/api/types.ts` | Định nghĩa đầy đủ DTO, envelope, `PagedResult`, `ApiRequestError` khớp `DatingWeb.Contracts` | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/api/sessionManager.ts` | Quản lý `contextGeneration`, `AbortController`, single-flight refresh, purge `localStorage` cũ, tách key Demo, slot ref-counting cho `blob:` URL | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/api/client.ts` | HTTP client thống nhất, parse lỗi RFC7807 + `ApiEnvelope`, retry chỉ cho `GET`/`HEAD` hoặc request gắn `Idempotency-Key` hợp lệ khi retry chủ động, tải private file kèm Bearer | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/api/endpoints.ts` | Typed wrappers cho 11 nhóm endpoint BE | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/api/adapters.ts` | Adapter chuyển DTO BE sang view state FE, định dạng lỗi `nextAllowedAt`, `formatMoney`, `formatMemoryGpsLabel`, deterministic SVG pin | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/utils/dateTime.ts` | Chuẩn hóa `DateOnly` `YYYY-MM-DD`, chuyển UTC datetime sang `Asia/Ho_Chi_Minh`/local, format `HH:mm:ss` | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/utils/idempotency.ts` | Sinh UUID v4, canonicalize payload, bảo toàn `Idempotency-Key` cho attempt chưa rõ kết quả | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/hooks/useAuthBlobUrl.ts` | Hook tải & tự release `blob:` URL theo `contextGeneration` và unmount | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/components/AuthImage.tsx` | Component hiển thị ảnh riêng tư bằng `blob:` URL, không dùng `<img src="/api/files/...">` trần | Mới (lõi FE) |
| `src/FE/aura-of-intimacy/src/components/NotificationsPanel.tsx` | Drawer danh sách, bộ lọc, đọc/đọc tất cả, điều hướng và form cài đặt thông báo | Mới (UI) |
| `src/FE/aura-of-intimacy/src/components/MemoryFormModal.tsx` | Modal tạo/sửa kỷ niệm hỗ trợ `Visited`/`Wishlist`, `CoupleOnly`/`Private`, multi-upload `MemoryImage`, cặp tọa độ GPS tùy chọn | Mới (UI) |
| `src/FE/aura-of-intimacy/src/components/PiggyBankScreen.tsx` | Màn hình Piggy Bank đa mục tiêu, ledger `Contribution`/`Withdrawal`/`Adjustment`, khóa tiền tệ, idempotency retry và conflict `409` confirmation | Mới (UI) |
| `src/FE/aura-of-intimacy/src/types.ts` | Mở rộng interface view state đồng bộ giữa demo và server mode | Có |
| `src/FE/aura-of-intimacy/src/App.tsx` | Điều phối phiên auth/demo, context generation bar (`#couple-history-selector`), lịch sử chỉ đọc, drawer thông báo, modal kỷ niệm và mobile nav | Có |
| `src/FE/aura-of-intimacy/src/components/Sidebar.tsx` | Bổ sung tab Piggy Bank, chuông thông báo + badge chưa đọc, `AuthImage` avatar, khóa Add Memory khi chỉ đọc/chưa ghép đôi | Có |
| `src/FE/aura-of-intimacy/src/components/LandingScreen.tsx` | Tích hợp auth, tìm Aura ID, inbox/sent/cancel/accept lời mời, luồng hủy ghép đôi 72h/withdraw/cooldown, lịch sử | Có |
| `src/FE/aura-of-intimacy/src/components/PersonalProfileScreen.tsx` | Cập nhật `displayName`/`bio`/`birthDate`/`gender`, upload avatar riêng tư, regenerate Aura ID, logout/logout-all (đã sửa lỗi effect clobber `isSaved`) | Có |
| `src/FE/aura-of-intimacy/src/components/DashboardScreen.tsx` | Nối `GET /api/dashboard`, `daysTogether` & milestone thật, solo/history UI, top Piggy goal | Có |
| `src/FE/aura-of-intimacy/src/components/MemoryMapScreen.tsx` | Lọc theo `coupleId`/`visibility`/`isFavorite`/search, gallery ảnh riêng tư `AuthImage`, `GPS: Unknown`, edit/delete/favorite | Có |
| `src/FE/aura-of-intimacy/src/components/FoodRouletteScreen.tsx` | Giữ nguyên `<input type="text" required ... />`; nối categories/items/active toggle/spin history; server-first winner và `Idempotency-Key` retry | Có |
| `src/FE/aura-of-intimacy/src/components/DatePlannerScreen.tsx` | Giữ nguyên `<input type="checkbox" ... />`; empty-state Create CTA, đa kế hoạch, cover upload, activities `HH:mm:ss`, checklist server `progressPercent`, `Done` + diary visibility | Có |

- Endpoint/method và DTO/error mới hoặc thay đổi: Không sửa API/DTO backend; FE tiêu thụ đúng toàn bộ endpoint và error codes hiện có (`COUPLE_DISCONNECTION_COOLDOWN_ACTIVE`, `PIGGY_GOAL_CONCURRENCY_CONFLICT`, v.v.) qua `src/api/types.ts`.
- Permission, membership, visibility và read-only: Mọi thao tác couple đọc từ server theo cặp đôi hiện tại hoặc cặp đôi lịch sử chỉ đọc; mọi nút tạo/sửa/xóa/quay/giao dịch bị vô hiệu hóa khi xem lịch sử hoặc chưa kết nối; ghi chú/kỷ niệm `Private` ẩn hoàn toàn khỏi người kia và nút sửa/xóa nhật ký chỉ hiển thị với tác giả ở trạng thái `Done`.
- Schema script/order, preflight, fresh/upgrade và rollback/recovery: Không thay đổi schema hay SQL migration (G08 chỉ sửa FE + report). Test DB E2E dùng `SqlMigrationRunner.InitializeFreshDatabaseAsync` tạo DB tạm cô lập `DatingWeb_Test_G08_*` và drop sạch sau test.
- Options/defaults, cấu hình local cần cấp (chỉ key, không ghi secret): FE đọc `VITE_API_BASE_URL` (mặc định `http://localhost:5229`). Chạy BE với env cô lập cần các key: `ASPNETCORE_ENVIRONMENT`, `ASPNETCORE_URLS`, `ConnectionStrings__DefaultConnection`, `Jwt__Issuer`, `Jwt__Audience`, `Jwt__SigningKey`, `Jwt__AccessTokenMinutes`, `Jwt__RefreshTokenDays`, `Jwt__ClockSkewSeconds`, `Cors__AllowedOrigins__0`, `FileStorage__LocalRootPath`.
- Transaction, lock order, RowVersion, idempotency, audit và notification: FE truyền `expectedRowVersion` cho edit/archive/ledger Piggy Bank và `Idempotency-Key` UUID v4 giữ nguyên khi retry Food spin & Piggy transaction sau lỗi mạng/5xx; trên `409 PIGGY_GOAL_CONCURRENCY_CONFLICT`, FE reload goal mới nhất và buộc user xác nhận thủ công qua `#btn-confirm-piggy-conflict`.
- Dependency/module khác cần tích hợp: Đề nghị BE (`G01`/`G09`) xem xét bổ sung `.WithExposedHeaders("X-Cache-Lookup")` trong chính sách CORS của `Program.cs` nếu deploy FE/BE khác origin để FE hiển thị được badge phân biệt idempotent replay trên response header, và `G07`/`G09` căn chỉnh ngày trong `QA20_21_DashboardAndNotificationIntegrationTests` theo `FakeTimeProvider`.
- Những chỉnh sửa có sẵn đã giữ nguyên:
  - Giữ `<input type="text" required ... />` trong `src/components/FoodRouletteScreen.tsx`.
  - Giữ `<input type="checkbox" ... />` trong `src/components/DatePlannerScreen.tsx`.
  - Giữ `@types/react` và `@types/react-dom` trong `src/FE/aura-of-intimacy/package.json`.

## Kiểm thử

| Test/scenario ID | Command hoặc bước tái lập | Expected | Actual | Trạng thái | Evidence |
|---|---|---|---|---|---|
| FE Static Build (`lint` & `build`) | `npm run lint && npm run build` tại `src/FE/aura-of-intimacy` | `tsc --noEmit` 0 lỗi; Vite build sạch | `tsc --noEmit` 0 lỗi; `vite build` 1692 modules -> CSS `72.03 kB`, JS `487.58 kB` (1.99s) | PASS | Log task-511 |
| QA-09 (Shared Writes & Read After Refresh) | Edge Session A (Alice) tạo CoupleOnly memory, Date Plan + activities + checklist + diary, Food item + spin, Piggy goal + ledger; Session B (Bob) reload đọc lại từ API thật | Mọi dữ liệu chia sẻ đồng bộ qua DB/API sau reload ở hai phiên trình duyệt độc lập | Pass toàn bộ ở TEST 2, TEST 4, TEST 5, TEST 6, TEST 7 | PASS | `evidence/G08/06-memory-map-blob-and-visibility.png`, `evidence/G08/07-date-planner-full.png`, `evidence/G08/e2e-trace.json` |
| QA-11 (Private Memory/Diary Visibility & File Auth) | Alice tạo Private memory (kèm ảnh) & Private diary; Bob kiểm tra Memory Map, Date Planner và fetch trực tiếp `GET /api/memories/{privateId}` + `GET /api/files/{privFileId}/content` | Bob không thấy item Private trên UI và nhận 403/404 khi gọi API trực tiếp | Pass ở TEST 4 & TEST 5 (`memStatus`/`fileStatus` trả 403/404) | PASS | `evidence/G08/06-memory-map-blob-and-visibility.png`, `evidence/G08/07-date-planner-full.png`, `evidence/G08/e2e-trace.json` |
| QA-15 (Date Planner Flow) | Tạo plan từ `#btn-empty-create-date-plan`, budget/currency `750000 VND`, ảnh bìa riêng tư, tạo plan thứ 2 và chuyển qua lại, activity `18:30`, checklist 0%➔50%➔100%, chuyển `Done`, viết diary | Progress do server tính, checklist khóa khi `Done`, diary phân quyền tác giả & visibility | Pass hoàn toàn ở TEST 5 | PASS | `evidence/G08/07-date-planner-full.png`, `evidence/G08/e2e-trace.json` |
| QA-18 (UI/Post-Disconnect Read-Only Lock) | Alice/Charlie hủy ghép đôi (test validation 10 ký tự, Withdraw, Mutual Approve), sau đó chọn lịch sử `#couple-history-selector` | Returning pairing không tự disconnect; xem lịch sử khóa toàn bộ thao tác ghi (`#btn-sidebar-add-memory` disabled), dữ liệu cũ giữ nguyên | Pass ở TEST 2 (Lưu ý: negative call API trực tiếp sau disconnect kiểm chứng ở BE integration G02–G06) | PASS (UI/E2E) | `evidence/G08/01-solo-with-history.png`, `evidence/G08/02-history-readonly.png`, `evidence/G08/e2e-trace.json` |
| QA-20 (FE Dashboard & Notifications) | Kiểm tra `daysTogether = 11`, empty `upcomingMilestones: []`, seed DB `CoupleMilestone` rồi Refresh; mở Notifications drawer lọc `Chưa đọc`/`Đã đọc`, đánh dấu đọc/đọc tất cả & lưu Settings | Hiển thị đúng `daysTogether`, empty state sạch không bịa 500 ngày, hiển thị milestone thật & thông báo đúng trạng thái | Pass trên FE E2E ở TEST 3 (Ghi chú: BE integration `QA20_21` fail 2/3 do `FakeTime` ở test fixture G07) | PASS (FE E2E) / BE Fixture Issue | `evidence/G08/03-notifications-panel.png`, `evidence/G08/04-dashboard-real-data.png`, `evidence/G08/e2e-trace.json` |
| QA-22 (2-Session FE Isolation, Late Response, Blob URL, Token Refresh, Idempotency & 409) | Edge A & B: purge key cũ, tách Demo, đổi user Charlie/Bob, đổi cặp đôi đang request `GET /api/memories` bị giữ bởi CDP Fetch, test hết hạn token đồng thời, replay 503 spin/tx giữ `Idempotency-Key`, đua Piggy `409` | Zero stale leak; late response bị hủy/bỏ qua; `blob:` URL tạo/thu hồi (`created: 8, revoked: 7`), zero `<img src="/api/files/...">`; đúng 1 `POST /api/auth/refresh` (200), 0 `409 AUTH_REFRESH_TOKEN_REUSED`; Food & Piggy không auto-retry, giữ nguyên `Idempotency-Key`; Piggy `409` tải lại `700.000 VND` và chờ `#btn-confirm-piggy-conflict` | Pass 100% qua 8 kịch bản (`12` assertions/checkpoints, 0 uncaught app page errors) | PASS | `evidence/G08/05-profile-private-avatar.png`, `evidence/G08/08-food-roulette-idempotent-replay.png`, `evidence/G08/09-piggy-409-conflict-alert.png`, `evidence/G08/10-context-switch-and-revocation-ok.png`, `evidence/G08/e2e-trace.json` |
| BE Baseline Test Run (tham chiếu trước chỉnh FE) | `dotnet test DatingWeb.sln` với local SQL Server (`TEST_SQL_CONNECTION_STRING` DB cô lập) | Hiểu trạng thái nền API G01–G07 | Unit: `179/179 PASS`; Integration G01–G06: `74/74 PASS`; G07 `QA20_21`: `1/3 PASS, 2/3 FAIL` (lệch `DateTime.UtcNow` vs `FakeTime 2026-11-24` khi accept invite) | Baseline Observed | Không sửa BE; xem Vấn đề còn mở |

- Database engine/version và database TEST (không connection string): SQL Server local (`MSSQLSERVER`), mỗi lần chạy browser E2E khởi tạo mới hoàn toàn DB tạm `DatingWeb_Test_G08_<guid>` bằng `SqlMigrationRunner.InitializeFreshDatabaseAsync` và drop sạch bằng `SqlMigrationRunner.DropDatabaseAsync` sau khi chạy (đã kiểm tra `sys.databases` còn 0 DB tạm).
- API/FE environment và baseline code: BE `DatingWeb.Api` chạy cô lập với `ASPNETCORE_ENVIRONMENT=E2E` (không nạp `appsettings.Local.json`), cổng `127.0.0.1:5299`; FE Vite dev server trỏ `VITE_API_BASE_URL=http://127.0.0.1:5299` trên `127.0.0.1:3099`.
- Unit/integration/API E2E/browser E2E nào thực sự chạy: Đã chạy đầy đủ `npm run lint` + `npm run build` + kịch bản CDP điều khiển 2 Edge headless profiles độc lập (`9222` & `9223`) sau lần sửa code FE cuối cùng (`task-511`). BE `dotnet test` chạy ở bước khảo sát baseline trước khi sửa FE.
- Clock control, seed/cleanup, concurrency barrier và connection độc lập: E2E dùng 2 profile trình duyệt & 2 WebSocket CDP độc lập; seed 3 user (`alice_e2e`, `bob_e2e`, `charlie_e2e`) + `FoodCategories` + 1 `CoupleMilestone` cho TEST 3; dùng CDP `Fetch.enable` mô phỏng dropped `503` sau commit cho idempotency replay và giữ `GET /api/memories` cho late-response race.
- Database assertions: E2E xác minh số lượt quay Food Roulette (`totalItems === 2` sau retry idempotent) và số giao dịch/số dư Piggy Bank (`Sổ giao dịch (4)` ➔ `500.000 VND`, sau conflict `700.000 VND` ➔ `850.000 VND`) đối chiếu đồng bộ giữa Session A và Session B sau reload.
- Test email giả hay SMTP test thực; không suy diễn kết quả giữa hai loại: Tài khoản E2E được seed đã confirm email trong DB test cô lập; không chạy SMTP test thực nên luồng gửi/nhận mã OTP 6 số qua email chỉ mới kiểm chứng tích hợp FE code path với BE contract chứ chưa test SMTP end-to-end trên browser.
- Redaction đã thực hiện cho logs/screenshots: Kiểm tra trực tiếp toàn bộ 10 file PNG trong `evidence/G08/` và `e2e-trace.json`; không hiển thị mật khẩu (trường `type="password"`), không có JWT/refresh token/connection string/signing key hoặc email thật trong bất kỳ ảnh chụp hay log nào.

## Vấn đề còn mở

| Severity | Điều kiện tái lập | Expected/actual | Tác động | Owner | Cần gì để xử lý |
|---|---|---|---|---|---|
| P2 | Chạy `dotnet test --filter QA20_21_DashboardAndNotificationIntegrationTests` khi đồng hồ hệ thống thực > `2026-11-24` | Expected `PairUsersAsync` dùng `FakeTime` (tương đối `2026-11-24`) để tạo couple hợp lệ; Actual `QA20_QA10...` và `QA21...` truyền `DateOnly.FromDateTime(DateTime.UtcNow)` (`2026-11-28`) vào couple start date nên API trả `400 BadRequest` tại line 103. | 2/3 integration test của G07 fail trên ngày thực > `2026-11-24` (không làm lỗi runtime API thật). | G07 / G09 | Đổi `DateOnly.FromDateTime(factory.FakeTime.GetUtcNow().UtcDateTime)` trong test G07. |
| P3 | FE và BE chạy khác origin (ví dụ `:3099` ➔ `:5299`) và gọi endpoint có replay `Idempotency-Key` | Expected `response.headers.get('X-Cache-Lookup')` đọc được `"HIT-IDEMPOTENT"`; Actual `Program.cs` chưa gọi `.WithExposedHeaders("X-Cache-Lookup")` trong CORS policy nên browser ẩn header tùy chỉnh, FE coi `isIdempotentReplay=false` dù vẫn nhận đúng kết quả server không tạo bản ghi trùng. | Chỉ ảnh hưởng việc không hiện badge phụ chú replay trên UI khi cross-origin; an toàn dữ liệu vẫn đảm bảo 100%. | G01 / G09 | Thêm `.WithExposedHeaders("X-Cache-Lookup")` ở `DatingWeb.Api/Program.cs` hoặc dùng same-origin reverse proxy. |

## Hướng dẫn reviewer chạy lại

1. Prerequisites:
   - Node.js 20+ (đã chạy trên Node v24.12.0), Edge/Chromium cho browser E2E, .NET 8 SDK, SQL Server chạy local (`MSSQLSERVER`).
2. Kiểm tra FE static lint & build:
   ```powershell
   cd D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\FE\aura-of-intimacy
   npm ci
   npm run lint
   npm run build
   ```
3. Kiểm tra BE test (đối chiếu dependency G01–G07):
   ```powershell
   cd D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE
   $env:TEST_SQL_CONNECTION_STRING="Server=localhost;Database=master;Integrated Security=True;TrustServerCertificate=True;"
   dotnet test DatingWeb.sln
   ```
4. Chạy App thủ công với 2 session trình duyệt độc lập (hoặc dùng 2 browser profiles):
   - Start BE `DatingWeb.Api` với DB đã chạy migration `DB_DATINGWEB_V1.sql` + 2 patch + 6 file `docs/DB/migrations/*.sql`, đặt CORS cho origin FE (`http://localhost:3000`).
   - Start FE `npm run dev` với `VITE_API_BASE_URL=<api_url>`.
   - Thực hiện theo checklist `QA-09/11/15/18/20/22` trên 2 profile trình duyệt A & B.
5. Evidence đã sanitize nằm trong `src/BE/AgentReport/evidence/G08/` (`01`..`10` PNG + `e2e-trace.json`).

## Checklist bàn giao

- [x] Chỉ sửa phạm vi task, giữ thay đổi người dùng.
- [x] Khớp approved decisions và delivery contract đã review.
- [x] Có negative/cross-couple/read-only/concurrency/browser E2E tests liên quan.
- [x] Không secret/credential/token/OTP/private content trong report/evidence.
- [x] File dùng chung và schema/config changes được liệt kê.
- [x] INDEX chỉ cập nhật task của mình; chờ Codex review.
