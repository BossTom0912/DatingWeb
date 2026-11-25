# Codex bàn giao bộ prompt Gemini

Ngày: 17/11/2026, timezone Asia/Bangkok. Phạm vi đã thực hiện: tài liệu giao việc và đồng bộ yêu cầu; chưa triển khai API/FE feature thay các agent Gemini.

## Baseline và thay đổi

- Commit khảo sát: d4593dec663d234831daab73fe48f942f34f5291. Chưa tạo commit/push cho gói này.
- Trước khi làm đã có diff ở generator/Word, package.json/package-lock và hai component FE; giữ các thay đổi đó. Đã lưu bản trước của generator/Word và hash các file FE trong thư mục QA bị gitignore.
- Thêm AgentReport/README, INDEX, COMMON, 10 prompt G00–G09 và template report; thêm approved decisions, research và review checklist dưới docs/implementation.
- README BE và 9 Markdown V1 có delivery notice trỏ về quyết định mới, tránh agent áp dụng rule draft đã bị thay thế. G00 vẫn chịu trách nhiệm đồng bộ contract chi tiết và UC/API/AC.
- Generator giữ nội dung đang có, cập nhật phần giới thiệu, mục 15 và mục 16 thành quyết định đã chốt và cổng giao việc. Mục 14 vẫn phản ánh implementation chưa hoàn thiện.
- Không sửa C#, SQL schema, cấu hình runtime hoặc source FE; không chạy migration, ghi database hay gọi SMTP.

## Quyết định đã ghi

Approved decisions D01–D11 ghi expiry/cooldown/withdraw, history/visibility/read-only, file authorization, feature contracts, Date time/budget, AdjustmentDirection, idempotency, dashboard, notification/audit và phạm vi Phase 3. Giá trị đã duyệt là yêu cầu triển khai, không phải chức năng đã có.

## Kiểm chứng

| Kiểm tra | Kết quả thực tế | Giới hạn |
|---|---|---|
| Baseline BE build | PASS: dotnet build DatingWeb.sln --no-restore --nologo; 0 warnings, 0 errors trong lượt khảo sát ngày 17/11 | Chỉ compile, không chứng minh nghiệp vụ |
| Baseline FE TypeScript và production build | PASS: npm run lint và npm run build trong lượt khảo sát ngày 17/11 | Không thay browser E2E |
| Generator bằng Python bundled | PASS: tạo lại Word từ nguồn hiện tại | Không sửa Word thủ công |
| render_docx.py chuẩn | BLOCKED: thiếu soffice.exe trên PATH; Windows runtime bundle không kèm LibreOffice | Không dùng LibreOffice desktop thay thế |
| Word render thay thế | PASS: Microsoft Word ExportAsFixedFormat → bundled Poppler; 20 trang, 144 DPI | Layout đã xem bằng ảnh từng trang 1–20; đây là fallback đã ghi rõ |
| Markdown links/prompt inventory/source–Word consistency | PASS: 28 Markdown, 51 local links, đủ G00–G09, 24 QA scenarios; Python syntax hợp lệ; Word body XML khớp generator | Chỉ kiểm tra tài liệu, không test application |
| Git whitespace và bảo toàn FE diff | PASS: git diff --check sạch; SHA256 của 4 file FE có diff trước đó giữ nguyên | Không reset/stash, không sửa source BE/FE feature |
| API/SQL Server/E2E/concurrency/SMTP | NOT RUN trong gói bàn giao | Là công việc G01–G09, chưa báo PASS |

QA intermediates và bản trước khi cập nhật nằm dưới docs/requirement/rendered/handoff-2026-11-17/, đã bị gitignore; không phải artifact cần giao/commit. Chỉ Word nguồn kết quả được cập nhật dưới docs/requirement.

## Cách sử dụng

Bắt đầu bằng [README](README.md), dán [prompt G00](Prompts/G00-contract-baseline.md) cho Gemini, gửi report cùng diff để Codex review. Sau mỗi đợt review Đạt mới giao dependency tiếp theo. Tất cả task Gemini trong INDEX ban đầu là NOT STARTED.

## Giới hạn và phần còn lại

- Delivery contract chi tiết chưa có vì đó là deliverable G00; không giả lập G00 report.
- Chưa có bằng chứng implementation/test cho feature mới. Không đánh dấu Phase 1/2 hoặc USER flow hoàn tất.
- Report/Support và đầy đủ quản trị staff giữ backlog Phase 3.
- Codex sẽ đối chiếu report với source/diff/evidence khi nhận lại task, không tự duyệt dựa trên lời tường thuật của agent.
