# DatingWeb quyết định triển khai Phase 1 và Phase 2

Ngày chốt: 17/11/2026. Chủ sản phẩm: Tom. Tech Lead, BA và reviewer kiểm thử: Codex.

## Trạng thái và thứ tự ưu tiên

Người dùng đã duyệt bộ giao việc Gemini, chọn BE + tích hợp FE Phase 1/2, giao theo đợt và giao Tech Lead chọn mặc định cho mục 16. Tài liệu này ghi các quyết định của kế hoạch đã duyệt. **Được duyệt không có nghĩa đã được code hoặc kiểm thử.**

Khi tài liệu V1 cũ khác nội dung bên dưới, quyết định tại đây thay thế đúng phần tương ứng. Giữ hành vi API đã có trừ thay đổi tương thích được nêu rõ. G00 phải đồng bộ contract chi tiết, AC và mapping UC trước khi agent viết code. Không được tự suy diễn UC Word và Markdown trùng số là cùng một use case.

Phạm vi: hoàn thiện Phase 1, backend feature Phase 2, tích hợp FE hiện có và kiểm thử. Giữ .NET 8, EF Core SQL Server, kiến trúc 5 layer, controller/service và envelope hiện tại. Không redesign UI, không thêm chat, AI, ngân hàng, ví, payment hay push/email notification.

## D01 Couple và disconnect

| Nội dung | Quyết định |
|---|---|
| Partner response deadline | 72 giờ từ CreatedAt, chỉ mở quyền escalate; không tự disconnect |
| Request expiry | 7 ngày từ CreatedAt; chỉ PendingPartnerApproval và PartnerRejected được expire |
| PendingAdminReview | Không tự expire; expiresAt trong response là null |
| Withdraw | Requester được rút ở PendingPartnerApproval, PartnerRejected và PendingAdminReview |
| Cooldown | 7 ngày từ AdminReviewedAt sau AdminRejected, theo cặp requester + CoupleId; không chặn partner tạo yêu cầu riêng |
| Final disconnect | Chỉ PartnerApproved hoặc AdminApproved mới kết thúc couple và active memberships |
| Race | Chuyển trạng thái hợp lệ commit trước thắng; request còn lại conflict, không ghi đè terminal state |
| Expiry processing | Worker mỗi 5 phút và kiểm tra expiry trước command; now >= expiresAt được coi là hết hạn |
| Deadline persistence | Snapshot deadline khi tạo request, không tính hồi tố từ cấu hình mới; chuyển Admin review bỏ effective expiry |

Thời lượng là cấu hình có validation, không hardcode trong controller/service. Tách invitation expiry hiện có khỏi disconnect request expiry. Chỉ một request unresolved được tồn tại trong mỗi couple. IsOpen phải nhất quán với ba trạng thái unresolved và có unique filtered index theo CoupleId; preflight phát hiện dữ liệu trùng cũ, không tự xóa.

Route bổ sung đã chọn:

- `GET /api/couples/history`: phân trang couple đã kết thúc mà user từng là member.
- `GET /api/couples/{coupleId}`: detail/summary theo membership.
- `GET /api/couples/{coupleId}/disconnection-requests`: request history có phân trang, theo membership.
- `POST /api/couples/current/disconnection-requests/{requestId}/withdraw`.

Response request bổ sung deadline partner, expiresAt, RowVersion và khả năng withdraw/escalate. Cooldown trả 409, mã lỗi riêng và `errors[].details.nextAllowedAt`. G00 chốt tên DTO/mã lỗi trong chuẩn chung. Giữ các request/respond/escalate/Admin decision hiện có và bổ sung metadata tương thích. CanManageUsers vẫn là permission của Admin decision hiện tại; USER/MANAGER mặc định không có quyền này.

## D02 History và quyền dữ liệu

