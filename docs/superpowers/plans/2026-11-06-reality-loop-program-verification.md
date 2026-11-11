# Reality Loop program: verification record

Branch: `feature/reality-loop`
Base: `13a3475eca7474243ceee9833e6124c636363e0e` (`feature/drive-linked-files`)

## Slice A

Date closed: 2026-11-10
Head verified: `8187e9c`
Commits: `51bd89e`..`944b1ec` (A1–A6 as first implemented, 2026-11-06/07), `29cdc94`..`80cc47d` (review fix rounds 1 and 2), `02c0ad0`..`8187e9c` (A7).

Tasks A1–A7 are implemented: migration 15 and the session outcome ledger, the original estimate kept on tasks, atomic ledger writes with outcomes and moves, the calibration read model, calibrated planning with its Why evidence, the estimate margin note and the draft reality line, and the backfill of the ledger from sessions resolved before it existed.

### Gate at `8187e9c`

Run as separate commands, one at a time.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **849 passed**, 0 failed, 0 skipped. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | PASS: **825 passed**, 0 failed, **5 skipped** (the opt-in screenshot captures). |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0, into the git-ignored `publish\win-x64`. |
| Disposable-profile launch of the published `BeBoosted.exe` | PASS. `BEBOOSTED_DATA_DIR` set to a fresh scratch folder; ran 5 s after the main window appeared; closed with `CloseMainWindow`; **exit code 0**. Log: `Applied migration 15 outcome_ledger`; no warning, error, or fatal lines. No process left behind. The live profile was not touched. |
| Screenshots | Six captures in `docs/implementation/screenshots/A/`, reviewed at both sizes (below). |

Launch timing: the first start of the freshly published build took 47.7 s to show its window; a second start against another fresh profile took 1.9 s, with all fifteen migrations applied inside one second. The slow first start is a first-run cost of new binaries, not a startup regression.

**Baseline for Slice B: `BeBoosted.Tests` 849 passed; `BeBoosted.Desktop.Tests` 825 passed / 5 skipped. Next free migration: 0016.**

