# DatingWeb Backend

Backend base for DatingWeb / Aura of Intimacy using .NET 8 and Clean Architecture.

## Structure

```text
DatingWeb.Api             API host, controllers, middleware
DatingWeb.Application     use cases, interfaces, application constants
DatingWeb.Domain          entities, enums, core business rules
DatingWeb.Infrastructure  persistence, external services, infrastructure DI
DatingWeb.Contracts       request/response DTOs
```

## Rules

- Domain entities stay in `DatingWeb.Domain`.
- EF Core `DbContext` and Fluent API mappings will live in `DatingWeb.Infrastructure`.
- API endpoints live in `DatingWeb.Api`, not in `DatingWeb.Contracts`.
- Contracts contains DTOs only.
- Do not hardcode roles, permissions, policies, status strings, limits, providers, or reusable messages in controllers/services.
- Use `USER` as the only default end-user role code. Do not introduce a `CUSTOMER` role.
- Backend documents are tracked under `docs/`.
- Backend business rules are tracked in `docs/backend-business-rules-v1.md`.
- Requirement document is generated at `docs/requirement/DatingWeb_Requirement_Document_V1.docx`.
- Database script is tracked at `docs/DB/DB_DATINGWEB_V1.sql`.

## Build

```powershell
dotnet restore DatingWeb.sln
dotnet build DatingWeb.sln
```

If PowerShell blocks NuGet user config under the Codex sandbox, run restore/build from a normal terminal.

## Local Configuration

Do not commit real secrets or machine-specific connection strings.

For local SQL Server setup, copy:

```text
src/DatingWeb.Api/appsettings.Local.example.json
```

to:

```text
src/DatingWeb.Api/appsettings.Local.json
```

Then update the local file for your machine. `appsettings.Local.json` is ignored by git.

For Gmail OTP delivery, keep the app password only in `appsettings.Local.json` or user secrets. The local example contains the required `EmailVerification` section; use `smtp.gmail.com`, port `587`, TLS enabled, and an app password generated from the sender's Google account. Do not use the regular Gmail password and do not commit the app password.

The committed `appsettings.json` and `appsettings.Development.json` intentionally keep `ConnectionStrings:DefaultConnection` empty.

## Documentation Reading Order

The approved 17/11/2026 Phase 1/2 decisions are recorded in [approved decisions](docs/implementation/approved-decisions-phase12.md). They supersede the corresponding draft V1 rules below; approval does not imply implementation or test completion. Start Gemini delivery with [AgentReport/README.md](AgentReport/README.md), then G00 to reconcile the detailed contract before coding.

Read backend documents in this order before implementation:

1. `docs/mvp-scope-v1.md`
2. `docs/use-cases-detail-v1.md`
3. `docs/api-contract-v1.md`
4. `docs/acceptance-criteria-v1.md`
5. `docs/error-code-standard-v1.md`
6. `docs/non-functional-requirements-v1.md`
7. `docs/traceability-matrix-v1.md`
8. `docs/role-permission-baseline-v1.md`
9. `docs/backend-business-rules-v1.md`
10. `docs/DB/DB_DATINGWEB_V1.sql`
11. `docs/requirement/DatingWeb_Requirement_Document_V1.docx`

## GitHub Safety Checklist

- Do not commit `.vs/`, `bin/`, `obj/`, `*.user`, logs, `.env`, or local appsettings files.
- Keep generated documentation under `docs/`.
- Keep database scripts under `docs/DB/`.
- Keep real credentials in local config, user-secrets, environment variables, or deployment secrets.
- Run `dotnet build DatingWeb.sln` before pushing.
