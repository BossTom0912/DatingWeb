# DatingWeb Role And Permission Baseline V1

> Delivery update 06/12/2026: **Phase 3 đã triển khai và kiểm chứng đầy đủ cho cả 3 vai trò `USER`, `MANAGER`, `ADMIN`** (cùng vai trò tùy biến do Admin tạo qua RBAC Matrix). Bảng bên dưới đã cập nhật trạng thái triển khai thực tế của toàn bộ 19 quyền hệ thống.
>
> Delivery update 17/11/2026: apply [approved data-access decisions](implementation/approved-decisions-phase12.md). Permissions do not replace couple membership, visibility or parent-child authorization; staff do not receive unrestricted private-content access. Full Report/Support operations remain Phase 3. [Gemini delivery](../AgentReport/README.md).

Created date: 2026-07-12
Last updated: 2026-12-06
Owner: Tom
Status: Implemented (Phase 1–3 Verified)

## 1. Purpose

This document defines the base roles and permissions that must exist from the beginning. The purpose is to avoid forgetting MANAGER and ADMIN while still keeping MVP implementation focused on USER flows.

## 2. Role Decision

System role codes:

- `USER`
- `MANAGER`
- `ADMIN`

Do not create or use a `CUSTOMER` role.

## 3. Implementation Principle

Even when Manager/Admin UI is deferred, the backend base must include:

- Role constants.
- Permission/policy constants.
- Role seed.
- Permission seed.
- Role-permission seed.
- Authorization policy registration.
- Protected endpoint pattern.
- Audit-ready design for admin/manager actions.

This avoids rewriting auth later.

## 4. USER Role

Purpose:

Normal app user who uses the private couple app.

Base permissions:

| Permission code | Description | MVP |
|---|---|---|
| `CanUseUserApp` | Access normal couple app features. | Yes |
| `CanManageOwnProfile` | View/update own profile. | Yes |
| `CanManageOwnCouple` | Send invitation, accept invitation, disconnect own couple. | Yes |
| `CanManageOwnMemories` | CRUD own couple memories. | Yes |
| `CanManageOwnFoodItems` | CRUD own couple food items and spin roulette. | Yes |
| `CanManageOwnDatePlans` | CRUD own couple date plans. | Yes |
| `CanManageOwnPiggyBank` | CRUD own couple piggy goals and transactions. | Yes |
| `CanReadOwnNotifications` | Read and mark own notifications. | Implemented (Phase 2) |
| `CanCreateSupportTicket` | Create own support ticket & reply/close. | Implemented (Phase 3) |
| `CanCreateReport` | Create content/user report (BOLA 404 enforced). | Implemented (Phase 3) |

Data boundary:

- USER can access only their own account and couple data where they are an active or historical member.
- USER cannot access another couple's private data.
- USER cannot write to disconnected couple shared data.

## 5. MANAGER Role

Purpose:

Operational role for moderation, support, content templates, and operational dashboard.

Base permissions:

| Permission code | Description | MVP |
|---|---|---|
| `CanUseUserApp` | Manager can also use normal app features if they have personal account data. | Implemented |
| `CanManageReports` | Review, assign, note, and resolve user reports. | Implemented (Phase 3) |
| `CanManageSupportTickets` | Handle, assign, reply, and update support tickets. | Implemented (Phase 3) |
| `CanManageContentTemplates` | Manage food categories & milestone templates. | Implemented (Phase 3) |
| `CanViewManagerDashboard` | View operational KPI dashboard & urgent queues. | Implemented (Phase 3) |
| `CanModerateUserContent` | Hide/restore reported memories & diary notes. | Implemented (Phase 3) |

Data boundary:

- MANAGER can access operational queues assigned or visible by policy.
- MANAGER actions that touch user/couple data must be audit-logged.
- MANAGER must not receive unrestricted ADMIN settings/role access.

V1 implementation decision:

- Seed MANAGER role and permissions now.
- Add policy constants now.
- Full Manager APIs/UI can be deferred.

## 6. ADMIN Role

Purpose:

System owner role for user administration, roles, settings, and audit.

Base permissions:

| Permission code | Description | MVP |
|---|---|---|
| `CanManageUsers` | List/inspect users, lock, unlock, soft-delete (auto-disconnect couple), force logout, force regenerate Aura ID, admin overview & disconnection queue. | Implemented (Phase 3) |
| `CanManageRoles` | Manage custom roles, user role assignments, and RBAC permission matrix (system roles & core ADMIN perms protected). | Implemented (Phase 3) |
| `CanManageSystemSettings` | View/update runtime AppSettings (cache invalidation + IsSensitive masking). | Implemented (Phase 3) |
| `CanViewAuditLogs` | Query audit logs and export CSV/JSON (formula-injection safe). | Implemented (Phase 3) |
| `CanManageReports` | Admin can review all reports if needed. | Implemented (Phase 3) |
| `CanManageSupportTickets` | Admin can review support tickets if needed. | Implemented (Phase 3) |
| `CanViewManagerDashboard` | Admin can view manager dashboard. | Implemented (Phase 3) |

Data boundary:

- ADMIN can perform system-level operations.
- ADMIN actions must be audit-logged.
- ADMIN should not be allowed to lock/delete their own account through normal admin API.
- System roles should be protected from deletion.

V1 implementation decision:

- Seed ADMIN role and permissions now.
- Add policy constants now.
- Full Admin APIs/UI can be deferred.

## 7. Policy Naming

Policy names should match permission codes where practical.

Examples:

- `CanUseUserApp`
- `CanManageOwnProfile`
- `CanManageOwnCouple`
- `CanManageReports`
- `CanManageSupportTickets`
- `CanManageUsers`
- `CanManageRoles`
- `CanManageSystemSettings`
- `CanViewAuditLogs`

## 8. JWT Claims Baseline

Access token should include:

- `sub`: user id.
- `email`: email when safe and needed.
- `name`: display/user name.
- `role`: one or more role codes.
- `permission`: optional permission codes if using permission claims.
- `security_stamp` or equivalent version claim for force logout strategy.

Do not include:

- Password hash.
- Refresh token.
- Secrets.
- Large profile/couple data.

## 9. Authorization Rules

- Controllers must use `[Authorize]` by default for private APIs.
- Anonymous endpoints must be explicitly marked.
- User-owned/couple-owned data must still be checked inside service/application layer; role alone is not enough.
- Manager/Admin policy checks do not replace data-scope checks.

## 10. Seed Baseline

Database V1 should seed:

Roles:

- `USER`
- `MANAGER`
- `ADMIN`

Permissions:

- USER permissions listed above.
- MANAGER permissions listed above.
- ADMIN permissions listed above.

Role-permission mapping:

- USER gets user app permissions.
- MANAGER gets user app permission plus manager operations.
- ADMIN gets all system/admin permissions.

## 11. Review Checklist

- [ ] Role codes are approved.
- [ ] Permission list is approved.
- [ ] Policy constants exist in code.
- [ ] Database seed matches this document.
- [ ] API contract uses role/policy decisions.
- [ ] Manager/Admin full workflow is clearly deferred, not forgotten.
