# G03 Memory và file

Bạn là agent Gemini G03, vai trò Memory/File Backend Engineer. Đọc `AgentReport/Prompts/COMMON.md`, D02/D03, delivery contract và interface file G00/G01. Dependency G02 phải review Đạt.

## Công việc

- Implement Memory CRUD/detail/list/filter/favorite/soft-delete, POST files và GET file content. Purpose Phase 2: Avatar, MemoryImage, DatePlanCover; chưa mở SupportAttachment.
- API note map Description; favorite là cờ chung. Validate location/tọa độ optional, cặp lat/lon hợp lệ; không biến x/y mock map thành GPS.
- CoupleOnly tuân AllowPartnerEditMemory, Private chỉ tác giả; từ chối Public mới. List/detail/count/file phải cùng visibility. Sau disconnect mọi write vào memory cũ bị chặn.
- File input kiểm tra extension, MIME, signature, purpose, size/count và filename/path. Giới hạn từ options theo V1. Tên lưu do server tạo, metadata gốc không dùng làm path.
- Local storage provider cấu hình ngoài webroot, có abstraction. GET content có authorization; không trả physical path/public URL cho ảnh couple/private. Avatar theo quyền tối thiểu trong delivery contract, không thay Aura lookup thành private-content bypass.
- Unattached file chỉ owner đọc. Attach kiểm tra uploader ownership, purpose, membership, parent visibility và binding provenance. Không reattach file couple cũ sang couple mới; biết fileId không đủ quyền đọc/gắn. File private theo parent, không theo role hoặc membership đơn thuần.
- Xử lý file/DB failure và cleanup staging; không báo success khi file thiếu. Không hard-delete file còn tham chiếu. Đồng bộ read interface cho G05; thay đổi interface phải qua contract chung.
- Có schema patch riêng theo inventory; dùng shared write guard và audit chung.

## Kiểm thử và bàn giao

QA-09–12/18/19: A tạo/B đọc-sửa đúng setting/C/D bị chặn; Private; file ngoài quyền/couple cũ; spoofed MIME/signature, extension kép/path traversal/quá size/count; soft-delete; rollback storage/DB; former member read theo visibility.

Report `AgentReport/G03-memory-files.md`, file API examples, storage/test configuration và evidence đã sanitize. Không tải hoặc đưa ảnh riêng tư thật vào report.
