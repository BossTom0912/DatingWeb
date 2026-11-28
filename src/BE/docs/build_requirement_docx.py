from __future__ import annotations

from pathlib import Path

from docx import Document
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.enum.text import WD_ALIGN_PARAGRAPH
from docx.oxml import OxmlElement
from docx.oxml.ns import qn
from docx.shared import Inches, Pt, RGBColor


ROOT = Path(__file__).resolve().parents[1]
OUTPUT_DIR = ROOT / "docs" / "requirement"
OUTPUT_PATH = OUTPUT_DIR / "DatingWeb_Requirement_Document_V1.docx"
REVIEW_DATE = "28/11/2026"
REVIEW_COMMIT = "4c5865d"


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
    paragraph.paragraph_format.space_after = Pt(3)
    paragraph.paragraph_format.line_spacing = 1.1
    cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER


def add_table(doc: Document, headers: list[str], rows: list[list[str]], widths: list[float] | None = None):
    table = doc.add_table(rows=1, cols=len(headers))
    table.alignment = WD_TABLE_ALIGNMENT.CENTER
    table.style = "Table Grid"
    table.autofit = False
    available_width = doc.sections[0].page_width - doc.sections[0].left_margin - doc.sections[0].right_margin
    weights = widths or [1.0] * len(headers)
    column_widths = [int(available_width * weight / sum(weights)) for weight in weights]
    for column, width in zip(table.columns, column_widths):
        column.width = width
    borders = OxmlElement("w:tblBorders")
    for edge in ("top", "left", "bottom", "right", "insideH", "insideV"):
        border = OxmlElement(f"w:{edge}")
        for key, value in (("val", "single"), ("sz", "4"), ("color", "D9D9D9")):
            border.set(qn(f"w:{key}"), value)
        borders.append(border)
    table._tbl.tblPr.append(borders)
    table.rows[0]._tr.get_or_add_trPr().append(OxmlElement("w:tblHeader"))
    hdr = table.rows[0].cells
    for i, header in enumerate(headers):
        set_cell_text(hdr[i], header, bold=True)
        set_cell_shading(hdr[i], "E8EEF5")
        hdr[i].width = column_widths[i]
    for row in rows:
        cells = table.add_row().cells
        for i, value in enumerate(row):
            set_cell_text(cells[i], value)
            cells[i].width = column_widths[i]
    for row in table.rows:
        row._tr.get_or_add_trPr().append(OxmlElement("w:cantSplit"))
        for cell in row.cells:
            margins = OxmlElement("w:tcMar")
            for side, value in (("top", "80"), ("bottom", "80"), ("left", "90"), ("right", "90")):
                margin = OxmlElement(f"w:{side}")
                margin.set(qn("w:w"), value)
                margin.set(qn("w:type"), "dxa")
                margins.append(margin)
            cell._tc.get_or_add_tcPr().append(margins)
    doc.add_paragraph()
    return table


def add_bullets(doc: Document, items: list[str]) -> None:
    for item in items:
        doc.add_paragraph(item, style="List Bullet")


def add_numbered(doc: Document, items: list[str]) -> None:
    numbering = doc.part.numbering_part.element
    abstract = numbering.xpath("./w:abstractNum[w:lvl/w:pStyle[@w:val='ListNumber']]")[0]
    num = numbering.add_num(int(abstract.get(qn("w:abstractNumId"))))
    override = OxmlElement("w:lvlOverride")
    override.set(qn("w:ilvl"), "0")
    start = OxmlElement("w:startOverride")
    start.set(qn("w:val"), "1")
    override.append(start)
    num.append(override)
    for item in items:
        paragraph = doc.add_paragraph(item, style="List Number")
        num_pr = paragraph._p.get_or_add_pPr().get_or_add_numPr()
        num_pr.get_or_add_ilvl().val = 0
        num_pr.get_or_add_numId().val = num.numId


def add_heading(doc: Document, text: str, level: int = 1) -> None:
    doc.add_heading(text, level=level)


def add_paragraph(doc: Document, text: str = "") -> None:
    paragraph = doc.add_paragraph()
    paragraph.add_run(text)


def add_labeled_paragraph(doc: Document, label: str, text: str) -> None:
    paragraph = doc.add_paragraph()
    paragraph.paragraph_format.keep_together = True
    paragraph.add_run(f"{label}: ").bold = True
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

    for style_name, size, before, after in [
        ("Heading 1", 16, 16, 8),
        ("Heading 2", 13, 12, 6),
        ("Heading 3", 12, 8, 4),
    ]:
        style = styles[style_name]
        style.font.name = "Arial"
        style.font.size = Pt(size)
        style.font.color.rgb = RGBColor(0, 0, 0)
        style.paragraph_format.space_before = Pt(before)
        style.paragraph_format.space_after = Pt(after)
        style.paragraph_format.keep_with_next = True
    styles["Title"].font.color.rgb = RGBColor(0, 0, 0)
    styles["Title"].font.name = "Arial"
    for border in styles["Title"].element.xpath(".//w:pBdr"):
        border.getparent().remove(border)


def add_title_page(doc: Document) -> None:
    title = doc.add_paragraph(style="Title")
    title.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = title.add_run("DatingWeb Aura of Intimacy")
    run.bold = True
    run.font.name = "Arial"
    run.font.size = Pt(24)
    run.font.color.rgb = RGBColor(0, 0, 0)

    subtitle = doc.add_paragraph()
    subtitle.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = subtitle.add_run("Requirement Document V1")
    run.font.name = "Arial"
    run.font.size = Pt(16)
    run.font.color.rgb = RGBColor(0, 0, 0)

    add_paragraph(doc, "Tiến độ backend/frontend Phase 1/2 và đối chiếu kiểm thử độc lập (G09)")
    add_paragraph(
        doc,
        "Mã nguồn Phase 1/2 BE (G01–G07) và tích hợp FE (G08) đã có mặt trên nhánh g08-frontend-integration-tom; Phase 3 (Report/Support/Full Staff) vẫn là backlog. "
        "Các đợt G00–G08 hiện ở trạng thái READY FOR REVIEW trên INDEX.md (chưa ghi nhận Codex Đạt) và còn 2 SQL test fail ở QA20_21 cùng finding CORS X-Cache-Lookup."
    )

    doc.add_paragraph()
    add_table(
        doc,
        ["Thông tin", "Giá trị"],
        [
            ["Tên tài liệu", "DatingWeb Requirement Document V1"],
            ["Tác giả", "Tom"],
            ["Ngày tạo", "12/07/2026"],
            ["Ngày cập nhật", REVIEW_DATE],
            ["Commit đối chiếu", REVIEW_COMMIT + " trên nhánh g08-frontend-integration-tom"],
            ["Vai trò thực hiện", "Solo project (Tom) + Codex/Gemini G00–G09"],
            ["Backend", ".NET 8, ASP.NET Core, SQL Server, Clean Architecture"],
            ["Frontend", "React/Vite tích hợp API thật tại src/FE/aura-of-intimacy (Demo tách biệt)"],
            ["Trạng thái", "Phase 1/2 BE+FE đã tích hợp code (chờ owner fix QA findings & Codex review Đạt). Phase 3 giữ nguyên backlog."],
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
    add_paragraph(doc, "Mục 14 ghi hiện trạng backend; mục 15 mô tả các flow cần hoàn thiện; mục 16 ghi quyết định Phase 1/2 đã chốt và phần Phase 3 còn cần đặc tả. Bộ prompt Gemini nằm trong BE/AgentReport. Quyết định hoặc yêu cầu mục tiêu không đồng nghĩa chức năng đã được triển khai hoặc kiểm thử.")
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
            ["Auth", "Đăng ký qua OTP email, đăng nhập, refresh token, logout; force logout là yêu cầu quản trị", "SSO mạng xã hội"],
            ["Couple", "Lời mời; yêu cầu disconnect qua partner/Admin; history", "Nhiều người trong một relationship"],
            ["Memory", "CRUD kỷ niệm, hình ảnh, vị trí, favorite", "Public social feed đầy đủ"],
            ["Food", "Danh sách món ăn và roulette", "Đặt món/ship đồ ăn"],
            ["Date Plan", "Kế hoạch, activity, checklist, diary note", "Booking nhà hàng/sự kiện thật"],
            ["Piggy Bank", "Goal, transaction, current amount", "Thanh toán/ngân hàng thật"],
            ["Notification", "Lưu notification trong database, Phase 2", "Email/push notification; OTP email thuộc Auth riêng"],
            ["Admin/Manager", "Role/policy nền tảng; Admin decision cho disconnect", "Report, support, user/setting/audit đầy đủ ở Phase 3; CRM lớn"],
        ],
        [1.3, 2.8, 2.2],
    )


