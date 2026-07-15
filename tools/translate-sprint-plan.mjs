import fs from 'node:fs/promises';
import { FileBlob, SpreadsheetFile } from '@oai/artifact-tool';

const inputPath = 'D:/Self_Project/DatingWeb_Project/outputs/sprint-plan-2026-07-13/DatingWeb_MVP_Sprint_Backlog.xlsx';
const outputDir = 'D:/Self_Project/DatingWeb_Project/outputs/translated-sprint-plan-2026-07-15';

await fs.mkdir(outputDir, { recursive: true });
const input = await FileBlob.load(inputPath);
const workbook = await SpreadsheetFile.importXlsx(input);

const summary = await workbook.inspect({
  kind: 'workbook,sheet,table',
  maxChars: 12000,
  tableMaxRows: 30,
  tableMaxCols: 16,
  tableMaxCellChars: 300,
});
console.log(summary.ndjson);

for (const sheetName of ['Detailed Backlog', 'Decisions & Risks']) {
  const details = await workbook.inspect({
    kind: 'table',
    sheetId: sheetName,
    maxChars: 20000,
    tableMaxRows: 40,
    tableMaxCols: 16,
    tableMaxCellChars: 500,
  });
  console.log(details.ndjson);
}

const assessment = workbook.worksheets.getItem('Assessment');
assessment.getRange('A1:H1').values = [Array(8).fill('Đánh giá yêu cầu MVP và kế hoạch triển khai DatingWeb')];
assessment.getRange('A3:B8').values = [
  ['Ngày đánh giá', '2026-07-13'],
  ['Giai đoạn hiện tại', 'Khép lại Phase 1 / tích hợp'],
  ['Trạng thái phát hành', 'Chưa sẵn sàng cho MVP'],
  ['Kết quả Jira', 'Đã kết nối dự án SCRUM, nhưng connector hiện tại không thể tạo hoặc phân công Sprint Jira.'],
  ['Bằng chứng chính', 'Phạm vi MVP, hợp đồng API, tiêu chí nghiệm thu, controller/service và triển khai FE hiện tại.'],
  ['Hành động tiếp theo khuyến nghị', 'Thực hiện Sprint 1 trước khi bắt đầu bất kỳ API tính năng Phase 2 nào.'],
];
assessment.getRange('A10:H10').values = [[
  'Hạng mục MVP', 'Trạng thái yêu cầu', 'Bằng chứng trong repository', 'Khoảng trống quan trọng trước MVP', 'Ưu tiên', 'Sprint đề xuất', 'Mức độ tin cậy', 'Đánh giá',
]];
assessment.getRange('A11:H19').values = [
  ['Nền tảng và schema', 'Đã triển khai', 'Đã có tài liệu MVP/contract/rule, SQL schema, EF persistence và chuẩn response/error.', 'Áp dụng và kiểm tra migration PendingRegistrations tại mọi database đích.', 'P0', 'Sprint 1', 'Cao', 'Nền tảng tốt; cần kiểm soát chênh lệch schema.'],
  ['Xác thực, hồ sơ và Aura ID', 'Một phần', 'Đã có API register/verify/login/refresh/logout; API profile và Aura ID; màn OTP/session FE.', 'SMTP chưa gửi được; FE thiếu tích hợp refresh/logout API và test auth tự động.', 'P0', 'Sprint 1', 'Trung bình', 'Phần lõi đã có nhưng chưa thể xem là sẵn sàng production.'],
  ['Lời mời ghép đôi và couple đang hoạt động', 'Một phần', 'Đã có gửi/list/accept/reject/cancel lời mời và GET couple hiện tại; FE pairing gọi các API này.', 'Thiếu API disconnect và lịch sử couple; chưa có bằng chứng test E2E về cạnh tranh/bảo mật.', 'P0', 'Sprint 1', 'Trung bình', 'Tính năng hiện tại kích hoạt được sản phẩm nhưng vòng đời chưa hoàn chỉnh.'],
  ['Dashboard', 'Chưa bắt đầu', 'Màn dashboard trực quan vẫn dùng dữ liệu DEFAULT/localStorage.', 'Thiếu GET /api/dashboard và tích hợp FE thực.', 'P0', 'Sprint 1', 'Thấp', 'Không nên xem dashboard trực quan hiện tại là đã bàn giao.'],
  ['Bản đồ kỷ niệm', 'Chưa bắt đầu', 'Đã có cấu hình schema/domain và màn FE mock.', 'Chưa có controller/service/API/file abstraction; thiếu CRUD giới hạn theo thành viên couple.', 'P1', 'Sprint 2', 'Thấp', 'Xây API trước khi thay mock state.'],
  ['Vòng quay món ăn', 'Chưa bắt đầu', 'Đã có entity schema/domain và FE mock.', 'Chưa có CRUD, API quay/lịch sử hay tích hợp FE.', 'P1', 'Sprint 3', 'Thấp', 'Hiện chỉ là phần hiển thị.'],
  ['Lập kế hoạch hẹn hò', 'Chưa bắt đầu', 'Đã có entity schema/domain và FE mock.', 'Chưa có API date plan/activity/checklist/diary hoặc ủy quyền theo couple.', 'P1', 'Sprint 3', 'Thấp', 'Cần thiết kế service và contract trước.'],
  ['Quỹ chung', 'Chưa bắt đầu', 'Đã có entity schema/domain và FE mock.', 'Chưa có API goal/ledger hoặc cập nhật số dư nguyên tử.', 'P1', 'Sprint 4', 'Thấp', 'Quy tắc ledger tài chính cần test transaction.'],
  ['Thông báo', 'Chưa bắt đầu', 'Đã có schema; UI invitation đang polling trực tiếp.', 'Chưa có API tạo/list/đánh dấu đã đọc notification hoặc tích hợp setting.', 'P2', 'Sprint 4', 'Thấp', 'Ở MVP chỉ nên lưu database.'],
];
assessment.getRange('A20:H20').values = [['Nền tảng role/policy và vận hành', 'Một phần', 'Đã có roles, policies, settings, audit schema và authorization helpers.', 'Chưa có bộ test chứng minh toàn bộ ranh giới truy cập; UI vận hành ngoài phạm vi MVP.', 'P1', 'Sprint 5', 'Trung bình', 'Công việc hardening, chưa phải tính năng người dùng.']];
assessment.getRange('A23:D26').values = [
  ['Tóm tắt mức độ bao phủ', 'Số lượng', 'Nguồn công thức', 'Diễn giải'],
  ['Hạng mục đã triển khai', 1, 'Cột trạng thái', 'Chỉ nền tảng là hoàn chỉnh.'],
  ['Hạng mục một phần', 3, 'Cột trạng thái', 'Cần khép lại trước khi mở rộng tính năng.'],
  ['Hạng mục chưa bắt đầu', 6, 'Cột trạng thái', 'Còn API và công việc tích hợp.'],
];

