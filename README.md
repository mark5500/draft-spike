# Conference schedule designer (spike)

A designer whose source of truth and validation live in a C# backend. A React frontend and an MCP
server both edit the same drafts, and the frontend updates live whichever one makes a change.

## Run it

```powershell
dotnet run --project backend/Scheduler.Api --launch-profile http
```

```powershell
npm --prefix frontend run dev
```

Open http://localhost:5173. The backend (HTTP API, event streams and MCP) is on http://localhost:5080.
State is in memory, so restarting the backend resets it to one seeded conference.

## Drive it from an agent

`.mcp.json` registers the MCP server (`http://localhost:5080/mcp`) for Claude Code in this folder.
Open a draft in the browser, then ask the agent something like "move the AI talk in the schedule I
have open to 10:30 and fix whatever that breaks". `get_active_draft` tells it which draft that is.

## How it fits together

- **Commands.** Every change is a `DraftCommand` (`backend/Scheduler.Api/Domain/Commands.cs`). The
  browser posts batches to `POST /api/drafts/{id}/commands`; each MCP tool builds one command. Both go
  through `DraftService.ExecuteAsync`, which applies them, bumps the revision, re-validates, saves and
  broadcasts.
- **Two layers of validation, both FluentValidation.**
  - `Validation/CommandValidators.cs`: is the command well-formed? A failure rejects it with a 400
    and nothing is saved.
  - `Validation/ScheduleValidator.cs`: business rules over the whole schedule. Failures are stored
    on the draft as `problems`, keyed by entity id and field. They never block saving, only publishing.
- **Live updates.** `GET /api/drafts/{id}/events` is a server-sent event stream: a snapshot on
  connect, then one per change, each carrying who made it (`lastChange`).
- **Types.** `dotnet build` writes `frontend/openapi/scheduler.json`; `npm run codegen` (Orval) turns
  it into Zod schemas in `frontend/src/api/generated`. TypeScript types are inferred from those.
- **Frontend form.** React Hook Form with a Zod resolver, keyed by entity id rather than list index
  (`frontend/src/designer/form.ts`). Fields autosave as commands (`fields.tsx`). Backend problems are
  rendered straight from the draft next to the matching field; Zod only reports wrong-shaped input.

## After changing backend types

```powershell
dotnet build backend/Scheduler.Api
```

```powershell
npm --prefix frontend run codegen
```