def add_roles(doc: Document) -> None:
    add_heading(doc, "4. Role Và Quyền")
    add_paragraph(doc, "Hệ thống dùng duy nhất role `USER` cho người dùng cuối. Không dùng lẫn `CUSTOMER` trong code, route, seed, policy hoặc enum.")
    add_paragraph(doc, "Customer trong trao đổi nghiệp vụ tương ứng USER. Bảng quyền dưới đây là phạm vi đích; API hiện có và phần chưa triển khai được tách riêng ở mục 9, 14 và 15.")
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
            ["Disconnect request", "PendingPartnerApproval", "Đã có flow: chờ partner quyết định; couple vẫn Active."],
            ["Disconnect request", "PartnerApproved", "Đã có flow: partner đồng ý và disconnect trong cùng transaction."],
            ["Disconnect request", "PartnerRejected", "Đã có flow: partner từ chối; requester có thể escalate."],
            ["Disconnect request", "PendingAdminReview", "Đã có flow: chờ Admin xét duyệt; couple vẫn Active."],
            ["Disconnect request", "AdminApproved / AdminRejected", "Đã có flow: Admin đồng ý thì disconnect; từ chối thì couple vẫn Active."],
            ["Disconnect request", "Withdrawn / Expired", "Đã có flow/API withdraw và background expiry worker 5 phút (D01)."],
            ["DatePlan", "Draft / Planned / Done / Cancelled / Archived", "Vòng đời kế hoạch hẹn hò."],
            ["PiggyBankGoal", "Active / Completed / Archived", "Vòng đời mục tiêu tiết kiệm."],
            ["Report", "Pending / Reviewing / Resolved / Rejected", "Vòng đời xử lý báo cáo."],
            ["SupportTicket", "Open / InProgress / Resolved / Closed", "Vòng đời hỗ trợ người dùng."],
        ],
        [1.4, 2.2, 2.7],
    )


