# DatingWeb Backend Business Rules V1

> **THỨ TỰ ƯU TIÊN TÀI LIỆU (DOCUMENTATION PRECEDENCE RULE - G00 BASELINE):**
> 1. `docs/implementation/approved-decisions-phase12.md` (Các quyết định kiến trúc và nghiệp vụ đã duyệt D01–D11).
> 2. `docs/implementation/delivery-contract-phase12.md` (Hợp đồng chuyển giao chi tiết Phase 1/2, wire contracts hiện hữu, planned changes, ma trận phân quyền và DTOs).
> 3. Mã nguồn implementation thực tế trong `src/BE` (Controllers, DTOs, Services, EntityConfigurations).
> 4. `docs/api-contract-v1.md`, `docs/backend-business-rules-v1.md`, `docs/acceptance-criteria-v1.md`: Tài liệu đặc tả nền tảng. Khi có bất kỳ điểm khác biệt nào với `delivery-contract-phase12.md`, tài liệu `delivery-contract-phase12.md` giữ vai trò căn cứ pháp lý cao nhất để nghiệm thu và kiểm thử.

> **Cập nhật Baseline G00 (23/11/2026 - Remediation G00-R5):** Đồng bộ 3 findings R5-01..R5-03 theo review của Codex: chuẩn hóa MinReasonLength = 10 và MaxReasonLength = 1000 theo options cấu hình repo (R5-01); phân biệt rõ mã lỗi theo từng trường nghiệp vụ, không khái quát chuỗi rỗng thành VALIDATION_MIN_LENGTH (R5-02); và chuẩn hóa guard resend OTP, bỏ VALIDATION_REQUIRED, xác định email thiếu/null trả MVC ValidationProblemDetails còn email rỗng/sai định dạng trả VALIDATION_INVALID_FORMAT (R5-03).

Created date: 2026-07-12  
Last updated: 2026-11-23  
Owner: Tom / Codex / Gemini G00  
Status: Sẵn sàng cho Codex Review (READY FOR REVIEW)

---

## 1. Role Naming

Use `USER` as the only default end-user role name.

Do not use `CUSTOMER` as a role code, enum value, policy name, folder name, API route, or database seed. The word "customer" can appear only in plain business explanation when describing a paying user, not as a system identifier.

Base roles:

- `USER`: normal app user who uses couple features.
- `MANAGER`: operational user who handles reports, support tickets, content templates, and moderation dashboard.
- `ADMIN`: system owner role for user management, role/permission management, system settings, and audit logs.

Role baseline must exist from the beginning. Full Manager/Admin workflows can be deferred, but role constants, permission constants, seed data, and authorization policy names must not be postponed.

---

## 2. Domain Status Definitions

### Couple

- `Active = 1`: the couple relationship is active and both users can access shared data.
- `Disconnected = 2`: the relationship has ended. Shared data becomes read-only unless a business rule explicitly allows export/delete.
- `Archived = 3`: administrative or retention state after disconnect, used when data should no longer appear in normal user lists.

### CoupleInvitation

- `Pending = 1`: invitation was sent and can still be accepted/rejected.
- `Accepted = 2`: invitation has created an active couple.
- `Rejected = 3`: receiver declined the invitation.
- `Expired = 4`: invitation passed configured expiry time.
- `Cancelled = 5`: sender cancelled before receiver accepted.

### CoupleDisconnectionRequest

This is a separate workflow record. It does not change `Couples.Status` until a final approval is recorded.

- `PendingPartnerApproval = 1`: one member requested cancellation and the other member has not responded.
- `PartnerApproved = 2`: the other member agreed; the couple is ready to be disconnected.
- `PartnerRejected = 3`: the other member declined; the requester may escalate only through the admin-review path.
- `PendingAdminReview = 4`: the request was escalated after rejection or after the configured partner-response deadline passed.
- `AdminApproved = 5`: ADMIN approved the justified request; the couple is ready to be disconnected.
- `AdminRejected = 6`: ADMIN rejected the request; the couple remains active.
- `Withdrawn = 7`: the requester withdrew an unresolved request (D01).
- `Expired = 8`: the request passed its configured validity period (7 days) without escalation (D01).

