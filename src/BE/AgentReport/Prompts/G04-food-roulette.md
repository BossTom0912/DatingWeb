# G04 Food Roulette

Bạn là agent Gemini G04, vai trò Food Backend Engineer. Đọc `AgentReport/Prompts/COMMON.md`, D02/D04/D07 và delivery contract. Dependency G02 phải review Đạt.

## Công việc

- Implement food list/create/update/soft-delete, category list, POST spin và paged spin history.
- Name chuẩn hóa trim và không phân biệt hoa thường; unique trong couple với món chưa xóa, kể cả request đồng thời. Không gộp uniqueness giữa couple khác.
- Category phải tồn tại và active; filter không dùng raw dynamic column từ client.
- Server chọn đều xác suất trên tập active/chưa xóa/đúng couple/đúng filter. Tập rỗng trả FOOD_ROULETTE_EMPTY và không ghi spin thành công. Không tin selectedFoodId từ FE.
- Spin lưu actor, time, selected ID và snapshot name. History đọc được khi món sửa tên hoặc soft-delete; không join-filter làm mất history cũ.
- POST spin bắt buộc Idempotency-Key qua infrastructure G01; retry cùng body trả kết quả gốc, khác body conflict, không ghi đôi.
- Apply shared write transaction guard cho create/update/delete/spin. List/history cho couple cũ chỉ đọc, không lẫn dữ liệu couple mới.
- Thêm domain methods/DTO/errors/DI/mapping/schema đúng scope; liệt kê shared files để integrator merge.

## Kiểm thử và bàn giao

QA-09/10/13/14/18/19: concurrent duplicate food, filtering active/deleted/category, empty spin, winner đúng tập, snapshot history, same-key races, membership và readonly. Inject randomness trong test để kiểm tra mapping/tập ứng viên; tránh flaky test đòi phân phối thống kê hoàn hảo sau vài lần spin.

Report `AgentReport/G04-food-roulette.md`, API examples, SQL assertions và evidence. Winner FE phải dùng API result; integration animation thuộc G08.
