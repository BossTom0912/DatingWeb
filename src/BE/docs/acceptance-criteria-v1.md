# DatingWeb Acceptance Criteria V1

Created date: 2026-07-12
Owner: Tom
Status: Draft for review

## 1. Purpose

This document turns requirements into testable acceptance criteria. Tom can use it as the first manual QA checklist and later convert it into automated tests.

Format:

```text
Given ...
When ...
Then ...
```

## 2. Definition Of Done For A Backend Feature

A backend feature is done when:

- API contract is implemented.
- Required business rules are enforced.
- Validation errors return standard error codes.
- Unauthorized access is rejected.
- Cross-user/cross-couple data access is blocked.
- List endpoints support pagination.
- Build passes.
- At least main happy path and important failure paths are tested manually or automatically.

## 3. Auth Acceptance Criteria

### AC-AUTH-01 Register success

Given a guest provides a unique email, valid username, valid password, and display name  
When the guest registers  
Then the system creates a user, profile, Aura ID, USER role assignment, and notification settings.

### AC-AUTH-02 Register duplicate email

Given an email already belongs to an active non-deleted user  
When a guest registers with that email  
Then the system returns `USER_EMAIL_ALREADY_EXISTS`.

### AC-AUTH-03 Login success

Given a user exists and is Active  
When the user logs in with valid credentials  
Then the system returns access token, refresh token, token expiry, and user summary.

### AC-AUTH-03A JWT access token is real

Given a user logs in successfully  
When the system returns an access token  
Then the access token is a signed JWT containing required identity/role claims and can be validated by protected APIs.

### AC-AUTH-04 Login invalid credentials

Given a login identifier or password is wrong  
When the guest attempts login  
Then the system returns `AUTH_INVALID_CREDENTIALS` without revealing which field was wrong.

### AC-AUTH-05 Locked user cannot login

Given a user is Locked  
When the user attempts login  
Then the system returns `AUTH_USER_LOCKED`.

### AC-AUTH-06 Refresh token rotation

Given a valid active refresh token  
When the client refreshes token  
Then the old refresh token is revoked and a new refresh token is issued.

### AC-AUTH-07 Refresh token reuse detection

Given a refresh token has already been revoked by rotation  
When the same token is used again  
Then the system returns `AUTH_REFRESH_TOKEN_REUSED` and revokes the token family/session.

### AC-AUTH-08 Logout current session

Given a user has an active refresh token  
When the user logs out  
Then that refresh token is revoked.

### AC-AUTH-09 Logout all sessions

Given a user has multiple active refresh tokens  
When the user logs out all devices  
Then all active refresh tokens for that user are revoked.

### AC-AUTH-10 Private APIs require authorization

Given a request has no valid access token  
When the request calls a private API  
Then the system returns `401` and does not execute the protected use case.

### AC-AUTH-11 Role/policy authorization is enforced

Given a USER calls an ADMIN or MANAGER protected API  
When the request is authenticated but lacks required policy  
Then the system returns `403`.

## 4. Profile And Aura ID Acceptance Criteria

### AC-PROFILE-01 Profile created with Aura ID

Given registration succeeds  
When the profile is created  
Then the profile has a unique Aura ID.

### AC-PROFILE-02 Aura ID lookup returns minimal data

Given USER searches an existing Aura ID  
When the lookup succeeds  
Then the response includes display name/avatar only and does not expose email or private data.

### AC-PROFILE-03 Aura ID not found

Given USER searches a non-existing Aura ID  
When the lookup runs  
Then the system returns `PROFILE_AURA_ID_NOT_FOUND`.

### AC-PROFILE-04 Regenerate Aura ID success

Given USER has no pending inbound or outbound invitation  
When USER regenerates Aura ID  
Then the system replaces Aura ID with a new unique value.

### AC-PROFILE-05 Regenerate Aura ID blocked

Given USER has a pending inbound or outbound invitation  
When USER regenerates Aura ID  
Then the system returns `PROFILE_AURA_ID_REGENERATE_BLOCKED`.

## 5. Couple Invitation Acceptance Criteria

### AC-INV-01 Send invitation success

Given sender has no active couple and receiver Aura ID exists  
When sender sends invitation  
Then a Pending invitation is created with configured expiry.

### AC-INV-02 Cannot invite self

Given sender enters their own Aura ID  
When sender sends invitation  
Then the system returns `COUPLE_CANNOT_INVITE_SELF`.

### AC-INV-03 Cannot send duplicate pending invitation

Given sender already has a Pending invitation to the same receiver Aura ID  
When sender sends another invitation  
Then the system returns `INVITATION_ALREADY_PENDING`.

