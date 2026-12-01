# Project Workspaces program: progress

Plan: `docs/superpowers/plans/2026-11-30-project-workspaces-program.md`
Spec: `docs/superpowers/specs/2026-11-30-project-workspaces-design.md`
Master prompt: `docs/superpowers/plans/2026-11-30-project-workspaces-master-prompt.md`
Verification record: `docs/superpowers/plans/2026-11-30-project-workspaces-program-verification.md` (created at the Slice A gate)
Branch: `feature/project-workspaces`, cut from `main` at `7c375bc`.
Worktree: `C:\Users\night\BeBoostedApp\project-workspaces`. The main checkout `C:\Users\night\BeBoostedApp\BEBOOSTED_REMASTER` stays on `main`.

Read this file first when resuming.

## Where things stand

- **Slice A: A1 done (`5350c89`). Next: Task A2.** After A1: BeBoosted.Tests 1561 passed; Desktop.Tests 2187 passed, 25 skipped.
- **Baseline (2026-11-30, before A1, SDK 10.0.404):** `dotnet build BeBoosted.slnx -warnaserror` clean; BeBoosted.Tests 1561 passed; BeBoosted.Desktop.Tests 2173 passed, 25 skipped (2198).
- **Next free migration:** 0021 (0021–0024 assigned by the plan).
- **Waiting on the owner:** the laptop `beboosted.db` copy for Task B0 (not needed until Slice B).

## Decisions and corrections

| When | What |
|---|---|
| 2026-11-30 | Spec, mockups (A1 and C1 without rings approved) and plan written in chat; owner decisions are recorded in the spec's table. |
| 2026-11-30 | The machine had only SDK 6.0.400; the owner installed SDK 10.0.404 before the baseline. |
| 2026-11-30 | Plan correction (A1): `DefaultAppDataPaths.CreateDefault` returns the `BEBOOSTED_DATA_DIR` override, so it can't name the real default profile. A1 adds a static platform-default-root method to `DefaultAppDataPaths` (outside the task's named files); `SeedFolderGuard.Prepare` takes the protected paths as inputs. |
| 2026-11-30 | Plan correction (A1): `TempDatabase` exists only in `BeBoosted.Tests`. `WorkspaceSeedTests` in Desktop.Tests build the real stack with `AddBeBoostedInfrastructure` over a temp profile folder instead, plus one test against `TestShell` services (what gate captures use). |
| 2026-11-30 | Plan correction (A1): pins need migration 0021 (A2), so the seeder pins its two cards in A2, not A1. |
| 2026-11-30 | A1 decision: the `.beboosted-seed` marker is written when the guard creates or empties the folder, not after `Populate`, so a crashed seed can be rerun. The guard also refuses a folder that contains a protected path, a path that is a file, and a folder another running copy holds. Refusal sentences other than the Copy row are Debug-only stderr text. |
| 2026-11-30 | A1 note: the drive-root refusal test asserts a reason only that rule produces, but it was never watched failing; the mutation run against the real `C:\` was blocked by the session's permission check and not retried. |
| 2026-11-30 | Plan reading (A5): `StretchGridPanel` owns the 24px side padding; the plan's 888/728/400px test widths are the panel's outer width. Only that reading makes 4×198 and 3×216 true. |

## History

| When | What |
|---|---|
