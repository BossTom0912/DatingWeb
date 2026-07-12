from __future__ import annotations

from pathlib import Path

from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Cm, Inches, Pt, RGBColor


ROOT = Path(__file__).resolve().parents[1]
OUTPUT_DIR = ROOT / "docs" / "requirement"
OUTPUT_PATH = OUTPUT_DIR / "DatingWeb_Requirement_Document_V1.docx"


def set_cell_shading(cell, fill: str) -> None:
    tc_pr = cell._tc.get_or_add_tcPr()
    shd = OxmlElement("w:shd")
    shd.set(qn("w:fill"), fill)
    tc_pr.append(shd)


def set_cell_text(cell, text: str, bold: bool = False) -> None:
    cell.text = ""
    paragraph = cell.paragraphs[0]
    paragraph.alignment = WD_ALIGN_PARAGRAPH.LEFT
    run = paragraph.add_run(text)
    run.bold = bold
    run.font.name = "Arial"
    run.font.size = Pt(10)
    cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER


def add_table(doc: Document, headers: list[str], rows: list[list[str]], widths: list[float] | None = None):
    table = doc.add_table(rows=1, cols=len(headers))
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.style = "Table Grid"
    hdr = table.rows[0].cells
    for i, header in enumerate(headers):
        set_cell_text(hdr[i], header, bold=True)
        set_cell_shading(hdr[i], "E8EEF5")
        if widths:
            hdr[i].width = Inches(widths[i])
    for row in rows:
        cells = table.add_row().cells
        for i, value in enumerate(row):
            set_cell_text(cells[i], value)
            if widths:
                cells[i].width = Inches(widths[i])
    doc.add_paragraph()
    return table


def add_bullets(doc: Document, items: list[str]) -> None:
    for item in items:
        doc.add_paragraph(item, style="List Bullet")


def add_numbered(doc: Document, items: list[str]) -> None:
    for item in items:
        doc.add_paragraph(item, style="List Number")


def add_heading(doc: Document, text: str, level: int = 1) -> None:
    doc.add_heading(text, level=level)


def add_paragraph(doc: Document, text: str = "") -> None:
    paragraph = doc.add_paragraph()
    paragraph.add_run(text)


def configure_document(doc: Document) -> None:
    section = doc.sections[0]
    section.top_margin = Inches(1)
    section.bottom_margin = Inches(1)
    section.left_margin = Inches(1)
    section.right_margin = Inches(1)
    section.header_distance = Inches(0.492)
    section.footer_distance = Inches(0.492)

    styles = doc.styles
    normal = styles["Normal"]
    normal.font.name = "Arial"
    normal.font.size = Pt(11)
    normal.paragraph_format.space_after = Pt(6)
    normal.paragraph_format.line_spacing = 1.15

    for style_name, size, color, before, after in [
        ("Heading 1", 16, "2E74B5", 16, 8),
        ("Heading 2", 13, "2E74B5", 12, 6),
        ("Heading 3", 12, "1F4D78", 8, 4),
    ]:
        style = styles[style_name]
        style.font.name = "Arial"
        style.font.size = Pt(size)
        style.font.color.rgb = RGBColor.from_string(color)
        style.paragraph_format.space_before = Pt(before)
        style.paragraph_format.space_after = Pt(after)


def add_title_page(doc: Document) -> None:
    title = doc.add_paragraph()
    title.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = title.add_run("DatingWeb / Aura of Intimacy")
    run.bold = True
    run.font.name = "Arial"
    run.font.size = Pt(24)
    run.font.color.rgb = RGBColor.from_string("0B2545")

    subtitle = doc.add_paragraph()
    subtitle.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = subtitle.add_run("Requirement Document V1")
    run.font.name = "Arial"
    run.font.size = Pt(16)
    run.font.color.rgb = RGBColor.from_string("1F4D78")

    doc.add_paragraph()
    add_table(
        doc,
        ["Thông tin", "Giá trị"],
        [
            ["Tên tài liệu", "DatingWeb Requirement Document V1"],
            ["Tác giả", "Tom"],
            ["Ngày tạo", "12/07/2026"],
            ["Vai trò thực hiện", "Solo project: FE, BE, PM, BA, Tester"],
            ["Backend", ".NET 8, ASP.NET Core, SQL Server, Clean Architecture"],
            ["Frontend", "React/Vite prototype tại src/FE/aura-of-intimacy"],
            ["Trạng thái", "Bản định hướng để duyệt trước khi triển khai base BE đầy đủ"],
        ],
        [1.9, 4.4],
    )
    doc.add_page_break()


