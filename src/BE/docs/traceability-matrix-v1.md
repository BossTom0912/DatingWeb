# DatingWeb Traceability Matrix V1

Created date: 2026-07-12
Owner: Tom
Status: Draft for review

## 1. Purpose

This matrix maps product requirements to use cases, APIs, database tables, business rules, and acceptance criteria.

Use it to answer:

- Why does this table exist?
- Which API implements this requirement?
- Which test proves this rule?
- What breaks if this requirement changes?

## 2. Traceability Status Legend

| Status | Meaning |
|---|---|
| Draft | Defined but not approved. |
| Approved | Ready for implementation. |
| Implemented | Code exists. |
| Tested | Acceptance criteria verified. |
| Deferred | Not in MVP. |

## 3. MVP Requirement Matrix

| Req ID | Requirement | Use case | API group | Main tables | Acceptance criteria | Status |
|---|---|---|---|---|---|---|
| REQ-AUTH-01 | User can register account. | UC-01 | Auth | Users, UserProfiles, UserRoles, NotificationSettings | AC-AUTH-01, AC-AUTH-02 | Draft |
| REQ-AUTH-02 | User can login. | UC-02 | Auth | Users, RefreshTokens | AC-AUTH-03, AC-AUTH-04, AC-AUTH-05 | Draft |
| REQ-AUTH-03 | Refresh token rotates. | UC-03 | Auth | RefreshTokens | AC-AUTH-06, AC-AUTH-07 | Draft |
| REQ-AUTH-04 | User can logout current/all sessions. | UC-04 | Auth | RefreshTokens | AC-AUTH-08, AC-AUTH-09 | Draft |
| REQ-PROFILE-01 | User can view/update profile. | UC-05 | Profile | UserProfiles, Files | AC-PROFILE-01 | Draft |
| REQ-PROFILE-02 | User has unique Aura ID. | UC-01, UC-06 | Profile | UserProfiles, CoupleInvitations | AC-PROFILE-01, AC-PROFILE-04, AC-PROFILE-05 | Draft |
| REQ-INV-01 | User can invite partner by Aura ID. | UC-07 | Couple Invitation | CoupleInvitations, Notifications | AC-INV-01, AC-INV-02, AC-INV-03, AC-INV-04 | Draft |
| REQ-INV-02 | Receiver can accept invitation. | UC-08 | Couple Invitation | CoupleInvitations, Couples, CoupleMembers, CoupleSettings | AC-INV-05, AC-INV-06, AC-INV-07, AC-INV-08 | Draft |
| REQ-INV-03 | Receiver can reject invitation. | UC-08 | Couple Invitation | CoupleInvitations | AC-INV-09 | Draft |
| REQ-INV-04 | Sender can cancel invitation. | UC-08 | Couple Invitation | CoupleInvitations | AC-INV-10 | Draft |
| REQ-COUPLE-01 | User can request cancellation of an active couple; partner consent is required to disconnect, with Admin review after rejection. | UC-09 | Couple | Couples, CoupleMembers, CoupleDisconnectionRequests, AuditLogs, Notifications | AC-COUPLE-01, AC-COUPLE-02, AC-COUPLE-03, AC-COUPLE-04, AC-COUPLE-05, AC-COUPLE-06 | Draft |
| REQ-COUPLE-02 | User can create new couple after disconnect. | UC-09 | Couple Invitation | Couples, CoupleMembers | AC-COUPLE-07, AC-COUPLE-08 | Draft |
| REQ-DASH-01 | User can view couple dashboard. | UC-10 | Dashboard | Couples, CoupleMembers, Memories, DatePlans, FoodItems, PiggyBankGoals | AC-DASH-01, AC-DASH-02 | Draft |
| REQ-MEM-01 | User can create/update/delete/list memories. | UC-11 | Memory | Memories, MemoryFiles, Files | AC-MEM-01, AC-MEM-02, AC-MEM-03, AC-MEM-05 | Draft |
| REQ-MEM-02 | Memory can use images within limit. | UC-11 | Memory/File | Files, MemoryFiles, AppSettings | AC-MEM-04, AC-FILE-01, AC-FILE-02, AC-FILE-03 | Draft |
| REQ-FOOD-01 | User can manage food items. | UC-12 | Food | FoodItems | AC-FOOD-01, AC-FOOD-02 | Draft |
| REQ-FOOD-02 | User can spin food roulette. | UC-12 | Food | FoodItems, FoodRouletteSpins | AC-FOOD-03, AC-FOOD-04 | Draft |
| REQ-DATE-01 | User can manage date plans. | UC-13 | Date Plan | DatePlans | AC-DATE-01, AC-DATE-04 | Draft |
| REQ-DATE-02 | User can manage activities/checklist/diary. | UC-13 | Date Plan | DatePlanActivities, DatePlanChecklistItems, DatePlanDiaryNotes | AC-DATE-02, AC-DATE-03, AC-DATE-05 | Draft |
| REQ-PIGGY-01 | User can create and update saving goal. | UC-14 | Piggy Bank | PiggyBankGoals | AC-PIGGY-01, AC-PIGGY-06 | Draft |
| REQ-PIGGY-02 | User can add contribution, withdrawal, and adjustment transactions safely. | UC-14 | Piggy Bank | PiggyBankGoals, PiggyBankTransactions | AC-PIGGY-02, AC-PIGGY-02A, AC-PIGGY-02B, AC-PIGGY-03, AC-PIGGY-04, AC-PIGGY-05 | Draft |
| REQ-NOTI-01 | System stores database notifications. | UC-15 | Notification | Notifications, NotificationSettings | AC-NOTI-01, AC-NOTI-02, AC-NOTI-03 | Draft |
| REQ-OPS-01 | System has base roles/permissions/settings. | UC-17, UC-18 | Manager/Admin | Roles, Permissions, RolePermissions, AppSettings | AC-OPS-01, AC-OPS-02, AC-OPS-03 | Draft |
| REQ-OPS-02 | System has role/policy baseline for USER, MANAGER, and ADMIN from the beginning. | UC-17, UC-18 | Auth/Authorization | Roles, Permissions, RolePermissions | AC-OPS-01, AC-OPS-02, AC-OPS-02A | Draft |