### DatePlan (Lifecycle State Machine - R2-04)

- `Draft = 1`: plan is being prepared. Transitions to: `Planned`, `Cancelled`, `Archived`.
- `Planned = 2`: plan is upcoming. Transitions to: `Done`, `Cancelled`, `Archived`.
- `Done = 3`: date was completed. Transitions to: `Archived`.
- `Cancelled = 4`: plan was cancelled. Transitions to: `Archived` (R2-04: cho phép lưu trữ để dọn dẹp view).
- `Archived = 5`: terminal historical state. Does NOT transition to any other status.

### PiggyBankGoal

- `Active = 1`: goal can receive transactions.
- `Completed = 2`: target has been reached or manually marked completed.
- `Archived = 3`: hidden from default lists and no longer accepts new transactions.

### Report (Phase 3)

- `Pending = 1`: report was submitted and waits for review.
- `Reviewing = 2`: manager is actively handling the report.
- `Resolved = 3`: valid report has been resolved with an action or decision.
- `Rejected = 4`: report is invalid, duplicate, or no action is needed.

### SupportTicket (Phase 3)

- `Open = 1`: user created ticket, not yet handled.
- `InProgress = 2`: manager is handling the ticket.
- `Resolved = 3`: answer or fix was provided.
- `Closed = 4`: ticket is finished and locked from normal replies.

---

## 3. Couple Disconnection, Consent, And Reconnect

A user can have only one active couple at a time.

### 3.1 Navigation To Pairing Is Not A Disconnection

- Returning from the dashboard to the pairing screen is only navigation. It must not change `Couples.Status`, `CoupleMembers.Status`, relationship history, or shared-data permissions.
- A member of an active couple may view the pairing screen, but cannot send or accept a new invitation while the active couple remains in place.
- The pairing screen must show the active-couple state and expose a distinct **Request couple cancellation** action. It must not label this action as an immediate disconnect.

### 3.2 Partner-Consent Cancellation Flow

- Either active member may submit one open `CoupleDisconnectionRequest` for the active couple. The request must include a reason.
- The system creates the request as `PendingPartnerApproval`, records the requester, reason, UTC timestamps, and sends a private notification to the other member.
- The other member may approve or reject the request. Only the other active member can take this decision. Both `approve: true` and `approve: false` require a mandatory `reason`:
  - **Tầng 1 (Model Binding - ASP.NET Core MVC) (R4-02):** Thiếu hoặc `null` reason bị chặn trước action bởi `ModelStateInvalidFilter` (`Program.cs:31`), trả về `400 Bad Request` dạng RFC 7807 `ValidationProblemDetails` không có envelope ứng dụng và không có `errors[].code`.
  - **Tầng 2 (Nghiệp vụ - CoupleService) (R4-02, R5-01):** Chuỗi rỗng `""`, toàn khoảng trắng `"   "`, hoặc chuỗi có độ dài sau trim ngắn hơn `_disconnectionOptions.MinReasonLength` (cấu hình hiện tại trong repo là 10 ký tự, `appsettings.json:35`) đi qua MVC vào `CoupleService.ValidateReason` (`CoupleService.cs:214-225`), trả về HTTP 400 trong envelope ứng dụng `ApiResponse<T>` với mã lỗi `VALIDATION_MIN_LENGTH`. Quá `_disconnectionOptions.MaxReasonLength` (1000 ký tự per `appsettings.json:36`) trả `VALIDATION_MAX_LENGTH`. (Cả `approve: true` và `approve: false` đều bắt buộc reason theo DTO `RespondToCoupleDisconnectionRequest` và `CoupleService.cs:109`).
- If the other member approves, the system changes the request to `PartnerApproved` and performs the final disconnect in the same transaction.
- If the other member rejects, the system changes the request to `PartnerRejected`; the couple stays `Active` and all existing shared-data access stays unchanged.
- Only one request in `PendingPartnerApproval`, `PartnerRejected`, or `PendingAdminReview` may exist for one active couple. A new request must be rejected until the existing request reaches a terminal outcome, is withdrawn, or expires.
- The requester may withdraw a request while it is unresolved (`PendingPartnerApproval`, `PartnerRejected`, `PendingAdminReview`). A withdrawn or expired request never disconnects the couple.