def add_overview(doc: Document) -> None:
    add_heading(doc, "1. Mục Đích Tài Liệu")
    add_paragraph(
        doc,
        "Tài liệu này là nguồn tham chiếu nghiệp vụ và kỹ thuật để thiết kế, xây dựng, kiểm thử và mở rộng hệ thống DatingWeb. "
        "Mục tiêu là giảm quyết định cảm tính khi code, đặc biệt với database, domain entity, role, trạng thái nghiệp vụ, API và business rule.",
    )
    add_bullets(
        doc,
        [
            "Chuẩn hóa phạm vi MVP và hướng mở rộng.",
            "Chốt role, status, use case, flow chính và business rule.",
            "Làm cơ sở cho thiết kế database, domain model, API contract và test case.",
            "Đảm bảo nguyên tắc không hardcode business value trong controller/service.",
        ],
    )

    add_heading(doc, "2. Mục Tiêu Sản Phẩm")
    add_paragraph(
        doc,
        "DatingWeb là ứng dụng đồng hành lãng mạn giúp các cặp đôi nuôi dưỡng mối quan hệ thông qua kết nối Aura ID, đếm ngày yêu, lưu kỷ niệm, chọn món ăn, lập kế hoạch hẹn hò và theo dõi mục tiêu tiết kiệm chung.",
    )

    add_heading(doc, "3. Phạm Vi")
    add_table(
        doc,
        ["Nhóm", "Trong phạm vi V1", "Ngoài phạm vi V1"],
        [
            ["Auth", "Đăng ký, đăng nhập, refresh token, logout, force logout", "SSO mạng xã hội"],
            ["Couple", "Tạo lời mời, accept/reject/cancel, disconnect, history", "Nhiều người trong một relationship"],
            ["Memory", "CRUD kỷ niệm, hình ảnh, vị trí, favorite", "Public social feed đầy đủ"],
            ["Food", "Danh sách món ăn và roulette", "Đặt món/ship đồ ăn"],
            ["Date Plan", "Kế hoạch, activity, checklist, diary note", "Booking nhà hàng/sự kiện thật"],
            ["Piggy Bank", "Goal, transaction, current amount", "Thanh toán/ngân hàng thật"],
            ["Notification", "Lưu notification trong database", "Email/push real-time"],
            ["Admin/Manager", "User, report, support, setting, audit", "CRM vận hành lớn"],
        ],
        [1.3, 2.8, 2.2],
    )


def add_roles(doc: Document) -> None:
    add_heading(doc, "4. Role Và Quyền")
    add_paragraph(doc, "Hệ thống dùng duy nhất role `USER` cho người dùng cuối. Không dùng lẫn `CUSTOMER` trong code, route, seed, policy hoặc enum.")
    add_table(
        doc,
        ["Role", "Mục đích", "Nhóm quyền chính"],
        [
            ["USER", "Người dùng app, kết nối với partner và sử dụng các chức năng couple.", "Profile, couple, invitation, memory, food, date plan, piggy bank, notification, support ticket."],
            ["MANAGER", "Người vận hành xử lý report, support và nội dung mẫu.", "Report moderation, support ticket, content template, manager dashboard."],
            ["ADMIN", "Chủ hệ thống quản trị cấu hình, user, role và audit.", "Manage users, roles, permissions, system settings, audit logs, force logout."],
        ],
        [1.2, 2.5, 2.6],
    )


def add_domain_and_status(doc: Document) -> None:
    add_heading(doc, "5. Domain Chính Và Trạng Thái")
    add_table(
        doc,
        ["Domain", "Status", "Ý nghĩa"],
        [
            ["Couple", "Active", "Hai user đang là một couple và có quyền ghi dữ liệu chung."],
            ["Couple", "Disconnected", "Quan hệ đã kết thúc, dữ liệu chung chuyển sang read-only."],
            ["Couple", "Archived", "Ẩn khỏi danh sách thường, giữ cho lịch sử/quản trị."],
            ["Invitation", "Pending", "Lời mời còn hiệu lực và có thể phản hồi."],
            ["Invitation", "Accepted", "Lời mời đã tạo active couple."],
            ["Invitation", "Rejected", "Người nhận từ chối."],
            ["Invitation", "Expired", "Quá thời hạn cấu hình."],
            ["Invitation", "Cancelled", "Người gửi hủy trước khi accepted."],
            ["DatePlan", "Draft/Planned/Done/Cancelled/Archived", "Vòng đời kế hoạch hẹn hò."],
            ["PiggyBankGoal", "Active/Completed/Archived", "Vòng đời mục tiêu tiết kiệm."],
            ["Report", "Pending/Reviewing/Resolved/Rejected", "Vòng đời xử lý báo cáo."],
            ["SupportTicket", "Open/InProgress/Resolved/Closed", "Vòng đời hỗ trợ người dùng."],
        ],
        [1.4, 2.2, 2.7],
    )


