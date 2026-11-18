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

## Slice C

Date closed: 2026-11-11
Head verified: `4403eff`
Commits: `4d59ebc` (C1), `0b2f37c`, `40875d5`, `db25aad` (C2 and its fixes), `8b9bdea`, `188064c` (C3 and its fix round), `5418389`, `ef3e2d0`, `4403eff` (C4 and its two fix rounds).

Tasks C1–C4 are implemented: the `session_notes` table and its repository, handoff notes written with outcomes in the same transaction, the `Where I stopped` field and the `NOTE` index tab on rows and blocks, and the Desk overlay for one session. Slice C adds migration 0016.

### Gate at `4403eff`

Run as separate commands, one at a time, in the foreground.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **938 passed**, 0 failed, 0 skipped. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | PASS: **940 passed**, 0 failed, **9 skipped** (the opt-in screenshot captures). |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0, into the git-ignored `publish\win-x64`. |
| Disposable-profile launch of the published `BeBoosted.exe` | PASS, three launches, each on a fresh scratch `BEBOOSTED_DATA_DIR`: **exit code 0** each time; log shows `Applied migration 16 session_notes`; no warning, error, or fatal lines; no process left behind. The window appeared after 42.6 s, 29.7 s, then 1.8 s. The first two ran while the machine was at about 71% CPU (a Unity editor was compiling) on a freshly published executable; the third, on the same build, was normal. Migrations finished within 2 s of start every time. The live profile was not touched. |
| Screenshots | Seven captures in `docs/implementation/screenshots/C/`, reviewed (below). |

**Baseline for Slice D: `BeBoosted.Tests` 938 passed; `BeBoosted.Desktop.Tests` 940 passed / 9 skipped. Next free migration: 0017.**

### Test counts through the slice

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` | Measured by |
| --- | --- | --- | --- |
| `44e1e0b` (Slice B gate) | 882 passed | 870 passed / 7 skipped | gate run |
| `4d59ebc` (C1) | 897 passed | 870 passed / 7 skipped | implementer |
| `0b2f37c` (C2) | 933 passed | 870 passed / 7 skipped | implementer |
| `db25aad` (C2 after its fixes) | 938 passed | 870 passed / 7 skipped | implementer |
| `8b9bdea` (C3) | 938 passed | 888 passed / 8 skipped | implementer |
| `188064c` (C3 after its fix round) | 938 passed | 889 passed / 8 skipped | implementer |
| `5418389` (C4) | 938 passed | 927 passed / 9 skipped | implementer |
| `ef3e2d0` (C4 fix round 1) | not re-run | 936 passed / 9 skipped | implementer |
| `4403eff` (C4 fix round 2) | 938 passed | 940 passed / 9 skipped | gate run |

### Review

Each task's diff was reviewed independently before it counted as done.

| Task | Outcome |
| --- | --- |
| C1 | Approved with minors. |
| C2 | The review found a defect older than this program (since `9bbf2d9`): saving the whole-task editor on an open task re-ran the aggregate reopen and cleared every Done session, its ledger row, and (now) its note. Fixed in `40875d5`: only a real change of the task's completion touches its sessions. The minors were fixed in `db25aad`: `GetTaskIdsWithHandoff` considers any pending occurrence in range, the latest-note tie-break uses `written_at`, an assertion that could not fail was replaced, and the in-memory note double drops notes of deleted blocks. Re-review: approved with minors. |
| C3 | Approved with minors. Fix round `188064c`: a no-overlap check that could pass without finding its elements, the tooltip's content asserted, the tab's bottom edge left open like the Projects folio tab, and a Week-block Needs-more-time-with-a-note test. Re-review: addressed. |
| C4 | Changes required. Fix round 1 (`ef3e2d0`): a refused one-off outcome reported in the Calendar's toast, which the Desk covers, so the Desk now mirrors that notice in its bottom bar; the Inbox rail and Ctrl+J could move focus into surfaces hidden under the Desk, so both now close the Desk first; focus after `Open in Projects`, after a record from the outcome flyout, and back to a rebuilt row. Re-review found the Week block's `Open desk` flyout item never ran on a real click. Fix round 2 (`4403eff`): see "Flyout actions" below. Re-review: addressed. |

### Flyout actions (a defect older than this program)

Both `OnFlyoutActionClick` handlers (`CalendarBlockView`, `DailyTaskListView`, since `8562aff` / `9bbf2d9`) closed their popup inside `Click`. In Avalonia 12.1.1 `Button.OnClick` raises `Click` before it reads `Command`, and closing the popup detaches its content first, so the command binding is null by then. Real-pointer-click tests failed on `ef3e2d0` for Week `Didn't happen`, Today `Needs more time` Save, Today proposal Approve, and the new `Open desk` item. The close is now posted so it runs after the command. The installed app carries this defect: those flyout buttons on Today rows and Week blocks most likely do nothing when clicked. This was reasoned from the framework's code and the headless tests, not observed in the running app.

### Handoff notes as built

- One note per (block, occurrence date), written in the same transaction as the outcome or occurrence completion. Blank writes nothing and leaves a stored note alone; a note over 280 characters refuses the whole outcome with `A handoff note is one line — keep it under 280 characters.`
- Clearing an outcome or reopening an occurrence removes its note; moving a resolved session re-keys it, as the ledger row is.
- The note waiting for a session is the latest note of an earlier session of the same task, by calendar time (date, then start time).
- The `NOTE` tab sits on a task's earliest pending session within the loaded range. Today (one day) and Week can therefore tab different sessions when an earlier pending session lies outside Today. Week blocks shorter than 54 px hide the tab; the block's accessible name still carries the note.

### The Desk as built

- Opens for local task sessions only (Today session rows and Week blocks; one-off or repeating, pending or resolved) from a quiet row action, the block's context flyout, or `D` on the focused row or block. Escape order: editor → Priority Sort → Desk → expanded chat → Inbox drawer. Focus goes into the Desk, Tab cycles within it, and closing returns focus to the row or block for the same session, or to its container.
- Outcomes go only through the calendar's existing funnels, so the re-slot, single reload, and single `DataChanged` are unchanged. The draft note is cleared after a record that took and kept after a refused one.
- The right column is a reading-only view of one File (the user's ruling, 2026-11-11): its title in the serif, its resources flat, note text in the serif, `Open` for links and stored files with the File view's own messages, and `Open in Projects`. No editing and no Drive sync. `FileDetailViewModel` and the File markup are unchanged; only the `Button.folio` style moved, unchanged, into `Styles/Controls.axaml`.
- The ruled strip shows the session's start and end, and the lime now-dot with the current time only while now is inside the session on its date. No countdown, elapsed, remaining, or percentage.

### Screenshot review

Captured at `4403eff` by `HandoffRenderTests.CaptureNoteTabReferenceScreens` and `DeskUiTests.CaptureDeskReferenceScreens` with `BEBOOSTED_SCREENSHOT_DIR` set:

- `week-note-tab-1440x960.png`, `week-note-tab-1280x800.png` (outcome flyout open)
- `daily-note-tab-1440x960.png`, `daily-note-tab-1280x800.png`
- `desk-1440x960.png`, `desk-1280x800.png`, `desk-1100x720.png`

Against mockup C2 (`C2-week-note-tab-outcome-flyout.png`): the `NOTE` tab in folio underlay with a hairline border open at the bottom, rounded top corners, and a mono label, on the session whose task has a note waiting; blocks without one have none; the flyout carries `Where I stopped (optional)`.

Against mockup C1 (`C1-desk.png`): scope line, title, parent and project line; the previous note in a quiet quoted block with `FROM Mon, Aug 10`; MATERIALS with the cited row and its lime-wash `cited` chip above two folios; the reading view on the right; the bottom bar with the ruled strip and now-dot, the checkbox, the outcome button, and the note field. Both columns hold at 1100×720 with no horizontal scroll and nothing under 11 px.

Differences from the mockups:

- The tab sits inside the block's top edge, not above it (the plan's correction), and the block's content steps down under it. The note field heads the flyout rather than following the options (the plan wins). The flyout keeps the shipped controls rather than the frame's radio list.
- The Desk's scope line has no year and is mixed case, per the Copy table; the reused time-range text puts spaces around the en dash (`2:00 – 3:30 PM`). The title is at the display size token (24 px), smaller than the frame draws it. The folio cards are flatter than the frame's stacked paper; the underlay is barely visible, as in Projects.
- On Today rows the Desk action appears as a folder icon among the quiet row actions.

### Not verified

- The flyout-action defect and its fix were not observed in the running app; a live click on `Didn't happen` in the installed app would confirm the defect.
- On Win32, whether closing the flyout restores focus after the Desk's posted focus move was not observed.
- Four flyout actions share the fixed handler but have no real-click test: Remove from calendar, Approve this (Week), Remove from draft, Remove proposal (Today).
- The weekday and month text was exercised only under the en-US culture.

