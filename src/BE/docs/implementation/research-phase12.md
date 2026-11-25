# Nghiên cứu tham khảo cho Gemini Phase 1 và Phase 2

Đối chiếu ngày 17/11/2026. Đây là căn cứ chọn cách triển khai; business rules DatingWeb do chủ sản phẩm và Tech Lead quyết định trong [approved decisions](approved-decisions-phase12.md). Không sao chép code hoặc mở rộng scope theo tính năng của nguồn khác.

## Repository và tài liệu kỹ thuật

| Nguồn chính thức | Áp dụng vào DatingWeb | Giới hạn |
|---|---|---|
| [ardalis/CleanArchitecture](https://github.com/ardalis/CleanArchitecture) | Tham khảo ranh giới domain/use case/infrastructure và test projects | Template hiện tại dùng framework mới hơn; không migrate .NET 8 hoặc thay controller/service hiện tại |
| [testcontainers/testcontainers-dotnet](https://github.com/testcontainers/testcontainers-dotnet) | SQL Server dùng riêng cho integration và race tests | Phải có Docker; nếu không có dùng test connection được cấp rõ, không fallback DB thật |
| [EF Core testing strategy](https://learn.microsoft.com/en-us/ef/core/testing/choosing-a-testing-strategy) | Test database thật cho collation, transaction, constraint và RowVersion | Unit test với fake không chứng minh SQL Server đúng |
| [EF Core concurrency](https://learn.microsoft.com/en-us/ef/core/saving/concurrency) | Concurrency token và xử lý DbUpdateConcurrencyException | Token có trong entity chưa đủ; command và test phải kiểm chứng |
| [EF Core transactions](https://learn.microsoft.com/en-us/ef/core/saving/transactions) | Atomic ledger/balance và business/audit/notification | Xem đúng EF Core 8/provider của project; không lấy ví dụ phiên bản mới rồi nâng package ngoài scope |
| [OWASP API1 BOLA](https://api-security.owasp.org/editions/2023/en/0xa1-broken-object-level-authorization/) | Authorization theo resource và parent-child, test tráo ID | JWT/role hợp lệ chưa chứng minh được quyền resource |
| [OWASP File Upload](https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html) | Validate nội dung, tên file, lưu ngoài webroot và cấp đọc có quyền | MIME/extension riêng lẻ không đủ; không public hóa ảnh couple/private |

## Website sản phẩm

[Between](https://between.us/?lang=en) mô tả không gian riêng cho hai người, ảnh/kỷ niệm, anniversary và lịch chung. Bài học áp dụng là dữ liệu chung phải lưu bền và hiển thị nhất quán giữa hai tài khoản; lịch và memories phục vụ hoạt động của couple.

Không đưa chat, voice call, subscription hoặc sao chép chính sách disconnect của sản phẩm này vào DatingWeb. Website không cung cấp căn cứ cho expiry/cooldown/withdraw; các giá trị đó là quyết định riêng đã được giao Tech Lead chọn.

## Kết luận đối chiếu repository hiện tại

- Có 5 layer BE, controller/service Auth/Profile/Invitation/Couple và SQL scripts; chưa có EF migrations được lưu.
- Partner respond/escalate và Admin decision có code. History/withdraw/expiry/cooldown vẫn cần triển khai.
- Memory/Food/Date/Piggy/Notification/Report/Support phần lớn mới có entity/mapping.
- FE đã gọi một số Auth/Couple API, nhưng shared feature state còn localStorage.
- Date contract budget chưa có field domain tương ứng; activity timestamp trong định hướng API khác TimeOnly của entity. D05 chốt cách giải quyết trước khi code.
- Piggy Adjustment cần direction để vừa giữ amount dương vừa thể hiện tác động tăng/giảm.
- Notification settings hiện hữu là các cờ reminder; cần cờ riêng cho invitation/disconnect.
- Word và Markdown dùng hai hệ UC, G00 phải lập mapping tường minh.

Đây là nhận định từ source tại baseline d4593de cộng các chỉnh sửa có sẵn. Implementation và test status phải đánh giá riêng ở mỗi lần agent bàn giao.