### AC-INV-04 Reverse invitation handling

Given A has sent Pending invitation to B  
When B attempts to send invitation to A  
Then the system returns `INVITATION_REVERSE_PENDING_EXISTS` or instructs B to respond to the existing invitation.

### AC-INV-05 Accept invitation success

Given invitation is Pending and not expired, and both users have no active couple  
When receiver accepts  
Then system creates one Active couple, two Active members, and marks invitation Accepted.

### AC-INV-06 Accept expired invitation

Given invitation expiry time has passed  
When receiver accepts  
Then the system returns `INVITATION_EXPIRED`.

### AC-INV-07 Accept when either user already active couple

Given either sender or receiver already has an active couple  
When receiver accepts invitation  
Then the system returns `COUPLE_ALREADY_ACTIVE`.

### AC-INV-08 Concurrent accept

Given two accept requests are submitted for the same invitation at nearly the same time  
When both requests run  
Then only one creates a couple and the other returns accepted state or `INVITATION_ACCEPT_CONCURRENCY_CONFLICT`.

### AC-INV-09 Reject invitation

Given invitation is Pending and current user is receiver  
When receiver rejects  
Then invitation status becomes Rejected.

### AC-INV-10 Cancel invitation

Given invitation is Pending and current user is sender  
When sender cancels  
Then invitation status becomes Cancelled.

## 6. Couple Disconnect Acceptance Criteria

### AC-COUPLE-01 Submit cancellation request

Given USER is an active member of an active couple
When USER submits a cancellation reason
Then the system creates one `PendingPartnerApproval` request and keeps the couple active.

### AC-COUPLE-02 Partner approves cancellation

Given the other active member has a `PendingPartnerApproval` request
When that member submits a reason and approves it
Then the system disconnects the couple and changes both active memberships to Left atomically.

### AC-COUPLE-03 Partner rejects cancellation

Given the other active member has a `PendingPartnerApproval` request
When that member submits a reason and rejects it
Then the couple stays active and the request status becomes `PartnerRejected`.

### AC-COUPLE-04 Escalate a rejected request to Admin

Given USER created a request that the partner rejected
When USER escalates that request
Then the request status becomes `PendingAdminReview` without changing either submitted reason.

### AC-COUPLE-05 Admin approves a justified request

Given ADMIN has a `PendingAdminReview` request
When ADMIN records a decision reason and approves it
Then the couple is disconnected and both active memberships become Left atomically.

### AC-COUPLE-06 Data becomes read-only

Given couple is Disconnected  
When former member tries to create/update shared memory/date/food/piggy data  
Then the system returns corresponding read-only error code.

### AC-COUPLE-07 Create new couple after disconnect

Given USER has only disconnected couple history  
When USER sends or accepts a new valid invitation  
Then USER can create a new active couple.

### AC-COUPLE-08 Reconnect same two users creates new row

Given A and B disconnected an old couple  
When A and B connect again  
Then the system creates a new `Couples` row and does not reactivate the old one.

## 7. Dashboard Acceptance Criteria

### AC-DASH-01 Connected dashboard

Given USER has active couple  
When USER opens dashboard  
Then response includes couple summary, partner summary, days together, and feature summaries.

### AC-DASH-02 Not connected dashboard

Given USER has no active couple  
When USER opens dashboard  
Then response clearly indicates no active couple and does not throw server error.

## 8. Memory Acceptance Criteria

### AC-MEM-01 Create memory success

Given USER has active couple  
When USER creates memory with valid title/date/type  
Then memory is created under current couple.

### AC-MEM-02 List memories paginated

Given couple has more memories than page size  
When USER requests memory list  
Then response includes paged metadata and only requested page items.

### AC-MEM-03 Memory access scoped to couple

Given memory belongs to another couple  
When USER requests that memory by id  
Then system returns `MEMORY_NOT_FOUND` or forbidden-safe response.

### AC-MEM-04 Memory image limit

Given file count exceeds configured memory image limit  
When USER creates/updates memory  
Then system returns `MEMORY_FILE_LIMIT_EXCEEDED`.

### AC-MEM-05 Soft delete

Given memory exists  
When USER deletes memory  
Then memory is marked deleted and hidden from default lists.

## 9. Food Roulette Acceptance Criteria

### AC-FOOD-01 Add food item

Given USER has active couple  
When USER adds unique food item name  
Then food item is saved.

### AC-FOOD-02 Duplicate food name

Given same couple already has active food item with same normalized name  
When USER adds duplicate  
Then system returns `FOOD_ITEM_DUPLICATE_NAME`.

### AC-FOOD-03 Spin success