def add_use_cases(doc: Document) -> None:
    add_heading(doc, "6. Use Case Chính")
    add_table(
        doc,
        ["Mã", "Actor", "Use case", "Kết quả mong muốn"],
        [
            ["UC-01", "USER", "Đăng ký tài khoản", "Tạo PendingRegistration, gửi OTP; verify thành công mới tạo User, profile, Aura ID và token."],
            ["UC-02", "USER", "Đăng nhập", "Nhận access token và refresh token."],
            ["UC-03", "USER", "Cập nhật profile", "DisplayName, bio, birth date, gender và AvatarFileId được lưu; không cập nhật ngày bắt đầu couple qua API profile."],
            ["UC-04", "USER", "Gửi lời mời couple bằng Aura ID", "Invitation Pending được tạo nếu hợp lệ."],
            ["UC-05", "USER", "Chấp nhận lời mời", "Couple và CoupleMembers được tạo trong transaction."],
            ["UC-06", "USER / ADMIN", "Yêu cầu disconnect và lịch sử", "Partner hoặc Admin phê duyệt mới disconnect; yêu cầu history/read-only còn cần hoàn thiện."],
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
            "Register kiểm tra dữ liệu và SMTP, lưu PendingRegistration và gửi OTP; chưa tạo User chính thức.",
            "Verify kiểm tra OTP và thời hạn; thành công tạo User, profile, Aura ID, role mặc định và NotificationSetting, rồi cấp token.",
            "Login kiểm tra mật khẩu, trạng thái Active, chưa bị xóa và đã xác thực email; cấp JWT access token cùng refresh token.",
            "Khi refresh, token cũ bị revoke và token mới được cấp.",
            "Nếu refresh token đã bị revoke được dùng lại, code hiện tại revoke mọi refresh token đang active của user.",
            "Logout revoke refresh token phiên hiện tại; logout-all revoke mọi refresh token active. Admin force logout chưa có API.",
        ],
        "7.2 Kết nối couple": [
            "User A nhập Aura ID của User B.",
            "Hệ thống kiểm tra Aura ID tồn tại, không phải chính mình, cả hai chưa có active couple.",
            "Nếu chưa có pending invitation trùng, tạo invitation Pending.",
            "User B accept trong thời hạn.",
            "Trong transaction Serializable, backend kiểm tra lại invitation và active couple của cả hai, tạo Couple, hai CoupleMembers và CoupleSetting.",
        ],
        "7.3 Disconnect couple": [
            "Quay lại trang ghép đôi chỉ là điều hướng, không thay đổi trạng thái couple.",
            "Active member gửi lý do; backend tạo PendingPartnerApproval và giữ couple Active. Chỉ một yêu cầu mở được tồn tại cho một couple.",
            "Partner còn lại trả lời kèm lý do. Đồng ý: PartnerApproved và disconnect trong cùng transaction. Từ chối: PartnerRejected, couple vẫn Active.",
            "Requester được escalate khi partner từ chối hoặc PendingPartnerApproval đã qua deadline cấu hình; hiện PartnerResponseHours = 72. Quá deadline không tự disconnect.",
            "Admin xét PendingAdminReview và ghi lý do. AdminApproved thực hiện disconnect; AdminRejected giữ couple Active. API hiện dùng policy CanManageUsers.",
            "Disconnect thành công chuyển Couple sang Disconnected và active members sang Left, có LeftAt. Mỗi lần reconnect phải tạo couple mới.",
            "History, read-only dữ liệu cũ, withdraw, expiry, cooldown, notification và audit đầy đủ là yêu cầu còn thiếu; xem mục 15.1 và 16.",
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
        if title == "7.5 Report và support":
            add_paragraph(doc, "Flow mục tiêu Phase 3 (Backlog); chưa có controller/service nghiệp vụ tương ứng trong backend V1.")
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
            "Email/push cho notification là provider tương lai và phải đi qua abstraction; không bao gồm OTP email đã triển khai cho Auth.",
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
    add_heading(doc, "9.1 API đã có controller và service", 2)
    add_paragraph(doc, "Danh sách sau phản ánh mã nguồn BE tại commit đối chiếu. Có endpoint không đồng nghĩa đã xác minh chạy thành công với database, SMTP hoặc đã hoàn tất E2E.")
    add_bullets(doc, [
        "Auth công khai: POST /api/auth/register, /verify-email, /resend-email-verification, /login và /refresh (cùng prefix /api/auth).",
        "Auth có xác thực: GET /api/auth/me; POST /api/auth/logout và /api/auth/logout-all.",
        "Profile và Aura ID: GET /api/me; PUT /api/me/profile; POST /api/me/aura-id/regenerate; GET /api/users/by-aura/{auraId}.",
        "Invitation: GET và POST /api/couple-invitations; POST /api/couple-invitations/{id}/accept, /reject và /cancel.",
        "Couple: GET /api/couples/current; GET /api/couples/current/disconnection-request; POST /api/couples/current/disconnection-requests.",
        "Partner/requester: POST /api/couples/current/disconnection-requests/{requestId}/respond và /escalate.",
        "Admin decision: GET /api/admin/couple-disconnection-requests/pending; POST /api/admin/couple-disconnection-requests/{requestId}/decision, policy CanManageUsers.",
        "Kỹ thuật: GET /api/health; Swagger/OpenAPI đã được cấu hình cho môi trường Development.",
    ])
    add_heading(doc, "9.2 Phạm vi API mục tiêu", 2)
    add_paragraph(doc, "Bảng này là định hướng quyền và khả năng nghiệp vụ, không phải danh sách tính năng đã hoàn thành. API chưa có được mô tả và gắn nhãn ở mục 15.")
    add_table(
        doc,
        ["Nhóm API", "USER", "MANAGER", "ADMIN"],
        [
            ["Auth", "register, login, refresh, logout, logout-all", "login/logout", "force logout user"],
            ["Profile", "get/update profile, regenerate Aura ID", "view user context khi xử lý case", "lock/unlock/delete user"],
            ["Couple", "invite, accept/reject/cancel; request/respond/escalate; history", "inspect khi có report/support", "disconnect decision; inspect/audit"],
            ["Memory / Food / Date / Piggy", "CRUD trong active couple", "moderate nếu bị report", "audit/config"],
            ["Report", "create/list own report", "queue, assign, review, resolve/reject", "view all, policy/config"],
            ["Support", "create/reply/list own ticket", "assign, reply, resolve, close", "view all, policy/config"],
            ["Settings", "read own notification settings", "limited operational config", "manage app settings, roles, permissions"],
        ],
        [1.25, 2.0, 1.9, 1.4],
    )

    add_heading(doc, "10. Database Và Domain")
    add_paragraph(doc, "Database dùng SQL Server. Entity nghiệp vụ nằm trong Domain; EF Core DbContext và mapping nằm trong Infrastructure.")
    add_table(
        doc,
        ["Nhóm bảng", "Bảng chính", "Lý do tồn tại"],
        [
            ["Identity", "Users, UserProfiles, PendingRegistrations, Roles, Permissions, UserRoles, RolePermissions, RefreshTokens", "Auth, OTP trước khi tạo user, profile, phân quyền và token lifecycle."],
            ["Couple", "Couples, CoupleMembers, CoupleInvitations, CoupleSettings, CoupleDisconnectionRequests", "Kết nối, lời mời, setting và quy trình yêu cầu disconnect."],
            ["Memory", "Memories, MemoryImages, MemoryTags, Files", "Kỷ niệm, ảnh, tag và metadata file; chưa có API nghiệp vụ."],
            ["Food", "FoodCategories, FoodItems, FoodRouletteSpins", "Nguồn quay món và lịch sử kết quả; chưa có API nghiệp vụ."],
            ["Date", "DatePlans, DatePlanActivities, DatePlanChecklistItems, DatePlanDiaryNotes", "Kế hoạch, activity, checklist và diary; chưa có API nghiệp vụ."],
            ["Piggy", "PiggyBankGoals, PiggyBankTransactions", "Theo dõi mục tiêu tiết kiệm và lịch sử tiền."],
            ["Operation", "Notifications, NotificationSettings, Reports, ReportNotes, SupportTickets, SupportTicketMessages, AuditLogs, AppSettings", "Nền tảng dữ liệu vận hành; NotificationSetting đã được tạo khi verify tài khoản."],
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
            ["DatingWeb.Api", "Controller, auth, policy, DI root; Swagger/OpenAPI Development đã có."],
            ["DatingWeb.Contracts", "Request/response DTO, shared API boundary contract."],
        ],
        [1.9, 4.4],
    )


def add_testing_and_approval(doc: Document) -> None:
    add_heading(doc, "12. Kiểm Thử Và Tiêu Chí Duyệt")
    add_paragraph(doc, "Đây là tiêu chí nghiệm thu, không phải kết quả test đã đạt. Build, kiểm thử API và E2E được ghi riêng tại mục 14; ma trận tình huống cần kiểm tra nằm ở mục 15.5.")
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
            "Phase 0: giữ baseline requirement, SQL scripts, domain model, EF mappings, response/error, options và auth infrastructure; chưa có EF migrations trong repository.",
            "Phase 1 hiện tại: hoàn thiện Auth/Profile/Aura ID/Couple core; bổ sung các nhánh history/disconnect còn thiếu và kiểm thử hai tài khoản. Dashboard basic hiện mới có dữ liệu couple hiện tại.",
            "Phase 2: triển khai Memory Map, Food Roulette, Date Planner và Piggy Bank cùng API dashboard tổng hợp; áp dụng quyền dữ liệu couple và concurrency ngay trong từng feature.",
            "Phase 2: thêm notification lưu DB tối thiểu và kiểm thử read-only dữ liệu cũ sau disconnect; chạy lại E2E xuyên suốt các feature.",
            "Phase 3: triển khai Report, Support, quản lý user/setting và audit đầy đủ. Admin decision cho disconnect là ngoại lệ đã có từ Phase 1.",
            "Enhancements về sau: email/push notification, AI prompts, calendar sync và các mở rộng ngoài MVP. Auth OTP email đã có và không thuộc nhóm notification mở rộng này.",
        ],
    )