### Test counts through the slice

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` |
| --- | --- | --- |
| `13a3475` (base, as measured by the first run) | 1,588 passed / 4 skipped across both projects | |
| `7e9dd60` (A1–A6 as first committed) | 809 passed | 824 passed / 5 skipped |
| `00d0e81` (after fix round 1) | 839 passed | 825 passed / 5 skipped |
| `80cc47d` (after fix round 2) | 843 passed | 825 passed / 5 skipped |
| `8187e9c` (after A7) | 849 passed | 825 passed / 5 skipped |

### Review

An independent review of `4983884`..`7e9dd60` found one Critical and three Important defects; all were fixed and re-reviewed.

| Finding | Fix |
| --- | --- |
| Critical: a resolved session moved to another day left an orphan or duplicate ledger row. | The row follows the block's date inside the same `mutations.Execute` as the move (`MoveBlock`, `RescheduleSession`, `UpdateSessionSchedule`); a failed row write rolls the move back. `planned_minutes` freezes when the outcome is recorded. |
| Important: the realization averages divided 56 days by up to nine calendar weeks and counted today as unrealized. | Windows redefined (below). |
| Important: a read-side fallback let a Needs-more-time remainder become the "original" estimate. | Fallback removed; the migration's backfill is the only source. |
| Important: the duration formatter existed twice. | One formatter, `DurationText`, in Domain. |
| Owner ruling: the ratio is a one-sided overrun factor. | The planner lengthens only when a ratio is strictly above 1.15; the ratio is floored at 1.0; a calibrated result at or below the plain plan is planned plain with the plain Why line. |
| Owner ruling: whole-task completion must not ledger future sessions. | Only sessions that have ended (date + end time ≤ `clock.Now`, local time) get a row; a Done session with no row counts on neither side of the realization figures. |
| Owner ruling (A7): profiles upgrading from version 14 must not start calibration from zero. | Migration 0015 backfills one ledger row per elapsed, one-off, local Done session. It survives a task that points at a deleted project. |
| Owner ruling (A7): a duration must not wrap mid-value. | `DurationText` joins its parts with U+00A0. |

Fix round 1 re-review: 13 of 13 items addressed. Fix round 2 re-review: 3 of 3 addressed. A7 review: approved; its one hardening fix re-reviewed and addressed.

### Realization windows

Named constants in `CalibrationService`:

- `WeekdayWindowDays` = `TrailingWeeks × 7` = 56: `ForWeekday` covers the 56 days **ending yesterday**, which holds exactly eight of each weekday.
- `CompleteWeeksWindowDays` = `TrailingWeeks × 7` = 56: `ForWeeks` covers the last eight **complete Monday–Sunday weeks**; the window ends on the Sunday before the current week, on every weekday including Sunday.
- Today's sessions are in neither window.
- Both figures average over the weeks that had something scheduled and are null under `MinimumWeeks` = 3. `ForWeeks` returns per-week averages.
- Realized minutes are the de-duplicated union of Done ledger rows and completed repeating occurrences.

### Screenshot review

Captured by `CalibrationRenderTests.CaptureCalibrationReferenceScreens` with `BEBOOSTED_SCREENSHOT_DIR` set, at `8187e9c`:

- `editor-margin-note-1440x960.png`, `editor-margin-note-1280x800.png`
- `plan-draft-reality-1440x960.png`, `plan-draft-reality-1280x800.png` (Today draft banner)
- `plan-draft-reality-week-1440x960.png`, `plan-draft-reality-week-1280x800.png` (Week draft card)

Against the mockups:

- **A2 (editor margin note).** The note is a second line under ESTIMATE, mono, pencil gray: `Past sessions of this task: 2 h 10 of 1 h 30 planned`. It wraps after the colon and keeps both durations whole. The mockup lays the editor out with labels on the left, so its note fits one line; the app's editor stacks its fields and ESTIMATE is a half-width column.
- **A3 (Week draft card).** Title, totals, dashed rule, the sentence `Your weeks have realized about 1 h of 1 h 30 planned (last 8 weeks).`, then Approve plan and Discard draft, in the mockup's order. The card sits top-right and its totals line is the existing UI-font summary; both predate this slice.
- **A1 (Today).** The Today draft banner carries the dashed rule and `Your Tuesdays have realized about 1 h of planned work (last 8 weeks).` under its summary. A1's coverage rule and re-slot row belong to Slice B.

No clipping or horizontal overflow at either size.

### Not verified

- The backfill has run only against test databases and empty disposable profiles. It has not been run against a copy of a real version-14 profile.
- Same-day "has ended" behavior in the backfill SQL was checked by reading, not by a test, because the migration reads the wall clock.

### Design rulings carried forward

See `2026-11-06-reality-loop-progress.md` for the full list. The ones later slices depend on:

- Calibration is an overrun factor and only ever lengthens (applies to Slice B's re-slot, which plans through the same scheduler).
- `planned_minutes` in the ledger is what was planned when the outcome was recorded.
- Slice A introduces no new color, type, radius, shadow, navigation, score, or statistic.

## Slice B

Date closed: 2026-11-10
Head verified: `44e1e0b`
Commits: `18fc231` (B1), `13f0739`, `7ad009e`, `ad3d0a2` (B2 and its fix round), `f8b6ac9` (B3), `928f460`, `44e1e0b` (B4 and its fix round).

Tasks B1–B4 are implemented: the coverage read model (remaining work against pending time before the deadline), the coverage rule and label on task rows, coverage as the tie-break among unranked tasks in the scheduler, and the re-slot proposal after Needs more time. Slice B adds no migration.

### Gate at `44e1e0b`

Run as separate commands, one at a time, in the foreground.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **882 passed**, 0 failed, 0 skipped. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | PASS: **870 passed**, 0 failed, **7 skipped** (the opt-in screenshot captures). |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0, into the git-ignored `publish\win-x64`. |
| Disposable-profile launch of the published `BeBoosted.exe` | PASS. `BEBOOSTED_DATA_DIR` set to a fresh scratch folder; the window appeared after 6.3 s; ran 5 s; closed with `CloseMainWindow`; **exit code 0**. Log: migrations through `Applied migration 15 outcome_ledger` (the newest; Slice B has none of its own); no warning, error, or fatal lines. No process left behind. The live profile was not touched. |
| Screenshots | Six captures in `docs/implementation/screenshots/B/`, reviewed at both sizes (below). |

**Baseline for Slice C: `BeBoosted.Tests` 882 passed; `BeBoosted.Desktop.Tests` 870 passed / 7 skipped. Next free migration: 0016.**

### Test counts through the slice

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` | Measured by |
| --- | --- | --- | --- |
| `8187e9c` (Slice A gate) | 849 passed | 825 passed / 5 skipped | gate run |
| `18fc231` (B1) | 867 passed | 825 passed / 5 skipped | implementer |
| `ad3d0a2` (B2 after its fix round) | 867 passed | 859 passed / 6 skipped | implementer; Desktop re-run by the controller |
| `f8b6ac9` (B3) | 874 passed | 859 passed / 6 skipped | implementer |
| `928f460` (B4) | 881 passed | 868 passed / 7 skipped | implementer |
| `44e1e0b` (B4 after its fix round) | 882 passed | 870 passed / 7 skipped | gate run |

### Review

