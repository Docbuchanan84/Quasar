# Play and test Quasar with agents

Quasar's MCP server gives Codex and Antigravity structured access to the same
ASP.NET API the browser uses. The simulation owns gameplay and validates
commands. The MCP transport is local standard input/output.

## Install on Windows

From a Quasar checkout, run with PowerShell 7 and the repository's pinned
.NET SDK installed. The installer finds Codex and Antigravity CLI (`agy`),
publishes a copy of this checkout, registers the server in each client's user
configuration, and installs the `quasar-playtest` skill. Use `-Clients Codex`
or `-Clients Antigravity` to install for one client.

```powershell
./scripts/Install-QuasarMcp.ps1
```

To add the Tailscale connection, pass the private HTTPS origin with `-LiveUrl`.
Use the browser address, including its port. Keep it out of tracked files and
public reports. The client must be signed in to Tailscale and allowed to reach
the host.

```powershell
./scripts/Install-QuasarMcp.ps1 -LiveUrl $quasarTailscaleOrigin
```

Open a new agent conversation or reload MCP servers. Check `codex mcp list`
and `agy mcp list`, then call `quasar_status` in each client. The published
build lives under `%LOCALAPPDATA%\Quasar\mcp`. Re-run the installer from the
worktree you want to test after changing C# code. Include `-LiveUrl` when
refreshing the live entry. Existing sessions can finish using their older build.

The copyable skill is [quasar-playtest](../.agents/skills/quasar-playtest/SKILL.md).
Keep it under `.agents/skills/` in the checkout or copy it to a skill directory
your client supports. Other MCP clients can launch the published
`Quasar.Mcp.dll` via their .NET 10 executable. Pass `--live-url` followed by the
HTTPS origin to enable live gameplay.

## Choose the campaign

| Connection | Use it for | Session state |
| --- | --- | --- |
| `quasar` | Reproducing bugs, trying orders, and testing a worktree | A fresh in-process host with its own temporary SQLite stores and no listening port. Each MCP process has its own campaigns. Saves last for that process. |
| `quasar-live` | Inspecting or playing the owner's Tailscale game | Gameplay and saves are shared with the browser and other live clients. |

Use `quasar_status` on live before issuing a command. If the game is at the
main menu, use `quasar_resume` with the intended saved campaign ID from
`continueTarget` or the compact `saves` list returned by `quasar_status` (or
`quasar_brief` with `scope: "saves"`). Live routes depend on the deployed Quasar
build. The disposable connection also exposes local Graph Studio authoring routes.

## Tools

| Tool | What it does |
| --- | --- |
| `quasar_status` | Identifies the connection and shows the foreground campaign, continue target, revisions, clock status, save count, and compact saved-campaign summaries (`saves`). |
| `quasar_routes` | Lists, groups (`grouped: true`), or describes (`path: "POST /api/..."` or `describe: true`) gameplay API routes from the installed build, including query/route params and POST JSON body schemas via reflection. |
| `quasar_brief` | Computes a compact, high-signal campaign digest (~300–600 tokens) in one call across scopes: `overview`, `fleet`, `economy`, `engineering`, `events`, or `saves`. |
| `quasar_batch` | Executes up to 8 read-only GET gameplay requests in a single turn with per-request `select` or `shape: true` projections. |
| `quasar_start` | Creates a disposable Pathfinder campaign or a seeded universe (optional fixed 32-digit hex seed and optional `select`). |
| `quasar_resume` | Opens the specified save using the game's Continue behavior, or reports the session if already loaded (optional `select`). |
| `quasar_read` | Reads a game route or requests a GET preview. Supports extended `select` queries, `shape: true` structural outline, `omitNulls` (default `true`), and `maxChars` (default `12000`, max `24000`). |
| `quasar_write` | Sends a JSON command and returns the result (supports `select`, `omitNulls`, and `maxChars`). Supplies a browser identity for legacy lab commands when omitted. |
| `quasar_advance` | Advances time using the current campaign version. Supports optional `select`, `diff: true` (elapsed delta and new events), and seeded `until: "anyEvent" \| "interrupt"` with `stepSeconds`. |

## Token-saving query syntax (`select` & `shape`)

`quasar_read`, `quasar_write`, `quasar_batch`, `quasar_start`, `quasar_resume`,
and `quasar_advance` accept RFC 6901 JSON pointers plus compact query extensions:

- **Exact pointer:** `/world/elapsedTicks`, `/fastest/previewId`
- **Wildcard tabular projection:** `/world/objects/*/{id,name,kind}` returns
  `{"columns":["id","name","kind"],"rows":[...]}` to avoid repeating JSON keys.
- **Equality/inequality filter:** `/world/objects[id=planet-earth]/0/name` or
  `/spacecraft[mapThrusting=true]/{id,name}`
- **Array slice:** `/items[-5:]/{sequence,kind,message}` or `/world/objects[0:3]/{id,name}`
- **Structural outline (`shape: true`):** returns a compact tree with array
  counts, sample element keys, and approximate character sizes before querying.
- **Oversized fallback:** if a response exceeds `maxChars`, the server returns
  `responseOmitted: true` along with `chars` and a 2-level `shape` outline so
  the next `select` call succeeds immediately. If a POST response is omitted,
  inspect resulting state before issuing another command.

## First playtest

1. On `quasar`, call `quasar_start` with `{"family":"legacy"}`. Call
   `quasar_brief` (`scope: "overview"`) to see the clock, version, ship, and
   bodies in one compact call.
2. Inspect route parameters if needed with `quasar_routes` and
   `path: "GET /api/lab/course-preview"`.
3. Use `quasar_read` on `/api/lab/course-preview`, with
   `{"mode":"auto","shipId":"ship-pathfinder","destinationId":"planet-earth","arrivalKind":"approach"}`
   in `query`. Select `/fastest/previewId`, `/fastest/instanceId`,
   `/fastest/revision`, `/fastest/trajectory/travelSeconds`, and
   `/fastest/trajectory/fuel`. Review the route and fuel estimate.
4. To issue that order, send `quasar_write` to `/api/lab/commands` with the
   preview's `instanceId`, `revision`, and `previewId`, plus
   `operation: "commit-course"` and `shipId: "ship-pathfinder"`. Select
   `/revision` and `/world/trajectory/arrivalTicks`.
5. With the current version, call `quasar_advance` with
   `family: "legacy"`, `seconds: 60`, and `diff: true`.

For economy and engineering, start a seeded campaign with
`seedHex: "0000000000000000000000000000002a"`. Use `quasar_brief` (`overview`,
`fleet`, `economy`, `engineering`, `events`), `quasar_batch`, and
`quasar_routes` with `grouped: true` or `path: "POST /api/universe/..."`.
See [scoped universe API](SCOPED_UNIVERSE_API.md),
[Economy Gameplay V1 verification](ECONOMY_GAMEPLAY_V1_VERIFICATION.md),
[campaign lifecycle](CAMPAIGN_LIFECYCLE.md), and [course plotting](COURSE_PLOTTING.md).

## Verify a change

`./scripts/Verify.ps1` includes the MCP stdio smoke test. To run just that
check after building the companion project:

```powershell
. ./scripts/Use-DevEnvironment.ps1
dotnet build src/Quasar.Mcp --configuration Release
node scripts/Test-QuasarMcp.mjs (Get-Command dotnet).Source
```

Give the agent the worktree revision, campaign family, seed when applicable,
commands, and expected state. Record the observed ticks, relevant object IDs
and events, and which connection was used. Use browser checks for rendering
and interaction, and the physical iPhone for device acceptance.
