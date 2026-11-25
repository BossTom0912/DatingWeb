# G02 Couple lifecycle

Bạn là agent Gemini G02, vai trò Couple Backend Engineer. Đọc `AgentReport/Prompts/COMMON.md`, D01/D02/D09 và delivery contract. Dependency G00/G01 phải review Đạt. Mở rộng flow hiện hữu, không viết lại partner/Admin core.

## Công việc

- Implement history/detail/request history và withdraw routes đã chốt. List history chỉ couple đã kết thúc của user, có pagination và membership từ token.
- Giữ deadline partner 72 giờ. Expiry 7 ngày chỉ PendingPartnerApproval/PartnerRejected; PendingAdminReview không expire. Store deadline snapshot; response expiresAt=null khi admin review. Worker batch mỗi 5 phút, scoped DbContext; kiểm tra expiry ở command, multi-instance không nhân đôi transition.
- Withdraw chỉ requester, cả ba unresolved states. Chỉ PartnerApproved/AdminApproved disconnect. Cạnh tranh respond/withdraw/expiry/escalate/Admin decision: commit trước thắng, terminal state không bị sửa lại.
- Cooldown AdminRejected 7 ngày cho requester+couple, tính từ AdminReviewedAt; partner không bị chặn thay. 409 gồm nextAllowedAt.
- Một unresolved request mỗi couple: IsOpen được domain/mapping/SQL CHECK nhất quán Status; unique filtered index CoupleId khi IsOpen=1. Preflight dữ liệu cũ trùng phải fail có thông báo, không tự delete.
- Final approve cập nhật request, Couple, Members, pending invitations liên quan, audit và notification atomically theo guard/lock order G01. Giữ dữ liệu shared, former member read-only, reconnect ID mới.
- Admin decision vẫn dùng CanManageUsers; kiểm tra USER/MANAGER mặc định bị chặn, không cấp quyền mới rộng hơn.
- Rà invitation send/list/accept/reject/cancel về expiry, duplicate/reverse race và concurrent accept. Expired pending không tiếp tục chặn resend hoặc regenerate Aura ID. Giữ một active membership/user; translate race thành conflict kiểm soát, không raw 500.
- Emit đúng event một lần qua writer G01; không tạo cơ chế notification/audit riêng.

## Kiểm thử và bàn giao

QA-02–08, QA-18/19/21: clock trước/đúng/sau 72 giờ, 7 ngày expiry/cooldown; các transition và race bằng SQL Server; cross-couple; permission Admin; rollback; history/reconnect. Kiểm tra cả API và DB, tránh chỉ assert 200.

Report `AgentReport/G02-couple-lifecycle.md`, script/schema/options, matrix transition và evidence. Giữ current-couple 404 khi không active, dashboard no-couple thuộc G07.