Given couple has at least one active food item  
When USER spins roulette  
Then system returns selected food item and stores spin history.

### AC-FOOD-04 Spin empty

Given couple has no active food item  
When USER spins roulette  
Then system returns `FOOD_ROULETTE_EMPTY`.

## 10. Date Plan Acceptance Criteria

### AC-DATE-01 Create date plan

Given USER has active couple  
When USER creates a valid date plan  
Then date plan is saved as Draft or Planned.

### AC-DATE-02 Add activity

Given date plan exists and couple is active  
When USER adds activity  
Then activity is stored under date plan.

### AC-DATE-03 Complete checklist item

Given checklist item exists  
When USER marks it completed  
Then item completion state is updated.

### AC-DATE-04 Invalid status transition

Given date plan is Archived  
When USER attempts to move it back to Planned  
Then system returns `DATE_PLAN_INVALID_STATUS_TRANSITION`.

### AC-DATE-05 Diary note

Given date plan exists  
When USER adds diary note  
Then note is stored with visibility.

## 11. Piggy Bank Acceptance Criteria

### AC-PIGGY-01 Create goal

Given USER has active couple  
When USER creates goal with positive target amount  
Then goal is saved as Active.

### AC-PIGGY-02 Add contribution

Given Active goal exists  
When USER adds positive contribution  
Then transaction is inserted and current amount increases in same transaction.

### AC-PIGGY-02A Add withdrawal

Given Active goal exists and current amount is sufficient  
When USER adds positive withdrawal  
Then transaction is inserted and current amount decreases in the same transaction.

### AC-PIGGY-02B Add adjustment

Given Active goal exists  
When USER adds adjustment with positive amount and note/reason  
Then transaction is inserted and current amount is adjusted according to adjustment direction.

### AC-PIGGY-03 Reject invalid amount

Given amount is zero or negative  
When USER adds transaction  
Then system returns `PIGGY_AMOUNT_INVALID`.

### AC-PIGGY-04 Prevent negative current amount

Given withdrawal/adjustment would make current amount below zero  
When USER submits transaction  
Then system returns `PIGGY_CURRENT_AMOUNT_NEGATIVE`.

### AC-PIGGY-05 Concurrency conflict

Given two users update same goal with stale RowVersion  
When second update commits  
Then system returns `PIGGY_GOAL_CONCURRENCY_CONFLICT`.

### AC-PIGGY-06 Archived goal blocked

Given goal is Archived  
When USER adds transaction  
Then system returns `PIGGY_GOAL_ARCHIVED`.

## 12. Notification Acceptance Criteria

### AC-NOTI-01 Notification created for invitation

Given invitation is sent  
When operation succeeds  
Then receiver has a database notification.

### AC-NOTI-02 List notifications

Given USER has notifications  
When USER requests notification list  
Then response is paginated and scoped to current user.

### AC-NOTI-03 Mark read

Given unread notification belongs to USER  
When USER marks it read  
Then `ReadAt` is set.

## 13. File Upload Acceptance Criteria

### AC-FILE-01 Upload valid image

Given USER uploads allowed image within size limit  
When upload succeeds  
Then file metadata is saved and file id is returned.

### AC-FILE-02 Reject invalid extension

Given USER uploads `.exe` file  
When upload is validated  
Then system returns `FILE_EXTENSION_NOT_ALLOWED`.

### AC-FILE-03 Reject too large file

Given USER uploads file larger than configured limit  
When upload is validated  
Then system returns `FILE_TOO_LARGE`.

## 14. Admin/Manager Foundation Acceptance Criteria

### AC-OPS-01 Roles seeded

Given database is initialized  
When seed script runs  
Then roles `USER`, `MANAGER`, `ADMIN` exist.

### AC-OPS-02 Permission seed

Given database is initialized  
When seed script runs  
Then base permissions exist and role-permission mapping is created.

### AC-OPS-02A Policy constants exist for all base roles

Given backend foundation is implemented  
When authorization policies are registered  
Then USER, MANAGER, and ADMIN baseline policies exist from constants and are not raw strings in controllers.

### AC-OPS-03 App settings seed

Given database is initialized  
When seed script runs  
Then configurable settings for invitation expiry, file upload, and refresh token lifetime exist.

## 15. Regression Checklist Before Moving To Next Module

- [ ] Build passes.
- [ ] No real secrets committed.
- [ ] New API follows response envelope.
- [ ] New list API has pagination.
- [ ] New endpoint has role/policy.
- [ ] Couple data is scoped to current user's couple.
- [ ] Error codes come from standard list or are added to standard.
- [ ] Business rule changes are reflected in docs.