def add_use_cases(doc: Document) -> None:
    add_heading(doc, "6. Use Case Chính")
    add_table(
        doc,
        ["Mã", "Actor", "Use case", "Kết quả mong muốn"],
        [
            ["UC-01", "USER", "Đăng ký tài khoản", "User, profile và Aura ID được tạo."],
            ["UC-02", "USER", "Đăng nhập", "Nhận access token và refresh token."],
            ["UC-03", "USER", "Cập nhật profile", "Thông tin cá nhân, avatar, ngày bắt đầu được lưu."],
            ["UC-04", "USER", "Gửi lời mời couple bằng Aura ID", "Invitation Pending được tạo nếu hợp lệ."],
            ["UC-05", "USER", "Chấp nhận lời mời", "Couple và CoupleMembers được tạo trong transaction."],
            ["UC-06", "USER", "Disconnect couple", "Couple chuyển Disconnected, dữ liệu chung read-only."],
            ["UC-07", "USER", "Quản lý Memory Map", "Tạo, sửa, xóa mềm, lọc kỷ niệm."],
            ["UC-08", "USER", "Food Roulette", "Random món ăn từ danh sách couple."],
            ["UC-09", "USER", "Quản lý Date Plan", "Lập kế hoạch, checklist, activity và diary note."],
            ["UC-10", "USER", "Quản lý Piggy Bank", "Goal và transaction nhất quán tiền."],
            ["UC-11", "USER", "Tạo support ticket", "Ticket được gửi cho manager xử lý."],
            ["UC-12", "MANAGER", "Xử lý report/support", "Cập nhật trạng thái, note và quyết định."],
            ["UC-13", "ADMIN", "Quản lý user/role/setting", "Thay đổi cấu hình hệ thống có audit log."],
        ],
        [0.75, 0.9, 2.25, 2.5],
    )


def add_flows(doc: Document) -> None:
    add_heading(doc, "7. Luồng Nghiệp Vụ Chi Tiết")
    flows = {
        "7.1 Auth và token": [
            "User đăng ký hoặc đăng nhập.",
            "Hệ thống kiểm tra trạng thái user Active.",
            "Sinh access token ngắn hạn và refresh token dài hạn.",
            "Khi refresh, token cũ bị revoke và token mới được cấp.",
            "Nếu phát hiện refresh token reuse, revoke toàn bộ token family/session.",
        ],
        "7.2 Kết nối couple": [
            "User A nhập Aura ID của User B.",
            "Hệ thống kiểm tra Aura ID tồn tại, không phải chính mình, cả hai chưa có active couple.",
            "Nếu chưa có pending invitation trùng, tạo invitation Pending.",
            "User B accept trong thời hạn.",
            "Trong một transaction, hệ thống lock invitation, kiểm tra active couple, tạo Couple và hai CoupleMembers.",
        ],
        "7.3 Disconnect couple": [
            "Một partner yêu cầu disconnect.",
            "Hệ thống kiểm tra couple Active và user là member.",
            "Set Couple Disconnected, set member Left và LeftAt.",
            "Shared data chuyển read-only.",
            "Mỗi user có thể tạo couple mới; reconnect cùng người cũ tạo Couple row mới.",
        ],
        "7.4 Piggy Bank": [
            "User tạo goal Active với target amount và currency.",
            "Mỗi transaction được ghi cùng lúc với update CurrentAmount.",
            "Không cho CurrentAmount âm.",
            "Goal Archived không nhận transaction.",
            "Concurrency xử lý bằng RowVersion hoặc lock transaction.",
        ],
        "7.5 Report và support": [
            "USER tạo report hoặc support ticket.",
            "MANAGER nhận xử lý và chuyển trạng thái Reviewing/InProgress.",
            "MANAGER thêm note hoặc message.",
            "Case được Resolved/Rejected/Closed tùy nghiệp vụ.",
            "Các thay đổi quan trọng ghi audit log.",
        ],
    }
    for title, steps in flows.items():
        add_heading(doc, title, 2)
        add_numbered(doc, steps)


