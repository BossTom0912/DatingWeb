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

The committed `appsettings.json` and `appsettings.Development.json` intentionally keep `ConnectionStrings:DefaultConnection` empty.

## GitHub Safety Checklist

- Do not commit `.vs/`, `bin/`, `obj/`, `*.user`, logs, `.env`, or local appsettings files.
- Keep generated documentation under `docs/`.
- Keep database scripts under `docs/DB/`.
- Keep real credentials in local config, user-secrets, environment variables, or deployment secrets.
- Run `dotnet build DatingWeb.sln` before pushing.
