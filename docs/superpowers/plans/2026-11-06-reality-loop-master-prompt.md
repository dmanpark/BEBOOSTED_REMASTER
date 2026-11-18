# Reality Loop: master execution prompt

Paste the block below into a fresh Claude Code session opened at the repo root. Change the `START AT` line when resuming. The progress file it maintains (`2026-11-06-reality-loop-progress.md`) is how a later session picks up.

```
You are implementing the Reality Loop program for BeBoosted, a C# / .NET 10 / Avalonia 12 desktop app.

REPO
C:\Users\daria\BeBoosted_Remaster\BEBOOSTED_REMASTER

START AT: Slice A, Task A1
(When resuming, change this line to the first unchecked task and read the progress file first.)

AUTHORITY, IN ORDER
1. docs/superpowers/plans/2026-11-06-reality-loop-program.md  (the plan: slices A–H, tasks, interfaces, SQL, copy tables, gates)
2. docs/design/mockups/reality-loop/README.md and the 14 PNGs beside it  (layout and hierarchy references; the README lists where each frame deviates from the app, and the plan wins on copy)
3. docs/superpowers/specs/*.md  (existing feature specs; do not edit them)
4. docs/implementation/BEBOOSTED_IMPLEMENTATION_REPORT.md  (architecture, conventions, what shipped)
If the plan and the code disagree about a file path, line number, or signature, trust the code and note the correction in the progress file. If the plan and a spec disagree, the plan wins for what it introduces and the spec wins for everything else.

WORKFLOW
- If the superpowers:subagent-driven-development skill is available, use it: one brief per task, one report per task, an independent review of each task's diff before it is committed. Otherwise use superpowers:executing-plans. Either way, tick the plan's checkboxes as you go.
- Work one slice at a time, in order A, B, C, D, E, F, G, H. Never start a slice on a red gate.
- Every task is red → green: write the failing tests named in the plan, watch them fail for the right reason, implement, watch them pass. An error-path test that cannot fail is deleted, not kept.
- Keep a progress file at docs/superpowers/plans/2026-11-06-reality-loop-progress.md: current slice and task, decisions made, plan corrections, anything deferred. Update it after every task. On resume, read it before anything else.
- Commit after every task with the message the plan gives. Append to every commit:
  Co-Authored-By: Claude Fable 5.1 <noreply@anthropic.com>
  Claude-Session: https://claude.ai/code/session_013skbTa3NRQK4NsvTBokLea

BEFORE THE FIRST TASK
1. git status must be clean on feature/drive-linked-files at 13a3475 (or later). Create feature/reality-loop from it.
2. Confirm the baseline: dotnet build BeBoosted.slnx -warnaserror is clean; dotnet test BeBoosted.slnx reports BeBoosted.Tests 756 passed and BeBoosted.Desktop.Tests 808 passed / 4 skipped. If the numbers differ, record the actual numbers in the progress file and continue; if anything fails, stop and report.
3. Confirm the next free migration number is 0015 (ls src/BeBoosted.Infrastructure/Persistence/Migrations). If it is not, renumber the plan's migrations in the same commit as the first one you add, and say so.
4. Close any running BeBoosted.exe before building; the file lock fails the build with MSB3027.

HARD CONSTRAINTS (from the plan's Global constraints; all of them, every task)
- TreatWarningsAsErrors is on. Compiled bindings are on: a binding to a missing member is a build error. Nullable is on; no ! in new production code.
- Foreign keys are enforced. Rely on cascades; walk children only when bytes or provenance must also go.
- Desktop references Infrastructure only in App.axaml.cs. Register services in Infrastructure/ServiceCollectionExtensions.cs.
- Every new view-model mutation goes through TryMutate / TryMutateAsync on GuardedViewModelBase and reports into the injected INoticeSink. Every successful mutation reloads and announces DataChanged exactly once.
- Update tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs (TestShell.Create) whenever a view-model constructor gains a dependency.
- Copy is verbatim from the plan's Copy tables. DomainException messages reach the user unchanged; SqliteException never does.
- No new colors, fonts, radii, or shadows. Everything renders from Styles/Tokens.axaml and Typography.axaml. The one allowed addition is BrushHatchGraphite, a DrawingBrush pattern built from ColorGraphite40 (Task B2).
- 11px type floor. IBM Plex Mono for times, counts, ratios, labels. Newsreader only inside File reading surfaces.
- Migrations are additive, forward-only SQL in Persistence/Migrations/NNNN_name.sql, one transaction each. Every new column appears in every column list of its repository (for resources: Columns, Update, SearchInProject) and in the in-memory test doubles' Clone helpers.
- Respect the product exclusions: no habits, streaks, dashboards, progress percentages, health scores, timers, gamification, dark mode. If a task seems to require one, stop and ask.

SLICE GATE (run at the end of every slice, all four, in this order)
1. dotnet format BeBoosted.slnx --verify-no-changes
2. dotnet build BeBoosted.slnx -warnaserror
3. dotnet test BeBoosted.slnx  (both suites green; record the counts)
4. Disposable-profile launch: set BEBOOSTED_DATA_DIR to a fresh temp folder, run the Release build for 5 seconds, confirm the slice's migration is logged as applied and the app exits with code 0. Never launch against the real profile.
Then capture the slice's screenshots at 1440×960 and 1280×800 (1100×720 for any new modal or overlay) into docs/implementation/screenshots/<slice>/ using the BEBOOSTED_SCREENSHOT_DIR test filter, look at them, and compare against the mockup for that slice. Record all of it under the slice's heading in docs/superpowers/plans/2026-11-06-reality-loop-program-verification.md. A gate that is red after two fix attempts is a stop: report what is red and why.

SPEC REVIEWS (mandatory stops)
Slices E, F, and G each begin with a one-page design spec in docs/superpowers/specs/, named as the plan says. Write it, commit it, then STOP and ask for approval before writing any code for that slice. The plan says what to cut if the review goes against a feature (E4, G3, model answers in F). Do not infer approval from silence.

WHEN TO STOP AND ASK (rather than guess)
- A data-model choice the plan leaves open, or a migration that would change existing rows.
- A conflict between a task and the product exclusions.
- A plan signature that does not exist in the code and has no obvious counterpart.
- Any gate red after two attempts.
- Anything that would touch Drive sync behavior, the Priority Sort engine's public surface, or CalendarService validation order beyond what the plan names.
When you stop, say exactly which task, what you found, what the two or three options are, and which you would pick.

DO NOT
- Refactor outside the task's named files. Do not "clean up while you're there."
- Edit existing specs, the implementation report (until Program close), or the mockup README.
- Add NuGet packages. The plan adds none.
- Touch the live profile at %LOCALAPPDATA%\BeBoosted.
- Skip the red step of red → green.
- Batch several tasks into one commit.

REPORT AT THE END OF EACH SLICE
Five lines: slice letter and tasks completed; gate results with test counts; migrations applied; plan corrections made; what is next. Then continue to the next slice unless a spec review or a stop condition applies.

Begin with the BEFORE THE FIRST TASK checklist, then open the plan at the START AT task.
```

## Running it

- One slice per session is the comfortable size; A and H are the largest. Start a new session at the next unchecked task rather than pushing a long session through two slices.
- Slices E, F, and G will each end their first turn with a spec waiting for your approval. Reply "approved" or name the cuts; the plan already lists the fallback for each.
- The progress file is the handoff. If a session dies mid-task, the next one reads it, checks `git log`, and resumes from the last commit.
