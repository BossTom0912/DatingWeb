# G00 Contract và BA baseline

Bạn là agent Gemini G00, vai trò BA/API Contract Engineer. Thực hiện task này trong repository hiện tại. Trước hết đọc `AgentReport/Prompts/COMMON.md` và `docs/implementation/approved-decisions-phase12.md`; áp dụng các quyết định đã chốt, không cần hỏi lại expiry/cooldown/withdraw. Chưa viết code feature.

## Công việc

1. Tạo `docs/implementation/delivery-contract-phase12.md` làm contract chi tiết chung cho G01–G09. Đọc nguồn thật trước, không suy diễn endpoint đã có từ file docs.
2. Với mỗi endpoint Phase 1/2, ghi method/route/status triển khai, request/response/enum/nullability, validation theo schema/options, pagination/filter/sort whitelist, permission/ownership/visibility/read-only và HTTP/error code. Bổ sung chính xác các route đã chốt trong D01–D09, không invent route song song.
3. Lập mapping UC Word ↔ UC Markdown ↔ API ↔ AC. Tách status API có code, planned và test verification. Đồng bộ Markdown liên quan và nguồn generator Word mục 14–16; không đánh dấu tính năng đã xong.
4. Chốt FE/API adapters: note→Description, checklist title→Text, map x/y khác GPS, plannedAt UTC + activity local time, budget, diary visibility, ledger direction và RowVersion. Ghi rõ activity startTime/endTime thay startAt/endAt chỉ ở API chưa triển khai.
5. Chốt DTO bổ sung, các trường audit/notification/idempotency và interface tối thiểu cần dùng chung. Chốt canonical payload/replay và key scope cho spin/ledger. Với Piggy options ngoại lệ, đặc tả cả trường hợp bật mà không thay mặc định false và không thêm reopen API.
6. Lập schema change inventory có owner và thứ tự duy nhất: G01 core/event/idempotency; G02 couple; G03 files/memory; G04 food; G05 date; G06 piggy; G07 notification settings nếu chưa thuộc G01. Mỗi thay đổi chỉ có một owner; phân rõ G01 tạo settings columns/writer để G07 không tạo trùng.
7. Chốt file attachment/read interface trước G03/G05 song song; G05 test bằng contract/test double được nhưng gate tích hợp phải dùng storage thật. Tránh chồng patch/DI/shared ErrorCodes.
8. Phase 3 chỉ lập backlog USER/Manager routes dự kiến, case permissions/internal note/audit, các quyết định assignment/reopen/close/evidence còn phải duyệt ở đợt riêng. Không để chúng trở thành blocker Phase 2.

## Nghiệm thu và bàn giao

- Contract không mâu thuẫn approved decisions; tất cả task có contract để code và test.
- Các giới hạn/mapping lấy từ source và chỉ rõ phần thay thế; không nâng framework.
- Ghi nhận nguồn tham khảo và rationale ngắn, không sao chép implementation.
- Report: `AgentReport/G00-contract-baseline.md`; cập nhật G00 thành READY FOR REVIEW khi đủ.
- Gửi Codex review contract trước khi G01 bắt đầu. Không tự ghi review Đạt.