### Design rulings carried forward

See `2026-11-06-reality-loop-progress.md`. The ones later slices depend on:

- Outcomes from rows, blocks, and the Desk all go through `CalendarViewModel.RecordOutcome` and `SetOccurrenceDone`; `RecordOutcome` reports refusals in the calendar's own toast, which the Desk mirrors.
- `ShellViewModel` owns `ActiveDesk`; anything that opens a surface under the Desk closes the Desk first.
- Flyout action buttons that both close their flyout and carry a `Command` must post the close.

## Slice D

Date closed: 2026-11-11
Head verified: `206dabc`
Commits: `eb9a9d8` (D1), `702483b`, `5c382fb` (D2 and its fix round), `206dabc` (D3).

Tasks D1–D3 are implemented: the heuristic's phrase parsers moved to `CapturePhraseParser` in Application with a `Hints` preview, live hint chips with dismissal in `ChatViewModel`, and the composer's chips row and visible lime Send in both the collapsed strip and the expanded panel, with a first-run placeholder. Slice D adds no migration.

### Gate at `206dabc`

Run as separate commands, one at a time, in the foreground.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **961 passed**, 0 failed, 0 skipped. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | PASS: **982 passed**, 0 failed, **10 skipped** (the opt-in screenshot captures). |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0, into the git-ignored `publish\win-x64`. |
| Disposable-profile launch of the published `BeBoosted.exe` | PASS. Fresh scratch `BEBOOSTED_DATA_DIR`; the window appeared after 14.5 s (first launch of a freshly published executable); ran 5 s; **exit code 0**. Log: migrations through `Applied migration 16 session_notes` (the newest; Slice D has none of its own); no warning, error, or fatal lines; no process left behind. The live profile was not touched. |
| Screenshots | Four captures in `docs/implementation/screenshots/D/`, reviewed (below). |

**Baseline for Slice E: `BeBoosted.Tests` 961 passed; `BeBoosted.Desktop.Tests` 982 passed / 10 skipped. Next free migration: 0017.**

### Test counts through the slice

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` | Measured by |
| --- | --- | --- | --- |
| `4403eff` (Slice C gate) | 938 passed | 940 passed / 9 skipped | gate run |
| `eb9a9d8` (D1) | 955 passed | 940 passed / 9 skipped | implementer |
| `702483b` (D2) | 960 passed | 958 passed / 9 skipped | implementer |
| `5c382fb` (D2 after its fix round) | 961 passed | 962 passed / 9 skipped | implementer |
| `206dabc` (D3) | 961 passed | 982 passed / 10 skipped | gate run |

### Review

| Task | Outcome |
| --- | --- |
| D1 | Approved with minors. The move is behavior-preserving (regexes, order, and project matching verbatim); the two parsing tables moved with the same rows. |
| D2 | Approved with minors, then one fix round (`5c382fb`): the preview tag reads the capture-model setting once per keystroke inside the guarded read (a `SqliteException` no longer escapes a binding); dismissing the project chip under a project scope keeps the scoped project; explicit arms in the accessible-name switch. Re-review: addressed. |
| D3 | Approved with minors. |

### Hints as built

- Chips preview the built-in parser over the whole text: at most one per kind, Deadline, Duration, Project. Labels `Fri` / `Today` / `Tomorrow`, the duration formatter's text (`2 h`, joined with a no-break space), and the project name. Accessible names `Deadline Friday, remove`, `Estimate 2 hours, remove`, `Project DECA, remove`.
- Dismissing a chip removes that attribute from every draft the capture produces, before anything is saved, including when auto-add is on (the dismissal is passed into `AiService.ExtractTasksAsync`). A dismissed project falls back to the scoped project, if any. Dismissals clear on any submit.
- The `preview` tag shows only when the capture model is Ollama or Claude and there is at least one chip.
- The first-run placeholder shows until the first capture is sent, then the standing placeholder; a project scope's `Ask about {project}…` still wins while scoped.

### Screenshot review

Captured at `206dabc` by `ComposerUiTests.CaptureComposerReferenceScreens` with `BEBOOSTED_SCREENSHOT_DIR` set:

- `composer-hints-1440x960.png`, `composer-hints-1280x800.png` (expanded panel, DECA sentence, three chips, `preview`)
- `composer-hints-collapsed-1280x800.png` (collapsed strip grown to hold the chips)
- `composer-first-run-1280x800.png` (first-run placeholder on a clean profile)

Against mockup D1 (`D1-composer-hints-send.png`): the input with a lime `Send ↵` of the same height beside it; the `Fri`, `2 h`, `DECA` chips in lime wash with `×` under the input and `preview` in pencil-gray mono at the row's end. No clipping at either size; the collapsed strip grows and the surface above shortens rather than being covered.

Differences from the mockup: chip and button text is at the 11px meta size and the body size (the frame is drawn larger); the ↵ is drawn as a small path icon because none of the bundled fonts has U+21B5; the expanded transcript is empty in the capture.

### Not verified

- Keyboard dismissal of a chip (Tab to `×`, then Enter or Space) works by reading but has no test; the collapsed strip's `preview` tag has no test of its own.
- The hints were exercised only with English text (the parser is English-only by design).

### Design rulings carried forward

- `CapturePhraseParser` is the one home of the capture phrase rules; the heuristic provider and the composer both call it.
- `AiService.ExtractTasksAsync` takes an optional set of dismissed hint kinds and applies it before auto-add.

## Slice E

Date closed: 2026-11-11
Head verified: `1a4ca5d` (gate); captures at `24ab00c`, which only adds the 1100×720 size to the project-sort capture test.
Commits: `f3f27c2`, `5172b89` (E1 and its test fix), `e1805c5`, `e1711f6` (E2 and its test fix), `49e83c7` (E3 part 1), `4eceb0b`, `0d21ccc` (E3 part 2 and its fix round), `9a2eced`, `1a4ca5d` (E4 and its fix round), `24ab00c` (capture size).

Tasks E1–E4 are implemented. A rank chip on Inbox and Today rows opens a flyout that lists the comparisons behind the rank, with Re-rank at the bottom. A weekly project sort writes a project tier that the scheduler uses as a tie-break after rank. The Week view gets a thin bar of scheduled hours per project. The spec (`docs/superpowers/specs/2026-11-10-project-level-sort-design.md`) was approved by the owner on 2026-11-10. Migration 0017 (`project_ranks`) is added.

### Gate at `1a4ca5d`

Run as separate commands, one at a time, in the foreground.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **1009 passed**, 0 failed, 0 skipped. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | First run: 1050 passed, **1 failed**, 13 skipped. The failing test's name was not captured: the output was cut to its last lines. Immediate rerun, no change in between: PASS, **1051 passed**, 0 failed, **13 skipped** (the opt-in screenshot captures). Recorded as an unidentified intermittent failure; see "Not verified". |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0, into the git-ignored `publish\win-x64`. |
| Disposable-profile launch of the published `BeBoosted.exe` | PASS. Fresh scratch `BEBOOSTED_DATA_DIR`; the window appeared after 11.2 s; ran 5 s; **exit code 0**. Log: `Applied migration 17 project_ranks` (after 1–16); no warning, error, or fatal lines; no process left behind. The live profile was not touched. |
| Screenshots | Twelve captures in `docs/implementation/screenshots/E/`, reviewed (below). |

**Baseline for Slice F: `BeBoosted.Tests` 1009 passed; `BeBoosted.Desktop.Tests` 1051 passed / 13 skipped. Next free migration: 0018.**

### Test counts through the slice

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` | Measured by |
| --- | --- | --- | --- |
| `206dabc` (Slice D gate) | 961 passed | 982 passed / 10 skipped | gate run |
| `f3f27c2` (E1) | 973 passed | 982 passed / 10 skipped | implementer |
| `e1805c5` (E2) | 974 passed | 1000 passed / 11 skipped | implementer |
| `49e83c7` (E3 part 1) | 1009 passed | 1001 passed / 11 skipped | implementer |
| `e1711f6` (E2 test fix) | 1009 passed | 1002 passed / 11 skipped | implementer |
| `4eceb0b` (E3 part 2) | 1009 passed | 1026 passed / 12 skipped | implementer |
| `0d21ccc` (E3 part 2 fix) | 1009 passed | 1028 passed / 12 skipped | implementer |
| `9a2eced` (E4) | 1009 passed | 1046 passed / 13 skipped | implementer |
| `1a4ca5d` (E4 fix) | 1009 passed | 1051 passed / 13 skipped | gate run |

### Review