def add_implementation_progress(doc: Document) -> None:
    add_heading(doc, "14. Trạng Thái Triển Khai Ngày 17 11 2026")
    add_paragraph(doc, f"Mốc đối chiếu: {REVIEW_DATE}, nhánh main, commit {REVIEW_COMMIT} ngày 09/11/2026. Phần đánh giá tiến độ chỉ xét backend; giao diện hoặc dữ liệu localStorage không được dùng làm bằng chứng backend đã hoàn thiện.")
    add_labeled_paragraph(
        doc,
        "Đánh giá đối chiếu (28/11/2026 - G09)",
        "BE Phase 1/2 (G01–G07) và FE integration (G08) đã có implementation và test tại 4c5865d: build 0 warning/0 error, UnitTests 179/179 PASS, IntegrationTests 75/77 PASS (2 FAIL tại QA20_21 do hardcoded DateTime.UtcNow vs FakeTime=2026-11-24), "
        "FE lint/build PASS, G09 E2E (18 API/SQL + 11 2-session Edge browser checks) PASS trừ finding CORS missing Expose-Headers X-Cache-Lookup. SMTP Gmail thật giữ NOT RUN / BLOCKED (đã test bằng loopback fake SMTP). INDEX G00–G08 chưa ghi nhận Codex Đạt. Phase 3 giữ nguyên backlog."
    )
    add_paragraph(doc, "Trạng thái triển khai gồm Đã có API/service, Một phần và Chỉ có nền tảng dữ liệu. Trạng thái kiểm chứng được ghi độc lập: build đạt không thay thế test nghiệp vụ, SQL Server, SMTP, phân quyền hoặc concurrency.")
    add_table(doc, ["Nhóm", "Triển khai BE/FE", "Phạm vi đã có / Còn mở", "Kiểm chứng (G09)"], [
        ["Nền tảng", "Đã có API/service & Runner", "5 layer, DbContext, JWT, policy, Swagger, SqlMigrationRunner (V1 + 2 pre-patches + 01..06), IdempotencyService, AuditWriter, TransactionLockHelper.", "Build đạt; QA-23 fresh/upgrade/rerun PASS. Finding: AuthService UtcNow & CORS Expose-Headers."],
        ["Auth và OTP", "Đã có API/service & FE", "Register, verify, resend, login, refresh, logout, logout-all. Admin force logout giữ Phase 3.", "QA-01 HTTP/SQL/Fake-SMTP PASS; real Gmail SMTP NOT RUN / BLOCKED."],
        ["Profile và Aura ID", "Đã có API/service & FE", "Get/update profile, lookup/regenerate Aura ID, Avatar Upload + AuthImage blob.", "QA-12 avatar isolation/ownership PASS."],
        ["Invitation", "Đã có API/service & FE", "Send/list/accept/reject/cancel, NotificationWriter. Lazy expiry khi đọc/phản hồi.", "Unit + QA02/QA03 concurrency SQL + G09 2-session E2E PASS."],
        ["Couple và disconnect", "Đã có API/service & FE", "Request/respond/escalate/withdraw/Admin decision, worker 5 phút, 7d cooldown, history read-only.", "QA04..08 SQL (FakeTimeProvider) + RBAC + G09 History/Reconnect PASS."],
        ["Dashboard tổng hợp", "Đã có API/service & FE", "GET /api/dashboard (hasActiveCouple, couple, partner, daysTogether, summaries, milestones 90 ngày).", "Unit PASS; QA20_21 SQL test FAIL 2/3 (UtcNow vs FakeTime=2026-11-24, owner G07)."],
        ["Memory Map", "Đã có API/service & FE", "MemoriesController + FilesController + LocalFileContentStore (CoupleOnly/Private, optional GPS, G03↔G05 wiring).", "Unit + QA09/12/18/19 SQL + G09 2-session E2E PASS."],
        ["Food Roulette", "Đã có API/service & FE", "FoodCategories/FoodItems/FoodRoulette + CryptoRandomizer + Idempotency-Key.", "Unit + QA13/14/18/19 SQL + G09 E2E PASS. Finding: CORS thiếu Expose X-Cache-Lookup."],
        ["Date Planner", "Đã có API/service & FE", "DatePlans/Activities (HH:mm:ss local)/Checklist freeze/Diary visibility/Cover file.", "Unit + QA09/11/15/18/19 SQL + G09 2-session E2E PASS."],
        ["Piggy Bank", "Đã có API/service & FE", "PiggyBankGoals/Transactions + RowVersion concurrency + Idempotency-Key + options.", "Unit + QA14/16/17/18/19 SQL + G09 409 confirm E2E PASS (cần CORS header expose)."],
        ["Notification", "Đã có API/service & FE", "Notifications list/read/read-all, Settings GET/PUT, UX_Notifications_Event_Recipient dedupe.", "QA21 AtomicRollback (6/6) + G09 E2E PASS; QA20_21 FAIL 2/3 cùng lỗi FakeTime G07."],
        ["Report và Support", "Phase 3 Backlog", "Chưa có API/service cho USER hoặc queue/decision/reply của Manager. Giữ nguyên ở Phase 3.", "QA-24 xác nhận endpoint trả 404 ngoài phạm vi V1."],
        ["Admin và Manager", "Chỉ phần Disconnect & RBAC", "Role/policy, Admin disconnect decision có code; Admin user/setting/report/support/audit CRUD giữ Phase 3.", "RBAC 403 USER/MANAGER, 404 outsider PASS."],
    ], [1.15, 1.15, 2.6, 1.6])
    add_heading(doc, "14.1 Bằng chứng và giới hạn kiểm chứng", 2)
    add_bullets(doc, [
        "Build BE/FE đã chạy lại ngày 28/11/2026 trên nhánh g08-frontend-integration-tom (4c5865d): dotnet build 0 warning/0 error; UnitTests 179/179 PASS; FE tsc --noEmit & vite build PASS.",
        "IntegrationTests SQL Server chạy trên DB test tách biệt (MASTER TEST_SQL_CONNECTION_STRING): 75/77 PASS, 2 FAIL tại QA20_21 do test helper PairUsersAsync dùng DateTime.UtcNow > FakeTime (2026-11-24). Tất cả test DB đã được dọn sạch (0 DB sót).",
        "G09 Independent E2E (Edge CDP 2 phiên + HTTP API + loopback Fake SMTP): 18/18 API/SQL/BOLA/race checks và 11/11 browser checks PASS; phát hiện Program.cs thiếu WithExposedHeaders(X-Cache-Lookup) khiến browser cross-origin đọc header replay = null.",
        "Giới hạn môi trường & gate: SMTP Gmail thật và tests/e2e/couple-disconnect-e2e.ps1 giữ NOT RUN / BLOCKED (không có mailbox test được cấp). AgentReport/INDEX.md hiện giữ G00–G08 ở READY FOR REVIEW (chưa ghi nhận Codex Đạt).",
        "Nguồn đối chiếu code: src/BE/src/DatingWeb.* Controllers/Application/Infrastructure/Domain, src/BE/tests/*, src/FE/aura-of-intimacy/src/*, và AgentReport/G09-final-qa.md.",
        "Phase 3 giữ nguyên Backlog: Reports, Support Tickets, Admin Users/Roles/Settings/Audit APIs không nằm trong đợt nghiệm thu Phase 1/2.",
    ])


