---
name: quasar-workflow
description: >-
  Use when starting, verifying, or submitting a Quasar development task across
  Codex and Antigravity sessions, including worktree isolation outside OneDrive,
  PowerShell 7 verification, GitHub PR/CI workflow, and Google Docs handoffs.
---

# Quasar Multi-Agent Workflow

Use this runbook whenever starting a new task or handing work between Codex and
Antigravity. **Coordinate exclusively through GitHub like separate human
teammates on different machines** — never through shared local uncommitted
files, local-only branches, or another agent's local worktree.

## 1. Pre-flight check

Before creating a branch or editing any file, inspect the live GitHub and Git
state (never assume the primary OneDrive checkout or local `main` is current):

```powershell
git fetch origin
gh pr list --state open
gh issue list --state open
git worktree list
```

- Treat GitHub (`origin/main`, remote PR branches, Issues, and PR comments) as
  the sole code coordination channel between Codex and Antigravity.
- Do not touch, stash, read for handoff, or switch branches inside a dirty
  checkout or another agent's local worktree.
- Read `README.md`, `docs/PROJECT_PLAN.md`, `docs/DECISIONS.md`, and
  `docs/SOURCES.md` from `origin/main` (or your fresh worktree) rather than an
  older branch.
- For design-sensitive work, verify a live read of the shared Google Game Design
  Record using the document ID in the ignored `docs/LOCAL_PROJECT_CONTEXT.md`
  (`gdocs readonly toc <DOC_ID>` in Antigravity, or the active Google connector
  in Codex). Never use Obsidian for Quasar, and never make dummy edits to test
  write access.

## 2. Create an isolated worktree outside OneDrive

Create a dedicated worktree from `origin/main` using your agent prefix (`codex`
or `agy`):

```powershell
pwsh -NoProfile -File .\scripts\New-AgentWorktree.ps1 -Agent agy -Task <short-slug>
# Or for Codex:
pwsh -NoProfile -File .\scripts\New-AgentWorktree.ps1 -Agent codex -Task <short-slug>
```

Worktrees default to `%LOCALAPPDATA%\Quasar\worktrees\<agent>-<slug>`
(overrideable with `QUASAR_WORKTREE_ROOT` or `-Root`).

## 3. Restore and verify with PowerShell 7

Always invoke Quasar scripts with PowerShell 7 (`pwsh`), especially from shells
that default to Windows PowerShell 5.1:

```powershell
pwsh -NoProfile -File .\scripts\Setup.ps1
pwsh -NoProfile -File .\scripts\Verify.ps1
```

For individual `.NET` commands inside a `pwsh` session, load the pinned local
SDK first (`. .\scripts\Use-DevEnvironment.ps1`). Never bind port `5080` or
modify `%LOCALAPPDATA%\Quasar\host` without explicit owner approval; use an
alternate loopback port (`5090+`) for isolated HTTP/browser checks.

## 4. Document, review, and open a PR

1. Update `docs/DEVLOG.md` (and `docs/DECISIONS.md`, `docs/PROJECT_PLAN.md`, or
   `docs/DEVELOPMENT_SETUP.md` when affected).
2. Re-run `pwsh -NoProfile -File .\scripts\Verify.ps1` after the final edit.
3. Review `git status` and `git diff --cached` to confirm no credentials,
   `docs/LOCAL_PROJECT_CONTEXT.md`, `docs/sources/`, generated files, or live
   save databases are staged.
4. Commit cleanly, push `origin <agent>/<short-slug>`, and open a PR against
   `main` following `.github/pull_request_template.md`.
5. Wait for the required `verify` GitHub Actions check. Do not merge to `main`
   or force-push without explicit owner authorization.

## 5. Clean up after merge

Once the PR is merged into `main`, remove the finished worktree and prune stale
references:

```powershell
git worktree remove <worktree-path>
git worktree prune
```