### 3.3 Admin Review When Consent Is Not Obtained

- A requester may escalate a `PartnerRejected` request, or a `PendingPartnerApproval` request after the configured response deadline (72 hours), to `PendingAdminReview`.
- Escalation must retain the original reason and may include additional evidence or explanation. It must not automatically disconnect the couple merely because the partner did not respond.
- Only `ADMIN` may approve or reject an escalated request. `MANAGER` may not confirm a couple cancellation unless a later rule explicitly delegates that authority.
- ADMIN must record a decision note and an audit event. The decision must be visible to both members, while any private evidence is visible only to authorized reviewers.
- ADMIN approval changes the request to `AdminApproved` and performs the final disconnect in the same transaction. ADMIN rejection changes the request to `AdminRejected`; the couple remains `Active`.
- A 7-day cooldown applies after an admin rejection to prevent repeated or abusive requests (`COUPLE_DISCONNECTION_COOLDOWN_ACTIVE`).

### 3.4 Final Disconnect Effects

The following effects occur only after partner approval or ADMIN approval:

- Set `Couples.Status = Disconnected`.
- Set active `CoupleMembers.Status = Left` and `LeftAt = current UTC time`.
- Keep memories, date plans, diary notes, food items, piggy bank goals, and transactions for history.
- Shared couple data becomes read-only for both former partners.
- New shared writes are blocked for the disconnected couple (`COUPLE_DISCONNECTED_READONLY`).
- Each user may create a new couple with another user after disconnect.
- Reconnecting the same two users must create a new `Couples` row, not reactivate the old one.
- The old couple remains available only through history/export/admin views.

---

## 4. Aura ID Rules

Aura ID is the public connection identifier for a user profile.

Rules:

- Aura ID must be unique among active, non-deleted profiles.
- Aura ID must not expose database IDs, email, phone number, or predictable sequence.
- Suggested format: uppercase alphanumeric, 8 to 12 characters, no confusing characters such as `O`, `0`, `I`, `1`.
- Aura ID is generated when a user profile is created.
- User can regenerate Aura ID only when there is no pending inbound or outbound invitation.
- Regenerating Aura ID invalidates future lookup by the old Aura ID.
- Historical invitations keep the old `ReceiverAuraId` value for audit/debugging.
- Admin may force regenerate Aura ID for abuse/security reasons.

---

## 5. Invitation Duplicate And Two-Way Rules

- **Receiver Aura ID As-Is (R4-06):** Mã nguồn hiện hữu `CoupleInvitationService.SendAsync:29` chỉ kiểm tra `string.IsNullOrWhiteSpace(request.ReceiverAuraId)` trả `400 VALIDATION_REQUIRED`. Không có ràng buộc độ dài 7–30 ký tự trong code hiện hữu (đây là đề xuất chưa được duyệt, không giao G02 triển khai).
- **Message field As-Is (R4-06):** DTO `SendCoupleInvitationRequest` có thuộc tính `Message`, nhưng code As-Is `CoupleInvitationService.SendAsync:29` không đọc, không validate giới hạn 500 ký tự và không lưu trường `Message` vào cơ sở dữ liệu. Không tự gán G02 nhiệm vụ mở rộng rule này khi chưa có CR được duyệt.
- **Duplicate rule:** The same sender cannot create a second `Pending` invitation to the same receiver Aura ID (`receiverAuraId`).
- **Self-invitation rule:** User cannot invite themselves. Controller/service returns `409 Conflict` (`COUPLE_CANNOT_INVITE_SELF`).
- **Two-way rule:** If user A invites user B and user B invites user A while the first invitation is still pending, the second request must not create a separate pending invitation (`409 INVITATION_REVERSE_PENDING_EXISTS`).
- **Acceptance rule:** Invitation acceptance must run in a database transaction with concurrency lock. Re-verify that neither user has an active couple. On success, create 1 `Couples` row, 2 `CoupleMembers` rows, and mark invitation `Accepted`.

