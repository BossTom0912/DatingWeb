# Task test FE: ghép đôi và ngắt kết nối bằng hai tài khoản

## Mục tiêu

Xác nhận frontend gọi API disconnect thật, chỉ đổi giao diện sau khi API thành công, và khi tài khoản còn lại tải lại trạng thái từ server thì không còn cặp đang hoạt động.

## Điều kiện trước khi test

- Backend đã khởi động với phiên bản có `POST /api/couples/current/disconnect`.
- Frontend chạy với `VITE_API_BASE_URL` trỏ đến đúng backend, ví dụ `http://localhost:5229`.
- Chuẩn bị hai tài khoản đã xác thực email, gọi là **Account A** và **Account B**.
- Cả hai chưa có cặp active. Nếu cần, gọi `GET /api/couples/current` cho từng account; kết quả mong đợi trước lúc ghép là `404 COUPLE_NOT_FOUND`.
- Mở hai phiên trình duyệt độc lập: một cửa sổ thường cho A và một cửa sổ Incognito hoặc browser profile khác cho B. Không dùng chung profile vì access token/localStorage sẽ bị dùng chung.

## Kịch bản

| Bước | Thao tác | Kết quả mong đợi |
| --- | --- | --- |
| 1 | Đăng nhập Account A, vào màn **Mã Ghép Đôi**, sao chép Aura ID của A. | A ở trạng thái chưa ghép; hiển thị Aura ID. |
| 2 | Đăng nhập Account B ở phiên trình duyệt thứ hai, lấy Aura ID của B. | B ở trạng thái chưa ghép. |
| 3 | Trên A, nhập Aura ID của B và gửi lời mời. | Thông báo gửi lời mời thành công. Network có `POST /api/couple-invitations` trả `201`. |
| 4 | Trên B, chờ lời mời xuất hiện hoặc tải lại trang; nhấn **Đồng ý** và xác nhận ngày bắt đầu. | B được ghép đôi. `POST /api/couple-invitations/{id}/accept` trả `200`. |
| 5 | Tải lại cả A và B, sau đó vào Dashboard. | Cả hai hiển thị cùng tên cặp/partner và trạng thái kết nối. `GET /api/couples/current` của mỗi bên trả `200`, cùng Couple ID, `status: Active`. |
| 6 | Trên A, nhấn **Quay lại Trang ghép** (Disconnect) ở sidebar hoặc menu mobile. | Nút bị disable trong lúc gửi yêu cầu. Network có `POST /api/couples/current/disconnect` trả `200` với `data.status: Disconnected`. Chỉ sau đó A quay về màn ghép đôi. |
| 7 | Kiểm tra lại phía A. | A không còn hiển thị partner/couple ở UI; localStorage `aura_couple_<user>` lưu `isConnected: false`. |
| 8 | Trên B, tải lại trang để lấy trạng thái mới từ server. | B quay về trạng thái chưa ghép, không còn hiển thị partner/couple. Network `GET /api/couples/current` trả `404` với error code `COUPLE_NOT_FOUND`. |
| 9 | Mở DevTools Network ở B và xác nhận response sau bước 8. | Không có response `200 Active` còn lại cho `GET /api/couples/current`. |

## Test lỗi bắt buộc

1. Trên A, mở DevTools > Network và bật Offline (hoặc dừng backend), sau đó bấm Disconnect.
2. Kỳ vọng: hiện thông báo lỗi; A **vẫn** ở Dashboard và `isConnected` không đổi. Không được chuyển màn hình trước khi API thành công.
3. Bật lại backend/network, bấm Disconnect lần nữa.
4. Kỳ vọng: request trả `200` và hai account theo các bước 6–8 đều bị ngắt kết nối.

## Dữ liệu cần gửi lại khi có lỗi

- Account nào thực hiện thao tác (A/B), bước xảy ra lỗi, ảnh chụp UI.
- Request URL, HTTP status và response body trong Network.
- Giá trị `aura_current_user`, `aura_has_entered`, `aura_couple_<username>` của profile bị lỗi (che access token/refresh token).
- Log backend tại thời điểm gọi `POST /api/couples/current/disconnect`.