def add_remaining_flows(doc: Document) -> None:
    add_heading(doc, "15. Các Luồng BE Cần Hoàn Thiện")
    add_paragraph(doc, "Các flow dưới đây là mục tiêu triển khai Phase 1/2 đã duyệt; contract DTO/validation chi tiết do G00 hoàn thiện trước khi code. Quyết định tại mục 16 và docs/implementation/approved-decisions-phase12.md thay thế phần định hướng V1 tương ứng. API chưa triển khai vẫn là yêu cầu, không phải bằng chứng endpoint đã hoạt động.")

    add_heading(doc, "15.1 Lịch sử couple và các nhánh disconnect", 2)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Đã triển khai đầy đủ CoupleLifecycle (invite/accept/reject/cancel, disconnect request/respond/escalate/withdraw/Admin decision, CoupleDisconnectionExpiryWorker 5 phút, 7d cooldown, history & read-only, NotificationWriter và AuditLog). Lưu ý: invitation expiry vẫn dùng lazy check khi đọc/phản hồi; CoupleService dùng chuỗi literal thay vì NotificationEventNames.")
    add_labeled_paragraph(doc, "Actor và điều kiện", "USER xem các couple mình từng tham gia; active member được mở request; chỉ requester rút hoặc escalate; chỉ partner còn lại respond. Admin review sử dụng quyền CanManageUsers hiện có; cần kiểm thử ADMIN được phép và USER/MANAGER thông thường bị chặn.")
    add_numbered(doc, [
        "History mục tiêu: xác định USER từ token, truy vấn các membership active/lịch sử của chính user, trả danh sách có phân trang; former member được đọc dữ liệu chung thuộc couple cũ theo visibility, người ngoài không được truy cập.",
        "Withdraw mục tiêu: chỉ requester được rút ở PendingPartnerApproval, PartnerRejected hoặc PendingAdminReview; chuyển Withdrawn và giữ couple Active. Khi đua quyết định, transition hợp lệ commit trước thắng.",
        "Expiry mục tiêu: 7 ngày từ CreatedAt cho PendingPartnerApproval hoặc PartnerRejected; chuyển Expired, không disconnect. PendingAdminReview không tự expire. Deadline partner 72 giờ chỉ mở quyền escalate. Worker mỗi 5 phút và kiểm tra lại trước command; deadline được lưu khi tạo.",
        "Cooldown mục tiêu: 7 ngày từ AdminReviewedAt sau AdminRejected, áp dụng requester trong couple đó; không chặn partner tạo yêu cầu riêng. Trả conflict kèm nextAllowedAt; thời lượng qua configuration có validation.",
        "Final disconnect: chỉ sau PartnerApproved hoặc AdminApproved mới chuyển couple/members; giữ dữ liệu cũ, chặn shared writes, cho phép tạo couple mới. Reconnect cùng người phải tạo Couple ID mới, không gộp dữ liệu hai thời kỳ.",
    ])
    add_labeled_paragraph(doc, "API", "Đã có request/respond/escalate/Admin decision. Cần triển khai GET /api/couples/history, GET /api/couples/{coupleId}, GET /api/couples/{coupleId}/disconnection-requests và POST /api/couples/current/disconnection-requests/{requestId}/withdraw. Bổ sung deadline, expiresAt, RowVersion, khả năng thao tác và metadata cooldown theo delivery contract của G00.")
    add_labeled_paragraph(doc, "Nghiệm thu", "History chỉ chứa couple của user; withdraw/expiry không disconnect; cooldown chặn đúng yêu cầu; partner/Admin approve cập nhật atomically; đọc lịch sử được phép nhưng ghi shared data bị chặn; hai user reconnect nhận ID mới. Có audit/notification đúng quyền và không gửi trùng khi retry.")

    add_heading(doc, "15.2 Dashboard tổng hợp", 2)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Đã triển khai GET /api/dashboard (DashboardController/DashboardService); đang có 2 SQL test fail tại QA20_21 do test helper truyền DateTime.UtcNow vượt FakeTime (2026-11-24).")
    add_labeled_paragraph(doc, "Actor và điều kiện", "USER đã xác thực. Dữ liệu dashboard mặc định thuộc active couple của chính user; lịch sử couple đi qua flow history riêng.")
    add_numbered(doc, [
        "Xác định user và active couple; nếu chưa ghép đôi, trả trạng thái hasActiveCouple = false, không trả lỗi server hoặc lộ dữ liệu couple khác.",
        "Nếu có active couple, lấy summary couple/partner và số ngày bên nhau theo cùng quy tắc với current couple.",
        "Tổng hợp counts memories, date plans, food items và active piggy goals; lấy upcoming milestones, bỏ dữ liệu soft-deleted và lọc visibility tương ứng.",
        "Trả dashboard có dữ liệu rỗng hợp lệ khi couple chưa tạo nội dung. Chưa yêu cầu realtime hoặc analytics mở rộng.",
    ])
    add_labeled_paragraph(doc, "API", "Cần triển khai GET /api/dashboard. Chưa ghép đôi trả 200 với hasActiveCouple=false, couple/partner=null, summary bằng 0 và milestones rỗng; không đổi GET current đang trả 404. Days together dùng chung công thức UTC. Milestone đọc record chưa hoàn thành trong 90 ngày tới, tối đa 5, giới hạn qua configuration; không tạo dữ liệu giả.")
    add_labeled_paragraph(doc, "Nghiệm thu", "Couple mới có counts bằng 0; chưa ghép đôi có trạng thái rõ ràng; hai member thấy dữ liệu chung nhất quán; counts không gồm couple cũ, dữ liệu đã xóa hoặc dữ liệu ngoài quyền. Days together không lệch giữa hai API.")

    add_heading(doc, "15.3 API nghiệp vụ các tính năng couple", 2)
    add_paragraph(doc, "Quyền chung mục tiêu: active member mới được ghi; former member chỉ đọc history theo visibility. List cho phép coupleId tùy chọn để chọn history, mặc định active couple; create lấy couple từ user hiện tại. Lookup ID phải kiểm tra membership và cha/con. Shared write kiểm tra Active và khóa couple row trong cùng transaction với ghi để không vượt qua disconnect. List dùng phân trang, filter/sort whitelist; MANAGER/ADMIN không mặc định đọc private content.")

    add_heading(doc, "15.3.1 Memory Map", 3)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Đã triển khai MemoriesController/MemoryService và FilesController/FileStorageService/LocalFileContentStore; FE dùng AuthImage fetch Bearer + blob URL.")
    add_labeled_paragraph(doc, "Flow mục tiêu", "USER tạo memory với title, note, ngày, loại, địa điểm/tọa độ tùy chọn và fileIds; backend kiểm tra active membership, dữ liệu vị trí và quyền sử dụng file, rồi lưu. Hai member liệt kê/lọc/tìm kiếm, đọc chi tiết, sửa, favorite và soft-delete theo quyền.")
    add_labeled_paragraph(doc, "Quyền và file", "Private chỉ tác giả đọc/sửa; CoupleOnly tuân AllowPartnerEditMemory; chưa mở Public sharing. Favorite là cờ chung. Ảnh lưu ngoài webroot, đọc qua GET /api/files/{id}/content có authorization theo parent visibility; không gắn file couple cũ sang couple mới. Map x/y của FE không phải tọa độ GPS.")
    add_labeled_paragraph(doc, "API", "Đã mô tả nhưng chưa triển khai: GET/POST /api/memories; GET/PUT/DELETE /api/memories/{id}; POST /api/memories/{id}/favorite; POST /api/files. File upload là phụ thuộc cần có để nghiệm thu luồng ảnh.")
    add_labeled_paragraph(doc, "Nghiệm thu", "A tạo, B đọc/sửa được trong cùng active couple; C ngoài couple bị chặn kể cả biết ID/fileId. Favorite và lọc/phân trang đúng; soft-delete không hiện trong list; disconnected couple không ghi được. Upload kiểm tra extension, MIME, dung lượng và ownership theo policy.")

    add_heading(doc, "15.3.2 Food Roulette", 3)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Đã triển khai FoodCategories/FoodItems/FoodRouletteControllers và CryptoFoodRouletteRandomizer + Idempotency-Key (còn finding Program.cs thiếu WithExposedHeaders X-Cache-Lookup cho browser cross-origin).")
    add_labeled_paragraph(doc, "Flow mục tiêu", "USER thêm/sửa/soft-delete món thuộc active couple. Khi quay, backend chọn từ món hợp lệ của couple theo bộ lọc, lưu spin cùng món được chọn, actor và thời gian, rồi trả kết quả. Không có món hợp lệ thì trả lỗi FOOD_ROULETTE_EMPTY; không tạo lịch sử quay thành công giả.")
    add_labeled_paragraph(doc, "API", "Cần triển khai GET/POST /api/food-items; PUT/DELETE /api/food-items/{id}; GET /api/food-categories; POST/GET /api/food-roulette/spins. Server chọn đều trong tập hợp hợp lệ; spin lưu snapshot tên món. POST spin dùng Idempotency-Key UUID, retry không tạo lịch sử mới.")
    add_labeled_paragraph(doc, "Nghiệm thu", "Chỉ quay ra món thuộc tập hợp hợp lệ; list rỗng trả lỗi chuẩn; spin lưu đúng một lần cho thao tác thành công; partner đọc được lịch sử đúng couple. Chặn ghi/spin trên couple đã disconnect và truy cập chéo couple.")

    add_heading(doc, "15.3.3 Date Planner", 3)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Đã triển khai DatePlansController/DatePlanService (plan, activity HH:mm:ss local Asia/Ho_Chi_Minh, checklist freeze, diary visibility Private/CoupleOnly, G03 cover wiring).")
    add_labeled_paragraph(doc, "Flow mục tiêu", "USER tạo plan, thêm/sửa/xóa activity, thêm và tick checklist, chuyển trạng thái theo vòng đời hợp lệ; sau buổi hẹn ghi diary. CoupleOnly cho member có quyền đọc; Private chỉ tác giả đọc. Archived/read-only và quyền ghi sau disconnect phải được áp dụng ở service, không chỉ ở giao diện.")
    add_labeled_paragraph(doc, "API", "Cần triển khai plan list/detail/create/update/status; activity CRUD; checklist create/update/delete/complete; diary list/detail/create/update/soft-delete dưới plan. PlannedAt là UTC; activity startTime/endTime HH:mm:ss theo ngày local plan, timezone cấu hình Asia/Ho_Chi_Minh, chưa hỗ trợ qua ngày. Thay định hướng startAt/endAt chưa triển khai. Bổ sung budgetAmount/currencyCode vào entity/schema, không bỏ dữ liệu budget.")
    add_labeled_paragraph(doc, "Vòng đời", "Draft sang Planned/Cancelled/Archived; Planned sang Done/Cancelled/Archived; Done/Cancelled sang Archived. Core/activity/checklist chỉ sửa ở Draft/Planned; diary ghi khi Done, chỉ tác giả sửa/xóa; Archived và disconnected read-only. Progress từ checklist đã lưu, bằng 0 khi rỗng; không tin progress client.")
    add_labeled_paragraph(doc, "Nghiệm thu", "Tạo plan từ dữ liệu rỗng; checklist phản ánh trạng thái đã lưu; chuyển trạng thái sai bị từ chối. Activity/item/note phải thuộc đúng plan và couple. Partner không đọc được diary Private; former member chỉ đọc nội dung lịch sử đúng visibility, không thêm/sửa plan cũ.")

    add_heading(doc, "15.3.4 Piggy Bank", 3)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Đã triển khai PiggyBankController/PiggyBankService với RowVersion optimistic concurrency, Idempotency-Key replay và signed delta ledger (còn finding Program.cs thiếu WithExposedHeaders X-Cache-Lookup cho FE replay badge).")
    add_labeled_paragraph(doc, "Flow mục tiêu", "USER tạo goal với targetAmount, currency và targetDate. Contribution tăng số dư; Withdrawal giảm số dư; Adjustment điều chỉnh tăng/giảm kèm lý do. Trong một DB transaction, kiểm tra membership, trạng thái goal, concurrency và số dư; ghi ledger và cập nhật CurrentAmount, rồi commit cùng nhau.")
    add_labeled_paragraph(doc, "API", "Đã mô tả nhưng chưa triển khai: GET/POST /api/piggy-bank/goals; PUT /api/piggy-bank/goals/{id}; POST /api/piggy-bank/goals/{id}/archive; GET/POST /api/piggy-bank/goals/{id}/transactions. Định hướng transaction dùng expectedRowVersion và trả rowVersion mới.")
    add_bullets(doc, [
        "Amount đầu vào decimal dương; Adjustment bắt buộc adjustmentDirection Increase/Decrease và lý do. Ledger chỉ thêm, sửa sai bằng Adjustment; currency không đổi sau khi có ledger.",
        "Không cho CurrentAmount âm; mặc định chặn vượt target, đạt target chuyển Completed, Completed/Archived không nhận giao dịch. expectedRowVersion bắt buộc cho update/archive/transaction; Idempotency-Key bắt buộc khi thêm ledger. Ngoại lệ qua cấu hình mặc định false, phải được G00 đặc tả rõ.",
        "Conflict dùng PIGGY_GOAL_CONCURRENCY_CONFLICT theo định hướng; không chấp nhận ledger đã ghi nhưng số dư chưa cập nhật hoặc ngược lại.",
        "Đây là sổ theo dõi thủ công, không chuyển tiền thật qua ngân hàng, ví hoặc payment gateway.",
    ])
    add_labeled_paragraph(doc, "Nghiệm thu", "Hai member thấy cùng goal/ledger; tổng số dư khớp tác động giao dịch; rút quá số dư bị chặn; rollback không để dữ liệu nửa chừng; hai giao dịch đồng thời không lost update hoặc làm âm số dư. Goal sai couple và couple cũ không được ghi.")

    add_heading(doc, "15.4 Notification và Report Support", 2)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Notification & NotificationSettings Phase 2 đã triển khai và tích hợp FE; Report & Support Ticket giữ nguyên Phase 3 backlog (API trả 404 đúng phạm vi).")
    add_heading(doc, "15.4.1 Notification trong Phase 2", 3)
    add_labeled_paragraph(doc, "Flow mục tiêu", "Khi invitation hoặc disconnect có sự kiện cần thông báo, hệ thống kiểm tra NotificationSettings, lưu notification cho người nhận đúng quyền. USER đọc list có phân trang, đánh dấu một hoặc tất cả thông báo của chính mình đã đọc. Chỉ lưu DB; OTP email của Auth là flow riêng.")
    add_labeled_paragraph(doc, "API", "Cần triển khai GET /api/notifications; POST /api/notifications/{id}/read; POST /api/notifications/read-all; GET/PUT /api/me/notification-settings. Thêm cờ invitation/disconnect bật mặc định; giữ cờ reminder hiện hữu, chưa triển khai reminder scheduler. Danh mục event/recipient ở quyết định D09, unique event-recipient chống trùng; business change, audit và notification cùng transaction. Tắt thông báo không tắt audit.")
    add_labeled_paragraph(doc, "Nghiệm thu", "Thông báo đến đúng recipient, tuân theo setting, read-all chỉ tác động user hiện tại; người khác không đọc/đánh dấu được. Retry không sinh trùng cho cùng một event. Nội dung nhạy cảm không bị lộ qua thông báo.")
    add_heading(doc, "15.4.2 Report và Support trong Phase 3", 3)
    add_labeled_paragraph(doc, "Flow mục tiêu", "USER báo cáo target mình có quyền nhìn thấy hoặc tạo support ticket kèm message đầu; chỉ theo dõi case của mình. MANAGER xem queue, nhận/assign, thêm note hoặc reply và chuyển trạng thái. Report đi Pending, Reviewing rồi Resolved/Rejected; ticket đi Open, InProgress, Resolved, Closed theo các chuyển trạng thái được duyệt.")
    add_labeled_paragraph(doc, "Quyền và audit", "User không đọc ticket/report của người khác. Ghi chú vận hành nội bộ không tự trở thành message công khai. Quyền Manager xem nội dung case phải giới hạn theo nghiệp vụ; ADMIN quản trị cấu hình/quyền. Quyết định, thay đổi trạng thái quan trọng có audit, không lưu secret/raw token/OTP.")
    add_labeled_paragraph(doc, "API", "Đã mô tả nhưng chưa triển khai: GET /api/manager/reports và /{id}; POST /{id}/assign, /status, /notes; GET /api/manager/support-tickets và /{id}; POST /{id}/reply, /status. Các suffix dùng prefix của nhóm tương ứng. Endpoint USER để tạo/list/reply và quy tắc assign/reopen/close chưa được đặc tả đầy đủ, cần duyệt.")
    add_labeled_paragraph(doc, "Nghiệm thu", "User tạo và theo dõi case riêng; Manager xử lý đúng quyền và vòng đời; dữ liệu private/case khác không bị lộ; note nội bộ và reply tách biệt. Các quyết định quan trọng có audit; report/support chưa phải điều kiện hoàn tất Phase 2 nếu chưa được đưa vào MVP bằng quyết định riêng.")

    add_heading(doc, "15.5 Kiểm thử E2E phân quyền và concurrency", 2)
    add_labeled_paragraph(doc, "Hiện trạng (4c5865d)", "Build BE/FE xanh, 179/179 unit tests PASS, 75/77 SQL integration tests PASS (2 FAIL tại QA20_21 cần G07 sửa), 18 API/SQL + 11 Edge browser E2E checks của G09 PASS. Các phần còn mở (QA20_21, CORS X-Cache-Lookup, real Gmail SMTP BLOCKED, INDEX.md chưa Đạt) được ghi rõ trong AgentReport/G09-final-qa.md.")
    add_labeled_paragraph(doc, "Chuẩn bị môi trường", "Dùng SQL Server test tách dữ liệu thật, tài khoản A/B cùng couple, C ngoài couple và tài khoản ADMIN/MANAGER riêng. Cung cấp secret qua cấu hình môi trường; kiểm soát thời gian cho expiry/cooldown. OTP chỉ gửi qua hộp thư test khi chạy E2E được cấu hình; không ghi credential vào báo cáo.")
    add_bullets(doc, [
        "E2E Auth: register tạo PendingRegistration, verify đúng/sai/hết hạn, resend cooldown; login, refresh rotation/reuse, logout và logout-all. Xác minh dữ liệu/token trong DB thay vì chỉ nhìn HTTP 200.",
        "E2E Couple: A invite B, B accept, cả hai nhận cùng Couple ID; kiểm tra duplicate, invitation hết hạn và user đã có couple. A request, B approve rồi cả hai GET current trả 404 COUPLE_NOT_FOUND.",
        "Nhánh disconnect: B reject vẫn Active; requester escalate khi đủ điều kiện; Admin approve/reject đúng trạng thái. Khi có implementation, test withdraw, expiry và ranh giới cooldown; deadline 72 giờ không tự disconnect.",
        "E2E feature: A tạo memory/food/plan/goal, B đọc được cùng dữ liệu; CRUD, favorite, spin history, checklist/diary và ledger lưu bền qua request/session độc lập. Dashboard tổng hợp phải phản ánh dữ liệu đã lưu.",
        "Phân quyền: C dùng ID memory, food, plan, activity, checklist, diary, goal, transaction, file hoặc request của A/B đều bị từ chối. Kiểm tra cả list, detail, thao tác ghi và quan hệ cha/con, không chỉ happy path.",
        "Privacy riêng: partner không đọc diary Private; notification chỉ cho recipient; ticket/report theo chủ sở hữu và quyền vận hành. USER/MANAGER thông thường không được quyết định disconnect của Admin.",
        "Sau disconnect: A/B đọc lịch sử đúng visibility, mọi shared write vào couple cũ bị chặn. A ghép đôi với C hoặc reconnect B phải có Couple ID mới; dữ liệu cũ không xuất hiện trong dữ liệu chung của couple mới.",
        "Concurrent accept: hai request chấp nhận cùng invitation, hoặc hai invitation liên quan cùng user, không được tạo hai active memberships. Kết quả là trạng thái hiện tại hoặc conflict kiểm soát được, không có dữ liệu dở dang.",
        "Concurrent disconnect: respond/withdraw/expiry/escalate/Admin decision tranh chấp chỉ tạo một kết quả cuối hợp lệ; không disconnect hai lần, không quyết định sau terminal state, không nhân đôi audit/notification.",
        "Race shared write/disconnect: write commit trước được giữ; sau disconnect commit thì mọi write bị chặn, kể cả favorite, spin, checklist, diary, ledger và gắn file. Race dùng connection/DbContext độc lập và barrier trên SQL Server test.",
        "Concurrent Piggy Bank: hai contribution/withdrawal cùng goal không lost update; tổng số dư/ledger nhất quán, không âm; stale RowVersion trả conflict. Lỗi giữa insert transaction và cập nhật goal phải rollback toàn bộ.",
        "Retry và FE isolation: spin/ledger cùng Idempotency-Key không ghi đôi; khác payload conflict. Hai browser session và đổi user/couple không lộ cache, blob ảnh hoặc response muộn. Kiểm thử fresh/upgrade schema riêng, không chạy trên database thật của user.",
    ])
    add_labeled_paragraph(doc, "Điều kiện đánh dấu hoàn tất", "Mỗi flow phải có API/service, quyền truy cập và validation; dữ liệu lưu đúng SQL Server; test thành công cùng các nhánh lỗi/quyền/concurrency có bằng chứng. Báo cáo test ghi mốc code, môi trường, scenario, kết quả và lỗi còn mở. Build xanh hoặc chỉ có entity không đủ để gắn nhãn hoàn thiện USER.")


