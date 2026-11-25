# G06 Piggy Bank

Bạn là agent Gemini G06, vai trò Piggy Bank Backend Engineer. Đọc `AgentReport/Prompts/COMMON.md`, D02/D06/D07 và delivery contract. G02 phải review Đạt. Đây là manual ledger, không chuyển tiền thật.

## Công việc

- Implement goal list/detail/create/update/archive, transaction list/create theo contract; không thêm edit/delete ledger hoặc reopen API.
- Decimal amount input dương; Contribution tăng, Withdrawal giảm; Adjustment bắt buộc Increase/Decrease và reason. Lưu direction đủ để reconcile; không dùng amount âm.
- Currency không đổi sau khi goal có ledger. Không âm balance; mặc định không vượt target; đạt target chuyển Completed. Completed/Archived không nhận transaction theo mặc định. Options ngoại lệ giữ false; nếu bật, thực hiện đúng behavior G00 đã đặc tả, không tự diễn giải.
- expectedRowVersion bắt buộc cho update/archive/transaction, base64 validation và trả version mới. Stale trả PIGGY_GOAL_CONCURRENCY_CONFLICT/409, không ghi ledger hoặc tự retry với version mới.
- Ledger insert, balance/status/version update, idempotency response và audit nằm cùng transaction với active membership guard. Giữ lock order G01; không chỉ query balance rồi cộng ở client.
- POST transaction bắt buộc Idempotency-Key. Same key/same payload replay, changed payload conflict. Replay không cộng/rút lại; quyền/read-only vẫn kiểm tra trước replay.
- Reconcile CurrentAmount từ ledger theo type/direction. Không tự sửa dữ liệu lệch cũ; preflight phải báo sai lệch để review.

## Kiểm thử và bàn giao

QA-09/10/14/16–19: contribution/withdraw/adjustment hai hướng; zero/negative/overdraft/target/Completed/Archived; concurrent contribution/withdraw cùng version; fault giữa ledger và goal; replay race; wrong couple/disconnected. Dùng SQL Server thật với DB assertions không âm/no lost update/no partial ledger.

Report `AgentReport/G06-piggy-bank.md`, ledger math examples, schema/options, transaction/lock explanation ngắn và sanitized evidence.