| Task | Outcome |
| --- | --- |
| E1 | Approved with minors, then a test-only fix (`5172b89`): the ordering tests now use an insertion-order stub, so they check the service's own sort rather than the SQLite repository's. |
| E2 | Approved with minors, then a test-only fix (`e1711f6`): the Inbox trail reads the navigated week, not the clock's week. |
| E3 part 1 | Approved with minors. `ComparisonSessionTests` 19 of 19 pass with no edit to that file. |
| E3 part 2 | Changes required: after a failed save, the sentence said "Try again." but every control was dead. Fixed in `0d21ccc` (the last question comes back, and answering it saves once); re-review approved with minors. The 29 existing Priority Sort tests pass unedited, and the task-sort captures are byte-identical before and after. |
| E4 | Approved with minors, then one fix round (`1a4ca5d`): the row is the same height with and without the bar (26 px both, measured; it was 32 with the bar); the bar clears at the start of each reload, so a failed read leaves it empty; accessibility asserted through the automation peer; tie-break, missing-project and single-read tests. Re-review approved. |

### As built

- **Rank flyout.** Heading `Why #{n} · Today` / `This week` for the current period, the short date or `Week of {MMM d}` for a navigated one. Rows are `Above`, `Tied with`, `Below`, then by title; tied rows carry a lime-wash bar. The trail is read when the flyout opens. A ranked task with no trail shows `Placed from an earlier sort; no comparisons this time.` Re-rank closes the flyout (posted) and opens the existing re-rank session.
- **Project sort.** `Sort projects` / `Re-sort projects` under the Week header, Week only. Enabled when no sort is open, at least two projects have an open task, and something is new since the week's saved order. Prompt and status are verbatim. Cards show the project name with an accent edge and `{n} open tasks · {6 h} scheduled`. Escape writes nothing. Completing writes once (decisions and ranks in one transaction) and reloads once. A storage failure shows `Couldn't save the project order — nothing was changed. Try again.` and keeps the previous order. Opening a sort closes the Desk.
- **Scheduler.** Order is rank → project tier → deadline → (unranked only) shortfall → created. The tier never moves a ranked task past a task of another rank. When the tier decided a placement, the Why line reads `{Project} protected this week` or `{Project} advancing this week`.
- **Allocation bar.** Scheduled local session minutes in the visible week, any outcome, excluding external events and proposals. Segments run by minutes, `No project` last in graphite. Mono labels show only where they fit. Accessible name `Scheduled hours by project: DECA 6 hours, Thesis 4 hours, Lab 2 hours, no project 2 hours`. Hidden on Today and on an empty week. No total, percentage or target.

### Screenshot review

Captured at `24ab00c` with `BEBOOSTED_SCREENSHOT_DIR` set (`RankFlyoutTests.CaptureRankFlyoutScreens`, `ProjectSortUiTests.CaptureProjectSortScreens`, `WeekAllocationUiTests.CaptureWeekAllocationScreens`):

- `rank-flyout-1440x960.png`, `rank-flyout-1280x800.png`, `rank-flyout-today-1280x800.png`
- `project-sort-1440x960.png`, `project-sort-1280x800.png`, `project-sort-1100x720.png`, `project-sort-result-1280x800.png`
- `project-sort-week-1440x960.png`, `project-sort-week-1280x800.png`, `project-sort-week-1100x720.png`
- `week-allocation-1440x960.png`, `week-allocation-1280x800.png`

Against mockup E1 (`E1-inbox-rank-flyout.png`): the Inbox drawer with the `#2` chip's flyout, heading `Why #2 · This week`, rows `Above Email Ms. Rivera`, `Tied with Read 1 paper` (lime-wash bar), `Below Draft §2.1`, and Re-rank across the bottom. The Today capture shows the same flyout from the row's priority marker.

Against mockup E2 (`E2-project-sort-allocation-bar.png`, whose January dates were never regenerated):
- **Top half.** The prompt (wrapped onto two lines; one line overflows the 760 px prompt width), two cards with the name large and mono metadata, `Too tough to decide [T]`, the mono status line, and the lime progress strip. It holds at 1100×720 with no clipping.
- **Differences, all from reusing the task-sort surface.** The status sits top-right rather than under the tie button. The progress strip runs along the window's bottom. The cards keep their `←` / `→` hints. The accent is a 4 px edge stripe inside the card rather than a full accent border, so the task card's style is unchanged.
- **Result stage.** `Protect now` / `Advance next` with `#1 DECA`, `#2 Thesis`; its status reads `1 comparisons` (deferred).
- **Bottom half.** The bar runs end to end in the project accents with `No project` last in graphite and the labels under each segment's start. It sits in the header row above the day headers, with `Sort projects` at its right, rather than below the day headers as the mockup draws it.

No clipping or horizontal overflow at any size; nothing under 11 px.

### Not verified

- The Desktop suite failed one test on its first gate run and passed in full on the immediate rerun; which test failed is unknown at the gate. Identified and fixed afterwards: see "The intermittent Desktop failure (follow-up, 2026-11-12)" below.
- Keyboard focus does not move onto a card when either sort opens (the task sort behaves the same way, and this predates the slice); arrow keys work once focus is inside.
- The bar's row height was measured at scale 1 only; at 150% and 200% it is reasoned, not measured.

### Design rulings carried forward

- The tier used for any draft is the week's (`PlanningPeriod.ForWeek` of the draft's start), for Week, Today and the B4 re-slot alike.
- A week's project sort cannot be redone when nothing is new: the action is disabled, as the spec's Re-sort paragraph says. The spec's Known limitations do not list it; it is recorded here and in the progress file as a limitation.
- Both sorts render through one `PrioritySortView` bound to `SortSurfaceViewModel`; a third sort would add a card type and a template, not a view.

### The intermittent Desktop failure (follow-up, 2026-11-12)

The owner asked for two more standalone runs of `BeBoosted.Desktop.Tests` with `--logger trx` before F1, and a fix if it failed again. At `865a087` (Slice E code unchanged since the gate):

| Run | Result |
| --- | --- |
| 1 | PASS, 1051 passed / 13 skipped (1 m 8 s). |
| 2 | **FAIL**, 1050 passed, 1 failed / 13 skipped (5 m 4 s): `UnifiedTaskUiTests.WeekHeaderClick_DoesNotOpenNewTask`, reported as `[Test Case Cleanup Failure] InvalidOperationException: The calling thread cannot access this object because a different thread owns it`, thrown from `DefaultRenderLoop.Add` → `Dispatcher.UIThread.VerifyAccess()` inside `HeadlessUnitTestSession.EnsureIsolatedApplication()` → `AppBuilder.SetupUnsafe()`. The test's own body was not what failed. |

**Cause** (read in the Avalonia 12.1.1 source):
1. Between tests, the headless session resets the dispatcher's global state, which clears `Dispatcher.UIThread`.
2. The next `Dispatcher` constructed, on any thread, becomes `UIThread` (`s_uiThread ??= this`).
3. Every `AvaloniaObject` reads `Dispatcher.CurrentDispatcher`, which constructs a dispatcher for the calling thread.
4. Plain `[Fact]` tests run in parallel on pool threads beside the headless session. Since E4, every `CalendarViewModel.Reload` builds the allocation segments with `ProjectsViewModel.BrushFor`, a `new SolidColorBrush`.
5. A reload landing just after a reset made a pool thread the "UI thread", so the next UI test's setup threw.

Before E4, `BrushFor` ran only from lazy `AccentBrush` getters that bindings read on the UI thread. This is why the failure arrived with Slice E.

**Fix** (`7437a6c`; review approved with minors, one taken in `6649744`: the test keeps the rig alive past the check): `BrushFor` returns an `ImmutableSolidColorBrush`, which is not an `AvaloniaObject` and belongs to no thread. It was red first: the new `WeekAllocationTests.Reload_OffTheUiThread_GivesThatThreadNoDispatcher` reloads on a dedicated thread and asserts that thread got no dispatcher. It failed before the change and passes after.

**After the fix**: format clean, build 0 warnings / 0 errors, and two full standalone Desktop runs with TRX. Both PASS, **1052 passed / 13 skipped** (5 m 25 s and 5 m 15 s, the slow, loaded pace of the failing run). A temporary first-chance diagnostic, never committed, logged nothing during either run.

The failure rate before the fix was about one in three runs, so two clean runs support the fix but do not prove it. The deterministic test is what shows the mechanism is gone. TRX files are kept in the session scratchpad, not the repository.

**Baseline for Slice F, revised: `BeBoosted.Tests` 1009 passed; `BeBoosted.Desktop.Tests` 1052 passed / 13 skipped.**

## Slice F

Date closed: 2026-11-12
Head verified: `0334fa3`. The code is at `2b54197`; the commit after it is docs only.

