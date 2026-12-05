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

- **Patches.** Every change is a `SchedulePatch` (`backend/Scheduler.Api/Domain/SchedulePatch.cs`):
  field-level changes keyed by entity id, e.g. `{ "sessions": { "ses_ab12": { "start": "10:30" } } }`.
  Some fields change an entity, every field under a new id adds one, and `null` removes one. The
  browser sends them to `PATCH /api/drafts/{id}`; each MCP tool builds one. Both go through
  `DraftService.PatchAsync`, which applies the patch, bumps the revision, re-validates, saves and
  broadcasts.
- **Two layers of validation, both FluentValidation.**
  - `Validation/EntityRules.cs`: is the patched entity well-formed? A failure rejects the patch with
    a 400 whose errors are keyed by field path (`rooms.room_ab12.capacity`), and nothing is saved.
  - `Validation/ScheduleValidator.cs`: business rules over the whole schedule. Failures are stored
    on the draft as `problems`, keyed by entity id and field. They never block saving, only publishing.
- **Live updates.** `GET /api/drafts/{id}/events` is a server-sent event stream: a snapshot on
  connect, then one per change, each carrying who made it (`lastChange`).
- **Types.** `dotnet build` writes `frontend/openapi/scheduler.json`; `npm run codegen` (Orval) turns
  it into Zod schemas in `frontend/src/api/generated`. TypeScript types are inferred from those.
- **Frontend form.** An ordinary React Hook Form with a Zod resolver, keyed by entity id rather than
  list index (`frontend/src/designer/form.ts`). The inputs (`ui.tsx`, standing in for a component
  library) take a label and an error and know nothing about drafts. One hook, `useDraftForm.ts`,
  keeps the form and the draft in step: after an edit it sends the fields that differ from the
  backend as a patch; when a new revision arrives it updates every field the user is not editing and
  turns the backend's problems into the fields' errors. Add and remove buttons send a patch directly.

## After changing backend types

```powershell
dotnet build backend/Scheduler.Api
```

```powershell
npm --prefix frontend run codegen
```