const sprints = workbook.worksheets.getItem('Sprints');
sprints.getRange('A1:J1').values = [Array(10).fill('Các Sprint triển khai — mỗi Sprint 2 tuần')];
sprints.getRange('A3:J8').values = [
  ['Sprint', 'Giai đoạn', 'Mục tiêu', 'Phạm vi / đầu ra', 'Phụ thuộc', 'Tiêu chí hoàn tất', 'Ưu tiên', 'Điểm ước tính', 'Trạng thái', 'Khuyến nghị Jira'],
  ['Sprint 1', 'Khép lại Phase 1', 'Hoàn thiện end-to-end xác thực, vòng đời couple và dashboard.', 'Cấu hình SMTP/app password; luồng client auth refresh/logout; kiểm tra DB migration; disconnect/history; dashboard API; loại bỏ dashboard local mock; integration/security test.', 'SQL Server và SMTP đang hoạt động; Auth/Couple API hiện có.', 'Hai tài khoản có thể register/verify/login/connect/disconnect; dashboard lấy từ API; các acceptance criteria chính đều đạt.', 'P0', 34, 'Sẵn sàng', 'Tạo Epic: Ổn định Phase 1, sau đó tạo các story liên kết bên dưới.'],
  ['Sprint 2', 'Phase 2A', 'Bàn giao Bản đồ kỷ niệm riêng tư với metadata ảnh an toàn.', 'Memory CRUD/list/filter/favorite; ủy quyền thành viên couple; file abstraction và validation; FE Memory Map nối API; test pagination.', 'Quy tắc active-couple/read-only của Sprint 1.', 'Couple đang kết nối có thể tạo/list/sửa/xóa/favorite memory; couple khác không truy cập được.', 'P1', 30, 'Đã lên kế hoạch', 'Epic: Bản đồ kỷ niệm.'],
  ['Sprint 3', 'Phase 2B', 'Bàn giao các tính năng lập kế hoạch hằng ngày cho couple.', 'Food item CRUD + spin/history; date plan CRUD/status; activities/checklist/diary; FE integration; authorization/list test.', 'Authorization Sprint 1; active couple context.', 'Vòng quay món ăn lưu kết quả; vòng đời date plan và checklist hoạt động cho cả hai người.', 'P1', 38, 'Đã lên kế hoạch', 'Epics: Vòng quay món ăn và Lập kế hoạch hẹn hò.'],
  ['Sprint 4', 'Phase 2C', 'Bàn giao sổ quỹ chung và thông báo trong ứng dụng.', 'Vòng đời piggy goal; ledger contribution/withdrawal/adjustment nguyên tử; notification list/read/settings; FE integration; transaction test.', 'Couple đang hoạt động của Sprint 1; quy ước audit/error.', 'Số dư khớp ledger; notification là riêng tư và có thể đánh dấu đã đọc.', 'P1/P2', 32, 'Đã lên kế hoạch', 'Epics: Quỹ chung và Thông báo.'],
  ['Sprint 5', 'Hardening MVP', 'Chứng minh mức sẵn sàng MVP và khép các khoảng trống phi chức năng.', 'Tự động hóa acceptance; test authorization/cross-couple; rate limiting; logging/audit; accessibility/mobile; CI; deployment/runbook; smoke test cuối.', 'Mọi API tính năng từ Sprint 1–4.', 'MVP acceptance checklist được kiểm chứng; build/test/deployment có thể lặp lại.', 'P0', 28, 'Đã lên kế hoạch', 'Epic: Sẵn sàng phát hành MVP.'],
];