Each task's diff was reviewed independently before it counted as done.

| Task | Outcome |
| --- | --- |
| B1 | Approved; no Critical or Important findings. |
| B2 | Approved with minors, then one fix round: the implementer had written code before tests, so every new test was proven able to fail by a targeted mutation (13 mutations) and three weak tests were strengthened; tests added that proposal, Done, and completed rows show no rule; the rule's accessible name is announced once; the width converter returns 0 for non-finite or negative input. Re-review: all addressed. |
| B3 | Approved; no Critical or Important findings. |
| B4 | Changes required: the re-slot fired for a task that still had another pending session. Fixed in `44e1e0b`: such a task gets no proposal and no notice. The same round made two service tests independent of the machine's time zone, tightened two notice assertions to the exact sentence, and added a test for the missing-task refusal. Re-review: approved, all four addressed. |

### Coverage definition as built

- `remaining` = the task's estimate minus Done minutes recorded after the most recent Needs more time (all Done minutes when there is none).
- `pending` = pending one-off sessions on or before the deadline plus future repeating occurrences through it.
- Covered when `pending ≥ remaining`, including `remaining ≤ 0` with nothing pending. Underfunded only when the deadline is within `UnderfundedHorizonDays` = 14.
- Completed repeating occurrences count as Done minutes; Didn't-happen sessions count as neither. Coverage reads block outcomes and completion records, never the ledger.

### Re-slot as built

- Recording Needs more time proposes the remainder as a one-task draft from now through Sunday of the current week, through the same scheduler as any draft, so calibration can lengthen the block. The label `Re-slot · {40 min} left` and the Why SOURCE `Needs more time on {Tue} · {40 min} left` always state the time the user gave.
- It never replaces an open draft: with one open, nothing is written and the notice sink receives `A plan draft is open, so the remaining {40 min} stays in your Inbox.` With no room this week it receives `No open time this week for the remaining {40 min}; it stays in your Inbox.`
- A task that still has another pending session gets no proposal and no notice.
- A failed re-slot never hides or undoes the recorded outcome; each gesture ends in exactly one reload and one `DataChanged`.

### Screenshot review

Captured at `44e1e0b` by `CoverageRenderTests.CaptureCoverageReferenceScreens` and `ReslotRenderTests.CaptureReslotReferenceScreens` with `BEBOOSTED_SCREENSHOT_DIR` set:

- `daily-coverage-1440x960.png`, `daily-coverage-1280x800.png`
- `inbox-coverage-1440x960.png`, `inbox-coverage-1280x800.png`
- `daily-reslot-1440x960.png`, `daily-reslot-1280x800.png`

Against mockup A1 (`A1-today-coverage-reslot.png`):

- **Coverage rule.** An underfunded row shows a solid graphite segment, a hatched remainder, and the mono label beneath (`2 h of 5 h before Fri`), as the mockup draws it. A covered row shows a plain full rule and no label. A task with no deadline or estimate shows nothing. A task whose deadline is beyond 14 days shows the hatched rule with no label.
- **Re-slot row.** `Read 1 paper  Re-slot · 40 min left` sits in SCHEDULED at the next open slot with the lime spark button and the `PROPOSED` chip; the resolved session is under COMPLETED.
- No clipping or horizontal overflow at either size. Slice B adds no modal or overlay, so there is no 1100×720 capture.

Differences from the mockup:

- The Today proposal row is the app's existing plain row with a `PROPOSED` chip; Approve and Remove are in its spark flyout; the time shows the start only; a "Plan draft · This week" banner sits above the list. The mockup draws a lime-wash dashed row with inline buttons and no banner. That treatment exists only on Week blocks, and B4 was told not to invent a row style.
- The mockup draws no rule under an unscheduled task with a deadline ("Morning run"). By the plan's definition such a task is uncovered, so it shows a fully hatched rule and `0 min of 45 min before Fri`.
- At 2 px the hatch reads as a fine dotted line rather than diagonal ticks, and the rule spans the title column, not the full row.

### Not verified

- The two re-slot notices were not captured on screen; only their text and channel are tested. They appear on the failure bar, which carries the error accent.
- The weekday in the Why SOURCE and in the coverage label was exercised only under the en-US culture.
- A re-slot that lands on a later day was not captured.

### Design rulings carried forward

See `2026-11-06-reality-loop-progress.md`. The ones later slices depend on:

- `CalendarViewModel.RecordOutcome` is the single funnel for outcomes from both the Today rows and the Week blocks; Slice C's handoff note passes through it.
- Among unranked tasks the scheduler orders by deadline, then larger shortfall, then created.
- Slice B introduces one token, `BrushHatchGraphite`, and no other color, type, radius, shadow, navigation, score, or statistic.