def add_business_rules(doc: Document) -> None:
    add_heading(doc, "8. Business Rules")
    add_heading(doc, "8.1 Không hardcode", 2)
    add_bullets(
        doc,
        [
            "Role, permission, policy phải dùng constants hoặc seed data.",
            "Status nghiệp vụ phải dùng enum hoặc lookup phù hợp.",
            "Limit, expiry, provider, file size, token lifetime phải đọc từ configuration/AppSettings.",
            "Response message dùng resource hoặc error code, không rải string trong service/controller.",
        ],
    )

    add_heading(doc, "8.2 Aura ID", 2)
    add_bullets(
        doc,
        [
            "Aura ID unique với profile active, không dự đoán được, không lộ email/phone/database ID.",
            "Sinh khi tạo profile, format đề xuất uppercase alphanumeric 8-12 ký tự.",
            "User chỉ được regenerate khi không có invitation pending inbound/outbound.",
            "Regenerate làm invalid lookup bằng Aura ID cũ; invitation lịch sử giữ ReceiverAuraId cũ để audit.",
        ],
    )

    add_heading(doc, "8.3 Invitation duplicate và hai chiều", 2)
    add_bullets(
        doc,
        [
            "Cùng sender không được tạo hai Pending invitation tới cùng ReceiverAuraId.",
            "Nếu A mời B và B mời A khi lời mời đầu còn Pending, không tạo thêm pending riêng.",
            "Acceptance phải chạy trong transaction, lock invitation row và kiểm tra active couple của cả hai user.",
            "Chỉ Pending invitation mới được accepted.",
        ],
    )

    add_heading(doc, "8.4 File upload", 2)
    add_bullets(
        doc,
        [
            "V1 cho phép image: jpg, jpeg, png, webp. Video mp4/mov để sau.",
            "Avatar tối đa 3 MB; memory/date cover tối đa 10 MB; support attachment tối đa 10 MB/file.",
            "Validate extension và MIME type; không dùng client file name làm storage path.",
            "File delete dùng soft-delete trước; physical cleanup qua scheduled job.",
        ],
    )

    add_heading(doc, "8.5 Pagination, sorting, filtering", 2)
    add_bullets(
        doc,
        [
            "List API dùng pageNumber, pageSize, sortBy, sortDirection, keyword và filter theo domain.",
            "pageNumber mặc định 1; pageSize mặc định 20; max mặc định 100 hoặc đọc config.",
            "sortBy phải mapping qua whitelist, không dùng raw column từ client.",
            "Response list có items, pageNumber, pageSize, totalItems, totalPages, hasPreviousPage, hasNextPage.",
        ],
    )

    add_heading(doc, "8.6 Notification", 2)
    add_bullets(
        doc,
        [
            "V1 chỉ lưu notification trong database.",
            "Email/push là provider tương lai và phải đi qua abstraction.",
            "NotificationSettings quyết định event nào được sinh notification.",
        ],
    )

    add_heading(doc, "8.7 Audit log", 2)
    add_bullets(
        doc,
        [
            "Lưu actor, action, entity, entity id, UTC time, path, method, IP, user agent.",
            "Lưu before/after JSON cho field nghiệp vụ thay đổi.",
            "Không lưu password, raw token, OTP secret, binary file, payment/provider secret.",
        ],
    )

    add_heading(doc, "8.8 Concurrency", 2)
    add_bullets(
        doc,
        [
            "PiggyBank transaction và update CurrentAmount phải nằm trong một database transaction.",
            "PiggyBankGoal dùng RowVersion hoặc lock tương đương.",
            "Invitation acceptance phải idempotent và race-safe.",
            "Database có unique filtered index để một user chỉ có một active couple membership.",
        ],
    )


