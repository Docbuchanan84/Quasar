# Contributing to Quasar

Quasar is in early development. Start with the README, project plan, and decision
record. The simulation library must remain independent of the browser and host.

## Development

Use Windows x64, PowerShell 7, the .NET SDK selected by `global.json`, and the
Node version in `.node-version`. Clone the repository, then run:

```powershell
.\scripts\Setup.ps1
.\scripts\Verify.ps1
```

Use the same verification command before submitting changes. It restores locked
NuGet packages, builds .NET, runs the test runner and formatter, then checks the
frontend lint, renderer packages, TypeScript, and Vite build. The suite includes
simulation and host-session xUnit cases plus Node navigation
and coordinate checks. Add focused regression tests when behavior changes.

## Version control and notes

1. Start from current `origin/main` and create a focused branch (using an isolated
   Git worktree outside OneDrive so local workspaces do not collide). Agent
   branches use `codex/<short-task-name>` for Codex and
   `agy/<short-task-name>` for Antigravity. Coordinate work across agents
   strictly through GitHub branches, pull requests, issues, and reviews rather
   than sharing local uncommitted files or worktrees.
2. Make a coherent change and update `docs/DEVLOG.md` with the result, validation,
   decisions/pending questions, and next step. Update the decision record or plan
   when the change affects them.
3. Run verification and review the diff, including newly added files. Keep
   dependency lock changes intentional. Never add credentials, private connection
   addresses, owner-only source documents, generated output, or live game data.
4. Commit with a descriptive message, push the branch, and open a pull request.
   CI must pass before merging. Resolve review discussions and use a clear merge
   message. Do not force-push or rewrite shared history without an explicit need
   and owner authorization.

The initial repository bootstrap may be committed directly to `main`; subsequent
work should use branches and pull requests. Avoid mixing unrelated changes.

`main` requires an up-to-date passing `verify` check and a pull request, including
for the owner. No additional approving reviewer is required for the solo-owner
workflow. Resolve review discussions before merging. Squash merge is enabled;
force-push and branch deletion are blocked. Merged task branches are cleaned up
automatically. These settings are recoverable repository policy, not a reason
to bypass checks or merge changes outside the authorized task.

## Design discussions

Public implementation decisions and progress live in repository documents and
pull requests. The owner also maintains a shared Google Game Design Record;
its access details and full snapshots are private working context. Do not infer
approval from exploratory ideas. Ask the owner for relevant context if a task
depends on information that is not public. Quasar does not use Obsidian.

## License

Contributions are provided under the repository's MIT license. Keep third-party
code and assets appropriately licensed and attributed.
