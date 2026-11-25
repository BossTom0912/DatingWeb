# G01 Nền tảng và test fixture

Bạn là agent Gemini G01, vai trò Backend Foundation Engineer. Đọc `AgentReport/Prompts/COMMON.md`, approved decisions và delivery contract đã được G00 review Đạt. Chỉ triển khai nền tảng dùng chung theo contract.

## Công việc

- Thêm TimeProvider có thể fake trong test; paging options có validation; couple access guard và transaction/lock helper. Chốt lock order để shared write, disconnect, expiry và idempotency không tạo vòng deadlock.
- Audit writer và notification writer chỉ stage data vào DbContext/transaction của caller, không tự Save/Commit riêng. Thực hiện event catalog/recipient/settings D09 và unique event-recipient. Không đăng ký no-op production.
- Idempotency cho spin/ledger: UUID validation, scope/fingerprint, atomic response snapshot; đúng một mutation khi cạnh tranh. Auth/membership/read-only luôn được kiểm tra trước replay. Key cùng body replay, khác body conflict.
- Map lỗi cụ thể cho concurrency/unique constraint/deadlock theo contract; không bắt mọi DbUpdateException rồi trả lỗi concurrency sai. Không nuốt lỗi ngoài dự kiến hoặc làm lộ SQL/secret.
- Tạo xUnit unit/integration projects và WebApplicationFactory. Đăng ký fake clock/test email trong test host; giữ real auth trong private API integration tests. Không thêm bypass vào production.
- SQL Server fixture ưu tiên Testcontainers; nếu Docker thiếu, chỉ dùng test connection được cấp rõ và tên DB test được allowlist. Không fallback sang DefaultConnection. Mỗi run có dữ liệu/DB riêng.
- Tạo runner SQL versioned cho fresh schema và upgrade. Thay hardcoded DB name/USE bằng target test đã validate trong runner; không chạy nguyên script lên DB user. Có patch order, preflight, schema version tracking và chạy lại an toàn. Không tự chuyển EF migrations.
- Thêm các fields/index/options dùng chung đã được G00 phân owner: event audit, notification dedupe/settings và idempotency. Không làm thay schema feature của agent khác.

## Kiểm thử

Test guard member/outsider/former member; 401/403/404/409 theo contract; rollback business+audit+notification+idempotency; same-key concurrency; clock boundary; fresh/upgrade schema và config fail-fast. Chứng minh guard chặn write đua disconnect bằng test transaction, không chỉ mock boolean.

Chạy `dotnet build DatingWeb.sln --nologo` và test project liên quan. Nếu SQL/Docker thiếu ghi BLOCKED riêng với build/unit kết quả thật.

## Bàn giao

Report `AgentReport/G01-foundation.md`, fixture commands, schema order, interface examples, lock order, required TEST config keys và QA-01/14/19/21/23 evidence. Chờ Codex review trước G02.
