# Cổng review Phase 1 và Phase 2

Reviewer: Codex ở vai trò Tech Lead, BA và Tester. Quyết định chuẩn nằm trong [approved decisions](approved-decisions-phase12.md). Mỗi case dưới đây phải được G00 map sang UC/API/AC và được owner ghi expected/actual/evidence; bảng này là test cần làm, không phải kết quả PASS.

## Cổng chung

- [ ] Tech Lead: diff đúng phạm vi; không mất thay đổi có sẵn; dependencies đã review; DI/schema/contracts nhất quán; không secret, no-op production hoặc auth bypass.
- [ ] BA: flow và transition đúng quyết định; permissions/visibility/history/read-only đúng; Phase 3 không bị triển khai lẫn.
- [ ] Tester: test tái lập được, có negative cases, evidence và database assertion; phân biệt build, API integration, browser E2E và SMTP.
- [ ] Mỗi task có report, baseline/diff, migration/config instructions và danh sách vấn đề chưa xong.
- [ ] Đạt chỉ khi implementation và required tests đều có bằng chứng; BLOCKED/NOT RUN phải ghi nguyên nhân và không được chuyển thành PASS.

## Ma trận scenario bắt buộc

| ID | Scenario | Owner chính | Bằng chứng tối thiểu |
|---|---|---|---|
| QA-01 | Register/pending/verify đúng, sai, hết hạn/resend/login/refresh rotation, reuse/logout/logout-all | G01/G09 | HTTP và DB token/session; secret được che |
| QA-02 | A invite B, B accept, hai user cùng couple; duplicate/reverse/expired invitation | G02 | API và active membership/query DB |
| QA-03 | Hai accept cùng invitation và hai invitation chung user | G02 | Parallel connections + barrier; một active membership; không orphan |
| QA-04 | Partner approve/reject; escalate trước/đúng/sau 72 giờ; Admin approve/reject đúng quyền | G02 | Fake clock, state/audit/notification và policy denial |
| QA-05 | Withdraw cả ba unresolved states; expiry đúng 7 ngày; review không autoexpire | G02 | Boundary test và couple vẫn Active khi withdraw/expire |
| QA-06 | AdminRejected cooldown trước/đúng/sau 7 ngày; partner không bị chặn thay requester | G02 | 409 + nextAllowedAt và isolation theo requester/couple |
| QA-07 | Respond/withdraw/expiry/escalate/Admin decision cạnh tranh | G02 | SQL Server race; một transition cuối; side effects không trùng |
| QA-08 | History/detail/request history đúng membership; reconnect ID mới, không merge dữ liệu | G02/G09 | Hai thời kỳ couple và query đối chiếu |
| QA-09 | A tạo shared memory/food/plan/goal; B đọc được qua session khác và sau reload | G03–G08 | API/browser + dữ liệu DB bền |
| QA-10 | C/D couple khác tráo resource/parent/child/couple/file ID ở list/detail/write | G03–G09 | 404/403 đúng contract; không lộ payload hoặc existence |
| QA-11 | Private memory/diary không lộ qua list/detail/count/notification/file | G03/G05/G07 | Hai user, DB fixture private và response assertions |
| QA-12 | Upload purpose/MIME/signature/extension/size/path; file couple cũ và fileId ngoại lai | G03 | File bytes, API ownership và storage cleanup |
| QA-13 | Food winner nằm đúng tập hợp; empty không ghi spin; history giữ snapshot tên | G04 | Seed có category/active/deleted cases và DB spin |
| QA-14 | Spin/ledger cùng key+cùng body replay; khác body conflict; concurrent retry | G01/G04/G06 | Đúng một record/idempotency result; không tăng đôi |
| QA-15 | Date tạo từ empty state, activity time/budget round-trip, lifecycle/checklist/progress | G05/G08 | API/browser; nested ownership và concurrent tick |
| QA-16 | Goal contribution/withdrawal/adjustment; zero/negative/over-target/Completed/Archived | G06 | Decimal balance và signed ledger reconciliation |
| QA-17 | Hai contribution/withdrawal cùng version; fault giữa ledger và goal update | G06 | SQL Server RowVersion, conflict, không âm/lost update/partial commit |
| QA-18 | Sau disconnect chặn mọi shared write, kể cả favorite/spin/checklist/diary/ledger/file binding | G02–G09 | Direct API calls, không chỉ disabled UI |
| QA-19 | Shared write đua disconnect | G01/G02/G09 | Commit order: write trước được giữ, write sau bị chặn |
| QA-20 | Dashboard no-couple/empty/soft-delete/private/current vs old couple; cùng daysTogether | G07 | API summary đối chiếu dữ liệu nguồn và UTC boundary |
| QA-21 | Notification recipient/settings/list/read/read-all, không trùng, rollback cùng business | G01/G02/G07 | User isolation, unique event-recipient và ReadAt đầu tiên |
| QA-22 | FE hai browser sessions; đổi user/couple/logout/disconnect, response muộn và blob URL | G08/G09 | Browser trace/screenshot có che dữ liệu; không stale cache |
| QA-23 | Fresh schema và upgrade từ V1; patch chạy lại và preflight dữ liệu trùng | G01/G09 | DB test riêng, schema version/constraints, không dùng production DB |
| QA-24 | Report/Support giữ backlog Phase 3, USER/Manager/audit scope có tài liệu | G00/G09 | Diff docs, không báo endpoint Phase 3 đã hoàn thiện |

Race tests dùng DbContext/connection/request độc lập và barrier để chồng thời điểm thật; chạy lặp có kiểm soát khi cần tăng khả năng bắt race. Dùng TimeProvider cho ranh giới thời gian; không sleep 72 giờ hay 7 ngày. Fixtures gồm A/B một couple, C/D couple khác, ADMIN/MANAGER tách tài khoản. Browser dùng hai session độc lập.

## Cách trả review

Mỗi finding ghi severity P0–P3, file/line hoặc route, điều kiện tái lập, expected/actual, tác động và owner. Trạng thái review là Đạt, Cần sửa hoặc Bị chặn. Agent owner sửa rồi gửi diff/test lại; integrator không tự đổi business rule để làm test pass. Không lấy lời mô tả trong report thay bằng chứng code và kết quả chạy.