const backlog = workbook.worksheets.getItem('Detailed Backlog');
backlog.getRange('A1:L1').values = [Array(12).fill('Backlog Sprint chi tiết — sẵn sàng tạo work item trên Jira')];
backlog.getRange('A3:L29').values = [
  ['Sprint', 'Mã backlog', 'Loại issue', 'Epic', 'Tóm tắt', 'Chi tiết triển khai', 'Bằng chứng nghiệm thu / test', 'Phụ trách', 'Ưu tiên', 'Ước tính', 'Phụ thuộc', 'Trạng thái ban đầu'],
  ['Sprint 1','DW-101','Công việc','Ổn định Phase 1','Áp dụng DB migration pending-registration ở mọi môi trường','Chạy 2026-07-13-add-pending-registrations.sql, xác nhận user chưa verify không được lưu và cleanup khi hết hạn hoạt động.','Register không OTP không tạo dòng Users/UserProfiles; thời hạn là 10 phút.','BE','P0',3,'Quyền truy cập SQL','Sẵn sàng'],
  ['Sprint 1','DW-102','Lỗi','Ổn định Phase 1','Sửa lỗi gửi email xác minh SMTP','Cấu hình Gmail app password bằng local secrets/environment; kiểm tra TLS, người gửi và người nhận; không commit secret.','Một người nhận thật nhận OTP; gửi lỗi sẽ xóa pending registration và trả lỗi ổn định.','BE','P0',5,'DW-101','Bị chặn'],
  ['Sprint 1','DW-103','User story','Ổn định Phase 1','Hoàn tất FE token refresh và API logout','Thêm API client/interceptor trung tâm, refresh khi access token hết hạn, gọi logout endpoint trước khi xóa local session.','Token hết hạn refresh đúng một lần; logout revoke session; refresh không hợp lệ dẫn đến sign-out có kiểm soát.','FE+BE','P0',5,'Auth APIs','Sẵn sàng'],
  ['Sprint 1','DW-104','User story','Ổn định Phase 1','Triển khai API disconnect và lịch sử couple','Thêm POST /api/couples/current/disconnect và GET /api/couples/history với quy tắc ownership và vòng đời read-only.','AC-COUPLE-01 đến AC-COUPLE-04 đạt.','BE','P0',8,'Couple service','Sẵn sàng'],
  ['Sprint 1','DW-105','User story','Ổn định Phase 1','Nối trải nghiệm disconnect/history trên FE','Thay local isConnected toggle bằng API calls và hiển thị đúng pairing state/history result.','Refresh sau disconnect vẫn ở trạng thái chưa ghép đôi; couple cũ không thể chỉnh sửa.','FE','P0',5,'DW-104','Đã lên kế hoạch'],
  ['Sprint 1','DW-106','User story','Ổn định Phase 1','Xây dashboard couple lấy dữ liệu từ API','Tạo GET /api/dashboard có couple/partner/day count và summary count; loại bỏ nguồn DEFAULT dashboard cho authenticated flow.','AC-DASH-01 và AC-DASH-02 đạt; không có active couple trả trạng thái rõ ràng.','BE+FE','P0',8,'DW-104','Đã lên kế hoạch'],
  ['Sprint 1','DW-107','Công việc','Ổn định Phase 1','Thêm integration test auth và invitation','Bao phủ register/verify/login/refresh/logout, invite self/duplicate/reverse, accept race, reject/cancel, member scoping.','Các AC-AUTH và AC-INV chính chạy trong CI hoặc bộ test lặp lại được đã tài liệu hóa.','BE','P0',8,'DW-101,DW-102','Đã lên kế hoạch'],
  ['Sprint 1','DW-108','Công việc','Ổn định Phase 1','Smoke test end-to-end Phase 1','Chạy UI flow hai tài khoản với SQL Server và SMTP; ghi hướng dẫn setup đã biết và cleanup test data.','Một môi trường mới hoàn tất activation journey mà không cần sửa DB thủ công.','QA','P0',3,'DW-102,DW-106,DW-107','Đã lên kế hoạch'],
  ['Sprint 2','DW-201','User story','Bản đồ kỷ niệm','Triển khai memory CRUD và API list phân trang','Tạo contracts/service/controller để create, update, soft delete, list/filter/sort và favorite theo couple.','AC-MEM-01, AC-MEM-02, AC-MEM-03, AC-MEM-05 đạt.','BE','P1',10,'Sprint 1','Đã lên kế hoạch'],
  ['Sprint 2','DW-202','User story','Bản đồ kỷ niệm','Triển khai file abstraction và validation ảnh memory','Thêm file metadata service, kiểm tra extension/MIME/size, giới hạn số ảnh và authorization an toàn.','AC-MEM-04 và các tiêu chí file validation đạt.','BE','P1',8,'DW-201','Đã lên kế hoạch'],
  ['Sprint 2','DW-203','User story','Bản đồ kỷ niệm','Kết nối FE Memory Map với API thật','Thay localStorage/default memories bằng trạng thái loading, empty, CRUD và image.','Couple chỉ thấy memory đã lưu của chính họ sau khi reload.','FE','P1',8,'DW-201,DW-202','Đã lên kế hoạch'],
  ['Sprint 2','DW-204','Công việc','Bản đồ kỷ niệm','Bộ test authorization và pagination cho Memory','Test truy cập chéo couple, deleted record, list sort/filter và limits.','Không lộ dữ liệu của couple khác.','BE+QA','P1',4,'DW-201,DW-202','Đã lên kế hoạch'],
  ['Sprint 3','DW-301','User story','Vòng quay món ăn','Triển khai food item CRUD và lịch sử roulette spin','CRUD theo couple, active-item validation, random spin và lưu kết quả.','AC-FOOD-01 đến AC-FOOD-04 đạt.','BE','P1',10,'Sprint 1','Đã lên kế hoạch'],
  ['Sprint 3','DW-302','User story','Vòng quay món ăn','Kết nối FE Food Roulette với API','Tải/quản lý food item và hiển thị spin result/history đã lưu.','Dữ liệu còn sau refresh và giới hạn theo active couple.','FE','P1',5,'DW-301','Đã lên kế hoạch'],
  ['Sprint 3','DW-303','User story','Lập kế hoạch hẹn hò','Triển khai API vòng đời date plan','Create/update/list/status change; pagination/filter/sort; active-couple authorization.','AC-DATE-01 và AC-DATE-04 đạt.','BE','P1',9,'Sprint 1','Đã lên kế hoạch'],
  ['Sprint 3','DW-304','User story','Lập kế hoạch hẹn hò','Triển khai API activities, checklist và diary','CRUD activities/checklist, completion state, private/couple diary notes.','AC-DATE-02, AC-DATE-03 và AC-DATE-05 đạt.','BE','P1',9,'DW-303','Đã lên kế hoạch'],
  ['Sprint 3','DW-305','User story','Lập kế hoạch hẹn hò','Kết nối FE Date Planner với API','Thay mock planner state bằng plan/detail editor dùng API và error state.','Cả hai người thấy plan state nhất quán sau reload.','FE','P1',5,'DW-303,DW-304','Đã lên kế hoạch'],
  ['Sprint 4','DW-401','User story','Quỹ chung','Triển khai API vòng đời saving goal','Create/update/archive/list goal giới hạn theo active couple.','AC-PIGGY-01 và AC-PIGGY-06 đạt.','BE','P1',7,'Sprint 1','Đã lên kế hoạch'],
  ['Sprint 4','DW-402','User story','Quỹ chung','Triển khai piggy-bank ledger nguyên tử','Contribution, withdrawal và adjustment tạo transaction và cập nhật current amount trong một DB transaction.','AC-PIGGY-02 đến AC-PIGGY-05 đạt; balance khớp.','BE','P1',10,'DW-401','Đã lên kế hoạch'],
  ['Sprint 4','DW-403','User story','Quỹ chung','Kết nối FE savings với goal và ledger API','Thay localStorage financial data bằng goal/transactions dùng API và validation.','Couple thấy cùng ledger sau login ở thiết bị khác.','FE','P1',6,'DW-401,DW-402','Đã lên kế hoạch'],
  ['Sprint 4','DW-404','User story','Thông báo','Triển khai API thông báo database và setting','Create/list/mark read/mark all read cùng user notification preferences; không có push/email delivery.','AC-NOTI-01 đến AC-NOTI-03 đạt.','BE','P2',6,'Sprint 1','Đã lên kế hoạch'],
  ['Sprint 4','DW-405','User story','Thông báo','Thêm notification center FE','Hiển thị unread state, mark read, và empty/error/loading state.','Notification chỉ riêng tư với người dùng đã đăng nhập.','FE','P2',3,'DW-404','Đã lên kế hoạch'],
  ['Sprint 5','DW-501','Công việc','Sẵn sàng phát hành MVP','Tự động hóa bộ regression acceptance và authorization','Bao phủ toàn bộ P0/P1 acceptance criteria, bảo mật cross-user/couple và token reuse rules.','Báo cáo test xanh, lặp lại được trong CI.','BE+QA','P0',10,'Sprint 1–4','Đã lên kế hoạch'],
  ['Sprint 5','DW-502','Công việc','Sẵn sàng phát hành MVP','Áp dụng yêu cầu security, privacy và rate-limit','Rate limit cho register/login/invite, secure headers/log redaction, audit check và config validation.','NFR security/privacy criteria được kiểm chứng.','BE','P0',6,'DW-501','Đã lên kế hoạch'],
  ['Sprint 5','DW-503','Công việc','Sẵn sàng phát hành MVP','Thực hiện QA responsive và accessibility','Keyboard flow, OTP usability, contrast, validation announcement, mobile layout và error UX.','Web flow quan trọng đạt manual QA trên desktop/mobile.','FE+QA','P1',5,'Sprint 1–4','Đã lên kế hoạch'],
  ['Sprint 5','DW-504','Công việc','Sẵn sàng phát hành MVP','Xây CI/deployment runbook và release checklist','Tài liệu environment variables, migration path, health check, rollback và smoke test.','Môi trường mới có thể deploy mà không cần setup local ẩn.','DevOps+BE','P0',4,'DW-501,DW-502','Đã lên kế hoạch'],
];

