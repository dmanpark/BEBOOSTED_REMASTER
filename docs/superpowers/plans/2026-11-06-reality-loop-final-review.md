# Program close: final whole-branch review

Branch `feature/reality-loop`, head `f8e2442`, base `13a3475` (the installed 1.1.0 build): 160 commits, 419 files, 163 of them under `src/`. A read-only review: code read at `f8e2442` with `git show` and `git diff`; nothing was built, run or tested, and nothing in the repository was edited. Reviewed 2026-11-16.

## Verdict

**Ready to install.**

- No deferred or carry-forward item, and nothing found across slices, is a defect that should stop 1.2.0: no data loss or corruption in normal use, no wrong sentence or count outside a storage failure, no focus or input trap, no broken owner ruling. 85 items triaged: **0** fix before 1.2.0, **67** backlog, **18** no action (section 1).
- The Global constraints hold across the branch (section 2). Copy: 117 of 130 new strings are owner-approved; 10 are not found in any owner source (five spoken names, two unreachable strings, a finished-sort status line, the composer's day chips, and a menu's `Copy`) and need the owner's approval, not a fix (section 2a).
- At `f8e2442` two owner questions were open; neither blocks the install (section 3). The owner has since ruled on both (see "After the reviewed head" below). The one code change this review would add before installing sits beside the first: restart the toast's timer when the Calendar comes back (item 74).
- At Program close, before `.\bb install`: confirm the profile copy starts at schema version 14 before the migration check, and move aside the stray untracked files in the main checkout before merging there (section 3, items 8 and 9).
- First in the backlog, both with roots in 1.1.0 that this branch makes more reachable or more costly: item 58 (re-ticking Repeats drops a stored occurrence completion with its ledger row and note) and item 74 (the toast timer).

**After the reviewed head (not reviewed here).** While this review ran, `b2e2c5e` (docs only) recorded the owner's rulings of 2026-11-16 on both open questions, each the recommended option: the toast closes on Escape or a click on its words, and the approval refusal uses the stale sentence. They are being built as H7; the worktree held uncommitted changes to `CalendarViewModel.cs`, `ShellViewModel.cs`, `MainWindow.axaml(.cs)` and two new toast-dismissal test files when this review finished. Sections 3 and 4 still quote the questions as open, as the brief asks. For H7: a dismissable toast makes item 74's stuck toast easy to clear, but the timer still never restarts on a return to the Calendar; starting it when the view gets a `DataContext` whose toast is visible is a few lines in the same area and would close item 74. Item 71 (`every block stays labeled`) still uses the word ruling 2 removes from the refusal.

## 1. Deferred and carry-forward items, triaged

Source: the progress file's "## Deferred" (every "for the final review" line elsewhere in the file is also on it) and "## Carry-forward notes". Compound bullets are kept as one row and split only where their parts land in different classes. Line numbers are at `f8e2442`.

**Fix before 1.2.0: none.** No deferred or carry-forward item is a defect a user meets in normal use that loses or corrupts data, misleads, traps focus or input, or breaks an owner ruling. The two items closest to that line are marked **(first in the backlog)** below; both are older than this program, and one is tied to open question 1.

### Slices A and B

| # | Item | Where | Class | Why |
| --- | --- | --- | --- | --- |
| 1 | Ledger `GetBetween` orders by `recorded_at` text | `SqliteSessionOutcomeLedger.cs:94` | No action | The order is `occurrence_date, recorded_at`, and no reader depends on it: every caller (`CalibrationService.cs` 60, 78, 197) sums rows or keys them by (session, date). |
| 2 | Dead `?? 1d` in `RatioLookup` | `CalibrationService.cs:83` | Backlog | Unreachable after the `Where(... is not null)` above it; harmless. |
| 3 | Optional constructor dependencies silently disable calibration | `PlanningService.cs:38-41`, `CalendarViewModel` constructor | Backlog | Production is wired: `ServiceCollectionExtensions.cs` 45-54 registers `CalibrationService`, `CoverageService`, `ProjectSortService` and `IProjectRepository`, and the container fills an optional parameter whose service is registered. What is missing is a composition test that would catch an unregistered one. |
| 4 | `CreateDraft` reads each task's project one at a time | `PlanningService.cs:69`, `127` | Backlog | Performance only. |
| 5 | `RefreshDraftRealityNote` re-expands 56 days on every reload while a draft is open | `CalendarViewModel.cs:1890` | Backlog | Performance only, and only while a draft is open. |
| 6 | "about" sentences at minute precision (`about 17 h 43 of 26 h 12`) | `CalendarViewModel.cs:2046-2054` | Backlog | Copy polish: the figures are right; rounding to the quarter hour would read better. |
| 7 | Stale doc comment on `TaskDeletionPlanningTests.ApplyLegacyMigrations` | tests | Backlog | Test comment. |
| 8 | A repeating series moved by drag keeps ledger and completion rows for dates it no longer occurs on | `CalendarService` move path | Backlog | Those rows record runs that happened; the completion half is in 1.1.0. No figure is made wrong for a run that happened. |
| 9 | Move-rollback tests would not catch a reversed split | tests | Backlog | Test gap. |
| 10 | A Done session whose ledger row is on another date is excluded by the neutral rule | calibration | No action | Not reachable: every move re-keys the row in the move's transaction (owner ruling 1). |
| 11 | "your {Project} sessions" built in two places | `CalendarViewModel.cs:205`, `DeterministicScheduler.cs:386` | Backlog | Duplication; both texts agree today. |
| 12 | `CoverageService.ForAll` reads one task at a time | `CoverageService` | Backlog | Performance only; H1c (`43a9110`) already made it count instead of listing. |
| 13 | `CoverageService` test gaps (equal timestamps, Done with no timestamp, a test that cannot fail) | tests | Backlog | Test gap. |
| 14 | `CoverageDisplay` repeats the underfunded comparison; `ICoverageRow` public; `SpokenDay` re-derives day buckets | `CoverageDisplay` | Backlog | Shares the horizon constant, so it cannot drift; tidy-up. |
| 15 | `PlanningService` takes `CoverageService` as a trailing optional; Desktop tests leave it null | tests | Backlog | Production is wired (row 3); test gap. |
| 16 | Hatch reads as a dotted rule at 2px; the rule spans the title column; row meta `1 h 15 min` beside label `1 h 15` | Slice B rows | Backlog | Cosmetic, recorded in the Slice B capture review. |
| 17 | B4: weekday in the Why SOURCE uses the current culture; summary comment; a missing-task assertion that cannot fail | `CalendarViewModel.ProposeRemainder` | Backlog | Codebase-wide culture pattern; doc and test gaps. |
| 18 | `Migration0015Tests` gaps (same-day ended, recurring and external exclusions); duplicated `DurationText` theory | tests | Backlog | Test gap. The Program-close check on a copy of the real profile covers the backfill against real data. |

### Slices C to E

