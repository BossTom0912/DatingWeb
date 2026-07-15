# DatingWeb Error Code Standard V1

Created date: 2026-07-12
Owner: Tom
Status: Draft for review

## 1. Purpose

This document standardizes API errors so the frontend can handle failures consistently and the backend does not hardcode random response messages.

Every reusable error must have:

- Stable error code.
- HTTP status.
- User-safe message.
- Developer/debug detail when appropriate.
- Optional field-level validation errors.

## 2. Response Shape

### Success response

```json
{
  "success": true,
  "message": "OK",
  "data": {},
  "errors": []
}
```

### Error response

```json
{
  "success": false,
  "message": "Request failed",
  "data": null,
  "errors": [
    {
      "code": "INVITATION_ALREADY_PENDING",
      "message": "A pending invitation already exists.",
      "field": null,
      "details": null
    }
  ]
}
```

### Validation error response

```json
{
  "success": false,
  "message": "Validation failed",
  "data": null,
  "errors": [
    {
      "code": "VALIDATION_REQUIRED",
      "message": "Email is required.",
      "field": "email",
      "details": null
    }
  ]
}
```

## 3. Naming Rules

Error codes use uppercase snake case.

Format:

```text
DOMAIN_REASON
```

Examples:

- `AUTH_INVALID_CREDENTIALS`
- `PROFILE_AURA_ID_ALREADY_EXISTS`
- `INVITATION_ALREADY_PENDING`
- `COUPLE_ALREADY_ACTIVE`
- `PIGGY_GOAL_CONCURRENCY_CONFLICT`

Do not expose internal exception names, SQL errors, stack traces, provider secrets, or raw validation library messages.

## 4. HTTP Status Mapping

| HTTP status | Use for |
|---:|---|
| 400 | Invalid request body, invalid command, business input error. |
| 401 | Missing/invalid/expired authentication. |
| 403 | Authenticated but not allowed. |
| 404 | Resource not found or not visible to current user. |
| 409 | Duplicate, invalid state transition, concurrency conflict. |
| 422 | Valid JSON but field-level validation failed. |
| 429 | Rate limit exceeded. |
| 500 | Unexpected server error. |

Preferred rule:

- Use `422` for validation problems.
- Use `409` for business state conflicts.
- Use `404` instead of `403` when revealing existence would leak private couple data.

## 5. Common Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `COMMON_UNEXPECTED_ERROR` | 500 | Unhandled server error. |
| `COMMON_INVALID_REQUEST` | 400 | Request shape is invalid. |
| `COMMON_NOT_FOUND` | 404 | Generic resource not found. |
| `COMMON_FORBIDDEN` | 403 | User has no permission. |
| `COMMON_CONFLICT` | 409 | Generic state conflict. |
| `COMMON_RATE_LIMITED` | 429 | Too many requests. |
| `VALIDATION_REQUIRED` | 422 | Required field missing. |
| `VALIDATION_INVALID_FORMAT` | 422 | Invalid format. |
| `VALIDATION_MAX_LENGTH` | 422 | Text exceeds max length. |
| `VALIDATION_MIN_LENGTH` | 422 | Text below min length. |
| `VALIDATION_OUT_OF_RANGE` | 422 | Numeric/date value out of range. |

## 6. Auth Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `AUTH_INVALID_CREDENTIALS` | 401 | Email/username or password is incorrect. |
| `AUTH_USER_LOCKED` | 403 | User is locked. |
| `AUTH_USER_DELETED` | 403 | User is deleted. |
| `AUTH_ACCESS_TOKEN_MISSING` | 401 | Access token is missing. |
| `AUTH_ACCESS_TOKEN_INVALID` | 401 | Access token is invalid. |
| `AUTH_ACCESS_TOKEN_EXPIRED` | 401 | Access token expired. |
| `AUTH_REFRESH_TOKEN_INVALID` | 401 | Refresh token is invalid. |
| `AUTH_REFRESH_TOKEN_EXPIRED` | 401 | Refresh token expired. |
| `AUTH_REFRESH_TOKEN_REUSED` | 409 | Revoked refresh token was reused. |
| `AUTH_REFRESH_TOKEN_REVOKED` | 401 | Refresh token was revoked. |
| `AUTH_ROLE_REQUIRED` | 403 | Required role missing. |
| `AUTH_PERMISSION_REQUIRED` | 403 | Required permission missing. |