Commits:
- F1: `954fd9c`
- F2: `0b64f99`
- F3a: `2cc0e47`, plus its fix `d98ab90`
- F3b: `fe3472a`, plus its fix `1146b36`
- F4a: `3e15c45`, plus its fix `525a2bb`
- F4b: `f3ac320`, plus its fix `7d71503`
- F4c: `bb425c8`, plus its fix `84104a8`
- F4d: `fe4fd21`, plus its fix `2b54197`
- Before F1: `7437a6c` and `6649744`, the fix for the Slice E flake.

The spec is `docs/superpowers/specs/2026-11-11-margin-questions-design.md`. The owner approved it on 2026-11-12: all seven decisions as recommended, plus five amendments folded in at `865a087`.

Tasks F1–F4 are implemented:
- **Margin questions.** Select a passage in a note and choose **Ask about this**. The answer is saved beside the passage as an anchored `ai_answers` row. The passage keeps a lime wash. The annotation is marked Needs review when its note changes, and it can be removed.
- **Folder-linked File.** A File can mirror a folder on this computer, with the same shape as the Drive mirror. Both run through a shared sync core, with Drive as an adapter.
- **Migrations:** 0018 `answer_anchors` and 0019 `linked_source_kind`.

### Gate at `0334fa3`

Each check ran as a separate command, one at a time, in the foreground, with the full output kept as TRX.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **1167 passed**, 0 failed, 0 skipped. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | PASS on the first run: **1215 passed**, 0 failed, **15 skipped** (the opt-in screenshot captures). |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0. The output is in `src/BeBoosted.Desktop/bin/Release/net10.0/win-x64/publish/`. The git-ignored `publish\win-x64` copy is from an older run and was not used. |
| Disposable-profile launch of the freshly published `BeBoosted.exe` | PASS. The window appeared after 6.7 s, ran 5 s, and the app exited with **code 0**. Details below the table. |
| Screenshots | Six captures in `docs/implementation/screenshots/F/`, reviewed below. |

The launch check ran against a fresh scratch `BEBOOSTED_DATA_DIR`:
- The log shows `Applied migration 18 answer_anchors` and `Applied migration 19 linked_source_kind`, after migrations 1–17.
- The log has no warning, error, or fatal lines.
- The scratch folder was deleted afterwards, and the live profile was not touched.

**Baseline for Slice G:**
- `BeBoosted.Tests`: 1167 passed.
- `BeBoosted.Desktop.Tests`: 1215 passed / 15 skipped.
- Next free migration: 0020.

### The Slice E intermittent failure

It was found and fixed before F1. See "The intermittent Desktop failure (follow-up, 2026-11-12)" under Slice E. Since `7437a6c`, every full Desktop run has passed first time: the two follow-up runs, the F4c controller run, the F4d runs, and this gate.

