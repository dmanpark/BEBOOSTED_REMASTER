# Reality Loop program: progress

Plan: `docs/superpowers/plans/2026-11-06-reality-loop-program.md`
Verification record: `docs/superpowers/plans/2026-11-06-reality-loop-program-verification.md`
Branch: `feature/reality-loop`, cut from `13a3475` (`feature/drive-linked-files`).
Worktree: `C:\Users\daria\wkspaces\BeBoosted-reality-loop`. The main checkout stays on `feature/drive-linked-files` and is not used for this program.

Read this file first when resuming.

## Where things stand

- **Slice A is closed** (2026-11-10). A1–A7 are committed, reviewed, and ticked; the gate passed at `8187e9c`; the verification record has the counts.
- **Current slice and task:** B, Task B1 (`CoverageService`). Not started. Its definition changed by owner ruling (Decisions 8); the plan text is already corrected.
- **Machine note:** this machine runs short on memory. Run the gate as separate commands, one test project at a time, in the foreground. A long background run was stopped by the harness once (2026-11-10).
- **Spec reviews:** Slice E's spec is written and approved (2026-11-10). Slices F and G still begin with a spec and a stop for approval.

## History

| When | What |
|---|---|
| 2026-11-06/07 | An earlier run implemented Slice A (A1–A6) in this worktree: commits `51bd89e`..`944b1ec`, verification `7e9dd60`. It did not keep this progress file, tick the plan, or add commit trailers, and its screenshots went to the git-ignored `artifacts/` folder. |
| 2026-11-10 | This program's master prompt was started at "A1". The branch already held Slice A, so the owner chose: resume at Slice B after bringing Slice A up to the master prompt's rules. |
| 2026-11-10 | Independent review of Slice A (`4983884`..`7e9dd60`): Needs fixes. One Critical, three Important. |
| 2026-11-10 | Fix round 1, `7e9dd60`..`00d0e81` (seven commits). Re-review: 13 of 13 items addressed. |
| 2026-11-10 | Fix round 2, `00d0e81`..`80cc47d` (three commits). Re-review: 3 of 3 addressed. |
| 2026-11-10 | Task A7, `80cc47d`..`8187e9c` (three commits): backfill in migration 0015, no-break spaces in durations, and a hardening fix so a task pointing at a deleted project cannot abort the migration. Reviewed and approved. |
| 2026-11-10 | Slice A gate passed at `8187e9c`; Slice A closed. |

## Baseline

