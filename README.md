# DatingWeb Project

DatingWeb is a romantic companion application for couples. The product goal is to help two people nurture their relationship through a shared day counter, memories, date planning, food decisions, and common saving goals.

## Current Direction

- Backend: C# / ASP.NET Core / .NET with Clean Architecture, using the same broad layering style as the CinemaSystem project.
- Frontend: React + HTML/JSX + CSS, currently started as a Vite application.
- Database: SQL Server, planned with EF Core Code First migrations.
- Product style: Modern Romantic, with cream, pastel pink, warm peach, soft rounded surfaces, and elegant display typography.
- Engineering rule: avoid hardcoded business values; use enums, constants, options, seed data, or lookup tables depending on whether the value is domain-stable or runtime-configurable.

## Repository Layout

```text
src/
  BE/                      Planned .NET backend workspace
  FE/
    aura-of-intimacy/      React + Vite prototype
docs/
  project-brief.md         Product and technical direction captured from chat
```

## Planned Backend Architecture

The backend should be scaffolded as a Clean Architecture solution:

```text
DatingWeb.Api/
DatingWeb.Application/
DatingWeb.Domain/
DatingWeb.Infrastructure/
DatingWeb.Contracts/
```

Initial backend priorities:

1. Authentication and user profile.
2. Aura ID generation and couple connection flow.
3. Couple dashboard and days-together calculation.
4. Memory Map data model.
5. Food Roulette data model.
6. Date Planner data model.
7. Piggy Bank goals and transactions.

## Backend Engineering Rules

- Do not hardcode roles, permissions, policies, statuses, limits, provider settings, or reusable messages directly in controllers/services.
- Put stable domain states in enums.
- Put auth and policy codes in shared constants.
- Put runtime values in `IOptions<T>` configuration.
- Put admin-manageable values in database seed data or lookup tables.
- Keep Domain entities clean; EF mapping and persistence details belong in Infrastructure.

## Frontend

The current frontend prototype is in `src/FE/aura-of-intimacy`.

```powershell
cd src/FE/aura-of-intimacy
npm install
npm run dev
```
