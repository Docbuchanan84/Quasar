---
name: quasar-playtest
description: Play Quasar through MCP, inspect the owner's live Tailscale campaign, or reproduce and verify gameplay and API behavior in a disposable Sol or seeded campaign.
---

# Play and test Quasar

Use MCP tools named `quasar_*`. Check `quasar_status` first. The **quasar**
connection runs a disposable build with its own campaigns. Use **quasar-live**
when the owner asks about their Tailscale game. On the live connection, check the
foreground family, campaign, and clock before acting. If the campaign is at the
main menu, inspect `continueTarget` and the saved campaigns. Use
`quasar_resume` with the owner's intended campaign ID when asked to resume.

- Call `quasar_start` with `family: "legacy"` for Pathfinder and the original
  Sol starter. Use `family: "seeded"` with a fixed `seedHex` for reproducible
  universe, planetary, economy, and engineering tests. Record the seed.
- Start with `quasar_routes` and a route prefix. Use `quasar_read` with
  JSON pointers in `select` to inspect the relevant state, rather than pulling
  entire map or economy snapshots. Route discovery describes the installed build.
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
