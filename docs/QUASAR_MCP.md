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
main menu, use `quasar_resume` with the intended saved campaign ID. Find it in
`continueTarget` or inspect `/api/shell/state` with `select: ["/storedCampaigns/0"]`.
Live routes depend on the deployed Quasar build. The disposable connection
also exposes local Graph Studio authoring routes.

## Tools

| Tool | What it does |
| --- | --- |
| `quasar_status` | Identifies the connection and shows the foreground campaign, continue target, revisions, clock status, and save count. |
| `quasar_routes` | Lists GET and POST route templates in the installed build. Filter with `prefix: "/api/universe/economy"` or another part of the game. |
| `quasar_start` | Creates a disposable Pathfinder campaign or a seeded universe. A fixed 32-digit hex seed makes seeded playtests repeatable. |
| `quasar_resume` | Opens the specified save using the game's Continue behavior, or reports the session if it is already loaded. |
| `quasar_read` | Reads a game route or requests a GET preview. Supply query parameters as strings in `query`. |
| `quasar_write` | Sends a JSON command and returns the result. It supplies a browser identity for legacy lab commands when omitted. |
| `quasar_advance` | Advances time once using the current campaign version. In legacy, it runs the regular Once clock and reports its stop. In seeded, it calls the interval advance endpoint. |

Read and write tools report the HTTP status. Supply JSON pointers such as
`/world/elapsedTicks` or `/items/0/id` in `select` to return a small response.
If the tool omits an oversized result after a write, inspect state before
issuing another command. Do the same after a timeout or disconnection.
On a version conflict, refresh state and review the command.

## First playtest

1. On `quasar`, call `quasar_start` with `{"family":"legacy"}`. Read
   `quasar_status` and inspect `/api/lab` using
   `select: ["/world/ship", "/world/elapsedTicks"]`.
2. Use `quasar_read` on `/api/lab/course-preview`, with
   `{"mode":"auto","shipId":"ship-pathfinder","destinationId":"planet-earth","arrivalKind":"approach"}`
   in `query`. Select `/fastest/previewId`, `/fastest/instanceId`,
   `/fastest/revision`, `/fastest/trajectory/travelSeconds`, and
   `/fastest/trajectory/fuel`. Review the route and fuel estimate.
3. To issue that order, send `quasar_write` to `/api/lab/commands` with the
   preview's `instanceId`, `revision`, and `previewId`, plus
   `operation: "commit-course"` and `shipId: "ship-pathfinder"`. Select
   `/revision` and `/world/trajectory/arrivalTicks`.
4. With the current version, call `quasar_advance` with
   `family: "legacy"` and `seconds: 60`. Check elapsed ticks and any interrupt.

For economy and engineering, start a seeded campaign with
`seedHex: "0000000000000000000000000000002a"`. Inspect its active system IDs
and use `quasar_routes` with `/api/universe/economy` or
`/api/universe/engineering`. See [scoped universe API](SCOPED_UNIVERSE_API.md),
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
