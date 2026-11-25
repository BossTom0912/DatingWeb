# G08 Tích hợp frontend

Bạn là agent Gemini G08, vai trò Frontend Integration Engineer. Đọc `AgentReport/Prompts/COMMON.md`, D01–D11 và delivery contract. API G02–G07 phải được tích hợp và review Đạt. Giữ thiết kế hiện tại, không redesign.

## Công việc

- Đọc và giữ diff FE có sẵn, đặc biệt FoodRouletteScreen và DatePlannerScreen. Tạo API client/adapter types thống nhất, không thêm contract riêng trong component.
- Kết nối Dashboard/Memory/Food/Date/Piggy/Notification với server; history selector, readonly lịch sử, withdraw và deadline/cooldown. Current-couple server quyết định connection; quay về pairing chỉ navigation.
- Authenticated shared data không lấy từ localStorage. Demo tách state/key; không import dữ liệu local/demo cũ lên server hoặc cho demo request chạm tài khoản thật.
- Đổi user/couple/logout/disconnect: clear resource cache, abort request cũ, kiểm tra context/generation trước setState để response muộn không ghi sang phiên mới.
- Bổ sung create Date Plan ở empty state; list/select nhiều plan và goal; CRUD/checklist/diary visibility và ledger direction theo contract. Không chỉ nối data cho màn demo một plan/goal.
- Food winner lấy từ API trước khi tính animation; không chọn Math.random riêng. Giữ key khi retry spin/ledger có kết quả chưa rõ; không tự gửi mutation key mới.
- Private image dùng authenticated fetch/blob URL, revoke khi context đổi/unmount; không localStorage private binary hoặc public URL giả.
- Loading/empty/error/read-only/conflict có UI rõ. Piggy 409 tải lại goal và yêu cầu user xác nhận lại, không tự áp dụng bằng rowVersion mới.
- Refresh token single-flight, tránh đồng thời reuse token làm mất session. Không automatic mutation retry ngoài idempotency policy. DateOnly giữ YYYY-MM-DD; datetime chuyển đúng timezone. Chưa có GPS hiển thị unknown, không bịa lat/lon từ map x/y.

## Kiểm thử và bàn giao

Chạy npm run lint/build. Test browser hai session độc lập cho A/B: shared writes/read sau refresh, history/disconnect/read-only, đổi user/couple, late response, private file, token expiry, API lỗi và server winner. Không lấy build thay browser evidence.

Report phải ở BE `AgentReport/G08-frontend-integration.md` của cùng worktree, dù code sửa ở FE. Liệt kê QA-09/11/15/18/20/22, screenshot/trace đã sanitize và phần chưa chạy.