---

## 6. File Upload & Authorization Policy (R2-01, R2-02, R2-05)

### 6.1 Allowed File Groups & Limits
- Image extensions: `.jpg`, `.jpeg`, `.png`, `.webp`.
- Avatar: max 3 MB.
- Memory image: max 10 MB per file, max 10 images per memory.
- Date plan cover: max 10 MB.

### 6.2 Avatar Upload & Attachment Without Active Couple (R2-02)
- **Tách biệt khỏi Shared Couple Data:** Người dùng chưa ghép đôi (hoặc đã hủy kết đôi) VẪN HOÀN TOÀN ĐƯỢC PHÉP upload file với `purpose = Avatar` và gắn làm avatar cá nhân thông qua `PUT /api/me/profile` (`AvatarFileId`).
- **Không yêu cầu couple:** Thao tác gắn avatar cá nhân CHỈ phụ thuộc vào quyền sở hữu file của chính user đó (`file.OwnerUserId == CurrentUserId`).

### 6.3 File Ownership & Attachment Authorization (R2-01)
Khi gắn file vào thực thể:
- **Nguyên tắc quyền sở hữu bất biến:** Gắn file mới vào bất kỳ thực thể nào (Profile avatar, Memory, DatePlan cover) BẮT BUỘC kiểm tra `file.OwnerUserId == CurrentUserId`.
- **Cùng couple KHÔNG thay thế ownership:** Việc biết `fileId` hoặc cùng là thành viên trong một couple KHÔNG cho phép người dùng gắn file của đối phương vào thực thể của mình.
- **Ràng buộc đối với Shared Couple Entities (Memory, DatePlan):**
  1. Người thực hiện phải là thành viên `Active` của couple hiện tại.
  2. Couple hiện tại phải ở trạng thái `Active` (không bị `Disconnected` / `Archived`).
  3. `file.Purpose` phải khớp chính xác (`MemoryImage` cho memory, `DatePlanCover` cho date plan).
  4. File chưa bị xóa mềm và không được tái sử dụng từ couple cũ sang couple mới.

### 6.4 File Read & Content Streaming Authorization (R2-05)
- **File chưa gắn (Unattached):** Bất kể purpose là gì (kể cả Avatar), CHỈ DUY NHẤT uploader (`file.OwnerUserId == CurrentUserId`) được phép đọc hoặc download (`GET /api/files/{id}/content`). Mọi người khác đều nhận `404 FILE_NOT_FOUND`.
- **Avatar đã gắn:** File đã thực sự được gắn vào `UserProfiles.AvatarFileId` của một người dùng hoạt động thì mọi người dùng đã xác thực (authenticated) đều được đọc để hiển thị giao diện.
- **File gắn với Memory / DatePlan:** Người đọc phải là thành viên của couple sở hữu thực thể cha, và thực thể cha phải hiển thị được với người đọc (Private memory chỉ uploader được đọc).
- **Quy tắc BOLA (Visibility First):** Bất kỳ truy vấn đọc file nào mà người gọi không có quyền nhìn thấy đều phải trả về **`404 FILE_NOT_FOUND`**. Tuyệt đối không trả `403` để không làm lộ sự tồn tại của ID file riêng tư.

---

## 7. List API Query Standard

All list APIs must support consistent pagination.

Default query:
- `pageNumber`: default `1`, minimum `1`.
- `pageSize`: default `20`, maximum `100`.
- `sortBy`: must be whitelisted per endpoint.
- `sortDirection`: `asc` or `desc`, default endpoint-specific.

Response format:
- `items`
- `pageNumber`
- `pageSize`
- `totalItems` *(F08: dùng `totalItems`, không dùng `totalCount`)*
- `totalPages`
- `hasPreviousPage`
- `hasNextPage`

---

## 8. Notification Delivery & Deduplication