- Create lấy active couple từ user hiện tại; actor/user ID không lấy từ body.
- List feature cho phép `coupleId` tùy chọn để đọc history, bỏ trống nghĩa là active couple. Detail bằng resource ID luôn tra quyền và quan hệ cha/con từ DB.
- Former member chỉ đọc dữ liệu couple cũ theo visibility. Không có active couple thì các feature vẫn dùng chuẩn COUPLE_NOT_FOUND; dashboard có trạng thái riêng ở D08.
- Active member mới được ghi. Kiểm tra active state và ghi nằm trong cùng transaction, khóa couple row để tuần tự hóa với disconnect. Không chỉ kiểm tra quyền trước transaction.
- Reconnect, kể cả cùng hai người, tạo Couple ID mới; không gộp history hoặc tự sao chép shared data.
- Resource không thuộc quyền nhìn thấy trả 404; thiếu permission chức năng trả 403; own resource đã read-only trả 409 với mã lỗi feature.
- MANAGER/ADMIN không có quyền duyệt toàn bộ private content mặc định. Áp dụng permission cùng object-level authorization; role không thay membership.
- Memory Private chỉ tác giả đọc/sửa. CoupleOnly tuân theo AllowPartnerEditMemory. Public sharing chưa mở trong Phase 2, từ chối tạo/chuyển Public; enum hiện có không chứng minh public API được phép.
- Diary Private chỉ tác giả đọc. CoupleOnly được member đọc; chỉ tác giả được sửa/xóa. Cả private note trong plan cũ cũng không được sửa sau disconnect hoặc archive.

## D03 Memory và file

Giữ API `note`, ánh xạ entity `Description`; favorite là trạng thái chung của memory. Location/tọa độ là tùy chọn, phải validate cặp latitude/longitude khi có. Phần trăm x/y trên map FE không phải GPS và không được chuyển giả sang lat/lon.

Giữ các Memory route V1; triển khai `POST /api/files` và thêm `GET /api/files/{id}/content`. Phase 2 hỗ trợ Avatar, MemoryImage, DatePlanCover; SupportAttachment giữ Phase 3.

File mới thuộc uploader. Khi attach phải kiểm tra purpose, ownership, membership, parent visibility và provenance; không gắn file couple cũ sang couple mới. File đang gắn vào entity phải được đọc theo quyền của entity đó; không cấp đọc cho partner chỉ vì biết ID hoặc chỉ vì cùng couple khi parent Private. File chưa gắn chỉ owner đọc. Không trả storage path hay public URL cho ảnh private/couple.

Lưu ngoài public webroot qua storage abstraction, local provider cấu hình. Kiểm tra extension, MIME, signature, size, số ảnh và filename/path an toàn. Áp dụng giới hạn V1 hiện hữu qua options: avatar 3 MB, memory/cover 10 MB, tối đa 10 ảnh/memory. Không hard-delete file đang được tham chiếu. Xử lý lỗi DB/storage, không báo upload thành công khi file thiếu.

## D04 Food

Giữ food CRUD và POST spin V1; thêm `GET /api/food-categories` và `GET /api/food-roulette/spins`. Category phải active. Tên món trim, không phân biệt hoa thường; không trùng món chưa xóa trong cùng couple, kể cả create đồng thời.

Server chọn đều xác suất trên món active, chưa xóa, thuộc couple và đúng filter. Tập rỗng trả FOOD_ROULETTE_EMPTY, không ghi spin thành công. Lưu actor, thời gian, selected ID và snapshot tên món; sửa/xóa món không làm history đổi tên hoặc mất record. Spin là write và bị chặn sau disconnect.

## D05 Date Planner

Giữ plan/activity/status route V1, thêm plan detail và các route cụ thể:

- `GET /api/date-plans/{id}`.
- `PUT/DELETE /api/date-plans/{id}/checklist-items/{itemId}`; giữ POST create và complete có sẵn trong định hướng.
- `GET /api/date-plans/{id}/diary-notes` và `GET/PUT/DELETE /api/date-plans/{id}/diary-notes/{noteId}`; giữ POST create.

