---
name: quasar-playtest
description: Play Quasar through MCP, inspect the owner's live Tailscale campaign, or reproduce and verify gameplay and API behavior in a disposable Sol or seeded campaign.
---

# Play and test Quasar

Use MCP tools named `quasar_*`. Check `quasar_status` first. The **quasar**
connection runs a disposable build with its own campaigns. Use **quasar-live**
when the owner asks about their Tailscale game. On the live connection, check the
foreground family, campaign, and clock before acting. If the campaign is at the
main menu, inspect `continueTarget` and `saves` in `quasar_status`. Use
`quasar_resume` with the owner's intended campaign ID when asked to resume.

## Minimize token use and round-trips

- **Start with `quasar_brief`** (`scope: "overview" | "fleet" | "economy" | "engineering" | "events" | "saves"`)
  to get a compact ~300–600 token campaign summary in one call instead of chaining
  5–8 raw `quasar_read` calls.
- **Discover contracts without reading C# source:** use `quasar_routes` with
  `grouped: true` to see route prefixes, or `path: "POST /api/..."` (or
  `describe: true` with a `prefix`) to inspect exact query parameters and JSON
  body fields reflected from the installed build.
- **Combine reads with `quasar_batch`** (up to 8 GET requests in a single turn,
  each with its own `select` or `shape: true`).
- **Use compact `select` queries on `quasar_read` / `quasar_write`:**
  - Standard JSON pointers: `/revision`, `/world/elapsedTicks`
  - Wildcard tabular projection: `/world/objects/*/{id,name,kind}` (returns compact `{columns, rows}`)
  - Equality/inequality filters: `/world/objects[id=ship-pathfinder]/0/shipStatus`
  - Array slices: `/items[-5:]/{sequence,kind,message}`
  - Structural outline before reading an unfamiliar endpoint: `shape: true`
- **Advance with `diff: true` (and `until` in seeded):** pass `diff: true` and
  `select` to `quasar_advance` to see newly generated events and elapsed time
  without a follow-up read turn. In seeded campaigns, use `until: "anyEvent"` or
  `until: "interrupt"` with `stepSeconds` to advance directly to the next event.

## Gameplay safety and verification

- Call `quasar_start` with `family: "legacy"` for Pathfinder and the original
  Sol starter. Use `family: "seeded"` with a fixed `seedHex` for reproducible
  universe, planetary, economy, and engineering tests. Record the seed.
- Refresh the campaign's `instanceId` and `revision` before sending versioned
  commands through `quasar_write` or `quasar_advance`. Review the current state
  after conflicts, timeouts, and reconnects before issuing a new command.
- For a course, inspect the ship and destination, pause time if needed, and
  request a preview. Review the route, arrival, and fuel. Commit the selected
  preview when the play instruction authorizes issuing the order. Never submit
  an expired preview or silently replay a command whose outcome is uncertain.
- Compare before and after state, including ticks and interrupts. A game-state
  check through MCP covers the API and simulation. Use the browser and relevant
  device for interaction, layout, rendering, or lifecycle checks.

In the Quasar repository, read [the MCP guide](../../../docs/QUASAR_MCP.md)
for install, worked examples, and testing a specific worktree. If this skill was
copied outside the repository, find the guide under `docs/QUASAR_MCP.md` in
[Docbuchanan84/Quasar](https://github.com/Docbuchanan84/Quasar).
