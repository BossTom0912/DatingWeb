# Báo cáo kiểm thử ghép đôi và disconnect

**Ngày:** 15/07/2026  
**Môi trường:** API cục bộ `http://localhost:5229`; frontend Vite `http://localhost:3001`

## Tài khoản dùng để kiểm thử

| Vai trò | Email | Tên hiển thị | Trạng thái |
| --- | --- | --- | --- |
| Người 1 | `tommy090305@gmail.com` | Hà | Đăng nhập API thành công; chưa ghép đôi |
| Người 2 | `bosstom090305@gmail.com` | Nina | Đã xác thực và ghép đôi thành công |

Mật khẩu Nina là mật khẩu test riêng và không được ghi vào báo cáo.

## Kết quả đã kiểm chứng

| Hạng mục | Kết quả | Bằng chứng |
| --- | --- | --- |
| Đăng nhập Tommy | PASS | `POST /api/auth/login` trả HTTP 200, tài khoản Hà |
| Tommy chưa có cặp | PASS | `GET /api/couples/current` trả HTTP 404 |
| Đăng ký Nina | PASS | `POST /api/auth/register` trả HTTP 201, email xác thực đã được gửi tới `bosstom090305@gmail.com` |
| Xác thực Nina | PASS | `POST /api/auth/verify-email` trả HTTP 200 |
| Ghép đôi qua lời mời | PASS | Tommy gửi lời mời (HTTP 201); Nina chấp nhận (HTTP 200) |
| Trạng thái cặp sau ghép đôi | PASS | Cả Tommy và Nina gọi `GET /api/couples/current` đều trả HTTP 200 và cùng một Couple ID; trạng thái `Active` |
| Disconnect thật ở backend | FAIL / chưa hỗ trợ | `DELETE /api/couples/current` trả HTTP 405, header `Allow: GET`; không có endpoint disconnect/unpair |

## Phát hiện quan trọng về Disconnect

Nút disconnect của frontend gọi `handleReturnToPairing` trong `src/FE/aura-of-intimacy/src/App.tsx`. Hàm này chỉ đặt `isConnected: false` trong state và localStorage của trình duyệt; không gọi API. Kiểm tra API xác nhận không có endpoint server-side tương ứng: `DELETE /api/couples/current` bị từ chối với HTTP 405 và `Allow: GET`.

Do đó, khi có cặp thật ở backend, thao tác này chỉ làm giao diện của phiên hiện tại quay về màn hình ghép đôi. Nó không thể hiện ngắt kết nối thật cho người còn lại và không cập nhật trạng thái `Couple` ở server.

## Bước còn lại

1. Bổ sung API disconnect/unpair để đổi trạng thái Couple trên server và đồng bộ cho cả hai thành viên.
2. Gọi API đó từ nút disconnect của frontend, chỉ cập nhật UI sau khi API thành công.
3. Thêm kiểm thử end-to-end: ghép đôi -> disconnect -> cả hai `GET /api/couples/current` phản ánh trạng thái đã ngắt.

## Ghi chú môi trường

- API đã chạy sẵn. `dotnet build` bị chặn khi sao chép DLL vì tiến trình API/Visual Studio đang khóa file, không phải lỗi biên dịch được xác nhận.
- Vite cổng 3000 đang bận nên phiên test chạy tại cổng 3001.
- Trình duyệt tích hợp không khởi tạo được (`Cannot redefine property: process`), nên chưa có bằng chứng UI/screenshot; các kết quả trên là kiểm thử API thật và kiểm tra source của UI.