## 7. User And Profile Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `USER_EMAIL_ALREADY_EXISTS` | 409 | Email is already used. |
| `USER_USERNAME_ALREADY_EXISTS` | 409 | Username is already used. |
| `USER_NOT_FOUND` | 404 | User not found. |
| `USER_INVALID_STATUS` | 409 | User cannot perform action in current status. |
| `PROFILE_NOT_FOUND` | 404 | Profile not found. |
| `PROFILE_AURA_ID_NOT_FOUND` | 404 | Aura ID does not match an active profile. |
| `PROFILE_AURA_ID_ALREADY_EXISTS` | 409 | Generated or requested Aura ID already exists. |
| `PROFILE_AURA_ID_REGENERATE_BLOCKED` | 409 | Aura ID cannot be regenerated due to pending invitation or active rule. |
| `PROFILE_AVATAR_INVALID_FILE` | 422 | Avatar file is invalid. |

## 8. Couple And Invitation Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `COUPLE_NOT_FOUND` | 404 | Couple not found or not visible. |
| `COUPLE_ALREADY_ACTIVE` | 409 | User already has an active couple. |
| `COUPLE_NOT_ACTIVE` | 409 | Couple is not active. |
| `COUPLE_DISCONNECTED_READONLY` | 409 | Cannot write to disconnected couple data. |
| `COUPLE_MEMBER_NOT_FOUND` | 404 | Current user is not a member. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_FOUND` | 404 | No visible current couple cancellation request exists. |
| `COUPLE_DISCONNECTION_REQUEST_ALREADY_PENDING` | 409 | An open cancellation request already exists for this couple. |
| `COUPLE_DISCONNECTION_REQUEST_RESPONDER_ONLY` | 403 | Only the other active member can respond to this request. |
| `COUPLE_DISCONNECTION_REQUEST_REQUESTER_ONLY` | 403 | Only the request creator can escalate it to Admin review. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_PENDING` | 409 | This cancellation request can no longer be responded to. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_ESCALATABLE` | 409 | Only a partner-rejected or overdue pending request can be escalated. |
| `COUPLE_DISCONNECTION_REQUEST_NOT_UNDER_ADMIN_REVIEW` | 409 | The request is not awaiting an Admin decision. |
| `COUPLE_CANNOT_INVITE_SELF` | 422 | User cannot invite their own Aura ID. |
| `INVITATION_NOT_FOUND` | 404 | Invitation not found or not visible. |
| `INVITATION_ALREADY_PENDING` | 409 | Pending invitation already exists. |
| `INVITATION_REVERSE_PENDING_EXISTS` | 409 | Reverse pending invitation exists. |
| `INVITATION_EXPIRED` | 409 | Invitation expired. |
| `INVITATION_NOT_PENDING` | 409 | Invitation cannot be accepted/rejected/cancelled. |
| `INVITATION_RECEIVER_ONLY` | 403 | Only receiver can accept/reject. |
| `INVITATION_SENDER_ONLY` | 403 | Only sender can cancel. |
| `INVITATION_ACCEPT_CONCURRENCY_CONFLICT` | 409 | Invitation was changed by another request. |

## 9. Memory Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `MEMORY_NOT_FOUND` | 404 | Memory not found or not visible. |
| `MEMORY_INVALID_STATUS` | 409 | Memory cannot be changed in current status. |
| `MEMORY_FILE_LIMIT_EXCEEDED` | 422 | Too many files for one memory. |
| `MEMORY_LOCATION_INVALID` | 422 | Latitude/longitude invalid. |
| `MEMORY_COUPLE_READONLY` | 409 | Couple is disconnected, memory is read-only. |

## 10. Food Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `FOOD_ITEM_NOT_FOUND` | 404 | Food item not found. |
| `FOOD_ITEM_DUPLICATE_NAME` | 409 | Food item name already exists for this couple. |
| `FOOD_ROULETTE_EMPTY` | 409 | No active food item available to spin. |
| `FOOD_COUPLE_READONLY` | 409 | Couple is disconnected, food data is read-only. |

## 11. Date Plan Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `DATE_PLAN_NOT_FOUND` | 404 | Date plan not found. |
| `DATE_PLAN_INVALID_STATUS_TRANSITION` | 409 | Status transition is not allowed. |
| `DATE_PLAN_ACTIVITY_NOT_FOUND` | 404 | Activity not found. |
| `DATE_PLAN_CHECKLIST_ITEM_NOT_FOUND` | 404 | Checklist item not found. |
| `DATE_PLAN_COUPLE_READONLY` | 409 | Couple is disconnected, date plan is read-only. |

## 12. Piggy Bank Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `PIGGY_GOAL_NOT_FOUND` | 404 | Goal not found. |
| `PIGGY_GOAL_ARCHIVED` | 409 | Archived goal cannot be changed. |
| `PIGGY_GOAL_COMPLETED_TRANSACTION_BLOCKED` | 409 | Completed goal cannot receive transaction. |
| `PIGGY_TRANSACTION_TYPE_INVALID` | 422 | Transaction type is not supported. |
| `PIGGY_AMOUNT_INVALID` | 422 | Amount must be positive. |
| `PIGGY_CURRENT_AMOUNT_NEGATIVE` | 409 | Transaction would make current amount negative. |
| `PIGGY_GOAL_CONCURRENCY_CONFLICT` | 409 | Goal was updated by another request. |
| `PIGGY_TRANSACTION_NOT_FOUND` | 404 | Transaction not found. |

## 13. File Upload Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `FILE_EMPTY` | 422 | File is empty. |
| `FILE_TOO_LARGE` | 422 | File exceeds configured max size. |
| `FILE_EXTENSION_NOT_ALLOWED` | 422 | Extension is not allowed. |
| `FILE_MIME_NOT_ALLOWED` | 422 | MIME type is not allowed. |
| `FILE_OWNER_REQUIRED` | 422 | File must be owned by user or entity. |
| `FILE_NOT_FOUND` | 404 | File not found. |
| `FILE_STORAGE_FAILED` | 500 | Storage provider failed. |

## 14. Notification Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `NOTIFICATION_NOT_FOUND` | 404 | Notification not found. |
| `NOTIFICATION_NOT_OWNER` | 403 | Current user does not own notification. |

## 15. Manager/Admin Error Codes

| Code | HTTP | Meaning |
|---|---:|---|
| `REPORT_NOT_FOUND` | 404 | Report not found. |
| `REPORT_INVALID_STATUS_TRANSITION` | 409 | Report status transition is not allowed. |
| `SUPPORT_TICKET_NOT_FOUND` | 404 | Support ticket not found. |
| `SUPPORT_TICKET_CLOSED` | 409 | Closed ticket cannot receive normal replies. |
| `ADMIN_CANNOT_LOCK_SELF` | 409 | Admin cannot lock their own account. |
| `ADMIN_SYSTEM_ROLE_PROTECTED` | 409 | System role cannot be deleted. |
| `SETTING_NOT_FOUND` | 404 | App setting not found. |
| `SETTING_INVALID_VALUE` | 422 | Setting value does not match expected type. |

## 16. Implementation Rules

- Do not throw raw strings from services.
- Prefer returning typed result/error objects from Application layer.
- Map domain/application errors to HTTP responses in API layer.
- Keep error code constants in Application or Contracts.
- Keep user-facing messages centralized for future localization.
- Log internal exception details server-side only.

## 17. Review Checklist

- [ ] Every API in `api-contract-v1.md` has expected error codes.
- [ ] Every business conflict has a `409` error code.
- [ ] Every validation failure has field-level detail.
- [ ] Auth errors do not leak whether email exists except where intentionally allowed.
- [ ] Private resource not visible to current user can return `404`.