### Test counts through the slice

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` | Measured by |
| --- | --- | --- | --- |
| `1a4ca5d` (Slice E gate) | 1009 passed | 1051 passed / 13 skipped | gate run |
| `7437a6c` (flake fix) | 1009 passed | 1052 passed / 13 skipped | controller |
| `954fd9c` (F1) | 1023 passed | 1052 passed / 13 skipped | implementer |
| `0b64f99` (F2) | 1048 passed | 1052 passed / 13 skipped | implementer |
| `d98ab90` (F3a + fix) | 1050 passed | 1101 passed / 13 skipped | implementer |
| `1146b36` (F3b + fix) | 1050 passed | 1124 passed / 14 skipped | implementer |
| `525a2bb` (F4a + fix) | 1113 passed | 1124 passed / 14 skipped | implementer |
| `7d71503` (F4b + fix) | 1113 passed | 1187 passed / 14 skipped | implementer, reviewer |
| `bb425c8` (F4c) | 1143 passed | 1187 passed / 14 skipped | implementer, controller |
| `84104a8` (F4c fix) | 1154 passed | not run (no Desktop change) | implementer |
| `2b54197` (F4d + fix) | 1167 passed | 1215 passed / 15 skipped | implementer |
| `0334fa3` (gate) | 1167 passed | 1215 passed / 15 skipped | gate run |

### Review

| Task | Outcome |
| --- | --- |
| F1 | Approved with minors. Citation order is not persisted; ruled at F3. |
| F2 | Approved with minors. Passage scoring runs one query per term, synchronously, so F3 runs the ask off the UI thread. |
| F3a | Approved with minors, then one fix round (`d98ab90`): a test that placement uses the offset first, the pin guard compares by reference, and culture and tie-break tests. Re-review approved. |
| F3b | Approved with minors, then one fix round (`1146b36`): `Asking…` moved into the field's right-hand content, focus returns after a failed ask, a note-switch test, peer-checked accessible names, the chip gap, and windows closed. Re-review approved. |
| F4a | Changes required, then one fix round (`525a2bb`). A Drive row with a NULL `link_kind` (which a pre-0019 build can still write) was read as an ordinary File, so its next Update would have erased the link. The read rule was amended, and folder paths are now stored as given. Re-review approved. |
| F4b | Approved with minors, then one fix round (`7d71503`). Stream-suffixed names are refused (`a.exe::$DATA` did launch), and the launched path is tested. Re-review approved. |
| F4c | Changes required, then one fix round (`84104a8`). See the note below the table. Re-review approved. |
| F4d | Changes required, then one fix round (`2b54197`). A refused folder pick was most likely invisible, because the modal picker closes the flyout; refusals now go to the notice bar. Also a composition test, and the Desk chip and badges. Re-review approved. |

F4c review in detail:
- The reviewer compared the Drive refactor line by line and found it changed no Drive behavior, so the Drive-sync stop condition did not apply.
- The folder reader now shares files with other apps' writers and bounds its reads.
- An unreadable child keeps its row, so answers anchored to it survive.
- Real junction and ACL tests were added, plus six Drive regression tests in a new file.

Every existing test under `tests/BeBoosted.Tests/Drive/` passed **unedited** through F4c: 129 before, 129 after. The six regression tests are in a new file.

### As built

- **Anchors.** Migration 0018 adds:
  - `anchor_resource_id`, a foreign key to `resources` with cascade;
  - `anchor_text` and `anchor_offset`;
  - an index;
  - the trigger `trg_ai_answers_drop_provenance`.

  Deleting a note removes its answers, their provenance, and their sources. Remove deletes the provenance; the trigger then has nothing left to do (tested). The note is identified by the anchor column, not by its position in the source list.
- **Asking.** `AiService.AskAboutPassageAsync(projectId, note, passage, offset, question)` takes the note as the view rendered it.
  - An over-long passage is refused with the spec sentence. A wrong kind, a blank question or passage, or a mismatched offset raises `ArgumentException`.
  - Provenance and answer are written in one transaction.
  - The heuristic ranks by the question's terms; the passage's terms only break ties (owner amendment).
  - The router passes passage questions to the heuristic.
- **Margin.** The note is a `SelectableTextBlock` with lime-wash runs.
  - **Ask about this** sits in the header row and the context menu. Selecting text never reflows the note (owner amendment).
  - The 280 px column appears on pin.
  - Cards are placed level with their passage's first line using text-layout positions; the fallback was not needed.
  - Citations are ordered by title, and `Open source` opens the first one.
  - The ask runs off the UI thread through the Projects guard.
- **Open path.** `ResourceOpener` is the only code that turns a resource into a launch.
  - Folder items open by local path and never through `OpenUrl`.
  - These offer `Show in folder` only, never Open: executables (the owner's 11 extensions), names with trailing dots or spaces, and stream-suffixed names.
- **Folder sync.** `LinkedSyncPlanner` and `LinkedSyncApply` form the core; `DriveSyncPlanner` and `DriveSyncService` are adapters over it. `LocalFolderSource`:
  - skips hidden and system entries and reparse points;
  - indexes `.txt` and `.md` files up to 1 MB, opened read-only and shared with writers;
  - keeps the rows of unreadable children;
  - records `SourceMissing` or `NoAccess` and keeps the list.

  Nothing is written to the folder.
- **Folder File UI.**
  - `Link a folder on this computer` opens a folder picker; a root that is inside, or contains, the data directory is refused.
  - The File shows a `FOLDER` badge, four status states, and the folder versions of the guard sentence and delete prompt.
  - Folder items get a panel with `Open` and `Show in folder`.
  - The File syncs on open (throttled) and with Sync now.

### Screenshot review

Captured at `0334fa3` with `BEBOOSTED_SCREENSHOT_DIR` set, from `MarginQuestionsUiTests.CaptureMarginQuestions` and `FolderLinkedFileUiTests.CaptureFolderLinkedFile`:
- `margin-questions-1440x960.png`, `margin-questions-1280x800.png`, `margin-questions-pinned-1280x800.png`
- `folder-linked-file-1440x960.png`, `folder-linked-file-1280x800.png`, `folder-linked-file-missing-1280x800.png`

**Margin questions, against mockup F1 (`F1-margin-questions.png`).**

Matches the mockup:
- the passage `the fire motif returns at Thornfield,` in lime wash, with its card level with it;
- the mono `NOV 6` header and its rule, the answer, the lime citation chip;
- `Open source` / `Remove` in mono gray;
- the question field at the column's foot, with no idle button.

Differences:
- The pane sits inside the File view, with its title row, meta line, and `Ask about this` at the right.
- The note is set in the reading serif, as the existing pane is; the mockup draws a sans.
- The card's border and corners are slightly lighter than drawn.
- At 1280 the field sits below the fold until the pane is scrolled.
- The list/pane split is 1 : 2 while the column shows. This is a controller ruling: the note was 128 px wide at 1280 beside a 280 px column.

The pinned capture keeps the pinned passage highlighted, with the field focused.

**Folder-linked File.** There is no mockup; the reference is the Drive-linked File UI.
- `FOLDER` sits where `DRIVE` does, and the status reads `Synced just now`.
- A top-level subfolder is a group (`Week 1`), a deeper file shows `Week 1 / Labs`, and root files are loose.
- Chips show the file extension.
- A selected `.md` shows its relative path, `Open`, and `Show in folder`, with no `Open in browser`.
- The missing-folder capture shows `Folder not found — it was moved or deleted.` and keeps the list.

No clipping or horizontal overflow at any size, and nothing under 11 px.

### Not verified

- The real folder picker was not driven in a running app. Refusals now reach the notice bar whether or not the flyout survives the picker.
- OneDrive:
  - online-only placeholders are listed, not skipped, because no reparse flag is visible to the app;
  - whether indexing an online-only `.txt` or `.md` makes the OneDrive client download it was not observed, because the client was not running.
- A folder that stays unlistable keeps its stored rows, and the File reads Synced. Deletions inside it are hidden until it can be read (F4c review N2).
- The data-directory check misses an 8.3 short name or a symlink spelling of the directory.
- Card placement and the 1 : 2 split were measured at scale 1 only.

### Design rulings carried forward

- A view model never constructs an `AvaloniaObject`. Plain tests run view models on pool threads beside the headless session; see the Slice E follow-up.
- Every launch of a resource goes through `ResourceOpener`, and a new surface binds to its `CanOpen` / `CanReveal`.
- A linked File's rows are never removed because of a read failure, since anchored answers cascade with them.
- A Drive File row with a NULL `link_kind` reads as Drive.

## Slice G

Date closed: 2026-11-12
Head verified: `23288fd`.

Commits:
- Spec: `d33537d`, with the owner's conditions folded in at `b672e14`.
- Owner rulings applied before G1: `5b3e019`, `964fd7c`, `0f8f941`, `d6e0559`.
- G1: `7b7ee1a`, plus its fix `420eb59`
- G2: `f9e7e00`, plus its fix `da03438` and the controller's follow-up `f12ef81`
- G3: `5022ac3`, plus its fix `23288fd`

The spec is `docs/superpowers/specs/2026-11-12-horizon-drawer-design.md`. The owner approved it on 2026-11-12: all five decisions as recommended, with four conditions and one clarification.

Tasks G1–G3 are implemented:
- **The Horizon.** A drawer of eight Monday-start weeks from the visible week, opened from a chip in the calendar header (`Wk 45 · 6 deadlines`) or with `Ctrl+Shift+H`. Each deadline is its own line: title, project chip, a tick at its weekday, and Slice B's coverage rule. Clicking a title opens the whole-task editor.
- **Moving a deadline.** Dragging a line to another week moves the deadline to the same weekday there. A toast offers `Undo`; `Ctrl+Z` does the same.
- **One undo list.** Approvals and deadline moves are both `IUndoEntry` entries on one stack, which Slice H's session ledger builds on.
- **Migrations:** none.

### Gate at `23288fd`

Each check ran as a separate command, one at a time, in the foreground.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **1184 passed**, 0 failed, 0 skipped. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | PASS on the first run: **1422 passed**, 0 failed, **18 skipped** (the opt-in screenshot captures). TRX kept. |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0. |
| Disposable-profile launch of the freshly published `BeBoosted.exe` | PASS on the second run: the window appeared after 1.5 s, ran 5 s, and the app exited with **code 0** (6.9 s in all). Details below the table. |
| Screenshots | Seven captures in `docs/implementation/screenshots/G/`, reviewed below. |

The launch check, against a fresh scratch `BEBOOSTED_DATA_DIR` each time:
- **First run:** the first start of the new build was slow. Migrations were logged 7 s after the process started, so there was no window to close at the 5 s mark. The instance was closed afterwards through its window and exited with code 0.
- **Second run:** the script waited for the window, then 5 s, then closed it. Exit code 0.
- Both logs show migrations 1–19 applied, ending with `Applied migration 19 linked_source_kind`. Slice G adds none.
- Neither log has a warning, error, or fatal line.
- Only the instance started from the publish folder was closed (matched by its path). The scratch folders were deleted afterwards, and the live profile was not touched.

**Baseline for Slice H:**
- `BeBoosted.Tests`: 1184 passed.
- `BeBoosted.Desktop.Tests`: 1422 passed / 18 skipped.
- Next free migration: 0020.

### Test counts through the slice

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` | Measured by |
| --- | --- | --- | --- |
| `0334fa3` (Slice F gate) | 1167 passed | 1215 passed / 15 skipped | gate run |
| `d6e0559` (owner rulings before G1) | 1184 passed | 1302 passed / 15 skipped | controller |
| `7b7ee1a` (G1) | 1184 passed | 1336 passed / 15 skipped | implementer |
| `f9e7e00` (G2) | 1184 passed | 1360 passed / 16 skipped | controller (the implementer's run was killed for memory) |
| `420eb59` (G1 fix) | 1184 passed | 1365 passed / 16 skipped | implementer |
| `da03438` (G2 fix) | 1184 passed | 1 failed | controller (the implementer's run was killed for memory) |
| `f12ef81` (tick columns) | 1184 passed | 1376 passed / 16 skipped | controller |
| `5022ac3` (G3) | 1184 passed | 1401 passed / 17 skipped | implementer |
| `23288fd` (G3 fix) | 1184 passed | 1422 passed / 18 skipped | implementer, then this gate |

The one failure at `da03438` was real: after the label column changed width, the weekday tick sat 1.4px off its place. `f12ef81` fixes it by giving the lines a fixed 245px column, seven whole 35px weekday columns.

### Review

Every task had an independent review of its diff, and a scoped re-review of its fix.

| Task | First verdict | What the fix round changed | Re-review |
| --- | --- | --- | --- |
| G1 | Approved with minors | A failed Horizon read is logged and stays quiet at all three reload sites; tests for the inclusive lower bound, the id tie-break and the chip's notifications. | Approved |
| G2 | Changes required | `Ctrl+Shift+H` and the chip are off while the task editor or a sort is open (it used to open the drawer behind them); focus falls back to a visible control; week labels in the primary ink. | Approved |
| G3 | Changes required | A deadline can be moved only while the Calendar section shows (elsewhere the move had no toast); a press whose release is lost no longer leaves a drag armed; `Ctrl+Z` is off while the task editor or a sort is open; a long notice wraps inside the toast; a drop that writes nothing reloads the Horizon; 21 more tests. | Approved with minors |

The G3 reviewer compared approval undo line by line with the code before G3 and found it unchanged on every path that succeeds. The twelve approval-undo and toast test classes pass unedited, 172 passed and 3 skipped before and after.

### As built

- **Chip and shortcut.** The chip reads `Wk {n} · {k} deadlines` (`1 deadline`, `no deadlines`). Both are off while the task editor, the task sort or the project sort is open.
- **Weeks.** Eight weeks from the visible week's Monday. A deadline before that Monday is left out; an overdue one earlier in the current week still shows in week 1.
- **Width.** The drawer is 440px: 165px of week label and a fixed 245px of lines.
- **Reloads.** On every data change, on a change of visible date or view, and on open. A failed read is logged and the drawer keeps what it last showed.
- **The move.** Same weekday in the target week. A drop on the deadline's own week, or one that would land before today, does nothing. The write goes through the guard; one reload and one announcement.
- **Where it works.** Only while the Calendar section is showing. Over Projects and Settings the drawer opens, scrolls and opens the editor, and a drag does nothing.
- **Undo.** The entry holds the task id and the two dates. Undo re-reads the task and restores only the date. If the task is gone, complete, or its deadline has changed, it refuses with `That deadline has changed since, so the move can't be undone.` and the entry leaves the list. After a storage failure the entry stays for a retry.
- **Toast.** Its button is named `Undo`. While the Horizon is open the toast centres in the room left of the drawer, and a long notice wraps.
- **Drag payload.** Its own format, `beboosted-deadline`. The Week grid ignores it, and an Inbox task dragged over the Horizon does nothing.

### Screenshot review

All seven were regenerated at `23288fd` and looked at. The mockup is `docs/design/mockups/reality-loop/G1-horizon-drawer.png`.

| Capture | What it shows | Against the mockup |
| --- | --- | --- |
| `horizon-1440x960.png` | Eight weeks; WK 45 on the lime chip; six deadlines, each on its own line with its tick; the coverage rule under `Draft §2.1`; `—` on the four empty weeks. | The mockup draws one rule per week with titles at their ticks. The owner's condition replaced that with one line per deadline, so two deadlines on neighbouring days never collide. Labels, chip, tick and coverage rule match. |
| `horizon-1280x800.png` | The same at the middle size; all eight weeks fit. | As above. |
| `horizon-1100x720.png` | The same at the smallest size; the drawer scrolls, with WK 52 below the fold. | As above. |
| `horizon-with-inbox-1100x720.png` | The Inbox and the Horizon open together. They do not overlap; about 200px of calendar shows between them. | The owner's fourth condition. No mockup. |
| `horizon-empty-1280x800.png` | `No deadlines in the next eight weeks.` and the chip `Wk 45 · no deadlines`. | Matches the copy table. |
| `horizon-drag-1280x800.png` | A drag in progress: a dashed chip `Draft §2.1 · Thesis` over a dashed tick at Friday in WK 47, lined up with the Friday tick in WK 45. | The mockup's ghost hangs on the week's shared rule. Here it sits in a strip at the top of the week, which grows by the ghost's height while the drag is over it. |
| `horizon-toast-both-drawers-1100x720.png` | Both drawers open with `Deadline moved to Wed, Dec 2` and `Undo`, clear of both. | No mockup. Added for the review's finding on the toast. |

### Not verified

- **The real Windows drag.** No test runs the operating system's drag loop; the tests replace it and drive the drop targets through Avalonia's own hit-testing. One live check with the installed build is still owed: drag one deadline to another week, and press on a line and then Alt+Tab away.
- **200% scaling.** The captures are at 100%.
- **Screen readers.** Accessible names are asserted through automation peers, not heard.

### Limitations

- A deadline cannot be moved from the keyboard (the spec's own limitation); the editor's deadline field is the route.
- A deadline cannot be moved while Projects or Settings is showing.
- The drawer does not scroll during a drag. At the smallest window a week below the fold takes two drags, or the editor.
- An approval whose undo can no longer succeed (its draft was discarded) stays on top of the undo list, and `Ctrl+Z` cannot reach a deadline move under it until the next plan draft clears it. Slice H's per-row Undo removes this.
- `Ctrl+Z` after the toast has gone undoes the newest entry with nothing on screen naming it, as it already did for approvals.
- `Ctrl+Z` no longer undoes anything while the task editor or a sort is open. Before G3 it could undo an approval from a non-text control there.
- At 1100×720 with both drawers open, a full Inbox, and the composer's hint row showing, the Inbox covers the toast's text and the left third of `Undo`. `Ctrl+Z` still works.
- The expanded chat covers the toast.

### Design rulings carried forward

- The owner's conditions: one line per deadline; undo re-reads the task; the stack is `IUndoEntry`; the Horizon-with-Inbox capture.
- The controller's rulings, reported to the owner: a failed Horizon read is silent; the Horizon cannot be toggled behind the editor or a sort; moves only on the Calendar section; a storage failure keeps a deadline undo entry for a retry; a stale drop writes nothing and reloads the Horizon; the toast re-centres beside the open Horizon; `Ctrl+Z` stands aside under the editor and the sorts.

## Slice H

Date closed: 2026-11-16
Head verified: `7d47a18`.

Slice H has no spec stop. Its rulings came from the owner on 2026-11-12, 2026-11-13 and 2026-11-14 (progress file, "Owner rulings"), and every task's brief, report, review and fix round is in the controller's workspace.

Commits, by task (each fix round reviewed again before the task counted as done):
- H1, skip or move one occurrence: `b8bf6a5` (H1a, storage, migration 0020), `2cb0342` (H1b), `4476c3a` + `43a9110` (H1c), `f7bd5fc` + `7279e43` (H1d), `defe898` (H1e).
- H2, swap or push on drop: `71ad215` + `65d0a73` (H2a), `2383edd` + `7352f8b` + `8ea63b4` (H2b).
- H3, the session ledger: `a5af745` + `4349830` (H3a), `cd6279d` + `f7bd989` (H3a-O1), `9548f18` + `4863738` + `c3f0448` + `6dc7b14` (H3b), `5950735` + `d35eb40` (H3c), `9755f64` + `d2d592e` (H3d), `7d47a18` (H3e).
- H4, compact Week cards and date fields: `95c6904` + `7632751` + `dc09b7c` (H4), `773c632` + `98d590a` (H4c).
- H5, the keyboard path through date and time pickers: `106648c` + `654294a` + `01f46a5`.
- H6, two owner rulings: `6d47116` + `dd8cc89` + `8278568`.
- Launch-path rulings made during the slice: `e0b7db8`, `0dc49c7`, `cdf4662`, `def09fb`, `97c6408`, `f652670`.

What Slice H delivers:
- **One occurrence of a repeating session** can be skipped, moved or restored, from the session editor, Today and the Week grid, without touching the rest of the series. Today, Projects, coverage and calibration follow the change.
- **Swap or push on drop.** Dropping a session onto another offers `Swap with …`, `Push … later` and `Keep the overlap`; a push moves a chain in one transaction and refuses past midnight. Inbox drops offer Push and Keep the overlap.
- **The session ledger.** One list of the session's last 50 undoable changes, in the owner's words, read by the toast, `Ctrl+Z` and a drawer, `This session`, on `Ctrl+Shift+L`. Every change in the owner's list is recorded on every surface, and its undo puts back exactly what it changed, deleted tasks included, with the same ids. A change that can no longer be undone says so and leaves the list; a refusal that can clear (another draft open, a task completed since) keeps its entry. A change that changes nothing writes nothing, so it never stales the one before it.
- **Compact Week cards** under 44px or three-way overlaps, with a tooltip; on a squeezed block the checkbox and `…` never give way and chips drop whole (the owner's option A). Date fields read `MMM d, yyyy`.
- **The keyboard** reaches every column of every date and time picker, and Escape closes only the picker.
- **The launch path** opens only 29 known file types from a mirror, starts Explorer by its full path, and keeps paths, addresses and platform words out of notices and logs.
- **Migrations:** 0020 `occurrence_exceptions`.

### H1: six wrong writes that never left the branch

Between `f7bd5fc` (H1d) and `defe898` (H1e) a user could move or skip one occurrence from the session editor or the Week grid, while Today and Projects still read an occurrence by the date it was shown on. The H1d review listed thirteen things that were wrong there until H1e. Six of them wrote wrong data:

1. **Today, tick.** Ticking a moved occurrence's row, on a day its series also occurs on, completed that day's own occurrence, with its ledger row and note.
2. **Today, untick.** Unticking a moved, completed row there removed the day's own occurrence's completion, ledger row and note.
3. **Today, Desk.** The Desk opened from a moved row there opened the day's own occurrence, and wrote to it.
4. **Projects, circle.** The circle on a moved occurrence's row there completed the day's own occurrence.
5. **Projects, editor.** The row opened the session editor on the shown date, so Skip, Move and Complete landed on the day's own occurrence.
6. **Projects, skipped.** Today's skipped occurrence still had a live circle, and ticking it stored a completion and a ledger row for a skipped occurrence.

**All six lived only in unreleased code.**
- Each needs a moved or skipped occurrence, and no build before `f7bd5fc` could create one. At `13a3475`, the commit the installed 1.1.0 build comes from, there is no `occurrence_exceptions` table, no service method and no UI for one: `git grep` under `src` at that commit for `occurrence_exceptions`, `MoveOccurrence`, `SkipOccurrence` and `OccurrenceException` finds nothing.
- `defe898` fixed all six. Each has a test on the case that exposed it, an occurrence moved onto a day its series already occurs on, and the H1e review confirmed each test fails without its fix.
- Nothing was installed between the two commits. No install has been made during this program.

### A related defect that is in the installed 1.1.0 build

Found while checking the above. It is not one of the six.

- **Since** `4f16144` (2026-09-12), on the Week grid, by keyboard.
- **What happens:** pressing Enter on a repeating occurrence that is not the first of its series in the visible week completes it correctly. Focus then moves to the series' first block in that week, because focus was restored by session id alone. A second Enter completes that occurrence too, unless it is already done.
- **In the installed app:** it is visible when it happens (another block's circle fills and the focus ring moves), and unticking that circle reverses it.
- **Fixed on this branch** by `7279e43`: focus is remembered by session id and original date, with real-key tests. It ships with 1.2.0.
- The owner was told on 2026-11-13, before H2b.

### Two more defects that are in the installed 1.1.0 build

Both were found by this slice's reviews, fixed on this branch, and ship with 1.2.0. The owner was told when each was found.

- **Escape in a whole-task editor's date picker discarded the whole editor.** In the installed build, Escape inside the open Deadline (or a session's date or time) picker reached the window's Escape binding and closed the editor, discarding every unsaved edit with no prompt. Fixed in `654294a` (H5): Escape closes only the picker and returns focus to its field, with real-key tests on all four fields.
- **Undoing an approval deleted a session that had an outcome since.** At `13a3475`, `PlanningService.UndoApproval` deleted the sessions an approval created without checking whether one had since been marked Done, Needs more time or Didn't happen; the database deleted its outcome record and note with it. In the installed build it could be reached only while the approval's toast still showed (1.1.0 has no `Ctrl+Z` for approvals). Fixed in `cd6279d` (H3a-O1): the undo is refused with its existing sentence, "A calendar block no longer matches its approval — it can't be reverted.", with SQLite tests for all three outcomes.

### Gate at `7d47a18`

Each check ran as a separate command, one at a time, in the background, with nothing else building. Logs and TRX files are in the controller's scratchpad (`gateH`).

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **1530 passed**, 0 failed, 0 skipped. TRX kept. |
| `dotnet test tests/BeBoosted.Desktop.Tests` | PASS on the first run: **2112 passed**, 0 failed, **25 skipped** (the opt-in screenshot captures). 8 m 15 s. TRX kept. |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, exit 0, no warnings. |
| Disposable-profile launch of the freshly published `BeBoosted.exe` | PASS on the first run: the window appeared after 5.6 s (the gate waits up to 60 s, owner 2026-11-13), ran 5 s, closed through its window, and the app exited with **code 0** (11 s in all). |
| Screenshots | 16 captures in `docs/implementation/screenshots/H/`, reviewed below. |

The launch check ran against a fresh scratch `BEBOOSTED_DATA_DIR` under the temp folder (the script refuses a folder inside `%LOCALAPPDATA%\BeBoosted`):
- The log shows migrations 1–20 applied, ending with `Applied migration 20 occurrence_exceptions`.
- It has no warning, error or fatal line.
- The scratch folder was deleted afterwards; the live profile was not touched.

**Baseline for Program close:**
- `BeBoosted.Tests`: 1530 passed.
- `BeBoosted.Desktop.Tests`: 2112 passed / 25 skipped.
- Next free migration: 0021.

### Test counts through the slice

The full list, commit by commit, is in the progress file. The milestones:

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` | Measured by |
| --- | --- | --- | --- |
| `23288fd` (Slice G gate) | 1184 passed | 1422 passed / 18 skipped | gate run |
| `defe898` (H1 done) | 1316 passed | 1678 passed / 21 skipped | implementer |
| `8ea63b4` (H2 done) | 1422 passed | 1832 passed / 24 skipped | implementer |
| `01f46a5` (H5 done) | 1422 passed | 1891 passed / 24 skipped | implementer |
| `98d590a` (H4c done) | 1427 passed | 1936 passed / 24 skipped | implementer |
| `8278568` (H6 done) | 1427 passed | 1942 passed / 24 skipped | implementer |
| `6dc7b14` (H3b done) | 1515 passed | 1969 passed / 24 skipped | implementer |
| `9755f64` (H3d) | 1521 passed | 2083 passed / 25 skipped | controller (the implementer's run was stopped for memory) |
| `d35eb40` (H3c fix) | 1521 passed | 2093 passed / 25 skipped | controller (the same) |
| `d2d592e` (H3d fix) | 1521 passed | 2104 passed / 25 skipped | controller (the same) |
| `7d47a18` (H3e) | 1530 passed | 2112 passed / 25 skipped | controller, then this gate |

From H3d on, the harness stopped every implementer's full Desktop run for low memory; the controller ran each one alone and committed only on green. One controller run (H3e) was itself stopped for memory; the owner chose to hold, then to continue, and the rerun was green.

### Review

Every task had an independent review of its diff, and a scoped re-review of each fix round. Only the last verdict counts.

| Task | First verdict | What the fix rounds changed | Last verdict |
| --- | --- | --- | --- |
| H1a–H1e | Changes required (H1c, H1d) | Coverage counts without a list; a skipped occurrence clears its Overdue row; the occurrence controls join the Tab order; focus stays on a moved occurrence; six wrong writes on Today and Projects (below) fixed in H1e. | Approved |
| H2a | Changes required | The service says whether a swap fits and what a push would move. | Approved |
| H2b | Changes required | The drop flyout survives a failing read, a reload and its own slot; a key that closes it never reaches the block (a key-release wait). | Approved |
| H3a | Changes required | A refusal that can clear (another draft open) keeps its entry (`UndoBlockedException`). | Approved |
| H3a-O1 | Changes required | Undoing an approval is refused when a session it would delete has an outcome; every dead check runs before any clearable one. | Approved |
| H3b | Changes required | A restore never puts open work back on a completed task; Done's undo there is stale; the clock moves between test steps; Needs more time survives the app's own project delete. | Approved |
| H3c | Changes required | A drop back on its own place, or Change time saved unchanged, writes nothing; a length-only change reads as a resize. | Approved with minors |
| H3d | Changes required | One press on a row's Undo undoes one change (a double click and a held Enter); focus stays in the list when a row leaves by any path. | Approved |
| H3e | Approved | — | Approved |
| H4 | Changes required (twice) | Crowded cards show their titles; no tooltip during a drag; a crowded card is its title at every width. | Approved |
| H4c | Changes required | One tooltip control per block (the old two-control switch threw on the third hover). | Approved with minors |
| H5 | Changes required (twice) | Tab moves between a picker's columns; Escape closes only the picker in every editor and the Today flyout; Enter puts focus in the picker. | Approved |
| H6 | Approved with minors | Tests for an unparsed address and extension edges. | Approved |

### Captures (`docs/implementation/screenshots/H/`)

Made by the opt-in capture tests at `7d47a18`, headless, at 100%.

| File | What it shows | Against the mockup |
| --- | --- | --- |
| `occurrence-exception-today-1440x960.png`, `-1280x800.png` | Today with a moved occurrence (`moved` chip) and a skipped one (muted row, `skipped` chip, the Restore control). | The H1 frame. The skipped row's chip and Restore are at full opacity, as the owner ruled. |
| `occurrence-exception-week-1280x800.png` | The Week with the moved occurrence on Tuesday at its own time and `moved` on its card. | As above. |
| `occurrence-exception-editor-1440x960.png`, `-1280x800.png`, `-1100x720.png` | The session editor on one occurrence: `THIS OCCURRENCE · TUE, AUG 11 MOVED`, Mark complete, Skip, and Move only this occurrence with its date and times. | The H1 frame. The time fields keep Avalonia's stock three-part face (`7 00 AM` with thin column dividers); H4 restyled the date fields only, as ruled. |
| `swap-or-push-1440x960.png`, `-1280x800.png` | A drop onto `Lab app`: `Swap with Lab app`, `Push Lab app later`, `Keep the overlap`, `Cancel`, and the dashed ghost of where it would land. | The H2 frame; the owner's four strings. |
| `ledger-1440x960.png`, `-1280x800.png`, `-1100x720.png` | `This session` on the right with four rows (`10:42 AM · Marked “Essay” done` and others), a long one wrapped, `Undo` aligned, and the footer `Ctrl+Shift+L toggles this list.` | The H3 frame, with the README's differences: the 12-hour time and `Ctrl+Shift+L`; a `·` after the time as the plan's row reads; the drawer as tall as its rows. |
| `ledger-empty-1280x800.png` | `Nothing to undo yet.` | Matches the copy. |
| `ledger-toast-inbox-hints-1100x720.png` | The Inbox and the ledger open, the hint row showing, a long undo toast above the drawers, clickable. | Ruling 10. The toast covers nearly all of the Inbox's Plan… and Priority Sort buttons for its 10 seconds; with the owner (below). |
| `week-compact-1440x960.png`, `-1280x800.png` | Tuesday's squeezed `Stats HW` with its circle, full title and `…` (no `Needs outcome`: it would not fit whole); Thursday's three crowded cards and their tooltip; Friday's moved occurrence keeping `moved`. | The H4 frame for crowded cards; option A for the squeeze. |
| `date-pickers-1100x720.png` | The whole-task editor: an empty deadline `—`, a session date `Aug 11, 2026` in mono. | The H4 README row. |

### Not verified

- **The real Windows popup windows.** On Windows the drop flyout and every date or time picker are separate popup windows; the headless tests draw them inside the main window. The owner's ten post-install checks (progress file) cover what that leaves out.
- **200% scaling.** The captures are at 100%. The squeezed-block widths are exact at 100% and 200% and up to about 1px off at 125%, 150% and 175%; a chip is never clipped.
- **Screen readers.** Accessible names are asserted through automation peers, not heard. Inside an open picker a screen reader hears nothing (Known limitations).
- **macOS.** The `⌘⇧L` display and `/usr/bin/open` with its argument list are checked by reading and by the `ProcessStartInfo` they build.

### Limitations

The plan's Known limitations hold the full list. The ones Slice H adds:
- Undoing a task's deletion does not bring back pending plan proposals for it, nor the undo of the approval that scheduled its sessions.
- Undoing an older change out of order can be refused for good when a newer change removed what it needs. Undo the newer change first.
- Inside an open date or time picker a screen reader hears nothing.
- `Needs outcome` shows on a lone Week block only from a window about 1,744px wide (`moved` from about 1,191px); it stays in the `…`, the Review bar, the accessible name and the tooltip.
- A Week drag of an ordinary repeating occurrence moves the series' time; Today's Change time on the same occurrence moves only that one.

### Open with the owner at the close

Neither blocks the slice; both stay as built until the owner rules (progress file, "Open with the owner"):
1. The raised undo toast over the Inbox's Plan… and Priority Sort buttons at 1100×720 with the hint row showing. Recommended: make the toast dismissable with Escape or a click.
2. The approval refusal's words, "A calendar block no longer matches its approval — it can't be reverted." Recommended: the owner's stale sentence.


## Program close

### Tasks after the Slice H gate

All reviewed independently before they counted as done.
- **H7** (the owner's rulings of 2026-11-15 and 2026-11-16): `7a2e087` + `c7afd7c` (a × on the undo toast, 32×32, named `Dismiss`; Escape and a click on the toast's words leave it alone; its timer runs again when the Calendar returns; a held Enter or a double click on × or Undo reaches nothing after it), `21fc87b` (an approval's undo refused for good says the stale sentence, in its title or plan form), `6f101da` (the owner's copy for spoken names, the sorts' count and the chat's undo line; "block" leaves user-facing copy), `d74448b` (the × keeps its rounded look across a square hit area; the toast's tests no longer depend on wall-clock time).
- **H8** `cb0610f`: turning Repeats off and on in the session editor keeps a stored completion (final review item 58, the owner's D2: data loss on a path with no undo).
- `44e4395`: the Horizon's toast scenes hold the toast's time (test only).
- Version 1.2.0: `ada8c16`.

### Gate at `8066edc`

Each check ran as a separate command, one at a time. The Desktop suite ran in two halves at `MaxParallelThreads=2` (the owner's rule of 2026-11-17 while another project held several GB).

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **1561 passed**, 0 failed. TRX kept. |
| `dotnet test tests/BeBoosted.Desktop.Tests`, ViewModels half | PASS: **1099 passed**, 0 failed. TRX kept. |
| `dotnet test tests/BeBoosted.Desktop.Tests`, the rest | PASS: **1072 passed**, 0 failed, **25 skipped** (the opt-in captures). 12 m 26 s. TRX kept. |
| `dotnet publish … -c Release -r win-x64 --self-contained -warnaserror` | PASS, no warnings; `BeBoosted.exe` reports `1.2.0+8066edc`. |
| Disposable-profile launch of the published build | PASS: window at 4.9 s, exit code 0 (11.3 s in all); migrations 1–20 applied; no warning, error or fatal line; the scratch profile deleted. |

### The migration check on a copy of the real profile (before `.\bb install`)

As the owner ruled (2026-11-12 and 2026-11-16): `beboosted.db` copied from `%LOCALAPPDATA%\BeBoosted` (540,672 bytes; no `-wal` or `-shm`; BeBoosted not running; the copy's hash matched) to a scratch folder; the new build run against the copy only; the copy deleted afterwards. The live profile was only read, to make the copy.

| | Before (the copy) | After the 1.2.0 build ran on it |
| --- | --- | --- |
| Schema version | **14** (`drive_linked_files`), as required | **20** (`outcome_ledger` … `occurrence_exceptions` applied in order) |
| `integrity_check` / `foreign_key_check` | ok / 0 rows | ok / 0 rows |
| tasks, calendar_blocks, comparisons, priority_ranks, planning_proposals, proposed_blocks, resources, project_files, projects, settings, occurrence_completions | 116, 21, 642, 221, 4, 21, 19, 6, 6, 6, 3 | unchanged |
| `session_outcomes` (the A7 backfill) | (table absent) | **17**: one per one-off local session marked Done and ended (the 17 Done sessions; repeating sessions carry no outcome, so the 3 occurrence completions are not backfilled, as the owner's A7 SQL specifies) |
| New tables | — | `session_notes`, `project_ranks`, `project_comparisons`, `occurrence_exceptions`: empty |

The run: window at 7 s, exit code 0; the log shows migrations 15–20 applied and no warning, error or fatal line. **The check passed.**

The owner, 2026-11-18, on the 3 completed repeating occurrences left out of the backfill: "that’s what the A7 ruling asked for, and they aren’t lost. The weekday realization figures read occurrence completions directly (a de-duplicated union with the ledger), so those three still count there. They’re only missing from the duration ratio, which never used repeating occurrences before 1.2.0 anyway." And: "The migration check stays valid", since the copy answers below touch no schema.

### The owner's copy answers (2026-11-18)

`4ac1ebb`: `That session no longer exists.` (was `Calendar session {id} no longer exists.`, in `CalendarService` twice and `SqliteCalendarBlockRepository`), `Overlaps something else on this day` (Today's conflict mark), `an untitled event` (the Change time warning's name for an untitled synced event), `First uninterrupted open stretch` (the Why line's placement reason). Today's own rank already said "today". Red first: five assertions changed and two tests added (`DailyListViewModelTests.ScheduleEditor_CallsAnUntitledSyncedEvent_AnUntitledEvent`, `DailyListUiTests.TheConflictMark_SaysItOverlapsSomethingElse`); all eight failed on the old words. Independent review: **Approved with notes** (a 2026-11 mockup prompt in `docs/design` still says "open block", left as a historical prompt; a local session whose task row is missing would also be called "an untitled event", and no normal path reaches it, since deleting a task deletes its sessions). `aab8d0a` records the owner's answers in the progress file.

### Gate at `aab8d0a` (2026-11-18)

Each check ran as a separate command, one at a time; the Desktop suite in the owner's two halves at `MaxParallelThreads=2`.

| Check | Result |
| --- | --- |
| `dotnet format BeBoosted.slnx --verify-no-changes` | PASS, exit 0. |
| `dotnet build BeBoosted.slnx -warnaserror` | PASS, 0 warnings, 0 errors. |
| `dotnet test tests/BeBoosted.Tests` | PASS: **1561 passed**, 0 failed. TRX kept. |
| `dotnet test tests/BeBoosted.Desktop.Tests`, ViewModels half | PASS: **1100 passed**, 0 failed. TRX kept. |
| `dotnet test tests/BeBoosted.Desktop.Tests`, the rest | PASS: **1073 passed**, 0 failed, **25 skipped** (the opt-in captures). 5 m 17 s. TRX kept. |
| `dotnet publish src/BeBoosted.Desktop -c Release -r win-x64 --self-contained -warnaserror` | PASS, no warnings; `BeBoosted.exe` reports `1.2.0+aab8d0a`. |
| Disposable-profile launch of the published build | PASS: window at 3.3 s, exit code 0 (8.4 s in all); migrations 1–20 applied; no warning, error or fatal line; the scratch profile deleted. |

Final counts: **1561 + 2173 passed / 25 skipped.**

### Version 1.2.0 installed (2026-11-18)

`.\bb install` from the worktree at `aab8d0a`, exit 0: published self-contained win-x64, compiled `publish\BeBoosted-Setup-1.2.0.exe` with Inno Setup, and ran it silently. BeBoosted was not running; the installed copy before was `1.1.0+40d8c53`. The installer's log: "Backed up the BeBoosted database to `%LOCALAPPDATA%\BeBoosted\backups\20261118-130347`" and "Installation process succeeded." The installed `%LOCALAPPDATA%\Programs\BeBoosted\BeBoosted.exe` reports `1.2.0+aab8d0a`. The installed app was not opened here (never against the real profile); the live profile moves to schema 20 the first time the owner opens it, at the start of the post-install checks.

### Local merges (2026-11-18)

In the main checkout (clean before; switched from `feature/drive-linked-files` to `main`): `git merge --no-ff feature/drive-linked-files` → `62956fe`, its tree identical to `13a3475`; then `git merge --no-ff feature/reality-loop` → `2dcdd24`, its tree identical to the branch's final head `411ca0c`. No conflicts. Nothing pushed: `main` is 208 commits ahead of `origin/main` (4 of them were already ahead before the merges); pushing is the owner's decision (2026-11-16).
