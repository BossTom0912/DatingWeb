# Gxx Tên task

## Thông tin bàn giao

- Ngày/giờ và timezone:
- Agent/task/lượt:
- Branch/worktree:
- Baseline commit và dependency đã review:
- Commit của task hoặc đường dẫn/phạm vi working diff:
- Trạng thái thực hiện: IN PROGRESS / READY FOR REVIEW / BLOCKED / NEEDS FIX.
- Review của Codex: chưa review. Agent không tự điền Đạt.

## Kết quả và phạm vi

Mô tả hành vi thực tế đã thay đổi, người dùng được gì và phần còn thiếu. Không coi requirement hoặc entity là implementation. Chỉ rõ Phase 2/Phase 3.

| Requirement/decision/UC/AC | API/flow | Đã làm | Chưa làm/sai lệch |
|---|---|---|---|
| Dxx / UC mapping / AC | | | |

## Thay đổi code và contract

| File | Lý do | File dùng chung? |
|---|---|---|
| | | |

- Endpoint/method và DTO/error mới hoặc thay đổi:
- Permission, membership, visibility và read-only:
- Schema script/order, preflight, fresh/upgrade và rollback/recovery:
- Options/defaults, cấu hình local cần cấp (chỉ key, không ghi secret):
- Transaction, lock order, RowVersion, idempotency, audit và notification:
- Dependency/module khác cần tích hợp:
- Những chỉnh sửa có sẵn đã giữ nguyên:

## Kiểm thử

| Test/scenario ID | Command hoặc bước tái lập | Expected | Actual | Trạng thái | Evidence |
|---|---|---|---|---|---|
| QA-xx / AC-xx | | | | PASS / FAIL / BLOCKED / NOT RUN | evidence/Gxx/... |

- Database engine/version và database TEST (không connection string):
- API/FE environment và baseline code:
- Unit/integration/API E2E/browser E2E nào thực sự chạy:
- Clock control, seed/cleanup, concurrency barrier và connection độc lập:
- Database assertions: membership, state, ledger/balance, audit/notification:
- Test email giả hay SMTP test thực; không suy diễn kết quả giữa hai loại:
- Redaction đã thực hiện cho logs/screenshots:

## Vấn đề còn mở

| Severity | Điều kiện tái lập | Expected/actual | Tác động | Owner | Cần gì để xử lý |
|---|---|---|---|---|---|
| P0–P3 | | | | | |

Ghi rõ contract conflict hoặc môi trường thiếu. Không đổi rule để né blocker. Phần chưa chạy giữ NOT RUN/BLOCKED; không tính build vào số case nghiệp vụ PASS.

## Hướng dẫn reviewer chạy lại

1. Prerequisites và cấu hình TEST cần có.
2. Restore/build/schema/test commands theo đúng thứ tự.
3. Kịch bản UI/API và query/assertion cần xem.
4. Evidence đã sanitize và giới hạn kiểm chứng.

## Checklist bàn giao

- [ ] Chỉ sửa phạm vi task, giữ thay đổi người dùng.
- [ ] Khớp approved decisions và delivery contract đã review.
- [ ] Có negative/cross-couple/read-only/concurrency tests liên quan.
- [ ] Không secret/credential/token/OTP/private content trong report/evidence.
- [ ] File dùng chung và schema/config changes được liệt kê.
- [ ] INDEX chỉ cập nhật task của mình; chờ Codex review.
