# DatingWeb Project Brief

## Core Goal

Build a romantic companion application that helps couples nurture their relationship by counting days together, saving memories, and planning their future together.

## Main Features

### Aura Connection

Users connect as a couple through a unique account ID. Before connection, the app shows a warm invitation flow. After connection, it shows both names and a real-time days-together counter.

### Central Dashboard

The dashboard is the heart of the product. It should show:

- Number of days together.
- Upcoming relationship milestones.
- Quick summaries for shared plans and finances.
- Shortcuts into memories, dates, food decisions, and savings.

### Memory Map

Save places the couple has visited and future dream destinations. Each memory can include a name, location, date, image, type, and short note.

### Food Roulette

Help answer "What should we eat today?" by randomly selecting from both partners' favorite foods.

### Date Planner

Create detailed date plans with time, place, activities, checklist items, and preparation notes.

### Piggy Bank

Track progress toward shared saving goals such as travel, shopping, or special dates.

## Design Direction

- Language: Modern Romantic.
- Color: cream base with pastel pink and warm peach accents.
- Feeling: soft, intimate, warm, elegant.
- UI: rounded surfaces, gentle cards, romantic imagery, clear emotional hierarchy.
- Typography direction: Playfair Display or a similar elegant display font for key headings.

## Technical Decisions

### Backend

Use C# / ASP.NET Core / .NET with Clean Architecture. The intended structure mirrors the successful separation used in CinemaSystem:

- `Domain`: entities, enums, core business rules.
- `Application`: interfaces, use cases, services, validation.
- `Infrastructure`: EF Core, SQL Server, repositories, external integrations.
- `Api`: controllers, auth, middleware, DI, Swagger.
- `Contracts`: request and response DTOs shared at API boundaries.

### Engineering Rules

The project must avoid hardcoded business values so the system can be extended safely.

Do not hardcode:

- Role names, role IDs, policy names, and permission codes directly in controllers or services.
- Business statuses such as invitation status, couple status, date plan status, payment/subscription status, and notification status as raw strings.
- Limits such as invitation expiry days, maximum memories, maximum uploaded files, token expiry, and file size.
- User-facing response messages that may need reuse or localization.
- External settings such as JWT, SQL Server connection strings, file storage, email, AI provider, or payment provider.

Preferred approach:

- Use `enum` for stable domain states.
- Use constants for internal policy/claim/role codes.
- Use `IOptions<T>` for configurable runtime values.
- Use seed data or lookup tables for values that admins may manage later.
- Keep controller code free from raw business strings and magic numbers.
- Keep EF/database mapping in Infrastructure, while Domain entities hold the core business model.

### Frontend

Use React with HTML/JSX and CSS. Vite is suitable for the first stage because it is lightweight and easy to run locally.

### Database

Use SQL Server with EF Core Code First migrations.

Planned MVP tables:

- Users
- Couples
- Memories
- FoodItems
- DatePlans
- DatePlanActivities
- DatePlanChecklistItems
- PiggyBankGoals
- PiggyBankTransactions

## Suggested Delivery Order

1. Finalize the Figma screens and primary user flow.
2. Finalize MVP database schema.
3. Scaffold the .NET Clean Architecture solution.
4. Implement auth, user profile, and Aura ID.
5. Implement couple connection.
6. Implement dashboard and days-together counter.
7. Implement Memory Map.
8. Implement Food Roulette.
9. Implement Date Planner.
10. Implement Piggy Bank.

## Current Project State

- `src/FE/aura-of-intimacy` contains the current React/Vite prototype.
- `src/BE` contains the .NET 8 backend base with Clean Architecture projects, SQL Server schema V1, backend business rules, and the requirement document.