Activity dùng `startTime/endTime` dạng HH:mm:ss, theo ngày local của plan trong timezone cấu hình Asia/Ho_Chi_Minh. EndTime khi có không được trước StartTime; Phase 2 không hỗ trợ activity qua ngày. **Quyết định này thay startAt/endAt trong contract định hướng chưa triển khai.** PlannedAt vẫn là UTC datetime; DateOnly truyền YYYY-MM-DD. Checklist API giữ `title` và map entity Text.

Bổ sung BudgetAmount decimal và CurrencyCode vào entity/mapping/schema: cùng có giá trị hợp lệ hoặc cùng null. Không bỏ qua field budget đã có trong định hướng API.

| Từ | Được chuyển tới |
|---|---|
| Draft | Planned, Cancelled, Archived |
| Planned | Done, Cancelled, Archived |
| Done | Archived |
| Cancelled | Archived |
| Archived | Không có |

Create cho phép Draft hoặc Planned; core/activity/checklist chỉ sửa ở Draft/Planned. Diary ghi khi Done. Archived và disconnected read-only. Áp dụng AllowPartnerEditDatePlan cho shared plan, không mở quyền sửa diary của partner. Progress lấy từ checklist đã lưu, 0 khi rỗng, làm tròn phần trăm; không tin progress từ client hoặc để lost update khi hai member tick.

## D06 Piggy Bank

Đây là manual ledger, không chuyển tiền thật. Giữ goal/transaction route V1, thêm `GET /api/piggy-bank/goals/{id}`. Input amount dùng decimal dương; Contribution tăng, Withdrawal giảm. Adjustment có `adjustmentDirection: Increase | Decrease` và note/reason bắt buộc; lưu hướng đủ để tái tính ledger, không dùng amount âm.

Ledger chỉ thêm. Sửa sai bằng Adjustment; không mở endpoint sửa/xóa ledger. Currency không được đổi sau khi có transaction. CurrentAmount không âm; mặc định chặn contribution/adjustment tăng vượt target và chặn mọi transaction trên Completed/Archived. Đạt đúng target thì goal chuyển Completed; không thêm reopen flow ngoài scope.

`expectedRowVersion` bắt buộc cho update goal, archive và create transaction; trả rowVersion mới. Stale version trả PIGGY_GOAL_CONCURRENCY_CONFLICT/409, không ghi ledger và không tự retry với version mới. Transaction, balance/status, audit và idempotency phải commit/rollback cùng nhau.

Giữ options AllowOverTargetContribution và AllowCompletedGoalTransaction mặc định false; ngoại lệ không tự bật. G00 phải đặc tả rõ hành vi nếu cấu hình ngoại lệ được bật trước khi G06 triển khai, không để agent tự diễn giải.

## D07 Retry và idempotency

POST spin và POST ledger transaction yêu cầu `Idempotency-Key` UUID. Phạm vi key gắn actor, operation và resource/couple. Cùng key/cùng canonical payload trả lại kết quả đã commit, không tạo record mới. Cùng key/khác payload trả 409. Kiểm tra quyền hiện tại trước replay; không bypass read-only sau disconnect bằng key cũ.

Fingerprint và response snapshot được lưu trong cùng DB transaction với operation. Replay dùng snapshot đã commit; FE tải lại resource nếu cần trạng thái mới nhất, không coi rowVersion từ replay là phiên bản hiện tại. Không tự retry mutation bằng key khác khi timeout không rõ kết quả.

## D08 Dashboard

`GET /api/dashboard` tổng hợp active couple từ DB, không từ localStorage. Chưa ghép đôi trả 200, hasActiveCouple=false, couple/partner null, summaries bằng 0, upcomingMilestones rỗng. Giữ GET current trả COUPLE_NOT_FOUND khi không có active couple.

DaysTogether dùng cùng calculator và công thức UTC hiện có ở current couple. Summary loại soft-deleted và nội dung ngoài visibility: memories là nội dung được nhìn thấy, datePlans không gồm Archived, foodItems chỉ active chưa xóa, activePiggyGoals chỉ Active chưa xóa. Không lẫn couple cũ. Private content không làm lộ số lượng cho partner.