- Database-only delivery for V1.
- In-app notification list with read status.
- Notification deduplication key: `(EventId, UserId)` to prevent double alerts from retry or event replay.
- `NotificationSettings` controls preferences per notification type.

---

## 9. Refresh Token Rotation And Logout

- Login (`POST /api/auth/login`) nhận payload `{"login": "...", "password": "..."}` (`LoginRequest.cs:3`). Trường `login` nhận email hoặc username; không dùng field name `emailOrUsername` (R4-01).
- Resend verification email (`POST /api/auth/resend-email-verification`) tuân thủ thứ tự guard per `AuthService.cs:304-380`: thiếu hoặc `null` email bị MVC chặn trả HTTP 400 `ValidationProblemDetails`; email rỗng, whitespace hoặc sai định dạng đi vào action được `AuthService.ResendEmailVerificationAsync:308-315` trả HTTP 400 `VALIDATION_INVALID_FORMAT` (bỏ `VALIDATION_REQUIRED` per R5-03) ➔ cấu hình SMTP (503 `AUTH_EMAIL_SMTP_NOT_CONFIGURED`) ➔ pending registration hợp lệ (401 `AUTH_EMAIL_OTP_EXPIRED`, tuyệt đối không trả 404) ➔ cooldown 60s (409 `AUTH_EMAIL_OTP_RESEND_TOO_SOON`) ➔ ngoại lệ gửi mail (503 `AUTH_EMAIL_DELIVERY_UNAVAILABLE`) (R4-03, R4-05, R5-03).
- Phân quyền ứng dụng dựa trên các policy chuẩn trong `AuthorizationPolicyNames` (R4-04):
  - `CanUseUserApp`: Cho phép người dùng ứng dụng thông thường (`POST /api/auth/logout`, `logout-all`).
  - `CanManageOwnProfile`: Cho phép xem/sửa profile và đổi Aura ID (`MeController`).
  - `CanManageOwnCouple`: Cho phép tra cứu Aura, gửi/nhận lời mời couple và quản lý couple (`UsersController`, `CoupleInvitationsController`, `CouplesController`).
  - `CanManageUsers`: Quyền quản trị hệ thống (`AdminCoupleDisconnectionRequestsController`).
  - Token thiếu permission claim tương ứng bị từ chối với HTTP 403 `AUTH_PERMISSION_REQUIRED`.
- Login creates access token (signed JWT) and refresh token.
- Refresh token rotation: each refresh revokes used token and issues new one.
- Token reuse detection: if a revoked refresh token is presented, revoke all active refresh tokens of that user (token family / security stamp revocation).
- Logout revokes single session; logout-all revokes all sessions.
- Locked user authentication attempts return `401 Unauthorized` (`AUTH_USER_LOCKED`).

---

## 10. Audit Log Standard & Domain Event Linking (F15)

Audit logs must record comprehensive operational context without storing secrets:

Store:
- `EventId`: Unique domain event identifier linking the audit entry to notification dispatch and outbox records (Guid?, matching `Notification.EventId`).
- `CorrelationId`: HTTP request tracing identifier across middleware and distributed calls.
- `ActorUserId`: User performing the action (or null for background jobs).
- `Action`: Business operation name (e.g., `Couple.DisconnectionRequest.Created`).
- `EntityName` & `EntityId`.
- `TimestampUtc`.
- `IpAddress` & `UserAgent`.
- `OldValueJson` & `NewValueJson`: JSON delta of changed business fields (sanitized).

Do not store:
- Passwords, JWT secrets, OTP codes, raw file binaries, payment data.

---

## 11. Piggy Bank Concurrency, Options & Currency Locking (D06, R2-07)