The master prompt expected 756 + 808 passed / 4 skipped at `13a3475`. The earlier run measured 1,588 passed / 4 skipped there. Measured in this session:

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` |
|---|---|---|
| `7e9dd60` (Slice A as first committed) | 809 passed | 824 passed / 5 skipped |
| `00d0e81` (after fix round 1) | 839 passed | 825 passed / 5 skipped |
| `80cc47d` (after fix round 2) | 843 passed | 825 passed / 5 skipped |
| `8187e9c` (after A7; **Slice B baseline**) | 849 passed | 825 passed / 5 skipped |

Next free migration after Slice A: **0016**.

## Decisions

Owner rulings (2026-11-10):

1. A resolved session's ledger row follows the block's **date** on a move, in the move's transaction. `planned_minutes` freezes when the outcome is recorded; clearing and re-recording is how the ledger takes a corrected duration.
2. Realization windows: the weekly figure covers the last 8 complete Monday–Sunday weeks; the weekday figure covers the 56 days ending yesterday; today's sessions are in neither. Both are named constants in `CalibrationService`.
3. Calibration is a one-sided overrun factor. The planner lengthens only when a ratio is strictly above 1.15; the ratio is floored at 1.0; the `≤ 0.85` branch is deleted. No "actual minutes" question at completion.
4. Whole-task completion writes ledger rows only for sessions that have already ended (date + end time ≤ now). Future sessions are still marked Done on the block, with no row.
5. The no-project editor sentence stays and has a Copy-table row.
6. The Why line is the plain one when calibration leaves the planned minutes unchanged.
7. Slice E's spec (`docs/superpowers/specs/2026-11-10-project-level-sort-design.md`) is approved; E3 and E4 are both in scope.
8. Coverage (Slice B) measures remaining work: `remaining` = estimate − Done minutes recorded after the most recent Needs more time (all Done minutes when there is none); `pending` = pending one-offs on or before the deadline plus future repeating occurrences through it; covered when `pending ≥ remaining`, including `remaining ≤ 0` with nothing pending. Completed repeating occurrences count as Done minutes; Didn't-happen counts as neither. It reads block outcomes and completion records, never the ledger. The label is `{pending} of {remaining} before {Fri}`.
9. Done sessions from before migration 0015 are backfilled by amending 0015 (Task A7): elapsed, non-repeating Done blocks with a task get a ledger row; Needs-more-time and Didn't-happen blocks do not.
10. The duration formatter joins its parts with U+00A0 so a duration never wraps mid-value (Task A7).
11. The gate's Release step is `dotnet publish -c Release -r win-x64 --self-contained`, and the gate runs as separate commands so a stop loses one step.

Controller rulings (made while executing; each can be overturned):

- The draft reality sentence is chosen by the calendar's view (Today view → weekday sentence; Week view → weeks sentence), the literal reading of A6. Cost if wrong: a one-day draft looked at in Week view shows the weekly sentence.
- Calibration never plans less than the estimate: a calibrated result at or below the uncalibrated plan is planned uncalibrated with the plain Why line. Follows owner ruling 3.
- A one-off session that is Done on its block with no ledger row counts on neither side of the realization figures. With the A7 backfill this leaves only sessions completed ahead of time. Cost if wrong: early-finished sessions vanish from the planned total instead of showing as unrealized.
- The `Coverage` record is `Coverage(PendingMinutes, RemainingMinutes, Deadline)` rather than the plan's `ScheduledMinutes` / `EstimateMinutes`, to match owner ruling 8, and `CoverageService` takes `IOccurrenceCompletionRepository` so it can count completed occurrences. Cost if wrong: a rename.
- Slice E open points, to settle at E: the bar's accessible name follows the spec (hours spelled out); a week's project sort cannot be redone when nothing is new (ship as the spec says, list as a limitation); the Why PRIORITY wording for a Can-wait project that wins over an untiered one is decided at E3; the save-failure sentence is verbatim copy.

## Plan corrections

Applied to the plan document:

- Design brief item 1 and the scheduler bullet: overrun factor floored at 1.0; `> 1.15` only; window definitions.
- A3: ledger rows follow the block's date on a move; `planned_minutes` freezes; aggregate completion ledgers only elapsed sessions.
- A4: ratio floored at 1.0; the two windows; the neutral rule for Done sessions without a ledger row; de-duplicated union of ledger rows and occurrence completions.
- A5: one-sided, exclusive band; calibration never plans less than the estimate.
- Copy table: the no-project editor sentence; durations joined with no-break spaces.
- Known limitations: calibration is an overrun factor.
- New Task A7 (backfill in migration 0015; unbreakable durations).
- Slice B design and B1: coverage redefined as remaining work; the `Coverage` record's fields and home; `CoverageService` takes the completions repository; B1's test list.

Corrections to the owner's A7 SQL as written (the intent is unchanged):

- "Has ended" compares the date against `date('now','localtime')` and the time against `strftime('%H:%M:%S','now','localtime')`. Comparing `date || 'T' || end_time` with `datetime('now','localtime')` would skip every session that ended earlier the same day, because that function separates date and time with a space.
- The backfill takes `project_id` through a `LEFT JOIN projects`, because `tasks.project_id` has no foreign key and a dangling id would abort the migration.
- A Done block with no `outcome_recorded_at` takes `modified_at` as its `recorded_at`.

Corrections to paths and assumptions in the plan (code wins):

- `DeterministicSchedulerTests` is at `tests/BeBoosted.Tests/Domain/`, not `tests/BeBoosted.Tests/Planning/`.
- There is no `FakeClock` in `tests/BeBoosted.Tests/Support`; the shared one is in the Desktop test project. Tests in `BeBoosted.Tests` use a per-class pinned clock.
- The A3 atomicity tests live in `CalendarServiceLedgerTests`, not `CalendarMutationAtomicityTests`.
- B1/B3: the `Coverage` record must live in Domain, because B3 has the Domain scheduler take a `Coverage` lookup and Domain cannot reference Application. The service stays in Application.
- Task headings are alphanumeric (`Task A1`), which the stock brief helper cannot parse; briefs are extracted by `.superpowers/sdd/2026-11-06-reality-loop-program/brief.sh`.

## Open with the owner

- The plain (uncalibrated) Why DURATION line in `DeterministicScheduler` builds its durations by hand (`90 min`, `N sessions · X min total`) with ordinary spaces, so that one line can still wrap inside a duration. Left as is; the owner's ruling named the single formatter.
- The backfill has not been run against a copy of the owner's real version-14 profile. Offered; not done, because the master prompt says not to touch the live profile.
- Unity and the other Claude sessions were never closed (2026-11-10): both were in active use when the owner asked. Memory recovered on its own before the gate ran.

## Deferred

For the final whole-branch review:

- `SqliteSessionOutcomeLedger.GetBetween` orders by `recorded_at` text; offset-bearing ISO strings do not sort chronologically.
- Dead `?? 1d` in `CalibrationService.RatioLookup`.
- Optional constructor dependencies (`PlanningService`, `CalendarViewModel`) silently disable calibration when omitted.
- `PlanningService.CreateDraft` calls `projects.GetById` once per task.
- `RefreshDraftRealityNote` re-expands 56 days of blocks on every `Reload` while a draft is open.
- The "about" sentences render minute precision (`about 17 h 43 of 26 h 12`).
- Stale doc comment on `TaskDeletionPlanningTests.ApplyLegacyMigrations`.
- A repeating block moved by drag keeps ledger and completion rows for dates it no longer occurs on (the completion half predates this program).
- The move-rollback tests would not catch a reversed split (ledger write first, block update in a second call).
- A Done session whose ledger row sits on a different date than its block is excluded by the neutral rule; the move fix keeps the dates in step, so this should not arise.
- The duplicated "your {Project} sessions" phrase is still built in two places.
- `Migration0015Tests` does not assert the same-day-ended case or the recurring / external exclusions of the backfill; the new `DurationText` theory largely duplicates the existing one.

## Carry-forward notes for later slices

- B4: the re-slot calls `DeterministicScheduler.Plan` with the calibration lookup, so the one-sided band applies to the remainder block.
- C1 is migration 0016. `Migration0015Tests` now asserts that version 15 is recorded rather than that it is the maximum.
- Commit trailers on every commit from this session on:
  `Co-Authored-By: Claude Fable 5.1 <noreply@anthropic.com>` and
  `Claude-Session: https://claude.ai/code/session_013skbTa3NRQK4NsvTBokLea`.
