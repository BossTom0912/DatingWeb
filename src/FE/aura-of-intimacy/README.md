# Aura of Intimacy — DatingWeb Frontend (v1.0.1)

Production web application for DatingWeb built with React 19, TypeScript (`strict: true`), Vite, Tailwind CSS v4, and SignalR.

## Architecture Overview

- **Guest Demo & Landing**: Isolated local experience with zero requests to `/api/*` or `/hubs/*` and lazy-loaded SignalR (`@microsoft/signalr` is loaded dynamically only after authentication).
- **User App (`#/app/*`)**: Couple Dashboard, Memory Map, Food Roulette, Date Planner, Piggy Bank, Support Center, and Personal Profile.
- **Role-Based Consoles**: Code-split, chunk-isolated workspaces for **Manager Console** (`#/manager/*`: reports queue, support tickets, templates) and **Admin Console** (`#/admin/*`: user governance, RBAC roles matrix, couple disconnection reviews, app settings, audit logs).
- **Real-time & Resilience**: Single-flight token refresh (`sessionManager`), SignalR couple/ops event sync (`realtimeClient`), and `ChunkErrorBoundary` for lazy route recovery.

## Environment Setup

Copy `.env.example` to `.env.local` (or `.env`) if you need to override the backend URL:

- **Local**: `VITE_API_BASE_URL="http://localhost:5229"` (default when unset).
- **Docker / Nginx reverse proxy**: `VITE_API_BASE_URL=""` (uses relative `/api/*` and `/hubs/*`).

## Commands

Prerequisite: Node.js 22+ and npm.

```powershell
npm install
npm run dev              # Start Vite dev server on http://localhost:3000
npm run lint             # TypeScript strict typecheck (tsc --noEmit)
npm run build            # Production Vite bundle build into dist/
npm run test:unit        # Run Vitest unit tests
npm run test:e2e:isolated # Run Playwright E2E suite against an isolated test DB
```