def add_pending_decisions(doc: Document) -> None:
    add_heading(doc, "16. Quyết Định Và Giao Việc Đã Chốt")
    add_paragraph(doc, "Chủ sản phẩm đã chọn BE và tích hợp FE Phase 1/2, giao việc theo đợt và giao Tech Lead chọn mặc định. Các quyết định dưới đây có hiệu lực cho gói Gemini ngày 17/11/2026; chưa có nghĩa code hoặc test đã hoàn tất. Nguồn chi tiết: docs/implementation/approved-decisions-phase12.md.")
    add_heading(doc, "16.1 Quyết định Phase 1 và Phase 2", 2)
    add_table(doc, ["Chủ đề", "Mặc định đã chọn"], [
        ["Withdraw", "Requester rút ở cả ba trạng thái unresolved, kể cả PendingAdminReview; race theo commit trước."],
        ["Expiry", "7 ngày từ CreatedAt cho PendingPartnerApproval/PartnerRejected; Admin review không expire; 72 giờ chỉ mở escalate."],
        ["Cooldown", "7 ngày sau AdminRejected, theo requester và CoupleId; conflict có nextAllowedAt."],
        ["History", "Former member đọc theo visibility; coupleId chỉ chọn phạm vi đọc có membership; reconnect ID mới."],
        ["Private và file", "Private chỉ tác giả; chưa mở Public; file ngoài webroot, đọc có authorization theo parent."],
        ["Date", "Activity dùng local time trong ngày; PlannedAt UTC; bổ sung budget; lifecycle và diary theo mục 15.3.3."],
        ["Piggy", "Decimal dương, AdjustmentDirection và lý do; ledger append-only; RowVersion, idempotency, mặc định chặn Completed/vượt target."],
        ["Notification và audit", "DB-only, event-recipient chống trùng, commit cùng nghiệp vụ; tắt thông báo không tắt audit."],
        ["Schema và test", "SQL script versioned, không tự migrate EF; SQL Server test riêng, race bằng connection độc lập."],
    ], [1.25, 5.25])
    add_heading(doc, "16.2 Contract và phạm vi còn đặc tả", 2)
    add_paragraph(doc, "G00 chi tiết hóa DTO, validation, error, filter/sort, các ngoại lệ cấu hình Piggy và mapping UC Word/Markdown/API/AC trong delivery-contract-phase12.md trước khi code. G00 không tự thay các quyết định đã chọn. Nếu nguồn mâu thuẫn, ghi blocker để Codex review.")
    add_paragraph(doc, "Report/Support và quản trị đầy đủ giữ Phase 3. USER chỉ theo dõi case riêng; MANAGER xử lý theo permission; internal note tách public reply, quyền xem bằng chứng giới hạn theo case và thao tác quan trọng có audit. USER routes, assignment/reopen/close và evidence access cần đặc tả trong đợt Phase 3, không chặn nghiệm thu Phase 2.")
    add_heading(doc, "16.3 Giao agent và cổng review", 2)
    add_paragraph(doc, "BE/AgentReport/README.md là hướng dẫn giao việc; Prompts chứa prompt chung và riêng G00 đến G09, Templates chứa mẫu báo cáo, INDEX ghi trạng thái. Bắt đầu G00, tiếp G01, G02, các feature G03 đến G06, G09 tích hợp, G07, G08 và G09 kiểm thử cuối. Chỉ chạy module song song với worktree riêng từ baseline đã review; dùng chung workspace thì làm lần lượt.")
    add_paragraph(doc, "Sau mỗi đợt gửi report và diff/commit cho Codex review ở vai trò Tech Lead, BA và Tester. Mỗi task ghi evidence, PASS/FAIL/BLOCKED/NOT RUN; agent không tự duyệt Đạt. Toàn bộ scenario và cổng nghiệm thu ở docs/implementation/review-checklist-phase12.md. Phần implementation của các agent chưa bắt đầu khi gói prompt được bàn giao.")


def add_footer(doc: Document) -> None:
    for section in doc.sections:
        footer = section.footer.paragraphs[0]
        footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
        run = footer.add_run(f"DatingWeb BE | {REVIEW_DATE} | Trang ")
        run.font.name = "Arial"
        run.font.size = Pt(9)
        run.font.color.rgb = RGBColor.from_string("555555")
        page_number = OxmlElement("w:fldSimple")
        page_number.set(qn("w:instr"), "PAGE")
        field_run = OxmlElement("w:r")
        properties = OxmlElement("w:rPr")
        size = OxmlElement("w:sz")
        size.set(qn("w:val"), "18")
        properties.append(size)
        field_run.append(properties)
        cached = OxmlElement("w:t")
        cached.text = "1"
        field_run.append(cached)
        page_number.append(field_run)
        footer._p.append(page_number)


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
    add_implementation_progress(doc)
    add_remaining_flows(doc)
    add_pending_decisions(doc)
    add_footer(doc)
    doc.save(OUTPUT_PATH)
    print(OUTPUT_PATH)


if __name__ == "__main__":
    build()
