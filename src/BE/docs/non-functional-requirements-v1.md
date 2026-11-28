# DatingWeb Non-Functional Requirements V1

> Delivery update 17/11/2026: [approved decisions](implementation/approved-decisions-phase12.md) and the [review checklist](implementation/review-checklist-phase12.md) require SQL Server integration/race tests, atomic audit/notification, authorized private-file reads and isolated test databases. Build success is not business/E2E evidence. [Gemini delivery](../AgentReport/README.md).

Created date: 2026-07-12
Owner: Tom
Status: G09 Reconciled (28/11/2026) — Verified via SQL/concurrency/E2E (2 QA20_21 fails & CORS Expose-Header open)

## 1. Purpose

This document defines quality attributes for DatingWeb. Functional requirements describe what the system does. Non-functional requirements define how safely, reliably, and maintainably it must do it.

## 2. Security Requirements

### NFR-SEC-01 Authentication

- API endpoints are private by default unless explicitly marked anonymous.
- Anonymous endpoints in V1: register, login, refresh token, health check.
- Access token should be short-lived.
- Access token must be a real signed JWT.
- JWT issuer, audience, signing key, expiry, and clock skew must be configurable.
- Refresh token must be rotated on every refresh.
- Reuse of revoked refresh token must revoke the token family/session.

### NFR-SEC-02 Password Storage

- Store password hash only.
- Never store raw password.
- Use a proven password hashing algorithm from .NET identity/security libraries or equivalent.
- Password policy should be configurable.

### NFR-SEC-03 Authorization

- Use role/permission constants and policies.
- Do not hardcode role strings in controllers/services.
- Authorization must be implemented in V1, not postponed.
- USER, MANAGER, and ADMIN baseline policies must exist even if Manager/Admin workflows are deferred.
- USER can only access own account and active/history couple data where they are a member.
- MANAGER and ADMIN access must be explicitly policy-protected.

### NFR-SEC-04 Sensitive Data

Never log or store in audit before/after JSON:

- Raw password.
- Raw refresh/access token.
- OTP/verification secret.
- Payment/provider credential.
- Full file binary/base64.

### NFR-SEC-05 Rate Limiting

Rate limit candidates:

- Register.
- Login.
- Refresh token.
- Aura ID lookup.
- Send invitation.
- File upload.

Initial recommended defaults:

- Login: 5 failed attempts per 15 minutes per email/IP combination.
- Aura lookup: 30 requests per minute per user.
- Invitation send: 10 requests per hour per user.
- Upload: 20 files per hour per user.

Values must be configurable.

## 3. Privacy Requirements

### NFR-PRI-01 Couple Privacy

Couple data is private to active or historical members of that couple.

Protected couple data includes:

- Memories.
- Date plans.
- Food items.
- Piggy bank goals.
- Diary notes.
- Notifications related to the couple.

### NFR-PRI-02 Data Visibility After Disconnect

After disconnect:

- Former members can read history.
- Former members cannot create new shared records under the disconnected couple.
- Admin access should be audit-logged.

### NFR-PRI-03 Aura ID Privacy

Aura ID lookup should return minimal public profile information:

- User display name.
- Avatar URL if public enough for invite confirmation.
- Aura ID.

It must not return:

- Email.
- Phone.
- User internal ID unless needed by API and authorized.
- Relationship/couple history.

## 4. Performance Requirements

### NFR-PERF-01 API Latency

Target for normal MVP endpoints on local/dev-grade data:

- P95 under 500 ms for simple reads.
- P95 under 1000 ms for writes with transaction.
- File upload depends on size and storage provider.

### NFR-PERF-02 Pagination

All list endpoints must use pagination.

Default:

- `pageNumber = 1`
- `pageSize = 20`
- max page size = 100 unless endpoint-specific config overrides.

### NFR-PERF-03 Query Safety

- No unbounded list query.
- Sort fields must be whitelisted.
- Search/filter columns must be indexed where expected to grow.

## 5. Availability And Reliability

### NFR-REL-01 Transactional Integrity

Transactions are required for:

- Accept invitation.
- Disconnect couple.
- Add piggy bank transaction.
- Revoke/rotate refresh token.
- Delete user or lock user with token revoke.

### NFR-REL-02 Concurrency

Concurrency protection is required for:

- Invitation acceptance.
- Active couple membership.
- Piggy bank current amount.
- Refresh token reuse detection.

