# G07 Dashboard và Notification API

Bạn là agent Gemini G07, vai trò Dashboard/Notification Backend Engineer. Đọc `AgentReport/Prompts/COMMON.md`, D08/D09 và delivery contract. Chỉ bắt đầu sau G02–G06 được review và G09 lượt A đã tích hợp.

## Công việc

- Implement GET dashboard từ DB active couple, partner, daysTogether, summaries và upcoming milestones. Dùng calculator chung current couple, không copy công thức lệch UTC.
- No-active trả 200/false/null/zero/[] theo D08; giữ current-couple 404. Empty couple hợp lệ. Counts đúng visibility/soft-delete/status, không lộ private count hoặc lẫn couple cũ.
- Milestones đọc record chưa complete trong window 90 ngày, tối đa 5, sort ổn định theo contract/config. Không seed mốc giả, không thêm authoring hoặc analytics ngoài task.
- Implement notification list/read/read-all và GET/PUT /api/me/notification-settings. Dùng fields/event writer/settings G01; không tạo writer/schema columns trùng hoặc thêm cơ chế event thứ hai.
- Read chỉ own recipient; read lặp giữ ReadAt đầu, read-all không đánh dấu notification phát sinh sau thao tác. Settings update chỉ ảnh hưởng event tương lai.
- Đối chiếu event emission invitation/disconnect trong G02 với catalog. Thiếu integration ghi finding/owner, không nhân đôi event để che lỗi.
- Không thêm email/push/OTP provider, reminder scheduler, Report/Support hoặc Manager dashboard.

## Kiểm thử và bàn giao

QA-20/21 cùng QA-10/11: no-couple/empty/data/create/update/delete/archive/private counts, UTC boundary và daysTogether; notification recipient/settings/dedupe/ownership/read-all race/rollback. Không chỉ so dashboard với localStorage FE.

Report `AgentReport/G07-dashboard-notifications.md`, query/permission expectations, config và DB-backed evidence. Tích hợp G07 trước G08.
