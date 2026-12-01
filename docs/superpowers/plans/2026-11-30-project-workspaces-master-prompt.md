# Project Workspaces: master execution prompt

Paste the block below into a fresh Claude Code session opened in the worktree. Change the `START AT` line when resuming. The progress file it keeps (`2026-11-30-project-workspaces-progress.md`) is how a later session picks up.

```
You are implementing the Project Workspaces program for BeBoosted, a C# / .NET 10 / Avalonia 12 desktop app.

REPO (a git worktree; the main checkout is ..\BEBOOSTED_REMASTER on main)
C:\Users\night\BeBoostedApp\project-workspaces   branch: feature/project-workspaces

START AT: Slice A, Task A1
(When resuming, change this line to the first unchecked task and read the progress file first.)

AUTHORITY, IN ORDER
1. docs/superpowers/specs/2026-11-30-project-workspaces-design.md  (behavior, owner decisions, the Copy table)
2. docs/superpowers/plans/2026-11-30-project-workspaces-program.md  (slices A–D, tasks, SQL, interfaces, gates)
3. docs/design/mockups/project-workspaces/README.md and the 14 PNGs beside it  (layout references; the README says what each frame is for and what to ignore)
4. Other docs/superpowers/specs/*.md  (existing features; do not edit them)
5. docs/implementation/BEBOOSTED_IMPLEMENTATION_REPORT.md  (architecture, conventions, what shipped)
If the plan and the spec disagree, the spec wins; record the correction in the progress file. If either disagrees with the code about a path or signature, trust the code and record it.

WORKFLOW
- If the superpowers:subagent-driven-development skill is available, use it: one brief per task, one report per task, an independent review of each task's diff before it is committed. Otherwise use superpowers:executing-plans. Tick the plan's checkboxes as you go.
- One slice at a time, in order A, B, C, D. Never start a slice on a red gate.
- Every task is red → green: write the failing tests the plan names, watch them fail for the right reason, implement, watch them pass. An error-path test that cannot fail is deleted, not kept.
- Keep docs/superpowers/plans/2026-11-30-project-workspaces-progress.md: current slice and task, decisions, plan corrections, deferrals. Update it after every task; read it first on resume.
- Commit after every task with the message the plan gives. End each commit message with the attribution lines your session's instructions specify.

BEFORE THE FIRST TASK
1. git status shows the untracked program docs (spec, mockup prompts, mockups folder, this prompt, the plan). Commit them first, alone: docs: project workspaces spec, mockups and plan
2. Confirm the branch is feature/project-workspaces and its base is main at 7c375bc or later.
3. Baseline: dotnet build BeBoosted.slnx -warnaserror is clean, then run each test project on its own (BeBoosted.Tests, then BeBoosted.Desktop.Tests). Record the counts in the progress file. If anything fails, stop and report.
4. Confirm the next free migration is 0021 (ls src/BeBoosted.Infrastructure/Persistence/Migrations). If not, renumber the plan's and the spec's migrations in the commit that adds the first one, and say so.
5. Close any running BeBoosted.exe before building (MSB3027).

HARD CONSTRAINTS (the plan's Global constraints; all of them, every task)
- TreatWarningsAsErrors, compiled bindings, nullable on; no ! in new production code.
- Foreign keys are enforced. Migrations are additive, forward-only SQL, one transaction each. Every new column appears in every column list of its repository and in the in-memory doubles' Clone helpers. New Rehydrate parameters have no default.
- Byte moves go through ResourceLayoutReconciler. Do not change the reconciler, ResourceLayout, or LocalResourceStorage's reservation rules. If a task seems to need that, stop and ask.
- Desktop references Infrastructure only in App.axaml.cs. Register services in Infrastructure/ServiceCollectionExtensions.cs. Update TestShell.Create when a view-model constructor gains a dependency.
- View-model mutations go through TryMutate / TryMutateAsync, report into INoticeSink, and end in exactly one reload and one DataChanged. View models never construct AvaloniaObjects.
- Copy is verbatim from the spec's Copy table. DomainException messages reach the user unchanged; SqliteException never does.
- No new colors, fonts, radii or shadows. 11px type floor. Mono for dates, counts, numbers and labels; Newsreader for card titles and File reading surfaces.
- Exclusions: no progress display of any kind (no percentages, rings, bars), no dashboards, no streaks, no automatic item-status changes.
- Never launch against the real profile at %LOCALAPPDATA%\BeBoosted. Manual runs use bb seed <folder> (Task A1) or BEBOOSTED_DATA_DIR=<temp>.
- Git: work only in this worktree. Never run git worktree add, remove or prune, and never touch other worktrees (..\BEBOOSTED_REMASTER, the orca workspaces). Never push.

SLICE GATE (end of every slice, in this order)
1. dotnet format BeBoosted.slnx --verify-no-changes
2. dotnet build BeBoosted.slnx -warnaserror
3. Each test project on its own, in the foreground; record the counts.
4. Disposable-profile launch: BEBOOSTED_DATA_DIR set to a fresh temp folder, Release build; wait up to 60 s for the main window, then 5 s; confirm the slice's migration is logged as applied and the exit code is 0.
Then run the slice's capture tests with BEBOOSTED_SCREENSHOT_DIR set, at 1440×960 and 1280×800 (1100×720 for flyouts and dialogs), into docs/implementation/screenshots/PW-<slice>/. Look at every capture and compare it with its frame and the mockups README. Record everything under the slice's heading in docs/superpowers/plans/2026-11-30-project-workspaces-program-verification.md. A gate still red after two fix attempts is a stop.

MANDATORY STOPS
- Task B0: after writing the File inventory, stop until the owner has marked every File "whole" or "split" and says go. Open the owner's database copy read-only only.
- Program close: draft the Amended block for the Aug 11 spec, then stop for the owner's approval of its wording.

WHEN TO STOP AND ASK (rather than guess)
- A data-model choice the plan leaves open, or a migration that would change existing rows.
- A conflict with the exclusions or with an owner decision in the spec.
- A plan signature with no counterpart in the code.
- Anything touching Drive or folder sync, the reconciler, Priority Sort's engine, or CalendarService validation order beyond what the plan names.
- Any gate red after two attempts.
Say which task, what you found, the two or three options, and which you would pick.

DO NOT
- Refactor outside the task's named files.
- Edit existing specs, the mockups README, or the implementation report before Program close.
- Add NuGet packages.
- Skip the red step, or batch several tasks into one commit.

REPORT AT THE END OF EACH SLICE
Five lines: slice and tasks completed; gate results with test counts; migration applied; plan corrections; what is next. Then continue to the next slice unless a stop applies.

Begin with BEFORE THE FIRST TASK, then open the plan at the START AT task.
```

## Running it

- One slice per session. A and B are the largest; B also waits on the File inventory.
- Before Slice B: on the laptop, close BeBoosted and copy `%LOCALAPPDATA%\BeBoosted\beboosted.db` somewhere outside the repo (for example `C:\Users\night\BeBoostedApp\laptop-profile\`). Give the session that path at Task B0.
- The progress file is the handoff. If a session dies mid-task, the next one reads it, checks `git log`, and resumes from the last commit.