Use:

- Database transaction.
- RowVersion where relevant.
- Unique filtered indexes where possible.

### NFR-REL-03 Idempotency

Recommended idempotent behavior:

- Accepting an already accepted invitation returns accepted state or conflict with stable error.
- Mark notification read can be called multiple times safely.
- Logout with already revoked token returns success or safe auth error.

## 6. Configuration Requirements

### NFR-CONF-01 No Hardcode

Do not hardcode:

- Role code.
- Permission code.
- Status string.
- Token lifetime.
- Invitation expiry.
- File size limit.
- Allowed file extensions.
- Provider name.
- User-facing reusable message.

### NFR-CONF-02 Config Sources

Allowed config sources:

- `appsettings.json` for safe defaults.
- `appsettings.Development.json` for non-secret dev defaults.
- `appsettings.Local.json` for local machine values; ignored by git.
- Environment variables.
- User secrets.
- AppSettings table for runtime editable business values.

## 7. Logging And Audit

### NFR-LOG-01 Application Logging

Log:

- Request path and method.
- Correlation id.
- User id if authenticated.
- Error code.
- Exception details for server logs only.

Do not log:

- Password.
- Raw token.
- File binary.
- Sensitive provider credentials.

### NFR-AUD-01 Audit Log

Audit required for:

- User lock/unlock/delete.
- Role/permission changes.
- App setting changes.
- Couple disconnect.
- Admin/Manager inspection of sensitive data.
- Report/support status changes.

Audit should store:

- Actor user id.
- Action.
- Entity name.
- Entity id.
- Before/after changed fields.
- Timestamp UTC.
- Request path/method.
- IP and user agent when available.

## 8. File Upload Requirements

### NFR-FILE-01 Allowed Types

V1 allowed:

- jpg
- jpeg
- png
- webp

Future:

- mp4
- mov

### NFR-FILE-02 Size Limits

Default limits:

- Avatar: 3 MB.
- Memory image: 10 MB per file.
- Date plan cover: 10 MB.
- Support attachment: 10 MB per file.

### NFR-FILE-03 Storage

V1 can use local storage abstraction, but API/application code must depend on an interface.

Required metadata:

- Original file name.
- Stored file name.
- Content type.
- Size.
- Extension.
- Owner user id.
- Linked entity type/id where applicable.
- Created at.
- Deleted at for soft delete.

## 9. Backup And Data Retention

V1 decision:

- No automated production backup implementation yet.
- Database schema must allow soft delete for user-generated shared content.
- Audit logs should not be edited by normal user flows.

Recommended future policy:

- Daily database backup.
- File storage backup.
- Retention policy for deleted files.
- Export data for user/couple.

## 10. Compatibility

### NFR-COMP-01 Backend

- .NET 8.
- SQL Server.
- Clean Architecture structure.

### NFR-COMP-02 Frontend

- React/Vite frontend consumes JSON APIs.
- CORS must be configurable by environment.

## 11. Accessibility And UX Requirements

Frontend-specific but relevant to API:

- Error response must be readable enough for accessible UI.
- Form validation should return field-specific errors.
- Lists should support pagination to avoid slow UI.

## 12. Observability

Minimum V1:

- Health check endpoint.
- Structured logs in development.
- Correlation id middleware later.

Future:

- Metrics.
- Tracing.
- Error monitoring provider.

## 13. Maintainability

### NFR-MAINT-01 Layering

- Domain does not depend on Infrastructure.
- Application does not depend on Infrastructure implementation.
- Api depends on Application, Contracts, Infrastructure for composition.
- Contracts contain DTOs only.

### NFR-MAINT-02 Documentation

Docs live under `src/BE/docs`.

Core docs:

- MVP scope.
- Use cases.
- API contract.
- Acceptance criteria.
- Error code standard.
- NFR.
- Traceability matrix.
- Business rules.
- Database script.

## 14. NFR Acceptance Checklist

- [ ] No real secret committed.
- [ ] Local config ignored by git.
- [ ] API list endpoints paginated.
- [ ] Auth uses refresh token rotation.
- [ ] Couple access is member-scoped.
- [ ] Disconnected couple data is read-only.
- [ ] File upload validates extension, MIME, and size.
- [ ] Important state changes are audit-ready.
- [ ] Build passes before push.