## 4. Business Rule Matrix

| BR ID | Business rule | Source doc | Related requirements | Acceptance criteria |
|---|---|---|---|
| BR-ROLE-01 | Use `USER`, not `CUSTOMER`. | backend-business-rules-v1.md | REQ-AUTH-01, REQ-OPS-01 | AC-OPS-01 |
| BR-AURA-01 | Aura ID must be unique and non-predictable. | backend-business-rules-v1.md | REQ-PROFILE-02 | AC-PROFILE-01, AC-PROFILE-04 |
| BR-AURA-02 | Aura ID regeneration blocked by pending invitation. | backend-business-rules-v1.md | REQ-PROFILE-02 | AC-PROFILE-05 |
| BR-INV-01 | No duplicate pending invitation from same sender to same Aura ID. | backend-business-rules-v1.md | REQ-INV-01 | AC-INV-03 |
| BR-INV-02 | Reverse pending invitation must not create duplicate connection flow. | backend-business-rules-v1.md | REQ-INV-01 | AC-INV-04 |
| BR-INV-03 | Invitation acceptance must be transactional and race-safe. | backend-business-rules-v1.md | REQ-INV-02 | AC-INV-05, AC-INV-08 |
| BR-COUPLE-01 | One user can have only one active couple. | backend-business-rules-v1.md | REQ-INV-02, REQ-COUPLE-02 | AC-INV-07, AC-COUPLE-07 |
| BR-COUPLE-02 | Disconnected couple data becomes read-only. | backend-business-rules-v1.md | REQ-COUPLE-01, REQ-MEM-01, REQ-DATE-01, REQ-PIGGY-01 | AC-COUPLE-06 |
| BR-COUPLE-03 | Reconnecting same two users creates new couple row. | backend-business-rules-v1.md | REQ-COUPLE-02 | AC-COUPLE-08 |
| BR-FILE-01 | Upload validates extension, MIME, and size. | backend-business-rules-v1.md | REQ-MEM-02 | AC-FILE-01, AC-FILE-02, AC-FILE-03 |
| BR-LIST-01 | List APIs use pagination, sorting whitelist, filters. | backend-business-rules-v1.md | REQ-MEM-01, REQ-DATE-01, REQ-PIGGY-01, REQ-NOTI-01 | AC-MEM-02 |
| BR-NOTI-01 | V1 notification delivery is database-only. | backend-business-rules-v1.md | REQ-NOTI-01 | AC-NOTI-01, AC-NOTI-02 |
| BR-AUTH-01 | Refresh token rotation is mandatory. | backend-business-rules-v1.md | REQ-AUTH-03 | AC-AUTH-06, AC-AUTH-07 |
| BR-AUDIT-01 | Audit before/after changed fields, never secrets. | backend-business-rules-v1.md | REQ-OPS-01 | AC-OPS-03 |
| BR-PIGGY-01 | Piggy transaction and current amount update happen in one transaction. | backend-business-rules-v1.md | REQ-PIGGY-02 | AC-PIGGY-02, AC-PIGGY-02A, AC-PIGGY-02B, AC-PIGGY-05 |
| BR-ROLE-02 | USER, MANAGER, and ADMIN policy baseline exists in V1 foundation. | role-permission-baseline-v1.md | REQ-OPS-02 | AC-OPS-02A |