const risks = workbook.worksheets.getItem('Risks & Decisions');
risks.getRange('A1:F1').values = [Array(6).fill('Rủi ro, quyết định và đầu vào bắt buộc')];
risks.getRange('A3:F9').values = [
  ['Mã', 'Rủi ro / quyết định', 'Tác động', 'Hành động', 'Phụ trách', 'Sprint mục tiêu'],
  ['R-01', 'Xác thực SMTP hiện đang lỗi.', 'Chặn kích hoạt tài khoản thật và QA OTP đầy đủ.', 'Tạo/thu hồi Google app password, chỉ đặt local secret, khởi động lại API, chạy smoke test hai tài khoản.', 'Tom + BE', 'Sprint 1'],
  ['R-02', 'Dữ liệu tính năng dashboard hiện là mock/localStorage.', 'Người dùng có thể tưởng dữ liệu đã được lưu trong SQL Server.', 'Bàn giao GET /api/dashboard và thay mock data cho authenticated user trước khi demo tính năng.', 'FE + BE', 'Sprint 1'],
  ['R-03', 'Disconnect/history couple có trong contract nhưng thiếu controller.', 'Không thể kiểm chứng quy tắc vòng đời/read-only.', 'Triển khai API và flow xác nhận/lịch sử trên FE.', 'BE + FE', 'Sprint 1'],
  ['R-04', 'UI Phase 2 tồn tại trước services/API.', 'Phạm vi tính năng có thể lệch contract và security rule.', 'Tạo API/acceptance test trước khi nối từng màn mock.', 'Tech lead', 'Sprint 2–4'],
  ['R-05', 'Tài liệu phạm vi MVP mâu thuẫn với quyết định email-OTP hiện tại.', 'Khả năng truy vết phạm vi trở nên mơ hồ.', 'Chấp thuận OTP là amendment MVP có chủ đích và cập nhật scope/traceability/AC documents.', 'Tom', 'Sprint 1'],
  ['R-06', 'Jira connector có phạm vi work-item nhưng không có Sprint/Board API.', 'Không thể tạo/phân công Jira Sprint thật bằng lập trình.', 'Tạo Sprint thủ công trong SCRUM và import/làm theo sheet Detailed Backlog.', 'Tom', 'Trước Sprint 1'],
];

assessment.name = 'Đánh giá';
sprints.name = 'Sprint';
backlog.name = 'Backlog chi tiết';
risks.name = 'Rủi ro & Quyết định';

const outputPath = `${outputDir}/DatingWeb_MVP_Sprint_Backlog_vi.xlsx`;
const check = await workbook.inspect({ kind: 'workbook,sheet,table', maxChars: 6000, tableMaxRows: 8, tableMaxCols: 12 });
console.log(check.ndjson);
const errors = await workbook.inspect({ kind: 'match', searchTerm: '#REF!|#DIV/0!|#VALUE!|#NAME\\?|#N/A', options: { useRegex: true, maxResults: 100 }, summary: 'formula error scan' });
console.log(errors.ndjson);
for (const sheet of workbook.worksheets.items) {
  const preview = await workbook.render({ sheetName: sheet.name, autoCrop: 'all', scale: 1.5, format: 'png' });
  await fs.writeFile(`${outputDir}/after-${sheet.name}.png`, new Uint8Array(await preview.arrayBuffer()));
}
const output = await SpreadsheetFile.exportXlsx(workbook);
await output.save(outputPath);
console.log(`EXPORTED ${outputPath}`);
