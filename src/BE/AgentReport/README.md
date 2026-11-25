# Giao việc Gemini cho DatingWeb

Gói này dành cho từng agent Gemini triển khai **BE + tích hợp FE Phase 1/2**. Codex review sau mỗi đợt ở vai trò Tech Lead, BA và Tester. Các file trong Prompts là lệnh giao việc; **chưa có agent Gemini nào được đánh dấu đã thực hiện**.

## Bắt đầu

1. Mở Gemini ở repository DatingWeb, cho phép đọc BE và FE liên quan.
2. Giao **G00 trước** bằng cách dán toàn bộ [prompt G00](Prompts/G00-contract-baseline.md). Prompt yêu cầu agent đọc COMMON và approved decisions trong repo, không cần lịch sử chat này.
3. G00 tạo report và delivery contract. Gửi report cùng diff/commit cho Codex review.
4. Chỉ giao đợt tiếp theo khi dependency đã được review Đạt. Agent không tự duyệt task của mình.

Mọi đường dẫn trong prompt tính từ BE root, trừ khi ghi FE/repository root. BE root hiện tại: `D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE`. Nếu dùng worktree, dùng BE/FE trong worktree đó, không ghi ngược về workspace gốc.

## Thứ tự giao việc

| Đợt | Task | Dependency và điểm review |
|---|---|---|
| 0 | [G00 Contract và BA](Prompts/G00-contract-baseline.md) | Chốt delivery contract và mapping trước khi code |
| 1 | [G01 Foundation](Prompts/G01-foundation.md) | G00 Đạt |
| 2 | [G02 Couple lifecycle](Prompts/G02-couple-lifecycle.md) | G00/G01 Đạt |
| 3 | [G03 Memory và File](Prompts/G03-memory-files.md), [G04 Food](Prompts/G04-food-roulette.md), [G05 Date](Prompts/G05-date-planner.md), [G06 Piggy](Prompts/G06-piggy-bank.md) | G02 Đạt; module độc lập trên baseline chung |
| 4 | [G09 lượt A tích hợp BE](Prompts/G09-integration-qa.md), rồi [G07 Dashboard và Notification](Prompts/G07-dashboard-notifications.md) | Tích hợp feature đã review trước khi tổng hợp |
| 5 | [G08 Frontend](Prompts/G08-frontend-integration.md) | G07/API đã tích hợp và Đạt |
| 6 | [G09 lượt B QA và bàn giao](Prompts/G09-integration-qa.md) | G08 hoàn tất; kiểm thử độc lập toàn hệ thống |

G09 là cùng một task có hai lượt; cập nhật report từng lượt, không coi lượt A là đã xong QA cuối. Sau G07, tích hợp thay đổi G07 trước khi G08 chạy.

## Làm song song và bảo vệ workspace

Chỉ chạy song song G03–G06 khi mỗi agent có worktree/branch riêng, từ cùng baseline đã review. Dùng một workspace thì chạy lần lượt. Không tự tạo worktree từ HEAD nếu các thay đổi cần thiết còn uncommitted; xác lập snapshot đã duyệt gồm các thay đổi đó trước. Không stash/reset hay commit hộ thay đổi của user để tạo baseline.

G03 và G05 phải thống nhất file API/interface theo G00/G01 trước khi chạy song song. File dùng chung như DI, solution, ErrorCodes và SchemaEntityConfigurations chỉ đổi phần cần cho module, liệt kê rõ để G09 merge có kiểm soát. Các SQL patch dùng số thứ tự đã cấp trong contract; không trùng số giữa các agent.

Nếu cần branch mới, dùng `codex/gemini-gXX-<task>`. Không auto-commit hoặc push; ghi diff trong báo cáo nếu chưa có commit. Không merge agent chưa được review Đạt.

## Nguồn bắt buộc

- [Quyết định Phase 1/2 đã chốt](../docs/implementation/approved-decisions-phase12.md).
- [Nghiên cứu repo và website](../docs/implementation/research-phase12.md).
- [Cổng review và scenario QA](../docs/implementation/review-checklist-phase12.md).
- [Prompt chung](Prompts/COMMON.md).
- [Template báo cáo](Templates/AgentReport.template.md).
- [Index trạng thái](INDEX.md).

`docs/implementation/delivery-contract-phase12.md` là deliverable G00 sẽ tạo, chưa phải contract chi tiết đã tồn tại. Các task còn lại phải đọc file đó sau khi G00 được review. Nếu có xung đột với approved decisions, ghi blocker để Codex giải quyết, không tự chọn rule khác.

## Gửi lại cho Codex

Gửi TASK-ID, report, commit hoặc diff và kết quả test/evidence liên quan. Chỉ gửi log đã che secret và dữ liệu tài khoản thật. Có thể dùng câu:

> Review Gxx theo vai trò Tech Lead, BA và Tester. Report tại AgentReport/..., thay đổi ở branch/commit ... hoặc working diff. Hãy đối chiếu approved decisions và review checklist, ghi lỗi theo severity và owner.

Evidence mỗi task nằm trong `AgentReport/evidence/Gxx/`. Không đưa screenshot/token/OTP/connection string chưa che vào repo. Không tạo báo cáo PASS giả khi chỉ mới có prompt hoặc build.