- **Optimistic Concurrency:** `PiggyBankGoals` uses a `RowVersion` (`rowversion` / `byte[]`) column. Concurrent updates detect conflict and return `409 Conflict` (`PIGGY_GOAL_CONCURRENCY_CONFLICT`).
- **Atomic Balance Updates:** Adding a transaction and updating `PiggyBankGoals.CurrentAmount` must execute in the same database transaction.
- **Adjustment Direction:** Adjustment requires explicit `AdjustmentDirection` (`1 = Increase`, `2 = Decrease`) and mandatory non-empty `Note`.
- **Non-negative Balance:** Goal `CurrentAmount` cannot drop below zero (`PIGGY_CURRENT_AMOUNT_NEGATIVE`).
- **Currency Code Immutability:** When a goal has zero transactions (`Transactions.Count == 0`), user may update `CurrencyCode`. Once at least one transaction exists in the ledger, currency is permanently locked (`409 PIGGY_GOAL_CURRENCY_LOCKED`).
- **Tùy chọn Cấu hình Heo đất (Piggy Bank Options - D06, R2-07, R3-02, R3-03):**
  1. `AllowOverTargetContribution` (Mặc định: `false`):
     - Thuật toán số dư mới: `newBalance = CurrentAmount + delta` (với delta = +amount cho Contribution và Adjustment Increase).
     - Khi `false`: Lệnh Contribution hoặc Adjustment Increase khiến `newBalance > TargetAmount` bị từ chối với lỗi `409 PIGGY_AMOUNT_EXCEEDS_TARGET` (R3-03); không ghi sổ ledger và không đổi số dư/trạng thái. Khi đạt đúng target (`newBalance == TargetAmount`), goal chuyển `Completed` (R3-02).
     - Khi `true`: Cho phép đóng góp/điều chỉnh tăng vượt mục tiêu (`newBalance > TargetAmount`).
  2. `Chuyển Trạng thái Completed (R3-02)`: Sau bất kỳ giao dịch tăng hợp lệ nào, nếu Goal đang ở trạng thái `Active` và `newBalance >= TargetAmount`, Goal tự động chuyển trạng thái sang `Completed`.
  3. `AllowCompletedGoalTransaction` (Mặc định: `false`):
     - Khi `false`: Mục tiêu đã ở trạng thái `Completed` sẽ chặn toàn bộ các giao dịch mới với mã lỗi `409 PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED`.
     - Khi `true`: Cho phép tiếp tục thực hiện giao dịch trên mục tiêu đã `Completed`.
       - Rút tiền (Withdrawal) hoặc Điều chỉnh giảm (Adjustment Decrease) được phép thực hiện (số dư không âm).
       - **Quy tắc bất biến về trạng thái:** Khi rút tiền làm `CurrentAmount` giảm xuống dưới `TargetAmount`, mục tiêu **VẪN GIỮ NGUYÊN trạng thái `Completed`**, TUYỆT ĐỐI KHÔNG tự động chuyển ngược về `Active`.
       - Đóng góp (Contribution) được phép nếu `CurrentAmount + amount <= TargetAmount` (hoặc vượt target nếu cả `AllowOverTargetContribution = true`).
  3. `Archived Goals`: Mục tiêu đã lưu trữ (`Archived`) luôn luôn chặn mọi giao dịch (`409 PIGGY_GOAL_ARCHIVED`), bất kể cấu hình options.
  4. Không có API Reopen goal ngoài phạm vi đã duyệt.

---

## 12. Date Plan & Checklist Lifecycle (R2-04, R2-10)

- **Vòng đời State Machine:**
  - `Draft` ➔ `Planned`, `Cancelled`, `Archived`.
  - `Planned` ➔ `Done`, `Cancelled`, `Archived`.
  - `Done` ➔ `Archived`.
  - `Cancelled` ➔ `Archived` *(R2-04: kế hoạch đã hủy được phép lưu trữ để ẩn khỏi danh sách mặc định)*.
  - `Archived` ➔ Terminal, không chuyển tiếp (trả `409 DATE_PLAN_INVALID_STATUS_TRANSITION`).
- **Đóng băng Checklist Mutation (F12, R2-10):**
  - Mọi thao tác thay đổi checklist items (thêm mới, sửa tiêu đề, xóa, complete, uncomplete) CHỈ ĐƯỢC PHÉP khi DatePlan ở trạng thái `Draft` hoặc `Planned`.
  - Khi DatePlan chuyển sang `Done`, `Cancelled`, hoặc `Archived`, toàn bộ checklist items bị đóng băng (read-only); mọi nỗ lực mutation phải bị từ chối với mã lỗi `409 DATE_PLAN_CHECKLIST_MUTATION_BLOCKED`.