Milestones chỉ đọc record chưa hoàn thành, TargetDate từ ngày UTC hiện tại đến 90 ngày tới, sort TargetDate rồi Id, tối đa 5 mục. Giới hạn/window qua configuration; chưa có record trả [], không sinh dữ liệu giả hoặc thêm milestone authoring vào task.

## D09 Notification và audit

Phase 2 lưu notification trong DB; không push/email. OTP email của Auth là flow riêng. Triển khai list/read/read-all V1 cùng `GET/PUT /api/me/notification-settings`. Giữ cờ reminder hiện hữu và thêm EnableCoupleInvitations/EnableCoupleDisconnection mặc định true; thay settings chỉ ảnh hưởng event phát sinh sau đó. Chưa triển khai scheduler reminder.

| Event | Recipient |
|---|---|
| Invitation sent/cancelled | Receiver |
| Invitation accepted/rejected | Sender |
| Invitation expired | Sender và receiver |
| Disconnect requested/escalated/withdrawn | Partner của requester |
| Partner responded | Requester |
| Admin decided / disconnect request expired | Hai member |

Một recipient nhận tối đa một notification cho mỗi event, unique (EventId, UserId), dù cùng lúc thỏa nhiều rule. Không thêm notification riêng cho final disconnect nếu cùng approve transition đã thông báo. Chưa gửi personal notification cho staff; staff dùng queue có permission.

Mỗi transition có event ID; business change, audit và notification ghi cùng transaction. Tắt notification không tắt audit. Mark-read lặp giữ ReadAt đầu tiên; read-all chỉ cập nhật notification chưa đọc hiện hữu của user tại thao tác, không đánh dấu notification tương lai.

Payload chỉ chứa nội dung tối thiểu và ID điều hướng; không chép reason nhạy cảm/private diary. Audit ghi actor hoặc System, event ID, action, entity/id, UTC, changed fields trước/sau và request path/method, IP/user agent khi có. Không ghi password, raw token, OTP, secret hay binary/base64 file.

## D10 Schema và kiểm chứng

Tiếp tục SQL script versioned, không tự chuyển EF migrations. Có fresh-schema runner, patch order, preflight và schema version tracking. Không chạy schema/test phá dữ liệu trên DB người dùng; không suy diễn DefaultConnection là test DB. Integration fixture phải chọn SQL Server test rõ ràng; Docker/Testcontainers là ưu tiên, test connection riêng là lựa chọn thay thế. InMemory/SQLite không chứng minh SQL Server locks/RowVersion.

Mọi test có commit, môi trường, expected/actual, command, evidence và trạng thái PASS/FAIL/BLOCKED/NOT RUN. Build xanh không thay test nghiệp vụ. Race dùng request/connection/DbContext độc lập và barrier. Clock-controlled tests không cần chờ 7 ngày thật.

## D11 FE và Phase 3

FE giữ thiết kế, thêm flow/control cần để dùng các API. Authenticated shared data lấy từ server; demo state riêng, không import dữ liệu local/demo lên server. Đổi user/couple/logout/disconnect phải clear cache, hủy request cũ và bỏ response muộn. Private image tải authenticated blob và revoke object URL khi context đổi. Food animation dùng winner server; Piggy conflict yêu cầu reload và user xác nhận lại.

Report/Support, đầy đủ user/settings/roles/audit management và Manager dashboard giữ Phase 3. Chỉ lập backlog: USER tạo/theo dõi case riêng; MANAGER queue/assignment/reply/status theo permission; internal note không trở thành public reply; quyền evidence giới hạn theo case. Assign/reply/decision/status phải audit. Contract USER routes, reopen/close/assignment và quyền evidence cần đặc tả ở đợt Phase 3; không phải blocker Phase 2.

## Giao việc và bằng chứng

Đọc [hướng dẫn giao agent](../../AgentReport/README.md), [nghiên cứu tham khảo](research-phase12.md) và [cổng review](review-checklist-phase12.md). G00 sẽ tạo delivery-contract-phase12.md; tài liệu đó chưa tồn tại không phải bằng chứng implementation bị thiếu ngoài kế hoạch, mà là deliverable đầu tiên của G00.
