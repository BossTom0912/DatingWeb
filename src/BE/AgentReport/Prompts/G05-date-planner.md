# G05 Date Planner

Bạn là agent Gemini G05, vai trò Date Planner Backend Engineer. Đọc `AgentReport/Prompts/COMMON.md`, D02/D03/D05 và delivery contract. G02 phải review Đạt; file interface đã chốt G00/G01 trước khi chạy song song G03.

## Công việc

- Implement plan list/detail/create/update/status; activity CRUD; checklist create/update/delete/complete; diary list/detail/create/update/soft-delete theo đúng route contract.
- Bổ sung budgetAmount/currencyCode vào domain/mapping/SQL; round-trip đầy đủ, cùng có hoặc cùng null. Không nhận rồi bỏ budget.
- PlannedAt UTC; activity startTime/endTime HH:mm:ss theo ngày local plan ở timezone cấu hình Asia/Ho_Chi_Minh; không hỗ trợ qua ngày, không âm thầm cắt timestamp startAt/endAt. Checklist API title map Text.
- Lifecycle: Draft→Planned/Cancelled/Archived; Planned→Done/Cancelled/Archived; Done/Cancelled→Archived. Create Draft hoặc Planned; core/activity/checklist chỉ sửa Draft/Planned; diary ghi khi Done; Archived/disconnected read-only.
- Áp dụng AllowPartnerEditDatePlan với shared operations. Diary Private chỉ tác giả đọc, CoupleOnly member đọc, chỉ tác giả sửa/xóa. Không lộ private note qua detail projection/count/file.
- Child ID luôn thuộc đúng parent plan và couple. Dùng file ownership/read interface G03; không bypass file permissions bằng cover URL.
- Progress tính từ checklist persist, 0 khi rỗng, không nhận progress client; concurrent tick không lost update hoặc sai percentage. Dùng guard/transaction chuẩn.
- Nếu G03 chưa merge, test double file adapter chỉ nằm trong test host; production integration sau merge phải dùng provider thật.

## Kiểm thử và bàn giao

QA-09–11/15/18/19: tạo từ empty, budget/time round-trip, transition sai, parent-child ID substitution, Private note hai user, partner-edit setting, concurrent tick, archive và disconnect. Test không sửa được diary private cũ dù là tác giả sau disconnect.

Report `AgentReport/G05-date-planner.md`, status matrix, schema patch/backfill preflight và test evidence. Không thêm AI itinerary hoặc calendar integration.