---

## 13. Date Plan Permission Matrix & Diary Privacy (R2-03, R2-05, R2-10)

- **Cấu hình AllowPartnerEditDatePlan (R2-03):**
  - Cấu hình `CoupleSetting.AllowPartnerEditDatePlan` chi phối toàn bộ các thao tác chỉnh sửa dùng chung của DatePlan:
    1. Cập nhật DatePlan (`PUT /api/date-plans/{id}`)
    2. Chuyển đổi trạng thái (`POST /api/date-plans/{id}/status`) (R2-03)
    3. Thêm/sửa/xóa hoạt động (`activities`)
    4. Thêm/sửa/xóa/complete checklist items (`checklist-items`)
  - Nếu setting này bật (`true`): Cả hai đối tác đều có thể thực hiện các thao tác trên theo vòng đời hợp lệ.
  - Nếu setting này tắt (`false`): CHỈ DUY NHẤT người tạo (Creator) DatePlan mới có quyền thực hiện. Đối tác (Partner) bị từ chối với mã lỗi `403 DATE_PLAN_PARTNER_EDIT_DISABLED`. Partner không được chuyển plan sang Done, Cancelled, hay Archived khi setting cấm sửa.
- **Nhật ký Hẹn hò (Diary Notes) Author-Only & Visibility (R2-05, R2-10):**
  - Diary notes sau buổi hẹn CHỈ CÓ THỂ được chỉnh sửa hoặc xóa bởi chính tác giả (author-only mutation).
  - Cấu hình `AllowPartnerEditDatePlan` TUYỆT ĐỐI KHÔNG mở quyền sửa hoặc xóa diary note của đối tác.
  - **Quy tắc Visibility First (R2-05):**
    - Note có `visibility = Private`: Partner gọi `GET`, `PUT`, hoặc `DELETE` đều nhận về **`404 DATE_PLAN_DIARY_NOTE_NOT_FOUND`** (không trả 403 để không làm lộ sự tồn tại của note).
    - Note có `visibility = CoupleOnly`: Partner được phép đọc qua `GET` (`200 OK`). Nhưng khi partner gọi `PUT` hoặc `DELETE`, hệ thống trả về **`403 DATE_PLAN_DIARY_NOTE_AUTHOR_ONLY`**!
  - **Read-only State (đối với note được nhìn thấy - R3-01):** Khi plan `Archived` hoặc couple `Disconnected`, tác giả sửa/xóa diary note nhận về `409 DATE_PLAN_DIARY_NOTE_READONLY`. Visibility luôn được kiểm tra trước tiên: bất kể trạng thái plan hay couple, partner gọi thao tác trên note `Private` của người kia LUÔN nhận về `404 DATE_PLAN_DIARY_NOTE_NOT_FOUND`, tuyệt đối không trả 409 hay 403 làm lộ sự tồn tại của note.
- **Parent-Child Integrity:** Mọi thao tác trên activity, checklist item, hoặc diary note phải kiểm tra child ID thuộc đúng parent plan ID và couple ID hiện tại.

---

## 14. Memory Location & Coordinate Pair Rule (F11)

- **Location Optionality (D03):** Địa điểm và tọa độ là tùy chọn trong mọi kỷ niệm. `LocationName`, `Latitude`, và `Longitude` đều chấp nhận giá trị `NULL`.
- **Coordinate Pair Integrity:**
  - `Latitude` và `Longitude` phải cùng có giá trị hoặc cùng là `NULL`.
  - Nếu cung cấp tọa độ:
    - `-90.000000 <= Latitude <= 90.000000`
    - `-180.000000 <= Longitude <= 180.000000`
  - Nếu chỉ cung cấp một trong hai trường, API validation và SQL CHECK constraint phải từ chối với lỗi `400/422` (`MEMORY_COORDINATE_INVALID`).