## 5. API To Requirement Matrix

| API | Requirement | Use case | MVP |
|---|---|---|---|
| `POST /api/auth/register` | REQ-AUTH-01 | UC-01 | Yes |
| `POST /api/auth/login` | REQ-AUTH-02 | UC-02 | Yes |
| `POST /api/auth/refresh` | REQ-AUTH-03 | UC-03 | Yes |
| `POST /api/auth/logout` | REQ-AUTH-04 | UC-04 | Yes |
| `POST /api/auth/logout-all` | REQ-AUTH-04 | UC-04 | Yes |
| `GET /api/me` | REQ-PROFILE-01 | UC-05 | Yes |
| `PUT /api/me/profile` | REQ-PROFILE-01 | UC-05 | Yes |
| `POST /api/me/aura-id/regenerate` | REQ-PROFILE-02 | UC-06 | Yes |
| `GET /api/users/by-aura/{auraId}` | REQ-PROFILE-02 | UC-07 | Yes |
| `POST /api/couple-invitations` | REQ-INV-01 | UC-07 | Yes |
| `GET /api/couple-invitations` | REQ-INV-01 | UC-07, UC-08 | Yes |
| `POST /api/couple-invitations/{id}/accept` | REQ-INV-02 | UC-08 | Yes |
| `POST /api/couple-invitations/{id}/reject` | REQ-INV-03 | UC-08 | Yes |
| `POST /api/couple-invitations/{id}/cancel` | REQ-INV-04 | UC-08 | Yes |
| `GET /api/couples/current` | REQ-COUPLE-01 | UC-09, UC-10 | Yes |
| `GET /api/couples/current/disconnection-request` | REQ-COUPLE-01 | UC-09 | Yes |
| `POST /api/couples/current/disconnection-requests` | REQ-COUPLE-01 | UC-09 | Yes |
| `POST /api/couples/current/disconnection-requests/{requestId}/respond` | REQ-COUPLE-01 | UC-09 | Yes |
| `POST /api/couples/current/disconnection-requests/{requestId}/escalate` | REQ-COUPLE-01 | UC-09 | Yes |
| `GET /api/admin/couple-disconnection-requests/pending` | REQ-COUPLE-01 | UC-09 | Yes |
| `POST /api/admin/couple-disconnection-requests/{requestId}/decision` | REQ-COUPLE-01 | UC-09 | Yes |
| `GET /api/couples/history` | REQ-COUPLE-02 | UC-09 | Yes |
| `GET /api/dashboard` | REQ-DASH-01 | UC-10 | Yes |
| `GET /api/memories` | REQ-MEM-01 | UC-11 | Yes |
| `POST /api/memories` | REQ-MEM-01 | UC-11 | Yes |
| `GET /api/memories/{id}` | REQ-MEM-01 | UC-11 | Yes |
| `PUT /api/memories/{id}` | REQ-MEM-01 | UC-11 | Yes |
| `DELETE /api/memories/{id}` | REQ-MEM-01 | UC-11 | Yes |
| `POST /api/files` | REQ-MEM-02 | UC-11 | Yes |
| `GET /api/food-items` | REQ-FOOD-01 | UC-12 | Yes |
| `POST /api/food-items` | REQ-FOOD-01 | UC-12 | Yes |
| `POST /api/food-roulette/spins` | REQ-FOOD-02 | UC-12 | Yes |
| `GET /api/date-plans` | REQ-DATE-01 | UC-13 | Yes |
| `POST /api/date-plans` | REQ-DATE-01 | UC-13 | Yes |
| `POST /api/date-plans/{id}/activities` | REQ-DATE-02 | UC-13 | Yes |
| `POST /api/date-plans/{id}/checklist-items` | REQ-DATE-02 | UC-13 | Yes |
| `GET /api/piggy-bank/goals` | REQ-PIGGY-01 | UC-14 | Yes |
| `POST /api/piggy-bank/goals` | REQ-PIGGY-01 | UC-14 | Yes |
| `POST /api/piggy-bank/goals/{id}/transactions` | REQ-PIGGY-02 | UC-14 | Yes |
| `GET /api/notifications` | REQ-NOTI-01 | UC-15 | Minimal |
| `POST /api/notifications/{id}/read` | REQ-NOTI-01 | UC-15 | Minimal |

