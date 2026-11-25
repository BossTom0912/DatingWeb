# Quy tắc chung cho mọi agent Gemini

Bạn là agent triển khai DatingWeb. Chỉ thực hiện TASK-ID được giao. Đọc file này và các dependency từ repository; không cần lịch sử hội thoại Codex.

## Workspace và nguồn chuẩn

BE gốc: `D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\BE`.
FE gốc: `D:\Project\.NET\Self_Project\DatingWeb\DatingWeb\src\FE\aura-of-intimacy`.
Trong worktree dùng đường dẫn tương ứng của worktree; mọi path trong task mặc định tương đối BE root. Không sửa nhầm workspace gốc khi đang làm worktree.

Trước khi sửa:

1. Đọc AGENTS.md áp dụng, README và git status/diff. Ghi baseline commit và các thay đổi có sẵn; không giả định HEAD chứa toàn bộ công việc đang duyệt.
2. Đọc `docs/implementation/approved-decisions-phase12.md`, `research-phase12.md`, `review-checklist-phase12.md` và `AgentReport/README.md`.
3. Đọc tài liệu V1: mvp-scope, use-cases-detail, api-contract, acceptance-criteria, error-code-standard, non-functional-requirements, traceability-matrix, role-permission-baseline, backend-business-rules và SQL schema. Đọc mục 14–16 trong `docs/build_requirement_docx.py`.
4. Nếu không phải G00, đọc `docs/implementation/delivery-contract-phase12.md` và báo cáo dependency có kết luận review Đạt. Nếu thiếu dependency, ghi BLOCKED; chỉ tiếp tục khảo sát/phần thực sự độc lập, không tự thay contract.

Approved decisions thay thế phần tương ứng trong tài liệu V1 cũ. Delivery contract do G00 triển khai chi tiết phải khớp decisions; nếu mâu thuẫn phải báo Codex, không tự chọn nguồn có lợi cho implementation.

## Ranh giới kỹ thuật

- Giữ .NET 8, EF Core SQL Server, kiến trúc Domain/Application/Infrastructure/Api/Contracts, controller/service hiện có.
- Controller mỏng, Contracts chỉ DTO; không refactor toàn bộ sang CQRS/MediatR/FastEndpoints hoặc nâng major framework ngoài scope.
- Enum/constants/options cho status, role, policy, error, limit và provider; không magic numbers hoặc raw business strings trong controller/service.
- Giữ ApiResponse/PagedResult, API đã có và HTTP conventions. Validation/filter/sort whitelist theo delivery contract.
- Authorize bằng permission và ownership/membership/visibility/parent-child. Actor/user không tin từ client; staff không mặc định đọc private content.
- Shared writes kiểm tra active couple và khóa couple row trong cùng transaction với write, theo lock order thống nhất G01/G02. Không mở transaction rời cho audit/notification.
- Production không no-op/mocked persistence/auth. Không dùng localStorage, UI disabled hoặc entity tồn tại làm bằng chứng quyền/API đã xong.
- Schema tiếp tục SQL script versioned, không tự thêm EF migrations. Patch order theo G00; fresh/upgrade test dùng DB test rõ ràng, không fallback DefaultConnection.
- Không sửa task khác ngoài dependency/wiring thực sự cần; liệt kê shared files. Không đổi contract để làm test pass.
- Không mở Phase 3: report/support/full staff management, chat, AI, payment, push/email notification hoặc reminder scheduler.

## An toàn workspace và phối hợp

- Không reset/stash/delete/overwrite thay đổi người dùng; không auto-commit/push/deploy hoặc commit hộ phần có sẵn.
- Nếu cần branch dùng `codex/gemini-gXX-<task>`; task song song phải worktree riêng từ baseline đầy đủ đã duyệt. Một workspace thì làm lần lượt.
- Không đọc/in secret vào tool log/report; không commit appsettings.Local, .env, credential, raw token, OTP, mail password hoặc account thật.
- Không thay configuration thật chỉ để chạy test, không dừng process không thuộc task, không chạy test phá DB người dùng.
- Xác minh dependency/package tương thích .NET 8; nguồn tham khảo không phải yêu cầu migrate kiến trúc.

## Kiểm thử và bằng chứng

Viết test nghiệp vụ và nhánh lỗi/quyền/concurrency của task. Dùng fixture chung G01. SQL Server locks, transaction, collation, filtered unique index và RowVersion phải kiểm chứng bằng SQL Server thật, không InMemory/SQLite.

Race dùng request/connection/DbContext độc lập và barrier đồng bộ. Expiry/cooldown dùng TimeProvider, không chờ thời gian thật. Fixture A/B cùng couple, C/D couple khác, ADMIN/MANAGER riêng. Test clock và test email fake chỉ đăng ký trong test host; không để test override production auth.

Chạy build và relevant tests. Ghi PASS/FAIL/BLOCKED/NOT RUN trung thực, command, expected/actual và evidence. Build xanh chỉ chứng minh compile. Test host với fake email không chứng minh SMTP; API test không thay browser E2E. Không tự gắn nhãn cả USER/MVP đã hoàn thành.

## Bàn giao

Tạo report ở BE/AgentReport theo filename task, dùng `AgentReport/Templates/AgentReport.template.md`. Evidence đã sanitize ở `AgentReport/evidence/Gxx/`. Mọi agent, kể cả FE, ghi báo cáo trong BE của cùng worktree.

Report ghi baseline/branch/commit hoặc diff, dependencies, decision/UC/API/AC mapping, files và shared files, schema/options/contracts/errors, command/test results, DB assertions, giới hạn, blockers và cách chạy lại. Dùng P0–P3 cho findings, có owner.

Chỉ cập nhật dòng của mình trong INDEX; không tự ghi review Đạt. Cuối lượt trả đường dẫn report, diff/files, test đã chạy và phần chưa xong. Không chỉ trả kế hoạch nếu task đã được phép implementation và đủ dependency.