def add_api_and_database(doc: Document) -> None:
    add_heading(doc, "9. API Định Hướng")
    add_table(
        doc,
        ["Nhóm API", "USER", "MANAGER", "ADMIN"],
        [
            ["Auth", "register, login, refresh, logout, logout-all", "login/logout", "force logout user"],
            ["Profile", "get/update profile, regenerate Aura ID", "view user context khi xử lý case", "lock/unlock/delete user"],
            ["Couple", "invite, accept, reject, cancel, disconnect, history", "inspect khi có report/support", "inspect/audit"],
            ["Memory/Food/Date/Piggy", "CRUD trong active couple", "moderate nếu bị report", "audit/config"],
            ["Report", "create/list own report", "queue, assign, review, resolve/reject", "view all, policy/config"],
            ["Support", "create/reply/list own ticket", "assign, reply, resolve, close", "view all, policy/config"],
            ["Settings", "read own notification settings", "limited operational config", "manage app settings/roles/permissions"],
        ],
        [1.25, 2.0, 1.9, 1.4],
    )

    add_heading(doc, "10. Database Và Domain")
    add_paragraph(doc, "Database dùng SQL Server. Entity nghiệp vụ nằm trong Domain; EF Core DbContext và mapping nằm trong Infrastructure.")
    add_table(
        doc,
        ["Nhóm bảng", "Bảng chính", "Lý do tồn tại"],
        [
            ["Identity", "Users, UserProfiles, Roles, Permissions, RefreshTokens", "Auth, profile, phân quyền, token lifecycle."],
            ["Couple", "Couples, CoupleMembers, CoupleInvitations, CoupleSettings", "Kết nối partner, trạng thái quan hệ, lời mời, setting riêng couple."],
            ["Memory", "Memories, MemoryFiles", "Lưu kỷ niệm và hình ảnh liên quan."],
            ["Food", "FoodItems, FoodRouletteSpins", "Nguồn random món ăn và lịch sử kết quả."],
            ["Date", "DatePlans, Activities, ChecklistItems, DiaryNotes", "Lập kế hoạch hẹn hò và ghi chú sau buổi hẹn."],
            ["Piggy", "PiggyBankGoals, PiggyBankTransactions", "Theo dõi mục tiêu tiết kiệm và lịch sử tiền."],
            ["Operation", "Notifications, Reports, SupportTickets, AuditLogs, AppSettings", "Vận hành, hỗ trợ, audit và cấu hình runtime."],
        ],
        [1.2, 2.25, 2.85],
    )

    add_heading(doc, "11. Backend Architecture")
    add_table(
        doc,
        ["Project", "Trách nhiệm"],
        [
            ["DatingWeb.Domain", "Entity, enum, domain rule cốt lõi, không phụ thuộc Infrastructure."],
            ["DatingWeb.Application", "Use case, interface, validation, policy/role constants, DTO mapping logic nếu cần."],
            ["DatingWeb.Infrastructure", "EF Core, SQL Server, repository/service implementation, provider ngoài."],
            ["DatingWeb.Api", "Controller, middleware, auth, DI root, Swagger/OpenAPI về sau."],
            ["DatingWeb.Contracts", "Request/response DTO, shared API boundary contract."],
        ],
        [1.9, 4.4],
    )


def add_testing_and_approval(doc: Document) -> None:
    add_heading(doc, "12. Kiểm Thử Và Tiêu Chí Duyệt")
    add_bullets(
        doc,
        [
            "Build BE không warning/error trước khi merge chức năng.",
            "API list phải có pagination metadata và validate sort whitelist.",
            "Auth phải test refresh rotation, logout, revoke, force logout.",
            "Invitation phải test duplicate, hai chiều, expired, concurrent accept.",
            "Disconnect phải test read-only dữ liệu cũ và tạo couple mới.",
            "Piggy Bank phải test transaction concurrency và không âm CurrentAmount.",
            "Upload phải test file type, MIME, size và ownership.",
            "Audit log phải test không lưu secret/raw token/password.",
        ],
    )

    add_heading(doc, "13. Roadmap Triển Khai")
    add_numbered(
        doc,
        [
            "Chốt requirement và business rules trong tài liệu này.",
            "Chốt database V1 và mapping domain entity.",
            "Thêm EF Core, DbContext, configurations và migrations.",
            "Implement Auth/User/Profile/Aura ID.",
            "Implement Couple Invitation và Disconnect.",
            "Implement Dashboard, Memory, Food, Date Plan.",
            "Implement Piggy Bank với concurrency.",
            "Implement Report, Support, Notification, Audit.",
            "Bổ sung Manager/Admin UI nếu cần.",
        ],
    )


def add_footer(doc: Document) -> None:
    for section in doc.sections:
        footer = section.footer.paragraphs[0]
        footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
        run = footer.add_run("DatingWeb Requirement Document V1 - Tom - 12/07/2026")
        run.font.name = "Arial"
        run.font.size = Pt(9)
        run.font.color.rgb = RGBColor.from_string("555555")


def build() -> None:
    OUTPUT_DIR.mkdir(parents=True, exist_ok=True)
    doc = Document()
    configure_document(doc)
    add_title_page(doc)
    add_overview(doc)
    add_roles(doc)
    add_domain_and_status(doc)
    add_use_cases(doc)
    add_flows(doc)
    add_business_rules(doc)
    add_api_and_database(doc)
    add_testing_and_approval(doc)
    add_footer(doc)
    doc.save(OUTPUT_PATH)
    print(OUTPUT_PATH)


if __name__ == "__main__":
    build()