## 6. Requirement To Database Matrix

| Requirement | Tables |
|---|---|
| REQ-AUTH-01 | Users, UserProfiles, Roles, UserRoles, NotificationSettings |
| REQ-AUTH-02 | Users, RefreshTokens |
| REQ-AUTH-03 | RefreshTokens |
| REQ-PROFILE-02 | UserProfiles, CoupleInvitations |
| REQ-INV-01 | CoupleInvitations, UserProfiles, CoupleMembers, Notifications |
| REQ-INV-02 | CoupleInvitations, Couples, CoupleMembers, CoupleSettings, Notifications |
| REQ-COUPLE-01 | Couples, CoupleMembers, CoupleDisconnectionRequests, Notifications, AuditLogs |
| REQ-DASH-01 | Couples, CoupleMembers, Memories, DatePlans, FoodItems, PiggyBankGoals |
| REQ-MEM-01 | Memories, MemoryFiles, Files |
| REQ-FOOD-01 | FoodItems |
| REQ-FOOD-02 | FoodRouletteSpins |
| REQ-DATE-01 | DatePlans |
| REQ-DATE-02 | DatePlanActivities, DatePlanChecklistItems, DatePlanDiaryNotes |
| REQ-PIGGY-01 | PiggyBankGoals |
| REQ-PIGGY-02 | PiggyBankGoals, PiggyBankTransactions |
| REQ-NOTI-01 | Notifications, NotificationSettings |
| REQ-OPS-01 | Roles, Permissions, RolePermissions, AppSettings, AuditLogs |
| REQ-OPS-02 | Roles, Permissions, RolePermissions |

## 7. Documentation Change Rule

When a requirement changes:

1. Update this matrix.
2. Update related use case.
3. Update API contract.
4. Update acceptance criteria.
5. Update DB/schema/domain if impacted.
6. Update error codes if a new failure case exists.

## 8. Review Checklist

- [ ] Every MVP requirement maps to at least one use case.
- [ ] Every MVP requirement maps to at least one API or deliberate non-API behavior.
- [ ] Every MVP requirement maps to database tables.
- [ ] Every MVP requirement has acceptance criteria.
- [ ] Deferred features are clearly marked.