| # | Item | Where | Class | Why |
| --- | --- | --- | --- | --- |
| 19 | C2: `GetTaskIdsWithHandoff` runs a note query per task | note repository | Backlog | Performance only. |
| 20 | C2: an editor left open while its task is completed elsewhere still reopens it on save | `CalendarService.UpdateTaskDetails` | Backlog | Needs a completion from another surface while the whole-task editor covers the window; `Ctrl+Z`, the Horizon and the sorts are all off under it. Rare. |
| 21 | C2: no Desktop test unticks a completed task in the editor; the round-trip test does not assert the timestamp offset | tests | Backlog | Test gaps. |
| 22 | C3: a refused occurrence tick rebuilds the rows and loses that row's typed note | Today rows | Backlog | Loses a draft of at most one line, only after a refusal. |
| 23 | C3: Week blocks under 123px wide have no note field | Week grid | No action | By design: the outcome button is hidden there too; Today and the Desk have the field. |
| 24 | C3: `SqliteRig.Dispose` opens a connection to clear the pool | tests | Backlog | Test rig. |
| 25 | C4: Materials and Cited rebuilt on every `DataChanged` (focus on a folio lost); the open File not re-read; an editor date move over the Desk closes it; a Desk opened during a notice starts with none; two tests that cannot fail; four flyout actions without a real-click test | Desk | Backlog | Focus loss on a rebuild and staleness after edits elsewhere, none of which writes data; test gaps. |
| 26 | D1: `Spoken()` casts minutes unchecked; empty project name gives an empty hint; no direct `90 min` → `1 h 30` test | `CapturePhraseParser` | Backlog | Edge input; test gap. |
| 27 | D2: one dismissal clears that attribute on every draft of a multi-sentence capture; a dismissed estimate is null; an empty Enter keeps dismissals | `AiService.ExtractTasksAsync` | No action | As designed and recorded (Slice D "Hints as built"). |
| 28 | D2: `PreferenceWriteGuard`'s doc says ten call sites | `PreferenceWriteGuard.cs:8`, `21` | Backlog | Still says ten; there are eleven. Comment only. |
| 29 | D2: the project-read failure logs on every keystroke; test gaps (unawaited submit, context date vs clock, plan and question routes) | `ChatViewModel` | Backlog | Log noise only during a storage failure; test gaps. |
| 30 | D3: `IconReturn` lives in `MainWindow.axaml`; the collapsed `preview` tag and keyboard dismissal untested; Send before the input in Tab order; the `×` focus ring overlaps the next chip; the Fluent focus border inside the expanded input | composer | Backlog | Still at `MainWindow.axaml:31`; cosmetic, test gaps, and two items older than D3. |
| 31 | E1: none beyond the test fix | | No action | Nothing deferred. |
| 32 | E2: no keyboard-open test for the flyout; about 40 lines of flyout XAML duplicated; the Today marker's tooltip lost the tier words | Inbox and Today views | Backlog | The accessible name keeps the tier words; test gap and duplication. |
| 33 | E3: "tier decided" means the tier ordered the pair; an Advance-next loser still reads `… advancing this week`; old rank rows kept when nothing is new; `decided_at` text order across DST; `ProjectComparisonDecision` in `ProjectRank.cs` | scheduler, project sort | Backlog | The Why copy is neutral (it names the project's standing, not a win) and matches the approved wording; the DST case needs two answers in the repeated hour, and nothing reads that order yet. |
| 34 | E3 part 2: `1 comparisons` on both sorts' result status | `ProjectSortViewModel.cs:189`; `PrioritySortViewModel.cs:204-205` | Backlog | The task sort has said this since 1.1.0; with exactly two projects the project sort always says `1 comparisons`. Pluralize both together. |
| 35 | E3 part 2: `CanStartProjectSort` reads the database outside a guard | `ShellViewModel.cs:549-550` | Backlog | Only matters during a storage failure, as the task sort's gate already does. |
| 36 | E3 part 2: `LiveProjectIds` and `ProjectSortCandidates` both compute projects with an open task; focus does not move onto a card when a sort opens | Shell, sort views | Backlog | Duplication; the focus point is older than the slice. |
| 37 | E3 part 2: the retry undo also runs when the save succeeded and only the reload threw | `ProjectSortViewModel.cs:117-123` | Backlog | Needs the reload after a successful save to throw; the result panel still shows (it is bound to `IsFinished`), so nothing is saved twice. Add `&& !IsFinished` when next in the file. |
| 38 | E3 part 2: the gate re-ask test's Inbox-count clause does not isolate its trigger | tests | Backlog | Test gap. |
| 39 | E4: widen `TestShell.CreateCalendarViewModel`'s projects parameter; a tiny share can round to a 0px segment; the converter's clamp at 0 untested | E4 | Backlog | The accessible name still lists a 0px segment; test tidy-up. |

### Slices F and G

| # | Item | Where | Class | Why |
| --- | --- | --- | --- | --- |
| 40 | F4d M7: the document and image panels show Open and Reveal unconditionally; only the folder panel binds to availability | `ProjectsView.axaml:1026-1027`, `1045-1046` | Backlog | Those panels serve stored files and are unchanged since 1.1.0; every launch goes through `ResourceOpener`, so a failure reads `Couldn't open '{name}'.` or the missing-file sentence. Folder items (the allowlist's surface) bind to `CanOpenExternally` / `CanRevealInFolder` (1011-1014). |
| 41 | G0a: no test for a file indexed while local that then goes online-only; the never-opened proof rests on the one open site; a live check with the OneDrive client still outstanding | folder sync | Backlog | Test gap; the live check is under "What I could not verify". |
| 42 | G0b: `IsFromScratch` is a public `init`; no test that a project with no open task stays out of a from-scratch sort; no test of the look-alike folder case (`C:\Data` vs `C:\Database`) | project sort, folder roots | Backlog | Test and API-shape gaps. |
| 43 | G0b: after a failed trail read the flyout still says `Placed from an earlier sort; no comparisons this time.` | `TaskRowViewModel.cs:128`, `DailyRowViewModel.cs:555`, `RankTrailRowViewModel.cs:16` | Backlog | A wrong sentence, but only after a storage failure, and the correct failure notice shows beside it. Show nothing in the flyout when the read failed. |
| 44 | G1/G2: stale comment that the chip "binds this directly"; the failing-read test skips the mirrored flag; two "types nothing" halves cannot fail headless; a project chip wider than 245px is clipped; the current week marked by color alone; the 1px tick and 2px coverage rules look alike | `ShellViewModel.cs:291` and the Horizon | Backlog | Comment, test gaps and cosmetic points (the owner was told about the last). The color-alone week marker is the one accessibility point to take next. |
| 45 | G3: the comment on the explicit pointer capture gives a reason that does not hold | `HorizonDrawerView.axaml.cs` ~63 | Backlog | Comment; the capture is harmless. |
| 46 | G3: the toast's `Undo` comes before the message, so a screen reader reads the button first | `MainWindow.axaml:350-358` | No action | Fixed in `9755f64`: the message is the first child, in a `*,Auto` grid. |
| 47 | G3: no test calls `MoveDeadline` directly with an own-week or before-today target | tests | Backlog | Test gap; the Horizon refuses first. |
| 48 | G3: `HorizonViewModel`'s `movesAllowed` is optional and defaults to allowed | `HorizonViewModel.cs:51` | No action | Required since `a5af745`. |
| 49 | G3 first review: the ghost chip is not centred on Monday and Sunday; the Week grid's drop effect flickers `Move` for a rejected payload | Horizon, Week grid | Backlog | Cosmetic. |

### Slice H and the launch path

| # | Item | Where | Class | Why |
| --- | --- | --- | --- | --- |
| 50 | **Decide (owner, 2026-11-13):** a Week drag of an ordinary repeating occurrence moves the whole series; Today's `Change time` on the same occurrence moves only that one | Week drag path; Today's Change time | Backlog | Decision below the table. |
| 51 | H1a/H1b: a format test compares stored dates with literals; the H1b report cites the first, failing format log | tests, report | Backlog | Test and record gaps; format passed at every later gate. |
| 52 | H1c/H1d: `Coverage.ShortfallMinutes` wraps when pending is capped at `int.MaxValue` | `Coverage` | Backlog | Needs more than four thousand years of pending minutes; only a sort key reads it. |
| 53 | H1c/H1d: calibration reads completions even when its figure will be null; the widened ledger read is bounded by the farthest moved occurrence; `OccurrenceExpansion.At`, `CalendarService.OccurrenceLength` and `PlaceOf` are three copies of one rule | `CalibrationService`, `CalendarService` | Backlog | Performance and duplication; the three copies agree today. |
| 54 | H1c/H1d: after a committed Skip a reload failure reads as nothing changed; Skip and Move are offered on an editor fallback date that is not an occurrence, and are refused inline | session editor | Backlog | A storage failure only; the fallback predates H1 and its refusal is shown. |
| 55 | H1c/H1d: two occurrences of one session in one Week column share a circle name; nothing takes focus after Skip from a Week block | Week grid | Backlog | Accessibility polish; focus after Skip matches Remove schedule. |
| 56 | H1c/H1d: conflicts are per session, so one overlapping moved occurrence hatches its whole series in the week | `CalendarViewModel.cs:1893-1898` | Backlog | The same keying is at `13a3475` (`CalendarViewModel.cs:1328-1333`): any overlapping occurrence of a series has hatched the whole series since 1.1.0. Moving one occurrence, `Keep the overlap` and a swap's collisions now reach it more often, and it adds `, conflict` to the other occurrences' accessible names. Fix: key conflicts by (session, date). |
| 57 | Launch path: nothing pins that `DefaultFileRevealService` is the only class that starts a process | tests | Backlog | Test gap; the 2026-11-13 `git grep` found five sites, all in that class. |
| 58 | H1d: unticking and re-ticking Repeats unticks a stored occurrence completion, and Save then reopens the occurrence **(first in the backlog)** | `SessionEditorViewModel.cs:156` (`IsOccurrenceCompleted = false`), not put back in the re-tick branch (161-184) | Backlog | It loses data: the completion, its ledger row and its handoff note go (C2 removes the note with the row), and an editor Save makes no ledger entry, so there is no undo. But it takes a deliberate off-and-on toggle, the unticked checkbox shows before Save, and the completion half is in 1.1.0. Smallest fix: in the re-tick branch, put back the opened occurrence's stored completion, as the stored move is put back there. |
| 59 | H1d: for a moved occurrence, START or END typed while Repeats is unticked is discarded on the re-tick | session editor | Backlog | The re-tick is a return to the series; the typed one-off times are visibly replaced. |
| 60 | H1d: whether Enter or Space opens a date or time picker that holds focus as a whole | pickers | No action | Fixed by H5 (`106648c`, `654294a`, `01f46a5`): Enter or Space opens the picker and puts focus in it, with real-key tests on every field. |
| 61 | H1e: the extra keyboard step can wrap a moved occurrence past midnight when the series starts within one step of 24:00 | key-step path in `CalendarViewModel` | Backlog | The old near-midnight wrap, reached by one more door; the occurrence stays moved and the change is on the ledger, so `Ctrl+Z` takes it back. Fix: stop when the extra step would reach 24:00. |
| 62 | H1e: two circles of one session at the same time share a name; after a failed Restore focus moves to the row | Today | Backlog | Accessibility polish; a storage failure only. |
| 63 | H2a: `CanSwap` tells a refusal from a fault by `InvalidOperationException`; nothing pins that a fault still throws | `CalendarService.CanSwap` | Backlog | No fault reachable today; a private marker type would make it exact. |
| 64 | H4: the date face ignores `DayVisible` / `MonthVisible` / `YearVisible` and the format properties; a tall crowded card centres its title; the compact tooltip carries the duration | date fields, Week cards | Backlog | No picker in the app sets those properties; the tooltip wording was told to the owner. |
| 65 | H5: Shift+Enter or Ctrl+Enter opens the picker without moving focus into it; Tab then closes it | whole-task editor, Today flyout | Backlog | A modified Enter only; dropping the modifier check fixes it. |
| 66 | H2b: `OnKey`'s handling of a held key's repeats is not pinned on its own | drop flyout | No action | Kept deliberately; the window binding's tests cover the path. |
| 67 | H4c: the width comment still says the worked-out width is exact at 150%; optional pin that a compact view with no view model has no tooltip | `CalendarBlockView.axaml.cs:266` | Backlog | Comment (exact at 100% and 200% only) and an optional test. |
| 68 | H6, for the owner's awareness: a name with no real extension logs the word after its last dot (`.gitignore` logs `gitignore`); a refused Show in folder also gets the reveal service's own entry | launch log | No action | The owner's rule as written; neither entry holds a path. |
| 69 | H3a: the deadline entry's shape pin cannot tell a frozen description from a kept title; the one-session approval's title lookup assumes one draft; `ApproveDraft` reads every pending title | `CalendarViewModel.cs:1204` | Backlog | One active draft at a time is the planner's rule, so the lookup holds; test and performance points. |
| 70 | H3b: some before-snapshots are read just before the transaction (three changes have none); old signatures read the title after commit; the in-memory ledger does not cascade through a wrapped repository; a move's undo is exact only with one row and one note; a dangling project id comes back as none; two summaries omit refusals; Needs more time's undo with a project cleared then deleted; "completed now" against "completed since" | `CalendarService` undo paths | Backlog | Every write comes from the UI thread, so a snapshot read just before equals the state it replaced; the rest needs legacy data (duplicate rows, a dangling id) or is a doc or test gap. The H3b review found every reverse exact in the normal state. |
| 71 | The chat's sentence `… every block stays labeled and undoable (Ctrl+Z).` uses "block" | `ShellViewModel.cs:804`; also `SettingsView.axaml`'s `Every block stays labeled and undoable.` | Backlog | Verbatim since 1.1.0 (`13a3475`, `ShellViewModel.cs:367`), and now true about `Ctrl+Z`. Reword it with open question 2 if the owner wants "block" gone. |
| 72 | H3c: the report's per-file test count was one off | report | No action | The total was right. |
| 73 | H3d: the Calendar's copies of the ledger and right-drawer flags serve only the toast | `CalendarViewModel` | Backlog | Duplication. |
| 74 | H3d: a toast left up when the section changes mid-timer stays with no timer on return **(first in the backlog, with open question 1)** | `CalendarView.axaml.cs:31-45` | Backlog | The 10-second timer starts only when `IsUndoToastVisible` turns true. Leaving the Calendar detaches the view, which stops it; on return `ViewLocator` builds a new `CalendarView` (it does not recycle views), which never starts it, so the toast stays until the next change or notice. The same happens to a change recorded on Projects (H3c records Projects' changes through the Calendar's `Offer`): its toast is raised while no Calendar view is attached and shows, with no timer, on the return. Older than H3d, but every change now raises a toast (H3c) and the toast now sits above the drawers (ruling 10), so this is ordinary use. (Each old view also stays subscribed to the view model, a small leak that predates the branch.) Nothing is written, and its `Undo` still names the newest entry. Smallest fix: when the view gets its `DataContext` and the toast is already visible, start the timer. If the owner picks (b) for open question 1, a dismissable toast answers this too. |
| 75 | H3d: a row's Undo remembers any key, modifiers included; after a release lost to another window a later click can leave focus on nothing | ledger drawer | Backlog | Nothing is undone twice; recording only Enter and clearing on deactivation fixes it. |
| 76 | H3d: pressing the toast's Undo moves focus to the toast, and focus is lost when it hides | toast | Backlog | Older than H3d; focus is lost, not trapped. |
| 77 | H3e: the R-N1 UI test calls the flyout's Confirm directly; an unchanged Change time on a repeating row asks for no row focus | tests, Today | Backlog | Test gap; the focus point is older than H3c. |
| 78 | Gate observation: the editors' time fields keep Avalonia's stock three-part face | editors | No action | As ruled: H4 restyled the date fields only. |
| 79 | H3a-O1: the order test sets up Done and the newer draft directly | tests | Backlog | Equivalent at the service level. |

**Decision on row 50 (the owner asked the whole-branch review to decide): keep it for 1.2.0; change it in the next program.** For keeping: the drag's behavior is the installed 1.1.0 behavior; the owner confirmed it for H2 on 2026-11-13 ("dragging a repeating occurrence still moves its series, with no flyout"); every series drag is now on the ledger with its own toast and `Ctrl+Z`; and changing the gesture now would reopen H2's swap and push readings and many tests with no review cycle left. For changing it later: Today's `Change time`, the editor's `Move only this occurrence`, a swap, a push and a drag of an already-moved occurrence all act on one occurrence, and a Week drag of an ordinary one is the only gesture that reaches the whole series. Recommended next step: a Week drag of any repeating occurrence moves only that occurrence (through `MoveOccurrence`, as a moved one already does), and the series' own time changes only in the session editor. That is a gesture change and needs the owner's ruling.

### Carry-forward notes

| # | Item | Class | Why |
| --- | --- | --- | --- |
| C1 | B4's re-slot plans through `DeterministicScheduler.Plan` with the calibration lookup | No action | Built and pinned in B4. |
| C2 | C3's note field passes through `CalendarViewModel.RecordOutcome`, the single funnel | No action | Built; `GuardedCallSiteTests` pins the funnel. |
| C3 | E3 is 0017; F took 0018 and 0019; "Slice G starts at 0020" | No action | G added no migration; H1a took 0020; 0015–0020 have no gap (section 2). |
| C4 | C1 is 0016; `Migration0015Tests` asserts version 15 is recorded | No action | As described. |
| C5 | Commit trailers on every commit from this session on | No action | All 141 commits in `80cc47d..f8e2442` carry them. |
| C6 | Slice H: rename `UndoLastApproval`; per-row Undo; entries for skip, move, restore, swap and push | No action | Built: no `UndoLastApproval` remains in `src`; `UndoNewestEntry`, the ledger drawer, `OccurrenceEntry` and `SwapOrPushUndoEntry` exist. |

**Counts:** 85 rows (79 deferred, 6 carry-forward). Fix before 1.2.0: **0**. Backlog: **67**. No action: **18** (12 deferred, 6 carry-forward).
## 2. Cross-slice checks (the plan's Global constraints, `13a3475..f8e2442`)

| Check | Result | How checked |
| --- | --- | --- |
| No null-forgiving `!` added in production code | **Holds.** Four `!` sit on added lines, all in `CalendarViewModel.cs` (`editor.TaskId!.Value` at 692 and 721, `editor.SessionId!.Value` at 854 and 905 of the head file); each is a pre-existing `!` on a line the branch edited (the same four are at 542, 563, 679 and 729 of the base file). No `null!`, `default!` or trailing `!` added. | `git diff -U0 -- 'src/*.cs'`, regex over added lines, then each hit compared with `git show 13a3475:` |
| Desktop references Infrastructure only in `App.axaml.cs` | **Holds for this branch.** The only Infrastructure references in Desktop are `App.axaml.cs`, `Program.cs` and `Services/DataRootStartup.cs`; the last two are identical at `13a3475` (they predate the program and the rule). No new reference. | `git grep BeBoosted.Infrastructure` at both commits |
| Migrations additive, `0015`–`0020`, no gap, none edited after landing | **Holds, with one recorded exception.** Six files added: `0015_outcome_ledger`, `0016_session_notes`, `0017_project_ranks`, `0018_answer_anchors`, `0019_linked_source_kind`, `0020_occurrence_exceptions`; no gap, none removed or renamed, 0001–0014 untouched. `0015` was edited twice after it landed (`02c0ad0` backfill, `8187e9c` dangling-project hardening). That is owner ruling 9 (A7, "amending 0015"), and no build carrying `0015` was installed in between. `MigrationRunner` records versions only (no checksum), so a profile that already ran the first `0015` would never get the backfill: see "What I could not verify". | `git diff --name-status`, `git log` per file |
| No NuGet package added | **Holds.** No `.csproj`, `Directory.Packages.props`, `Directory.Build.props` or `global.json` changed in the range. `<Version>` is still `1.1.0` (the bump is a Program-close step). | `git diff --stat` on those files |
| `SqliteException` text never reaches a notice; `DomainException` messages pass unchanged | **Holds.** Every added `catch (SqliteException)` either sets the fixed `Couldn't save — nothing was changed. Try again.`, shows `StorageFailureNotice`, returns empty after logging (`ChatViewModel` 349), or rethrows the Copy's sentence as a `DomainException` (`ProjectSortViewModel` 171). The two added `.Message` reads are a `DomainException`'s (`CalendarViewModel` occurrence write) and `TryRead`'s `error is DomainException ? error.Message : failureSentence`. The undo path rethrows a refusal into `TryMutate`, which passes it as written; `UndoBlockedException` is a `DomainException`. The one `DomainException` catch that substitutes its own text (`That session was already removed — the list has been updated.`) predates the branch. | grep over added lines, then each site read at `f8e2442` |
| New user-facing strings match an approved copy table or ruling | **Mostly holds: 117 of 130 new strings are owner-approved; 10 lack an owner approval** (listed in 2a; none is wrong, five are spoken names, two are unreachable). No mismatch in quotes, dashes, ellipses or no-break spaces. | 130 strings checked against every approved source (2a) |
| No new colors, fonts, radii or shadows; 11px floor | **Holds in substance.** One new token, `BrushHatchGraphite`, a pattern drawn in the existing `BrushGraphite40` (recorded and accepted at Slice B). Every literal `CornerRadius`, `FontSize`, `BoxShadow` and color in added AXAML repeats a value already used before the branch (counts compared at both commits: radii 2, 3, 4, 5 and `6,6,0,0`; sizes 19 and 26, the Desk copying the Projects folio title and File title, and 21, the sort cards' size moved within `PrioritySortView`; the focus ring `#8CC8F24A`; the shadow tokens). The H2 ghost in `TimelineDecorations.cs` uses that file's existing `Graphite` constant (`#20231F`, the token's value). No literal font size below 11 in AXAML or C#; the smallest token used is `TextSizeMeta` (11). Style note, not a breach: several new radii are literals rather than the `Radius*` tokens, as the older views already do. | regex over added AXAML and C#; `git grep -c` at both commits |
| Commit trailers (carry-forward note) | **Holds.** All 141 commits in `80cc47d..f8e2442` carry the `Co-Authored-By` trailer. | `git show -s` per commit |



### 2a. Copy

Every string added under `src/` that a person can see or hear was checked against the slice Copy tables, the Slice H task text, the progress file's owner rulings, Plan corrections and the F4d list the owner read, the three specs and their Amended blocks, and the mockup README. Strings already present at `13a3475` (moved or reused), log text, SQL, and exception texts the guards never show were left out. **130 checked; 117 approved; 1 told to the owner but not ruled as copy (the `, moved`, `, needs an outcome` and `, done` additions to a block's spoken name); 10 not found in any owner-approved source; 2 found only in the plan's task text.** Every approved sentence matches byte for byte: curly quotes in the ledger and toast rows, straight quotes in the launch notices, `…` (U+2026), em dashes, and U+00A0 in durations. I re-read three of the findings in the code (`Open {title}`, the ledger's `Close`, and the project card's duration) and they are as stated.

**Not found in any owner-approved source.** None is a wrong sentence; five are spoken names a sighted user never sees, and two cannot be reached. They need the owner's approval, or a ruling to accept them as built, not a fix:

| String | Where (`f8e2442`) | Shown as | Recorded where |
| --- | --- | --- | --- |
| `Open {title}` | `DeskViewModel.cs:586`, bound at `DeskView.axaml:314` | Spoken name of a Desk material's Open | Nowhere; C4 approved only `Open` |
| `Close` | `MainWindow.axaml:320` | Spoken name of the ledger drawer's close button | Nowhere; the other drawers say `Close Inbox` and `Close the Horizon` (bare `Close` is already the editors' name) |
| `Project Sort · This week · {n} comparisons` | `ProjectSortViewModel.cs:189` | The finished sort's status line | Nowhere; the Copy table has only `… · Comparison {3}`. Copies the task sort's existing pattern (and its `1 comparisons`, item 34) |
| `(deleted project)` | `ProjectSortViewModel.cs:196` | A result row whose project is gone | Nowhere; most likely unreachable |
| `Project Sort needs at least one project.` | `ProjectComparisonSession.cs:28` | A `DomainException`, shown as written | Nowhere; unreachable (the action needs two projects); mirrors `Priority Sort needs at least one task.` |
| `NOTE {FROM Tue, Nov 4} {note text}` | `WaitingHandoff.cs:27` | Spoken name of the NOTE tab, also appended to the block's and the row's names | Controller only: `task-C3-addendum.md` ruling 5; PF Decisions C3 |
| `{Why #2 · This week}, {title}` | `DailyRowViewModel.cs:548`, `TaskRowViewModel.cs:110` | Spoken name of the rank chip | Controller only: `task-E2-addendum.md` ruling 7; PF Decisions E2 |
| `Complete {title}, {9:00 AM}` / `Reopen {title}, {9:00 AM}` | `DailyRowViewModel.cs:427-428` | Spoken name of Today's circle when two rows of one session share a day | Controller only: PF Decisions "H1e as built" (H1 accepted as a whole) |
| Chip labels `Today`, `Tomorrow`, `Fri`; spoken `today`, `tomorrow`, `Friday` | `CapturePhraseParser.cs:57-61` | Composer hint chips | Controller only: `task-D1-addendum.md` rulings 4-5; the Copy table has the pattern `Deadline {Friday}, remove` |
| `Copy` | `ProjectsView.axaml:887` | The note pane's context menu, beside `Ask about this` | Controller only: `task-F3-addendum.md` ruling 14 ("keep the existing Copy behavior") |

**In the approved plan's task text but not a Copy table (low risk):** `Open desk` (`CalendarBlockView.axaml:155`, `DailyTaskListView.axaml:513`; the plan's C4 names the quiet action "Open desk") and `A handoff note is one line — keep it under 280 characters.` (`SessionNote.cs:12`, a shown `DomainException`; the plan's C1 text). `Couldn't save the project order — nothing was changed. Try again.` is in the approved project-sort spec's Error handling section and counts as approved.

**Approved, built text differs in form only:**
- The Project Sort prompt breaks the line where the Copy table has a space (`ProjectSortViewModel.cs:96`), as the task sort's prompts already do.
- The project card's `{6 h} scheduled` uses the row formatter, `TaskRowViewModel.FormatDuration` (`ProjectSortViewModel.cs:35`), so a non-whole value reads `1 h 30 min` with ordinary spaces where the bar and the Why lines read `1 h 30` with no-break spaces (`DurationText`, owner ruling 10). Whole hours, the Copy table's example, agree. The same split as item 16.
- Already recorded: the Desk scope line's `9:00 – 10:30 AM` (Plan corrections, C4); the Horizon tick's name without a project, `{title}, due {Fri, Nov 14}`.

The per-string record is in the brief's scratch folder, `C:\Users\daria\AppData\Local\Temp\claude\2f9edb9207c369f5\3044629c-846e-4793-8f2f-d626fe7ea8ad\scratchpad\final-review\strings.md` and `C:\Users\daria\AppData\Local\Temp\claude\2f9edb9207c369f5\3044629c-846e-4793-8f2f-d626fe7ea8ad\scratchpad\final-review\ledger-of-checks.tsv`, not in the repository.

## 3. For the owner, before installing

In plain words, the things you are most likely to notice first.

1. **Every change can be undone, and says so.** Marking a session done, moving or resizing one, scheduling, unscheduling, deleting a task, skipping or moving one occurrence, a swap or a push, an approval and a deadline move each show a dark toast at the bottom for 10 seconds, with `Undo`. `Ctrl+Z` undoes the newest change at any time, and `Ctrl+Shift+L` opens `This session`, the last 50 changes, each with its own `Undo`. The list starts empty at each start of the app. Saving an editor is not on the list (your ruling for the whole-task editor, applied to the session editor too), so an editor's Save cannot be undone. Two things you may see:
   - If you switch to Projects or Settings within 10 seconds of a change, or make a change on Projects, the toast can be showing when you come back to the Calendar, and it then stays until your next change (item 74). Nothing is lost; it just does not go away by itself.
   - At the smallest window, with the Inbox open and the hint row showing, the toast covers the Inbox's `Plan…` and `Priority Sort` for its 10 seconds (open question 1 below).
2. **Week blocks look different when squeezed.** A short block keeps its checkbox and `…` and drops chips whole. At your usual window sizes a lone elapsed session's `Needs outcome` chip does not show on the block (it needs a window about 1,744px wide); it is still in the `…` menu, the Review bar, the block's tooltip and its spoken name. `moved` shows from about 1,191px. Where three or more sessions share a time, each card is its title only, with no checkbox; Today, the editor and Enter still complete them.
3. **One occurrence of a repeating session** can be skipped, moved or restored from the session editor, from Today (`Change time` and the muted `skipped` row's Restore) and by dragging an occurrence that is already moved. **Dragging an ordinary repeating occurrence on the Week still moves the whole series**, as 1.1.0 does, while Today's `Change time` moves only that one. You asked this review to decide: keep it for 1.2.0 (the drag is undoable now) and make the Week drag move one occurrence in the next program, if you agree (decision under item 50).
4. **Dropping a session onto another** asks: `Swap with …`, `Push … later`, `Keep the overlap`, `Cancel`. An Inbox task dropped on a session gets Push, Keep the overlap and Cancel.
5. **Date fields** read `Nov 16, 2026` in the mono face and `—` when empty. Enter or Space opens any date or time picker, the arrows and Tab work inside it, and Escape closes only the picker.
6. **What Slices A to G added**, which you approved slice by slice: the coverage rule under Inbox and Today rows; a re-slot proposal after `Needs more time`; one-line handoff notes (`Where I stopped`) and the `NOTE` tab; the Desk (`D` on a session); hint chips and a visible `Send` in the composer; the `Why #n` flyout on ranks; `Sort projects` and the week's allocation bar; `Ask about this` on a note's passage; Files linked to a folder on this computer (only 29 file types open from such a folder; anything else offers `Show in folder`); the Horizon (`Ctrl+Shift+H`) with deadline drags.
7. **Fixed defects that are in your installed 1.1.0** (all found during this program, all with tests):
   - Flyout buttons on Today rows and Week blocks (`Didn't happen`, `Needs more time`'s Save, Approve) most likely did nothing when clicked (`4403eff`; your post-install check 3).
   - Saving the whole-task editor on an open task cleared every Done session, its ledger row and its note (`40875d5`).
   - Escape inside a date picker in the whole-task editor closed the editor and threw away every unsaved edit (`654294a`).
   - Undoing an approval could delete a session that had since been marked Done, Needs more time or Didn't happen (`cd6279d`).
   - On the Week grid, a second Enter on a repeating occurrence could complete another occurrence (`7279e43`).
8. **The first start of 1.2.0 upgrades your data** (migrations 15 to 20) and copies your past Done sessions into the new ledger, so calibration does not start from zero. There is no way back to 1.1.0's data format, so the planned check on a copy of your profile comes first. When that check runs, confirm the copy starts at schema version 14 before the new build opens it: the upgrade records only version numbers, so a profile that had already run an earlier draft of migration 15 would never get the backfill.
9. **Before the merges in your main checkout:** it holds untracked stray copies of branch files (`src/BeBoosted.Desktop/ViewModels/ProjectSortViewModel.cs`, empty; `tests/BeBoosted.Desktop.Tests/ViewModels/ProjectSortViewModelTests.cs`, which holds AXAML, not C#; plus older copies of the plan, the Slice E spec and the mockups). Git will refuse to merge `feature/reality-loop` there while they exist, and the test file would break a full build of that checkout. Move them aside first; the branch has the real versions. (`.\bb install` builds only the Desktop project, so it is not affected when run from the worktree.)
10. **Behavior you were told about and may meet:** a push whose chain would pass midnight is offered and then refused with the midnight sentence; a crowded proposal keeps its button; a deadline can be moved only while the Calendar shows; an undone task deletion does not bring back its pending plan proposals; undoing an older change out of order can be refused for good (undo the newer one first).

**The two questions still open with you**, as the progress file states them (unchanged):

1. **The raised toast over the Inbox (ruling 10).** At 1100×720, with the Inbox open and the composer's hint row showing, the undo toast now sits above the drawers, as ruled. It covers nearly all of the Inbox's Plan… and Priority Sort buttons for its 10 seconds: the pointer cannot reach them (Tab can), Escape and a click on the toast do not dismiss it, and the scrim no longer dims it. Options: (a) keep it as built; (b) make the toast dismissable with Escape or a click on it; (c) move it clear of the Inbox (a layout change); (d) put it back under the Inbox and record the covering as a limitation. **Controller's recommendation: (b).**
2. **The approval refusal's words.** With H3a-O1, undoing an approval after one of its sessions got an outcome is refused with "A calendar block no longer matches its approval — it can't be reverted.", which uses "block", the word the owner called internal. Options: keep it; or use the owner's stale sentence, `“{title}” has changed since, so this can't be undone.`; or new words. **Controller's recommendation: the owner's stale sentence.**

This review's view on them: neither blocks the install. If you choose (b) for the first, it also clears the toast that stays after a section change (item 74), and is the one code change worth making before the install. For the second, the chat's `every block stays labeled` sentence (item 71) uses the same word and could change with it.

**After installing**, the ten post-install checks in the progress file still stand (deadline drag; press then Alt+Tab; `Didn't happen` once; the drop flyout chosen and cancelled with a held Enter; Escape held with the Horizon open; the flyout on Sunday in a window that is not maximised; `Ctrl+Z` in the flyout; the session editor's pickers by keyboard; Escape in the whole-task editor's Deadline picker).

## 4. Rulings I made (the controller's rulings the owner has not explicitly approved)

One line each, with where it is recorded, so they can be read in one place. **PF** is the progress file at `f8e2442` (`docs/superpowers/plans/2026-11-06-reality-loop-progress.md`) by line number; addendum references are to files in this folder (`H add.` is `task-H-addendum.md` by line). **told** means the record says the owner was told (including "read by the owner on 2026-11-12, no ruling given") with no explicit approval; **not told** means no record of telling the owner. Left out: rulings the owner approved, confirmed or overruled (43), what the approved Slice E, F and G specs already say, and pure mechanics (types, signatures, commit splits, test rigs). The owner's "H1 is accepted" (PF 361) is read as accepting H1 as a whole, not each ruling, so H1's rulings stay listed; the owner may treat them as approved.
### Slice A (calibration, ledger)

- [not told] A draft's reality sentence follows the calendar view (Today view: weekday sentence; Week view: weeks sentence). PF 129.
- [not told] Calibration never plans below the estimate: a calibrated result at or under the plain plan is planned plain, with the plain Why line (derived from owner ruling 3). PF 130.
- [not told] A one-off session marked Done with no ledger row counts on neither side of the realization figures (sessions finished early drop out). PF 131.
- [not told] The owner's A7 backfill SQL was changed: "has ended" compares local date and time separately; `project_id` comes through a LEFT JOIN (a dangling id backfills with no project); a Done block with no `outcome_recorded_at` uses `modified_at`. PF 237-241 (Plan corrections).

### Slice B (coverage, unranked order, re-slot)

- [not told] Coverage label sits beneath the rule (mockup A1), not beside the row meta as B2's text says. PF 133.
- [not told] The coverage rule shows on Inbox rows, Today unscheduled rows and pending Today session rows only; not on proposals or resolved rows. PF 134.
- [not told] Needs more time on a task that still has another pending session (or one that ended with no outcome, or a repeating series) gives no re-slot and no notice. PF 137.
- [not told] The Why SOURCE day is the session's date, not the day the outcome was entered. PF 138.
- [not told] The SOURCE line was added to Today's proposal Why flyout (not only the Week block's). PF 139.
- [told: read by owner, no ruling] A remainder is placed whole or not at all; a 2 h 30 remainder that only partly fits proposes nothing ("No open time"). PF 463.
- [told: read by owner, no ruling] An overdue task that needs more time always gets "No open time this week". PF 464.
- [told: read by owner, no ruling] A re-slot on a later day shows on Today only via the draft banner; completing a task leaves its pending proposal behind. PF 465.
- [not told] On the Desk, a B4 notice is repeated in the Desk's own notice line (the toast is covered there). PF 180.

### Slice C (handoff notes, Desk)

- [told] Saving the whole-task editor changes completion only when the requested state differs (a save no longer clears Done sessions, ledger rows and notes). PF 140 ("Told the owner"), PF 467.
- [told: read by owner, no ruling] Notes follow the ledger: written in the outcome's transaction, removed wherever the ledger row is removed (clear, reopen occurrence, reopen task, convert to repeating, an edit that drops occurrences), re-dated on a move. PF 141, PF 469.
- [told: read by owner, no ruling] A blank note writes nothing and keeps a stored note; a non-blank note replaces it; an over-length note refuses the whole outcome. PF 142, PF 469.
- [told: read by owner, no ruling] "Previous note" = the latest earlier session by calendar time (date, then start), not by when typed. PF 143, PF 469.
- [not told] An exact calendar-time tie between two notes goes to the note written last. PF 143.
- [not told] Completing an already-complete occurrence writes nothing, its note included. PF 142; C2 addendum rule 5.
- [told: read by owner, no ruling] The NOTE tab goes on the task's earliest pending row with a previous note within the loaded range, so Today and Week can tab different sessions. PF 145, PF 469.
- [not told] The note text shows in the tab's tooltip and in the row's or block's accessible name (`NOTE FROM {date} {text}`). PF 145; C3 addendum rule 5.
- [not told] `FROM {Tue, Nov 4}` uses the note's session date (not when it was written), in the current culture. C3 addendum rule 4.
- [not told] The note field sits above the outcome buttons (plan over mockup C2, which draws it below). PF 145; C3 addendum rule 8.
- [not told] Week blocks under 54px tall hide the NOTE tab; blocks under 123px wide have no note field (no outcome button). PF 145.
- [not told] Repeating occurrences get no note field on Week or Today; their note can only be typed on the Desk. PF 145; C4 addendum "What C3 left for C4".
- [not told] The note field has MaxLength 280 and is single-line, so the over-length refusal cannot be reached by typing. C3 addendum rule 2.
- [not told] A typed note draft survives a failed outcome (row and Desk) and is cleared after success. C3 addendum rule 1; C4 addendum "What C3 left for C4".
- [not told] The Desk records outcomes only through the calendar's existing funnels (one re-slot, one reload); unticking Done on the Desk takes the outcome back. PF 147; C4 addendum rule 1.
- [not told] Only Escape, Close, or the session ceasing to exist closes the Desk (the last one quietly). C4 addendum rule 1.
- [not told] Only local task sessions open a Desk (not proposals, external events, unscheduled tasks); `D` opens it only with focus on the row/block itself, never in a text field or with a modifier; accessible name `Open desk for {title}`. C4 addendum rule 2.
- [not told] Escape order: editor, Sort, Desk, expanded chat, Inbox drawer; Escape with a File open still closes the whole Desk. PF 147; C4 addendum rule 3.
- [not told] Desk focus: starts on the bottom-bar checkbox, Tab wraps inside, closing returns focus to the opener, or to the list/timeline if it is gone. C4 addendum rule 4.
- [not told] The Desk's previous-note body is in the UI font, not the serif; no note means no block and no placeholder. C4 addendum rule 5.
- [not told] Cited resources are listed above the Files; a cited resource whose File was deleted is skipped; a cited row opens its File. PF 147; C4 addendum rule 6.
- [not told] If the File open on the Desk is deleted elsewhere, the Desk clears it quietly on the next refresh. C4 addendum rule 7.
- [not told] The now-dot (with a time label) shows only while now is inside the session on its date. PF 147; C4 addendum rule 8.
- [not told] The Desk scope line has no year (Copy table over mockup C1); the overlay's accessible name is `Desk — {title}`. PF 147; C4 addendum rule 9.
- [not told] Desk title is the session's own title, else the task's; the task title shows as a parent line only when it differs. C4 addendum rule 10.
- [not told] Opening a Desk while one is open replaces it; opening either sort closes the Desk first. C4 addendum rule 12; E3b addendum rule 5.

### Slice D (composer hints, Send)

- [not told] Hints are read from the whole text, at most one per kind, in the order Deadline, Duration, Project; first match wins. D1 addendum rule 3.
- [not told] Chip labels: `Today`, `Tomorrow`, else the short weekday in invariant English (`Fri`); durations by the shared formatter; the project's stored name. Spoken: `Friday`, `2 hours`, `1 hour 30 minutes`. D1 addendum rules 4-5.
- [not told] Dismissals are applied inside `AiService` before auto-add, so auto-added tasks lose the dismissed attribute too; a dismissed project falls back to the scoped project; a dismissed estimate is saved as no estimate. D2 addendum rule 1; PF 235.
- [not told] A dismissed kind stays dismissed while the user keeps typing; any submit (capture, question or plan request) clears dismissals and hints. D2 addendum rules 3-4.
- [not told] The `preview` tag shows only when the capture source is not the heuristic and at least one hint shows. D2 addendum rule 6.
- [not told] New stored setting `composer.firstCaptureSent`: the first-run placeholder shows until the first capture is sent (questions and plan requests do not count); the scoped placeholder still wins while scoped. D2 addendum rule 7.
- [not told] One Send per state: the icon-only Send in both the collapsed strip and the expanded panel is replaced by the lime `Send ↵` button (accessible name `Send message`). D3 addendum rule 1.
- [not told] The chips row shows in both composer states, with the `preview` tag at its right; the collapsed strip grows taller when chips show. D3 addendum rules 2-3.
- [not told] The expanded panel keeps `Reply or adjust…`; the first-run sentence is only the collapsed composer's placeholder. D3 addendum rule 4.
- [not told] Dismissing a chip returns focus to the input and keeps the typed text. D3 addendum rule 6.

### Slice E (rank trail, project sort, allocation bar)

Items the approved Slice E spec already states (owner ruling 7) are not listed.
- [not told] Trail heading for a navigated period: the short date (`Tue, Nov 4`) or `Week of {MMM d}` (copy beyond the table). PF 149; E2 addendum rule 2.
- [not told] A comparison against a task since deleted is left out of the trail. PF 149; E2 addendum rule 3.
- [not told] The rank chip's accessible name becomes the trail heading plus the title (`Why #2 · This week, Lab app`). PF 149; E2 addendum rule 7.
- [not told] The project tier used is the week's, for Week drafts, Today drafts and the B4 re-slot alike. PF 150; E3 addendum rule 2.
- [not told] A Can-wait project winning over an untiered one keeps the plain PRIORITY line; only Protect now / Advance next get the project wording. PF 150, PF 152; E3 addendum rule 3.
- [not told] A failed project-sort save puts the last question back so "Try again." works. PF 150.
- [not told] Project card "scheduled" hours count the week's approved, non-external sessions; proposals excluded. E3b addendum rule 2.
- [not told] The allocation bar counts sessions in any outcome state (Done included); segments ordered by minutes, `No project` always last, in graphite. PF 151; E4 addendum rule 1.
- [not told] The bar shares the `Sort projects` row (action at the right on every week); the row's height does not change with the bar. PF 151; E4 addendum rule 6.
- [not told] The bar's accessible name follows the spec (hours spelled out, lower-case `no project`) over the plan's table. PF 152; E4 addendum rule 3.
- [not told] A from-scratch project re-sort deletes that week's earlier project comparisons and ranks when it completes; Escape writes nothing. PF 179 (implementing the owner's re-sort ruling).

### Slice F (margin questions, folder-linked Files)

- [not told] A margin question's passage and question are stored trimmed (the offset shifts by the trimmed lead). F2 addendum rules 2 and 6.
- [not told] Production margin answers go through the heuristic (`RoutedAiProvider` delegates `AnswerPassageAsync` to it, as it does project questions), whatever capture model is chosen. F2 addendum rule 5; PF 255 (Plan corrections).
- [not told] An anchored answer is not listed in the provenance panel under its own note (it still lists under other notes it cites). PF 156; F2 addendum rule 7.
- [not told] Card citations are shown and opened in title order; `Open source` opens the first one shown; a citation whose resource is gone is skipped. PF 154, PF 157; F3 addendum rule 7.
- [not told] Unplaced annotation cards go first, at the top; placed cards follow by passage position, then time. F3 addendum rule 8.
- [not told] A failed ask keeps the pinned passage and the question; success clears both; switching notes clears them; a refresh of the same note keeps them. F3 addendum rules 3 and 5.
- [not told] A failed annotation read on a selection change is logged and shows no cards, with no notice. PF 157.
- [told: read by owner, no ruling] While the margin column shows, the list/pane split goes from 1.15 : 1 to 1 : 2, so the list column's width changes between annotated and plain notes. PF 158, PF 471.
- [told: read by owner, no ruling] The header-row `Ask about this` button takes no keyboard focus; the keyboard route is the note's context menu. PF 158, PF 471.
- [not told] Resource titles in the reading pane now wrap, for every resource kind (not only notes). PF 158.
- [not told] A File row with no `link_kind` but a Drive folder id still reads as Drive (rows written by the installed pre-0019 build keep their link). PF 159.
- [not told] An unknown `link_kind` throws on read, so the whole Project fails to load; accepted, not masked in the UI. PF 159; F4 addendum "Carried into F4d".
- [not told] Folder item paths are stored exactly as given, not trimmed. PF 159.
- [not told] Folder reader: text files are read shared with other apps' writers and bounded at 1 MB + 1 byte. PF 169.
- [not told] A subfolder that can't be listed or a file that can't be read keeps every stored row and group under it; deletions inside stay hidden and the File still reads Synced. PF 170.
- [not told] Reparse points inside the folder are skipped; a junction or symlink chosen as the root itself is followed. PF 171; F4 addendum "Carried into F4d" (M1).
- [not told] Folder-link refusals show in the notice bar (the picker closes the New File flyout); opening the flyout clears stale link errors. PF 174.
- [not told] The new folder File's title defaults to the folder's name. F4 addendum F4d rule 2.
- [not told] Folder items get their own panel with `Open` and `Show in folder` (no `Open in browser`), the relative path shown in mono where a link shows its URL. PF 175; F4 addendum F4d rule 8.
- [not told] A folder item's chip on the Desk shows its file extension. PF 175.
- [not told] Known gap: an 8.3 short name or a symlink spelling of the data directory gets past the "part of / contains BeBoosted's data" root check. PF 176.
- [told: read by owner, no ruling] New accessible names `Linked to a folder on this computer` and `Sync this File with its folder now`; a folder that can't be read before any sync shows `That folder can't be read.` PF 472.

### Slice G (Horizon drawer, deadline moves)

Items the approved Slice G spec states (drawer width, `Ctrl+Shift+H`, Escape order, own drag format, no-op drops on the own week or before today) are not listed.
- [not told] A failed Horizon read is logged and keeps the last state, with no notice (the brief had said "as the Inbox handles its own"). PF 185.
- [not told] The Horizon cannot be toggled (chip or `Ctrl+Shift+H`) while the task editor or either sort is open. PF 186.
- [not told] Drawer layout: 165px week labels, a fixed 245px lines column so weekday columns are whole pixels; the drawer ends above the composer; the two drawers not overlapping at 1100×720 is recorded as today's layout, not a requirement. PF 186.
- [not told] Opening the Horizon moves focus to the first deadline title (or Close when empty); the Horizon stays open under the whole-task editor; a week with no deadlines shows a rule with `—`. G addendum G2 rules 6, 8, 9.
- [not told] A storage failure while undoing a deadline move keeps the entry so it can be retried. PF 188.
- [not told] A drop for a task completed, deleted or re-dated behind the Horizon writes nothing and reloads the Horizon. PF 188.
- [not told] While the Horizon is open, the toast centres in the room left of the drawer. PF 188.
- [told] Limitations: the drawer does not scroll during a drag; the expanded chat covers the toast. PF 272.
- [told] Grab cursor: the owner asked for none over Projects and Settings; the controller found the deadline lines set no cursor anywhere and changed nothing. PF 275.

### Slice H

"H addendum" = `task-H-addendum.md`, with its line numbers.

#### H1 (skip or move one occurrence)

The owner wrote "H1 is accepted" (PF 361) after the H1e review. That is acceptance of H1 as a whole, not approval of each ruling, so the H1 rulings below stay listed.
- [told] A skipped occurrence is not drawn on the Week grid (Today's muted row is approved separately). PF 190, PF 273.
- [told] Skip acts at once through the editor's unsaved-changes gate; Move is staged and saved with the editor. PF 190.
- [told] Dragging, resizing or nudging a moved occurrence changes only that occurrence; an ordinary occurrence still moves its whole series. PF 190.
- [told] Moving onto a date the series already occurs on is allowed (two occurrences of one session on one day). PF 190.
- [told] The service does not refuse skipping or moving a completed occurrence; only the UI withholds Skip on one. PF 190.
- [told] An occurrence exception is deleted by the series edit that orphans it (weekday removed, Repeats off). PF 190.
- [told] Chips are lower-case `moved` / `skipped`, upper-case only in the editor's section heading. PF 190.
- [told: owner aware, decision deferred to the final review] Today's `Change time` was added to repeating rows and moves only that occurrence (errors inline in its flyout), while a Week drag of an ordinary occurrence moves the series. PF 257, PF 199, PF 342, PF 513.
- [not told] A move that lands an occurrence exactly on its series' own date and times is a restore (its exception is removed), from a drag, the editor, a swap or a push. H addendum 58, 440.
- [not told] A series time edit never touches a moved occurrence; it keeps its own date and times. H addendum 62.
- [not told] A moved occurrence cannot cross midnight; refused with the existing `A block must end after it starts.` H addendum 57.
- [not told] An occurrence completed and then skipped still counts as realized wherever the ledger is read, but is not a scheduled occurrence and is not listed on Projects. PF 192, PF 196; H addendum 190, 285.
- [not told] Editor: an already-moved occurrence whose move fields were untouched sends no move when the same Save removes its weekday (the exception goes with the weekday); a move staged in that session is sent and refused inline. PF 192; H addendum 217.
- [not told] Projects Overdue: completing, skipping or moving ahead the most recent elapsed occurrence leaves no Overdue row; a completed occurrence moved in from ahead counts as that run (a tie counts too); a deciding occurrence moved into the past shows as Overdue at its shown date, even outside 14 days. PF 196; H addendum 297-299.
- [not told] Turning Repeats off on a moved occurrence prefills the one-off from where it sits; turning it back on restores the series' own times. PF 196.
- [not told] Session editor: the section label names the original date even when moved; first ticking Move fills the original date and the series' times; Skip/Restore and the Move checkbox join the Tab order before `Repeats`. PF 196; H addendum 233-240.
- [not told] Restore in a skipped occurrence's editor acts at once and closes the editor. H addendum 238.
- [not told] For a moved occurrence, the NOTE tab's `FROM` date and the Desk scope line show where it sits now (keys stay on the original date). H addendum 222.
- [told] A keyboard nudge or resize never restores a moved occurrence: a step landing exactly on the series' place takes one more step; a drag or the editor still restores. PF 198.
- [told] A moved block's accessible name ends `, moved` after any state (done, conflict). PF 198.
- [told] Turning Repeats off and on again puts the stored move back; the completion checkbox keeps its older behaviour. PF 198.
- [not told] On Today a moved row's accessible name says `moved`; two rows of one session on one day carry their time in the completion circle's name. PF 199; H addendum 303-304.
- [not told] Restore on a moved or skipped Today row is an icon button (`IconRepeat`) that keeps focus on the row (or the nearest row). H addendum 310.

#### H2 (swap or push on drop)

H2 controller rulings 2, 3, 6 and 9 were confirmed by the owner (H addendum 343; PF 341); the rest were reported 2026-11-13 with no recorded approval.
- [told] "Another session" for the flyout: a local one-off with no outcome on an open task, or an uncompleted occurrence of a local repeating session. H addendum 345.
- [told] Push order: overlapped sessions in start order (ties by id); each keeps its length and date. H addendum 348.
- [told] A swap in which either session would end after 23:59 is not offered (the service also refuses it). H addendum 349.
- [told] Cancel (the item, Escape, a click away) puts a moved session back and writes nothing; an Inbox drop schedules nothing. H addendum 351.
- [told] A dragged session with an outcome that changes date takes its ledger row and note; an Inbox-drop Push creates the session in the same transaction. H addendum 352.
- [told] The flyout opens at the drop point with focus on its first item; every item is reachable by keyboard. H addendum 354.
- [told] The displaced ghost is dashed graphite with no fill while hovering. H addendum 355.
- [told] The Push line and the toast count the whole chain the push moves, not only what the drop overlaps. PF 202.
- [not told] The dragged session's own end is clamped at 23:59 like any move; only pushed sessions are refused at midnight. PF 200.
- [not told] A pushed repeating target shows `moved` (with Restore on Today); restoring it and then pressing Undo is refused with the approved sentence. H addendum 428.
- [not told] A drop back on a session's own place takes today's path; hovering there draws no ghost. PF 203.
- [not told] A reload while the drop flyout is open closes it as Cancel. PF 203.
- [not told] After the flyout closes with a key held, focus returns to the block only at that key's release, repeats are swallowed, and the next key, pointer press or window activation restores focus if the release is lost. PF 203.
- [told] Press, release and press Enter again after a keyboard choice marks the block done ("accepted (owner told)"). PF 203.

#### H3 (session ledger and undo)

- [told] One ledger (the toast's and `Ctrl+Z`'s list), newest first, capped at 50 (oldest dropped). H addendum 494.
- [told] Undoing an older row does not withdraw the toast unless the toast was offering that entry. H addendum 495.
- [told] Approval entries take the same undo path as every other entry; a storage failure keeps any entry for a retry. PF 208; H addendum 496.
- [told] A row's text is frozen at the change (title as it was then), the deadline entry included. H addendum 497.
- [told] Consecutive arrow-key nudges or resizes of one session coalesce into one entry; a drag is one entry. H addendum 498.
- [told] Not entries: completing or reopening a whole task, Reopen on a session, creating a task in the editor, plan drafts. H addendum 499.
- [told] Undoing a task deletion: rank rows stay where they were; if a sort ran since and dropped the task, it comes back unranked there. H addendum 500.
- [told] A restored row whose project was deleted since comes back with no project (checked just before the restore's transaction). H addendum 501; PF 209.
- [told] The ledger drawer opens on the right in the Horizon's place; opening one closes the other; the Inbox can stay open beside either. H addendum 502.
- [told] The toast's message is read before `Undo` (reading order). H addendum 504.
- [told] The session editor's Save (including a staged one-occurrence move) makes no ledger entry; its immediate Skip, Restore and Remove do. PF 211.
- [told; open question 2] Undoing an approval is refused when any session it would delete has an outcome, a ledger row or a note since (a 1.1.0 defect); the refusal says "calendar block", whose wording is open with the owner. PF 210, PF 268; H addendum 606.
- [told; open question 1] The toast raised above the drawers covers the Inbox's Plan… and Priority Sort buttons at 1100×720 for its 10 s; Escape and clicks don't dismiss it; the scrim no longer dims it (controller recommends making it dismissable). PF 213, PF 267; H addendum 618.
- [not told] No planning proposals are restored by any undo, whatever their status (the owner ruled only on pending ones); new limitation: undoing a task's deletion does not bring back the undo of the approval that scheduled its sessions. PF 209; H addendum 586.
- [not told] A refusal whose sentence says what to do first ("discard it", "reopen it") keeps its entry; every other refusal removes it, "has changed since" included, even where undoing a newer entry first would let it succeed. PF 208; H addendum 590, 596, 600.
- [not told] Limitation: undoing an older change out of order can be refused for good when a newer change removed what it needs. H addendum 600.
- [not told] A restore or an outcome's undo never puts open work on a task completed since: Done's undo is then stale (removed); Didn't happen's asks to reopen and keeps its entry. PF 209; H addendum 610.
- [not told] Every "dead" check runs before any clearable one, so "discard it" / "reopen it" shows only when doing it will let the undo succeed. H addendum 614.
- [not told] A storage failure on an approval undo now reports through the shared guard's notice, not on the toast. H addendum 582.
- [not told] A change that changes nothing writes nothing and records no entry: a drop back on its own place, Change time saved unchanged, a draft proposal dropped on its own slot, an unchanged Save in either editor. PF 212, PF 214; History PF 91-92.
- [not told] An unchanged whole-task Save no longer backfills the task's `OriginalEstimate`, and no longer announces a change. PF 215.
- [not told] A length-only change on Today's repeating row is recorded as a resize. History PF 91 (`d35eb40`).
- [not told] A row's Undo is gated as `Ctrl+Z` is; it keeps focus in the list; its help text is the row's words; one press undoes one entry (a double click's second click and a held Enter's repeats do nothing). PF 213; History PF 91 (`d2d592e`).

#### H4 (compact Week cards, date fields)

- [told] The compact card's tooltip reuses the block's whole time text plus the title (`10:00 – 11:00 · 1 h · Lab app`), so it carries the duration the mockup omits. PF 276; H addendum 566.
- [told] One shared date-field face everywhere (both editors and the Today flyout): `MMM d, yyyy` in mono, at least 32px tall, an empty date shows `—`. The owner approved only the layering approach. PF 274; H addendum 567; PF 371.
- [told] A crowded card's accessible name also says "needs an outcome". PF 276.
- [told] Option A's measured cost: on a lone block `Needs outcome` shows only from about 1,744px wide and `moved` from about 1,191px; neither shows in a two-way overlap at any tested size; three older tests moved to larger windows. PF 205; H addendum 578.
- [not told] A title narrower than 48px is never trimmed; each block has one tooltip, set only while it is compact or has dropped something. PF 206.

#### H5 (date and time pickers by keyboard)

- [told only through post-install checks 9-10] Beyond the owner's session-editor ruling: Tab/Shift+Tab move between a picker's columns; Escape in an open picker closes only the picker in every editor and the Today flyout; Enter/Space puts focus in the picker's first column everywhere; a picker closes when focus leaves both field and picker. PF 204; PF 449-450.

#### H6 (failed-launch log)

- [not told] A Drive item is identified by `Resource.Drive`, in the order Open takes its paths; a stream-suffixed name logs extension `(other)`; an address that does not parse logs no origin. PF 207.

### Launch path

No unapproved controller rulings: the launch-site list, the Explorer full path, the bare-name refusal, the macOS corner and the plain launch sentences were all approved by the owner (PF 193-194; PF 345-358). The failed-launch log details are under H6.

### Process (no app effect)

- [not told] After a subagent's test run is stopped for low memory, the controller reruns that suite in the foreground once about 5 GB is free, under the owner's "run it in pieces" instruction. PF 148.

### Counts

- **A (explicitly approved, confirmed or overruled by the owner; not listed here): 43**.
- **B (told the owner, no explicit approval): 51** (includes 10 "read by the owner 2026-11-12, no ruling", 2 rulings behind the open questions, and 11 H1 items told before the owner's blanket "H1 is accepted").
- **C (not recorded as told): 108.**
- Per area (B / C): A 0/4 · B 3/6 · C 5/21 · D 0/10 · E 0/11 · F 3/19 · G 2/7 · H1 11/12 · H2 9/5 · H3 13/10 · H4 4/1 · H5 1/0 · H6 0/1 · launch path 0/0 · process 0/1.
- Not counted: items the approved Slice E, F and G specs already state; pure mechanics (types, signatures, commit splits, test rigs, test rewrites).

## Also found (documents, not code)

For the implementation report at Program close; neither changes the app.
- The plan's Known limitations still say "The Desk embeds the full File surface rather than a read-only reading mode; edits made there are real." That is out of date: the Desk's File column is reading-only (the owner's ruling of 2026-11-11, C4). Say so in the report rather than copying the line.
- The verification record's Slice E "Design rulings carried forward" still says a week's project sort "cannot be redone when nothing is new: the action is disabled". The owner overruled that on 2026-11-12 (`Re-sort projects` starts a full sort from scratch, built in G0b). The Slice E spec's Amended block has the ruling; the record's line is history, but the report should state the current behavior.

## What I could not verify by reading alone

- **Nothing was built, run or tested.** Test counts, format, build, publish and the disposable-profile launch are the controller's gate records at `7d47a18`; `f8e2442` adds only the verification record and captures (no code). I confirmed by `git diff --stat 7d47a18..f8e2442` only that no `src/` or `tests/` file changed after the gate.
- **Items 58 and 74 are reasoned from the code**, not observed. For item 74, `ViewLocator` (a plain `IDataTemplate`, `ViewLocator.cs`) builds a new `CalendarView` each time the Calendar section returns, and the H3d review reached the same conclusion; the stuck toast itself was not watched on screen.
- **The real profile.** Whether the live profile is still at schema version 14 (see section 3, item 8), and the backfill's row count against real data, are for the copy check before `.\bb install`.
- **The live checks no test can make:** the real Windows popups (the drop flyout and every picker), the operating system's drag loop on the Horizon, `Didn't happen` clicked once in the installed app, OneDrive with its client running, 200% scaling, a screen reader, and macOS (`⌘⇧L`, `/usr/bin/open` with its argument list). Each is already listed in the verification record and the owner's post-install checks.
- **Copy.** Section 2a lists what the string audit could not match to an approved source; a string that is approved in a conversation the progress file does not record would show up there as unapproved.
