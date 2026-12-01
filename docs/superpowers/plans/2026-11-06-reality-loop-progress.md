# Reality Loop program: progress

Plan: `docs/superpowers/plans/2026-11-06-reality-loop-program.md`
Verification record: `docs/superpowers/plans/2026-11-06-reality-loop-program-verification.md`
Branch: `feature/reality-loop`, cut from `13a3475` (`feature/drive-linked-files`).
Worktree: `C:\Users\daria\wkspaces\BeBoosted-reality-loop`. The main checkout stays on `feature/drive-linked-files` and is not used for this program.

Read this file first when resuming.

## Where things stand

- **Slice A is closed** (2026-11-10). A1–A7 are committed, reviewed, and ticked; the gate passed at `8187e9c`; the verification record has the counts.
- **Slice B is closed** (2026-11-10). B1 (`18fc231`), B2 (`13f0739`, `7ad009e`, `ad3d0a2`), B3 (`f8b6ac9`), and B4 (`928f460`, `44e1e0b`) are committed, reviewed, and ticked; the gate passed at `44e1e0b`; the verification record has the counts and the capture review.
- **Slice C is closed** (2026-11-11). C1 (`4d59ebc`), C2 (`0b2f37c`, `40875d5`, `db25aad`), C3 (`8b9bdea`, `188064c`) and C4 (`5418389`, `ef3e2d0`, `4403eff`) are committed, reviewed, and ticked; the gate passed at `4403eff`; the verification record has the counts and the capture review.
- **Slice D is closed** (2026-11-11). D1 (`eb9a9d8`), D2 (`702483b`, `5c382fb`) and D3 (`206dabc`) are committed, reviewed, and ticked; the gate passed at `206dabc`; the verification record has the counts and the capture review.
- **Slice F is closed** (2026-11-12). F1 (`954fd9c`), F2 (`0b64f99`), F3 (`2cc0e47`, `d98ab90`, `fe3472a`, `1146b36`) and F4 (`3e15c45`, `525a2bb`, `f3ac320`, `7d71503`, `bb425c8`, `84104a8`, `fe4fd21`, `2b54197`) are committed, reviewed, and ticked; the gate passed at `0334fa3`; the verification record has the counts and the capture review.
- **Slice E is closed** (2026-11-11). E1 (`f3f27c2`, `5172b89`), E2 (`e1805c5`, `e1711f6`), E3 (`49e83c7`; `4eceb0b`, `0d21ccc`) and E4 (`9a2eced`, `1a4ca5d`) are committed, reviewed, and ticked; `24ab00c` adds the overlay capture size; the gate passed at `1a4ca5d`; the verification record has the counts and the capture review.
- **Slice G is closed** (2026-11-12). G1 (`7b7ee1a`, `420eb59`), G2 (`f9e7e00`, `da03438`, `f12ef81`) and G3 (`5022ac3`, `23288fd`) are committed, reviewed, and ticked; the gate passed at `23288fd`; the verification record has the counts and the capture review.
- **Current slice and task:** **Slice H is closed** (gate green at `7d47a18`). **Program close is under way.** H7 is done: `7a2e087` + `c7afd7c` (the toast's ×, its timer, a held Enter), `21fc87b` (the approval refusals), `6f101da` (the owner's copy rulings and the last "block" sentences), `d74448b` (the × keeps its rounded look across a square hit area; the toast's tests no longer depend on wall-clock time), each reviewed. H8 `cb0610f` (turning Repeats off and on keeps a stored completion), reviewed and approved; `44e4395` holds the toast's time in the Horizon's tests. Version 1.2.0 is committed (`ada8c16`). **Program-close gate green at `8066edc`** (verification record, "Program close"); **the migration check on a copy of the real profile passed** (2026-11-17). **The owner answered the five copy questions on 2026-11-18** (all five as recommended, below): `4ac1ebb`, red first, reviewed (approved with notes). **Gate green at `aab8d0a`** (2026-11-18): format clean, build 0 warnings, `BeBoosted.Tests` 1561, `BeBoosted.Desktop.Tests` 1100 + 1073 passed, 25 skipped, publish clean (`1.2.0+aab8d0a`), launch window at 3.3 s, exit 0. **Version 1.2.0 is installed** (`.\bb install`, 2026-11-18; the installer backed up the database to `backups\20261118-130347`). The implementation report is complete (`411ca0c`, then the merge hashes on `main`). **Merged locally, 2026-11-18:** `feature/drive-linked-files` into `main` (`62956fe`), then `feature/reality-loop` (`2dcdd24`), both `--no-ff`. **`main` pushed to GitHub on 2026-11-30** at the owner's request, to work on another computer (through `dc151ee`, then this line); the `v1.2.0` tag and the worktree and backup cleanup still wait for the checks. The main checkout is now on `main`. **The program's work is done.** **The owner's decisions after the install (2026-11-18, below):** hold the push until the eleven post-install checks pass (a fix for any failure lands on `main` first); on the owner's "push", push `main` and tag `aab8d0a` as `v1.2.0`, then remove the worktree (the branch stays) and the untracked-files backup folder. **Waiting on the owner:** the post-install checks, reported by letter (a–k are checks 1–11; the first open of the installed app moves the live profile to schema 20).
- **Counts at `7437a6c` (Slice F baseline):** `BeBoosted.Tests` 1009 passed; `BeBoosted.Desktop.Tests` 1052 passed / 13 skipped. At `954fd9c` (F1): 1023; 1052 / 13. At `0b64f99` (F2): 1048; 1052 / 13. At `d98ab90` (F3a + fix): 1050; 1101 / 13. At `1146b36` (F3b + fix): 1050; 1124 / 14 (one more opt-in capture). At `525a2bb` (F4a + fix): 1113; 1124 / 14. At `7d71503` (F4b + fix): 1113; 1187 / 14. At `84104a8` (F4c + fix): 1154; 1187 / 14 (Desktop measured at `bb425c8`; the fix touches no Desktop code). At `2b54197` (F4d + fix): 1167; 1215 / 15. At `d6e0559` (owner rulings before G1): 1184; 1302 / 15. At `f12ef81` (G1 and G2 with fixes): 1184; 1376 / 16. At `5022ac3` (G3): 1184; 1401 / 17. At `23288fd` (G3 fix, the Slice G gate, the Slice H baseline): 1184; 1422 / 18. At `b8bf6a5` (H1a): 1214; 1422 / 18. At `e0b7db8` (the open allowlist): 1214; 1505 / 18. At `2cb0342` (H1b): 1275; 1508 / 18. At `0dc49c7` (29 types; Show in folder on the Desk): 1275; 1528 / 18. At `4476c3a` (H1c): 1299; 1532 / 18. At `cdf4662` (Explorer by full path): 1299; 1550 / 18. At `f7bd5fc` (H1d): 1299; 1596 / 19. At `43a9110` (H1c fix): 1313; 1597 / 19. At `7279e43` (H1d fix): 1313; 1620 / 19. At `def09fb` (the refused-reveal sentence): 1313; 1625 / 19. At `defe898` (H1e): 1316; 1678 / 21. At `97c6408` (no platform text in a launch notice): 1316; 1686 / 21. At `71ad215` (H2a): 1377; 1686 / 21. At `f652670` (the launch log leaves out paths and addresses): 1377; 1687 / 21. At `95c6904` (H4): 1377; 1713 / 23. At `65d0a73` (H2a fix): 1420; 1713 / 23. At `7632751` (H4 fix): 1420; 1730 / 23. At `2383edd` (H2b): 1422; 1776 / 24. At `dc09b7c` (H4 second fix): 1422; 1780 / 24. At `7352f8b` (H2b fix): 1422; 1798 / 24. At `106648c` (H5): 1422; 1829 / 24. At `8ea63b4` (H2b second fix): 1422; 1832 / 24. At `654294a` (H5 fix): 1422; 1860 / 24. At `01f46a5` (H5 second fix): 1422; 1891 / 24. At `773c632` (H4c): 1422; 1919 / 24. At `6d47116` (H6, the launch log's source and extension): 1422; 1934 / 24. At `dd8cc89` (H6, the unplaced reason's duration): 1427; 1934 / 24. At `98d590a` (H4c fix): 1427; 1936 / 24. At `8278568` (H6 follow-up tests): 1427; 1942 / 24. At `a5af745` (H3a): 1427; 1960 / 24. At `9548f18` (H3b, restores): 1444; 1965 / 24. At `4863738` (H3b, reverses): 1502; 1965 / 24. At `4349830` (H3a fix): 1502; 1969 / 24. At `c3f0448` (H3b fix): 1515; 1969 / 24. At `6dc7b14` (H3b, Done is stale): 1515; 1969 / 24. At `cd6279d` (H3a-O1): 1518; 1969 / 24. At `5950735` (H3c): 1518; 2041 / 24. At `f7bd989` (H3a-O1 fix): 1521; 2041 / 24. At `9755f64` (H3d; the full Desktop run made by the controller): 1521; 2083 / 25. At `d35eb40` (H3c fix): 1521; 2093 / 25. At `d2d592e` (H3d fix; controller's run): 1521; 2104 / 25. At `7d47a18` (H3e; controller's run, then the Slice H gate): 1530; 2112 / 25. Migration 0020 (`occurrence_exceptions`) is the last; next free migration: 0021. Migration 0020 (`occurrence_exceptions`, H1a) is taken; next free migration: 0021. Migration 0019 (`linked_source_kind`) is taken. Migration 0018 (`answer_anchors`) is taken.
- **Machine note:** this machine runs short on memory. Run the gate as separate commands, one test project at a time, in the foreground. Background runs were stopped by the harness twice (2026-11-10). Implementers are told to run every dotnet command in the foreground and to stop if one is killed.
- **Spec reviews:** Slice E's spec is approved (2026-11-10); Slice F's is approved with amendments (2026-11-12). Slice G's is approved with four conditions and one clarification (2026-11-12). On 2026-11-13 the owner ruled that superseding rulings are recorded as a dated **Amended** block at the top of a spec, the body left as approved; the Slice E, F and G specs carry one.
- **Gate launch step (owner ruling, 2026-11-13):** wait for the main window, up to 60 s, and then run the 5 seconds. A cold start on a loaded machine is not a failure.
- **Gate note:** capture the full failure output on every gate run (`--logger trx`, and never cut the console to its last lines). The Slice E intermittent failure was a pool-thread dispatcher race and is fixed in `7437a6c`. Rule for new code: a view model never constructs an `AvaloniaObject` (`SolidColorBrush`, controls, `DispatcherTimer`). Use immutable brushes (`ProjectsViewModel.BrushFor`) or let the view build them, because plain tests run view models on pool threads beside the headless UI session.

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
| 2026-11-10 | Slice B: B1 `18fc231` (review clean); B2 `13f0739` plus one fix round `7ad009e`, `ad3d0a2` (re-review clean); B3 `f8b6ac9` (review clean); B4 `928f460` plus one fix round `44e1e0b` (re-review clean). |
| 2026-11-10 | Slice B gate passed at `44e1e0b`; Slice B closed. |
| 2026-11-10/11 | Slice C: C1 `4d59ebc` (review clean); C2 `0b2f37c` plus `40875d5` (an older editor-save defect the review found) and `db25aad` (re-review clean); C3 `8b9bdea` plus one fix round `188064c` (re-review clean); C4 stopped once on the File view (owner chose a reading-only column), then `5418389` plus fix rounds `ef3e2d0` and `4403eff` (an older flyout-click defect; re-review clean). |
| 2026-11-11 | Slice C gate passed at `4403eff`; Slice C closed. |
| 2026-11-11 | Slice D: D1 `eb9a9d8` (review clean); D2 `702483b` plus one fix round `5c382fb` (re-review clean); D3 `206dabc` (review clean). Gate passed at `206dabc`; Slice D closed. |
| 2026-11-11 | Slice E: E1 `f3f27c2` plus a test fix `5172b89`; E2 `e1805c5` plus a test fix `e1711f6`; E3 in two parts, `49e83c7` (review clean) and `4eceb0b` plus one fix round `0d21ccc` (a failed save could not be retried); E4 `9a2eced` plus one fix round `1a4ca5d` (constant row height, stale bar on a failed read). Gate passed at `1a4ca5d` (one Desktop test failed once, unidentified, and passed on rerun); Slice E closed. |
| 2026-11-12 | Slice F spec approved with five amendments, folded in at `865a087`; B3 deadline-before-shortfall confirmed. Owner-requested flake reruns: run 1 passed, run 2 failed (`UnifiedTaskUiTests.WeekHeaderClick_DoesNotOpenNewTask`, headless setup "a different thread owns it"). Cause: E4's `SolidColorBrush` made on pool threads by plain tests. Fixed red→green in `7437a6c`; two full reruns passed. |
| 2026-11-12 | F1 `954fd9c`: migration 0018, `PassageAnchor`, `Annotation`, `GetAnnotations`, `Delete` (review: approved with minors). |
| 2026-11-12 | F2 `0b64f99`: `AskAboutPassageAsync`, `IAiProvider.AnswerPassageAsync` with a default body, the question-led heuristic, the router member, `AddWithAnswer` (review: approved with minors). |
| 2026-11-12 | F3a `2cc0e47` (view models, placement, `AiService.GetAnnotations`/`RemoveAnnotation`) plus one fix round `d98ab90` (offset-first test, pin guard by reference, culture and tie-break tests); re-review approved. F3b (the view) started. |
| 2026-11-12 | F3b `fe3472a` (the view: selectable note with lime-wash runs, header-row and context-menu Ask about this, 280px column with cards placed level with their passages, captures) plus one fix round `1146b36`; re-review approved. F3 ticked. |
| 2026-11-12 | F4a `3e15c45` (migration 0019, `LinkedSourceKind`, `FolderLink`, `FolderItem`, `SourceMissing`, mapping) plus one fix round `525a2bb` (a Drive row with no `link_kind` still reads as Drive; folder paths stored as given); re-review approved. |
| 2026-11-12 | F4b `f3ac320` (`ResourceOpener`: the one open path; folder items open by local path; executables refused) plus one fix round `7d71503` (stream-suffixed names refused; launched-path test); re-review approved. |
| 2026-11-12 | F4c `bb425c8` (`LinkedSyncPlanner`/`LinkedSyncApply` core, Drive as adapter, `IFolderSource`/`LocalFolderSource`, `FolderSyncService`; Drive tests unedited, 129 → 129) plus one fix round `84104a8` (reads share with writers; unreadable children keep their rows; junction, ACL and six Drive regression tests); re-review approved. |
| 2026-11-12 | F4d `fe4fd21` (link a folder from New File; `FOLDER` badge, status, guard and delete wording; folder item panel with Open / Show in folder) plus one fix round `2b54197` (refusals reach the notice bar; stale link errors cleared; composition test); re-review approved. F4 ticked. |
| 2026-11-12 | Slice F gate passed at `0334fa3`: format, build, Tests 1167, Desktop 1215 / 15 (first run), publish, launch exit 0 with migrations 18 and 19 logged, six captures. Slice F closed. |
| 2026-11-12 | Owner approved the Slice G spec with four conditions and one clarification (folded in at `b672e14`) and settled the open list. |
| 2026-11-12 | Owner rulings applied before G1: `5b3e019` (plain Why durations), `964fd7c` (online-only files never indexed), `0f8f941` (executable list of 31), `d6e0559` (`fix: owner rulings from the open list`: re-sort from scratch, B4 notices to the toast, trail-read sentence, coverage label rule, two data-folder sentences). Both reviews: approved with minors. |
| 2026-11-12 | G1 `7b7ee1a` (Horizon read model, shell state, chip text) plus one fix round `420eb59` (a failed Horizon read is logged and stays quiet; lower-bound, tie-break and chip-notification tests); re-review approved. |
| 2026-11-12 | G2 `f9e7e00` (the drawer, the chip, `Ctrl+Shift+H`, captures) plus fix round `da03438` (the Horizon cannot be toggled behind the editor or a sort; focus fallback; week labels in the primary ink) and controller follow-up `f12ef81` (the lines' column is 245px, seven whole weekday columns); re-review approved. Two implementer Desktop runs were killed for low memory; the controller ran the suite alone each time. |
| 2026-11-12 | G3 `5022ac3` (move a deadline by dragging its line to another week; one undo list of `IUndoEntry`; the toast's button is `Undo`) plus one fix round `23288fd` (moves only while the Calendar section shows; a lost release disarms the drag; `Ctrl+Z` off under the editor and the sorts; the long notice wraps; 21 more tests). Review: changes required, then approved with minors. |
| 2026-11-12 | **Slice G gate passed at `23288fd`**: format 0; build 0 warnings; `BeBoosted.Tests` 1184; `BeBoosted.Desktop.Tests` 1422 / 18 on the first run; publish OK; disposable-profile launch exit 0 with migrations 1–19 (the first start was slow and had no window at 5 s; the second run waited for the window); seven captures reviewed. |
| 2026-11-12 | Slice H prepared while G3 was in review: read-only code maps for H1 and for H2 and H4, and the controller's rulings for H1 (workspace files `task-H1-code-map.md`, `task-H2-H4-code-map.md`, `task-H-addendum.md`). |
| 2026-11-13 | Owner rulings: H2's Swap and Push semantics; the executable list becomes an allowlist; superseded specs get Amended blocks; `Ctrl+Z` off under the editor and Calendar-only deadline moves approved; the dead undo entry and the covered toast go to H3; the gate's launch step waits for the window; H1's weekday figures follow a moved occurrence to its effective date. |
| 2026-11-13 | H1a `b8bf6a5` (migration 0020 `occurrence_exceptions`, the `OccurrenceException` record, its repository, the seventh argument of `ICalendarMutations.Execute`; no behavior change). 30 new tests; 31 files touched only mechanically. |
| 2026-11-13 | `e0b7db8`: a mirrored folder item opens only if its type is on the owner's allowlist of 33; the 31-entry denylist is gone. |
| 2026-11-13 | H1a review: approved with minors (the in-memory double was more lenient than SQLite; two rigs with a split store). Allowlist review: approved with minors; it raised two points for the owner. |
| 2026-11-13 | Owner rulings, second message: the list drops `.xml .doc .xls .ppt` (29 types, no "open anyway"); the Desk row gets Show in folder; the four H2 strings are approved and the four H2 readings confirmed; the Week-drag and Today mismatch goes on the deferred list. |
| 2026-11-13 | H1b `2cb0342` (`SkipOccurrence`, `MoveOccurrence`, `RestoreOccurrence`; `GetOccurrences` applies exceptions; an occurrence carries its original date and its own times; the editor's save takes an occurrence request in the same transaction; orphan cleanup). 61 + 3 new tests; the 266 existing calendar-service tests pass unedited. Review: approved with minors, no production defect. |
| 2026-11-13 | `0dc49c7`: 29 openable types; `Show in folder` on the Desk for an item with no Open (the File view's action and accessible name); the stream check has cases only it refuses; `Open` reads the stored location once. |
| 2026-11-13 | H1c `4476c3a` (coverage, calibration and project rows follow occurrence exceptions; the owner's weekday test against the draft reality line, in three cases) plus fix round `43a9110` (coverage counts instead of building a list: 513 MB to 20 KB for a far deadline; the Projects Overdue row clears on a skip or a move ahead; rigs share one exception store). Review: changes required, then approved with minors. |
| 2026-11-13 | `cdf4662` (controller): Show in folder starts Explorer by its full path; `/usr/bin/open` on macOS with the path in `ArgumentList`; one `Launch` helper refuses a bare program name; help text on the Desk's Show in folder. Found by the re-review of `0dc49c7`. Review: approved with minors. |
| 2026-11-13 | H1d `f7bd5fc` (the session editor's Skip, Move and Restore; the Week block's `moved` chip; a moved occurrence drags, resizes and nudges by itself) plus fix round `7279e43` (the new controls join the Tab order; focus stays on a moved occurrence after a keyboard nudge; the chip's screen-reader name; `, moved` in the block's name). The fixer's full Desktop run was killed for memory; the controller ran it alone (37 minutes on a loaded machine) and committed. Review: changes required, then approved with minors; three rulings from the re-review are H1e's first items. |
| 2026-11-13 | `def09fb` (controller, owner ruling): a reveal refused for want of Explorer's full path reads `Couldn't show '{name}' in its folder.`; the refusal is its own exception type; the detail is logged. |
| 2026-11-13 | H1e `defe898` (Today: `Change time` moves one occurrence, `moved` and `skipped` chips, skipped rows stay as muted rows with Restore; Projects rows keyed by the original date; a keyboard step never restores a moved occurrence; all thirteen items of the H1d review's list, the six wrong writes included). The implementer stalled on a harness watchdog mid-run; the controller checked the tree held no temporary change and resumed it. |
| 2026-11-13 | `97c6408` (controller, owner ruling): a failed or refused Open reads `Couldn't open '{name}'.`, a failed or refused Show in folder reads `Couldn't show '{name}' in its folder.`; the platform's text is logged, and the launch result has no message field; a link's Open is guarded like a file's. |
| 2026-11-13 | H1e review: approved with minors, no defect; all thirteen acceptance items fixed, each with a test that fails without its fix. **The owner accepted H1.** Its leftovers (two unpinned Projects writes, five unpinned behaviors, one more way a key press restores, the Reopen gate) are H2b's first items. |
| 2026-11-13 | H2a `71ad215` (`SwapSessions`, `PushLater` for a session and for an Inbox drop, `UndoSwapOrPush`, `GetDisplaceableSessions`; one transaction each). 61 new tests; the 356 existing calendar-service tests pass unedited. In review. |
| 2026-11-13 | `f652670` (controller, owner ruling): a failed launch's log entry holds the resource id, kind, exception type and system error code, with no exception attached; a web address is logged as scheme and host only. |
| 2026-11-13 | H2a review: approved with minors, no defect. Launch-log review: approved. |
| 2026-11-13 | H4 `95c6904` (two kinds of compact Week card; a mono tooltip with the time and title; one shared date-field face layered over the stock picker). The implementer stopped before coding when the first ruling would have broken two H1d tests; the ruling changed and the owner approved it. Two harness stalls, nothing lost. 26 new tests; no existing test edited. In review. |
| 2026-11-14 | H4 review: changes required for one finding (a compact card's tooltip can open during a drag or a resize, showing the time from before it); the rest are test gaps and wording. It verified that the squeezed `Needs outcome` chip predates H4 (since `30232a1`, in 1.1.0). |
| 2026-11-14 | H2a fix `65d0a73` (`CanSwap` and `PreviewPush`, each sharing its logic with the write it mirrors; three clauses of the undo's re-read pinned; an Inbox push refuses a non-positive duration). Re-review: approved with minors. H2a is done. |
| 2026-11-14 | H4 fix `7632751` (a crowded card is its title alone; no tooltip opens during a move or a resize; a block's accessible name says "needs an outcome" and "done" as well as "conflict"; a date field's button reports the field's name). The fixer's full Desktop run was killed for memory; the controller ran it alone and committed. Re-review requested. |
| 2026-11-14 | H2b `2383edd` (the swap-or-push flyout on the Week grid for both gestures; the displaced ghost; one undo entry per Swap and Push; the H1e leftovers; the owner's muted-row ruling). Review: approved with minors; fix round being built. H4 second fix round `dc09b7c` (a crowded card hides its `…` too; three paths pinned). Re-review: approved. |
| 2026-11-14 | **Owner rulings on every open question** (keyboard gap: fix it here; squeezed block: option A; H3 copy table approved with changes; both log fields; `UnplacedReason`; the rest accepted). Folded in verbatim. |
| 2026-11-14 | H4c `773c632` (on a squeezed Week block the checkbox and `…` never give way; the title trims to 48px, then the session label, `Needs outcome` and `moved` drop whole, in that order, into the block's tooltip). The implementer stopped on three older tests that option A contradicts; controller ruling below. Review: changes required for one Important finding (a block whose tooltip switched between two controls on a window resize threw on the third hover, and the fourth throw in 30 seconds would close the app); fixed in `98d590a` (one tooltip control per block; the throw reproduced headlessly on the old code first). Re-review approved. The tooltip came with H4, so the installed 1.1.0 never had it. **H4c is done.** |
| 2026-11-14 | H6 `6d47116` (a failed launch's log entry names its source, `mirrored folder`, `Drive`, `stored file` or `web link`, and a local file's extension) and `dd8cc89` (the unplaced reason formats its duration like the Why line; the one test pinning `60 min` edited with approval). Review approved with minors; its test gaps added in `8278568` (an address that does not parse leaves nothing in the log; extension edges). **H6 is done.** |
| 2026-11-14 | H3a `a5af745` (one ledger of the last 50 undoable changes, read by the toast and `Ctrl+Z`; one undo path for every entry, a dead entry removed with its sentence and no fall-through; the owner's approval and deadline wording; ruling 11's renames). The implementer stopped on three tests that pinned approvals' separate undo path; ruling 3 decided them. Review: changes required (an approval refused because another draft is active lost its entry, though its sentence promises a retry); fixed in `4349830` with `UndoBlockedException`, a refusal that can clear and keeps its entry. Re-review approved. **H3a is done.** |
| 2026-11-14 | H3b `9548f18` (the service restores a deleted task or removed sessions with the same ids; the owner's dump test compares every table) and `4863738` (a reverse for each recorded change, each re-reading and refusing with the owner's stale sentence when anything changed since). Review: changes required (a restore could put a repeating schedule back on a task completed since); fixed in `c3f0448` (refused with "reopen it", which can clear) and `6dc7b14` (Done's undo on a completed task is stale, since reopening clears Done). Re-review approved. **H3b is done.** |
| 2026-11-15 | H3a-O1 `cd6279d`: undoing an approval is refused as stale when a session it would delete has an outcome, a ledger row or a note since. **A defect in the installed 1.1.0** (see the verification record). |
| 2026-11-15 | H3a-O1 review: changes required (the clearable "discard it" refusal was checked before the new dead one, so following its sentence led to a refusal for good); fixed in `f7bd989` (every dead check runs before any clearable one, on every undo path). Re-review approved. **H3a-O1 is done.** |
| 2026-11-15 | H3c `5950735`: an undo entry, in the owner's words, at every change of ruling 6, on every surface (Week, Today, the Desk, the editors' immediate actions, Inbox drops, Projects); repeated arrow-key steps on one session make one entry. The implementer stopped on 15 existing tests that pinned "no entry" or "no toast"; all approved. Review: changes required (a drop back on its own place, or Change time saved unchanged, still wrote the session and made the entry before it stale); fixed in `d35eb40`. |
| 2026-11-15 | H3d `9755f64`: the ledger's drawer, `This session`, on `Ctrl+Shift+L`, in the Horizon's place; the toast raised above the drawers (ruling 10). The implementer's full Desktop run was stopped for memory; the controller ran it (2083 / 25) and committed. Review: changes required (a double click or a held Enter on a row's Undo undid several entries; focus lost when a row leaves another way); fix round next. |
| 2026-11-15 | H3c fix `d35eb40` (a drop back on its own place, or Change time saved unchanged, writes nothing; a length-only change on Today's repeating row reads as a resize) and H3d fix `d2d592e` (one press on a row's Undo undoes one entry: the second click of a double click does nothing, and a held Enter's repeats reach nothing until its release, through H2b's wait moved into a shared `KeyReleaseWait`; focus stays in the list when a row leaves by any path). Both re-reviews approved. **H3c and H3d are done.** From here the controller runs every full Desktop suite: the harness stopped every implementer's full run that day. |
| 2026-11-16 | H3e `7d47a18`: an editor's Save, or a plan-draft proposal dropped back on its own slot, that changes nothing writes nothing; Today's unchanged Change time returns focus to its row. The controller's first full run was stopped for memory; the owner chose to hold, then to continue; the rerun was green (2112 / 25). Review approved. **H3e is done; Slice H's tasks are all done.** |
| 2026-11-16 | **Slice H gate green at `7d47a18`:** format, build (0 warnings), `BeBoosted.Tests` 1530, `BeBoosted.Desktop.Tests` 2112 / 25, publish, a disposable-profile launch (window at 5.6 s, exit 0, migrations 1–20, no warnings), 16 captures in `docs/implementation/screenshots/H/`. Plan's H3 and gate ticked. **Slice H is closed.** |
| 2026-11-14 | H2b fix rounds `7352f8b` (the drop flyout survives a failing read, a reload and its own slot; focus returns after it closes, waiting for a choosing key's release; the displaced ghost drawn above the blocks) and `8ea63b4` (the wait covers every close made with a key; a detached block view ignores keys). Re-reviews approved. **H2 is done.** |
| 2026-11-14 | H5 `106648c` (the session editor's six date and time fields open on Enter or Space; Escape closes the picker and returns focus) plus `654294a` (Tab moves between a picker's columns; the whole-task editor and the Today flyout get the same Escape, which found and fixed a defect in the installed build: Escape in a whole-task editor picker closed the editor and discarded every unsaved edit) and `01f46a5` (Enter or Space puts focus in the picker everywhere; a picker closes when focus leaves it). Reviews approved. **H5 is done.** |

## Baseline

The master prompt expected 756 + 808 passed / 4 skipped at `13a3475`. The earlier run measured 1,588 passed / 4 skipped there. Measured in this session:

| Head | `BeBoosted.Tests` | `BeBoosted.Desktop.Tests` |
|---|---|---|
| `7e9dd60` (Slice A as first committed) | 809 passed | 824 passed / 5 skipped |
| `00d0e81` (after fix round 1) | 839 passed | 825 passed / 5 skipped |
| `80cc47d` (after fix round 2) | 843 passed | 825 passed / 5 skipped |
| `8187e9c` (after A7; **Slice B baseline**) | 849 passed | 825 passed / 5 skipped |
| `44e1e0b` (after B4; **Slice C baseline**) | 882 passed | 870 passed / 7 skipped |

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
- B2: the coverage label sits beneath the rule, as mockup A1 draws it, not to the right of the row's meta as one sentence of B2 says. Cost if wrong: a layout move in one shared control.
- B2: the rule appears on Inbox rows, Daily unscheduled rows, and pending Daily session rows; not on proposals or resolved rows. Cost if wrong: add the control to those templates.
- B2: the implementer skipped the red step, so every new test was afterwards proven able to fail by a targeted mutation, and three weak tests were strengthened. Cost if wrong: none.
- B3: among unranked tasks the order is deadline, then larger shortfall, then created. The plan put shortfall ahead of deadline, which would plan a large task due in three weeks before a small one due tomorrow, since an unscheduled task's shortfall is its remaining estimate. Cost if wrong: swap two sort keys and one test. Told the owner; plan text corrected. **Confirmed by the owner (2026-11-12):** keep deadline before shortfall — earliest deadline first keeps the most tasks feasible, and shortfall breaks ties between equal deadlines.
- B4: a task that still has another pending session after Needs more time gets no re-slot and no notice. The re-slot stands in for the task's return to the Inbox, such a task is not returning there, and coverage already counts that session against the remainder. The check is the Inbox's own query, so a task whose other session has ended without an outcome, or that has a repeating series, is also never re-slotted. Cost if wrong: one condition in `CalendarViewModel.ProposeRemainder` and one test.
- B4: the Why SOURCE day is the session's date, not the day the outcome was typed in; the parameter keeps the plan's name `recordedOn`. Cost if wrong: pass today's date from the view model.
- B4: the SOURCE line was added to the Today proposal's Why flyout (a copy of the Week block's existing element), because the re-slot shows on Today and the Copy table's SOURCE text would otherwise never appear there. `DailyListViewModel.cs` and `CalendarBlockViewModel.cs`, named in B4's file list, needed no edit: both already call `CalendarViewModel.RecordOutcome`.
- C2: saving the whole-task editor changes completion only when the requested state differs from the task's state before the save. Before this, every editor save of an open task ran the aggregate "reopen", clearing each Done one-off session, its ledger row, and its handoff note (a defect present since `9bbf2d9`, August 2026; the row and calendar checkboxes already guarded it). `CompleteTask` / `ReopenTask` are unchanged. Cost if wrong: remove one condition in `CalendarService.UpdateTaskDetails`. Told the owner.
- C2: a note exists only for a resolved session. It is written in the outcome's transaction, removed wherever the ledger row is removed (clearing an outcome, reopening an occurrence, reopening the task, converting to repeating, an edit that drops occurrences), and follows the block's date on a move, as owner ruling 1 does for the ledger row. Cost if wrong: one call per site.
- C2: a blank note writes nothing and leaves a stored note alone; a non-blank one replaces it. An over-length note refuses the whole outcome. Completing an already-complete occurrence writes nothing.
- C2: the previous note for a session is the one from the latest earlier session of the same task by calendar time (date, then start time), never by when it was typed; an exact tie goes to the note written last. A task has a note waiting when any of its pending sessions in the range has such a note.
- C2: the plan left `ISessionNoteRepository`'s members open; they are `Upsert`, `Remove`, `Get`, `GetForBlock`, `GetForTask`. `CalendarService` takes the repository as a required constructor parameter for reads.
- C3 (built): the tab goes on a task's earliest pending row that has a previous note, judged within the loaded range, so Today (one day) and Week can put it on different sessions when an earlier pending session sits outside Today; the note text shows in the tab's tooltip and in the row's or block's own accessible name (a plain `Border` exposes no name to screen readers); the field sits above the outcome buttons, as the plan says, though mockup C2 draws it below the options. Week blocks shorter than 54px hide the tab. Blocks narrower than 123px already hide the outcome button, so they have no note field; Today does. Repeating occurrences have no outcome flyout, so their note is typed on the Desk (C4). `RecordOutcome` reports a refusal in the calendar's own toast (not `TryMutate`), as `GuardedCallSiteTests` pins. Avalonia 12 calls the watermark `PlaceholderText`.
- C4, the Desk's right column (user's ruling, 2026-11-11): the plan says the Desk hosts "the existing `FileDetailViewModel` and its view, unchanged", but the code has no reusable File view. Its template is inline in `ProjectsView.axaml`, and the view model's Back, Delete, Rename and Drive-sync refresh all act on the File open in Projects. The user chose a reading-only view: the File's title in the serif, its resources listed flat, note text in the serif, `Open` for links and stored files, and `Open in Projects` for anything more. No editing, no sync, and no change to `FileDetailViewModel`. The Desk's folio cards are its own, in the Projects folio's look. `Button.folio` moves unchanged from `ProjectsView.axaml` into `Styles/Controls.axaml`. New copy beyond the plan's table: `Open in Projects`, `Open`, `No resources in this File yet.`
- C4 (to be built): the Desk records outcomes only through the calendar's existing funnels; Escape order is editor → Sort → Desk → chat → drawer; a cited row opens its File; the now-dot shows only while now is inside the session; the scope line has no year (Copy table over mockup C1).
- After a subagent's test run is stopped for low memory, the controller re-runs that one suite in the foreground once about 5 GB is available, under the owner's "run it in pieces" instruction. Cost if wrong: the owner wanted to be asked each time.
- E2: the flyout heading's label is `Today` / `This week` for the current period, the short date or `Week of {MMM d}` for a navigated one; titles within a group in title order; a deleted task's decision is skipped; the chip's accessible name is the heading plus the title.
- E3: two commits (back end, then Desktop); scheduler order rank → tier → deadline → shortfall → created; the tier is the week's for every draft; the Why line names the project only when the tier ordered the pair; a failed project-sort save puts the last question back so "Try again." works; `TestShell.Create` builds a real `ProjectSortService`.
- E4: sums scheduled local session minutes in the visible week (any outcome; no external events, no proposals); `No project` last in graphite; the accessible name follows the spec; the bar shares E3's row and the row's height does not change with the bar; `Sort projects` sits at the row's right on every week.
- Slice E open points, settled at E (were: the bar's accessible name follows the spec (hours spelled out); a week's project sort cannot be redone when nothing is new (ship as the spec says, list as a limitation); the Why PRIORITY wording for a Can-wait project that wins over an untiered one is decided at E3; the save-failure sentence is verbatim copy).
- Flake (2026-11-12): `ProjectsViewModel.BrushFor` returns `ImmutableSolidColorBrush`. This is outside E4's named files, but it is the one place every accent brush is made, and the owner asked for the flake to be fixed before F1.
- F1: an annotation's note is identified by `ai_answers.anchor_resource_id`, not by source position. `ai_provenance_sources` keeps no order, so "the anchor note is the first source" holds for membership only, and citations are the sources minus the anchor. The order citations are shown in is ruled at F3: display order, and `Open source` opens the first one shown. A partly filled anchor row, which no code path writes, would throw on read; accepted.

- F2: `AskAboutPassageAsync(ProjectId, Resource note, passage, offset, question)` takes the note the view rendered, not its id. The offset refers to the text the user saw, and `AiService` keeps its five dependencies. Provenance and answer are written in one transaction (`AddWithAnswer`). An anchored answer is not listed under its own note in the provenance panel. Refusals: wrong kind, blank question or passage, and a mismatched offset are `ArgumentException`; an over-long passage is the spec sentence.
- F3: two commits, view model then view, like E3. Margin ask and remove go through `ProjectsViewModel`'s guard via internal pass-throughs, so failures reach `INoticeSink`. They announce no `DataChanged`, which carries calendar data. The ask runs off the UI thread because the heuristic is synchronous. Citations are shown and opened in title order. A failed annotation read when the selection changes is logged and shows no cards.
- F3b (controller): while the margin column shows, the File view's list/pane split goes from 1.15 : 1 to 1 : 2. Beside a 280px column the note was 128px wide at 1280. An unannotated note keeps today's split. The header-row `Ask about this` button takes no keyboard focus, because focusing it cleared the note's selection; the keyboard route is the note's context menu. Card placement used text-layout positions; the fallback was not needed. Resource titles in the reading pane now wrap for every kind.
- F4: four commits (F4a domain and migration, F4b one open path, F4c folder sync, F4d UI). F4a reads `link_kind`, falling back to Drive when it is NULL and `drive_folder_id` is set. A build from before 0019 (the installed `feature/drive-linked-files` build shares the profile) can still write such rows, and reading one as ordinary would let its next Update erase the link. Migration 0019 adds `resources.folder_modified_time`, which the spec does not name, as part of decision 5. Folder item paths are stored as given, not trimmed. An unknown `link_kind` throws on read.
- F4b: `ResourceOpener` (Desktop/Platform) is the only code that turns a `Resource` into a launch. Call sites at `7d71503`:
  - **Launches.** `ResourceOpener.Open`: `OpenUrl` for non-folder Links, Drive items included; `OpenFile` for folder items and stored files. `ResourceOpener.Reveal` uses `RevealInFolder`.
  - **Surfaces routed through it.** The File row's `OpenExternally`, `RevealInFolder`, `CanOpenExternally` and `CanRevealInFolder`. The Desk material's `Open` and `CanOpen`; cited rows open the same way.
  - **Navigation only.** Chat citation chips and the margin card's `Open source` go to the row by way of `ShowResource`.
  - **Not resources.** The Drive sign-in URI (`DriveSettingsViewModel.cs:85`, `OpenUrl`), and `OpenFile(ProjectFileId)`, which navigates in the app.
  - **Missing files.** A missing folder item reuses the existing sentence `The stored file for '{Title}' is missing from disk.`
  - **Executables.** Folder items with the owner's 11 extensions are refused. So are names with trailing dots or spaces, and names with a `:` stream suffix.
- F4c: the Drive types stay as adapters over `LinkedSyncPlanner`/`LinkedSyncApply` (spec decision 4). A reviewer compared old and new Drive logic line by line and found no behaviour change; Drive tests are unedited. `LinkedEntry` gains a nullable `IndexText` (null keeps the stored text) and an optional `Type` (Drive mime type).
- F4c folder reader:
  - **Indexing.** Text files open read-only and are shared with other apps' writers. Reads are bounded at 1 MB + 1 byte.
  - **Unreadable items.** A subfolder that can't be listed, or a file that can't be read, keeps every stored row and group at or under it unchanged. Removing them would cascade any anchored margin answers. A folder that stays unlistable therefore hides deletions inside it, and the File still reads Synced (review N2; a status hint is possible later).
  - **Reparse points** are skipped. A junction chosen as the root itself is followed; that is the user's choice.
- F4d: `ProjectService.CreateLinkedFile(projectId, title, LinkedSourceKind, root)`; the Drive overload stays as a wrapper.
  - **Refused folder roots:** a root that is not fully qualified, does not exist, or is inside or contains the app's data directory is refused with `That folder can't be read.` If the data directory is not known, every folder root is refused.
  - **How refusals are shown:** they go to the notice bar, because the modal picker closes the New File flyout. Opening the flyout clears stale link errors.
  - **Sync:** folder sync runs through `DriveServices.FolderSync`.
  - **Folder items:** they get their own panel with `Open` and `Show in folder`, and their Desk chip shows the file extension.
  - **Not caught:** an 8.3 short name, or a symlink spelling of the data directory, gets past the root check.
- Owner rulings before G1 (2026-11-12), as built:
  - **Re-sort from scratch.** `ProjectSortService.StartFullSession`; the session carries `IsFromScratch`; `IProjectPrioritizationRepository.ReplaceSessionResult` deletes the week's project comparisons and ranks and writes the new ones in one transaction. Escape writes nothing.
  - **B4 notices** use `ShowNotice`. The toast has one slot, so a B4 sentence shown within 10 s of an approval replaces that approval's Undo toast; `Ctrl+Z` still undoes. On the Desk the toast is covered, and the Desk's own notice line repeats the sentence.
  - **Trail read.** `GuardedViewModelBase.TryRead(read, failureSentence)` logs and reports the sentence; a `DomainException` passes unchanged. `TryMutate` is untouched.
  - **Coverage.** The lower-case day and the hidden overdue rule are display only (`CoverageDisplay`); `CoverageService` and the planner's numbers are unchanged.
  - **Data-folder checks,** in order: not qualified or missing → `That folder can't be read.`; unknown data directory → the same; equal to or inside the data directory → "is part of"; containing it → "contains".
  - **Online-only files** are treated as not indexed by text, not as unreadable, so no later sync retries the read.
- G1: the shell builds the Horizon itself (`CoverageService` joins its constructor). It reloads on `Calendar.DataChanged`, on a change of visible date or view, and on open; all three go through `ReloadHorizon()`, which logs a failed read and keeps the last state, with no notice. Coverage is computed only for the tasks inside the eight weeks.
- G2: the chip reaches shell state the way `SortProjectsButton` does (mirrored members on `CalendarViewModel`). `ToggleHorizonCommand` cannot run while the task editor or either sort is open. The drawer is 440px wide: 165px for week labels and a fixed 245px for the lines, so the seven weekday columns are whole pixels. It ends above the composer. The two drawers do not overlap at 1100×720 (208px apart); a test records that as today's layout, not a requirement. Week labels use the primary ink at the small size.
- G3: the drag payload is its own format (`beboosted-deadline`), so the Week grid cannot read it. `CalendarViewModel.MoveDeadline` is the one method a drop reaches, through a shell callback; `DeadlineMoveTarget` gives the Horizon's `CanMove` and the move the same answer. The toast follows its entry by reference instead of a sequence number. The names `UndoLastApproval` and `UndoApprovalCommand` are kept (the unedited approval tests and the `Ctrl+Z` binding use them); H3 renames them.
- G3, controller rulings from the review: **a deadline can be moved only while the Calendar section shows**, because the undo toast exists only there (the shell hands the Horizon a `movesAllowed` gate); a storage failure on a deadline undo keeps the entry for a retry; a drop for a task that was completed, deleted or re-dated behind the Horizon writes nothing and reloads the Horizon; while the Horizon is open the toast centres in the room left of the drawer; **`Ctrl+Z` is off while the task editor or a sort is open**, because under the editor it undid a move that Save then wrote back.
- H1 (2026-11-12, controller, before any code): the plan's one paragraph meets code it did not expect. An occurrence cannot carry its own times (`BlockOccurrence` computes them from the block); five places expand a repeating session without `GetOccurrences` (`CoverageService`, `CalibrationService`, `ProjectService`, `ProjectDetailViewModel`, `CalendarViewModel.EditorOccurrenceFor`); and a repeating row on Today has no `Change time` action at all. So H1 is five tasks, one commit each: **H1a** storage (migration 0020, the domain record, the repository, the seventh argument of `ICalendarMutations.Execute`), **H1b** the service (`SkipOccurrence`, `MoveOccurrence`, `RestoreOccurrence`, `GetOccurrences`, the editor's one-transaction save), **H1c** coverage, calibration and project rows, **H1d** the session editor and the Week grid, **H1e** Today and Projects. The one rule: a skipped occurrence is absent and a moved one sits at its new date and times wherever the app shows or counts it; everything stored about it stays keyed by its original date.
- H1 rulings to build to (told the owner): a skipped occurrence stays on Today as a muted row with a `skipped` chip and a Restore button, and is not drawn on the Week grid; Skip acts at once through the editor's unsaved-changes gate, Move is staged and saved with the editor; dragging or resizing a moved occurrence on the Week grid changes only that occurrence, and an ordinary repeating occurrence still moves its series; moving onto a date the series already occurs on is allowed; the service does not refuse a completed occurrence, the UI does not offer Skip on one; an exception is deleted with the series edit that orphans it; chips are lower-case `moved` and `skipped`, drawn upper-case only in the editor's section heading as the mockup shows; no undo for skip or move in H1. H1 overrides the non-goal "No one-off exceptions to a repeating schedule" in `2026-08-20-task-session-editor-scope-design.md`, as the plan intends.
- H1b as built (`2cb0342`): `BlockOccurrence` keeps its three positional members and gains `OriginalDate` (defaults to `Date`, the shown date), its own `StartTime` and `EndTime`, and `IsMoved`. One helper, `OccurrenceExpansion.Expand(block, exceptions, from, to)`, yields each occurrence's original date, shown date and times; `GetOccurrences` uses it and H1c reuses it. `UpdateSessionSchedule` takes an optional `OccurrenceExceptionRequest` (`Move` or `Restore`) applied inside the same transaction. `RestoreOccurrence` refuses like Skip and Move; `GetOccurrenceException` returns null for an exception that no longer applies; orphan cleanup lives only in `UpdateSessionSchedule`, and an orphan is inert at every read.
- H1, controller rulings from the H1b review: an occurrence that was completed and then skipped still counts as realized where the ledger is read, and is not a scheduled occurrence. In the editor, an already-moved occurrence whose move fields the user did not touch sends no request when the same save removes its weekday (the series edit wins and the exception goes with the weekday); a move the user staged in that session is sent, and its refusal shows inline.
- **Launch sites (checked 2026-11-13).** `git grep` over `src/` for `Process.Start`, `ProcessStartInfo`, `UseShellExecute` and Avalonia's `Launcher`: five sites, all in `Platform/IFileRevealService.cs`, all through `DefaultFileRevealService.Launch`. (1) Show in folder on Windows: Explorer, now by its full path. (2) Show in folder on macOS: `/usr/bin/open -R`. (3) Open file on macOS: `/usr/bin/open`. (4) Open file on Windows: the document itself, through the shell; it names no program. (5) Open URL: an `http` or `https` address through the shell; it names no program. `RunningInstance.cs` only reads the process list.
- **Every launch outcome has a plain sentence, and no launch reaches the failure backstop with a refusal or a platform failure (owner, 2026-11-13).** `ResourceOpener` runs every launch (a mirrored file, a stored file, a link, a reveal) through one guarded method. A launch the platform fails, and one the reveal service refuses, become `OpenOutcome.CouldNotOpen` or `OpenOutcome.CouldNotReveal`, and both view models show `Couldn't open '{name}'.` or `Couldn't show '{name}' in its folder.` The platform's text is logged with its exception; a refusal is logged where it is refused. `OpenResult` has no message field, so a notice has nothing of the platform's to show. A missing file keeps `The stored file for '{Title}' is missing from disk.` The fatal window that shows an exception's own message on its fourth repeat in thirty seconds is unchanged: the failure-reporting spec designed it that way, because the log may not exist at that point. `LaunchNoticeTests` and `ResourceOpenerRefusalTests` pin all of it.
- H1c as built: `OccurrenceExpansion.Enumerate` is lazy and unordered and `Expand` sorts it; Coverage sums over `Enumerate`. Calibration reads one window at a time, widened to the original dates of the exceptions in it, and places each realized run on the date it actually happened. `ProjectScheduledBlock` carries `OriginalDate` and its own `StartTime` and `EndTime`. `ProjectService.OverdueOccurrence` holds the Overdue rule.
- H1c and H1d, controller rulings from the reviews: an occurrence completed and then skipped still counts as realized where the ledger is read. On Projects, completing, skipping, or moving ahead the most recent occurrence whose place in the series has elapsed leaves no Overdue row; a completed occurrence moved in from ahead counts as that most recent run. A moved block's accessible name gains `, moved`. Turning Repeats off on a moved occurrence prefills the one-off from where it sits; turning Repeats back on brings the series' own times back. The existing tab-order test gained the two new stops before `Repeats`.
- Calibration resolves a moved run when it reads. If a completed, moved run is later restored or skipped, it counts on the series' own weekday again. Told the owner 2026-11-13; no ruling asked.
- H1d, controller rulings from the re-review of `7279e43`, to be built first in H1e (told the owner 2026-11-13): **a keyboard step never restores a moved occurrence.** When a nudge or a resize by key would land it exactly on the series' own date, start and end, it takes one more step in the same direction, because the restore turned the next press of a held key into an edit of the whole series. A drag onto that place still restores, and so does the editor. A moved block's accessible name ends `, moved` after whatever state it has (done and conflict included). Turning Repeats off and on again puts the stored move back, so the pair is a no-op for the move; the completion checkbox keeps its older behavior.
- H1e as built (`defe898`): on Today every per-occurrence action is keyed by the original date; `Change time` on a local repeating row calls `MoveOccurrence` inside the list's own `try`, so errors show inline in its flyout; skipped occurrences of whatever date Today shows are muted rows whose only action is Restore, and count nowhere; two rows of one session on one day carry their time in the circle's name. Projects rows are keyed by `OriginalDate`. A keyboard step that would land a moved occurrence exactly on its series' place takes one more step.
- H2a as built (`71ad215`): a session that may be one occurrence is named by `SessionRef(Id, OccurrenceDate)` (the original date for an occurrence). `GetDisplaceableSessions` is the one place that decides what a drop can displace; `PushLater` finds its own chain from the drop point, so the plan's `PushLater(anchor, displacedChain)` signature became `PushLater(dragged, date, start)` and `PushLater(taskId, date, start)`, and `SwapBlocks(a, b)` became `SwapSessions(dragged, target)`. Each returns a `SwapOrPushRecord` (every session moved, where from and to, an occurrence's exception before, a session created), which `UndoSwapOrPush` re-reads against before putting everything back. The dragged session's own end is clamped at 23:59 as every move's is; only pushed sessions are refused at midnight.
- H4, controller ruling approved by the owner (2026-11-13): the implementer stopped before coding because "compact hides every chip" would have broken two H1d tests that pin a visible `moved` chip on a 45-minute (42px) block. The ruling changed, not the tests: **short** (under 44px, fewer than three sharing) is one line with the status group kept; **crowded** (three or more sharing) is title-only.
- H2a review rulings (2026-11-13): the service gets `CanSwap(dragged, target)` and `PreviewPush(...)` so the Week grid re-derives no rule; **the Push line and the toast both count what the push moves** (the whole chain), not only what the drop overlaps directly. Told the owner; the copy is unchanged, only which number goes in.
- H2b, controller rulings from its reviews (2026-11-14): a drop back on a session's own place takes today's path, and hovering there draws no ghost; a reload while the flyout is open closes it as Cancel; after the flyout closes with a key still down (a choice, Cancel or Escape), focus returns to the block only at that key's release, repeats of the key are swallowed, and if the release never comes the next key, pointer press or window activation brings focus back. A deliberate press, release and press of Enter after a keyboard choice acts on the block (marks it done); that is accepted (owner told), and becomes undoable in H3.
- H5, controller rulings from its reviews (2026-11-14): Tab and Shift+Tab move between an open picker's columns in every editor and the Today flyout (Avalonia's presenters treat every Tab as next, so the shared `PickerFields` helper handles Shift+Tab); Escape inside an open picker closes only the picker, everywhere; Enter or Space puts focus in the picker's first column everywhere; a picker closes when focus leaves both its field and the picker.
- H4c, controller ruling at the implementer's stop (2026-11-14): the owner's option A (the title keeps 48px before a chip shows) contradicts three older tests: the owner's 2026-11-13 long-title test on a 42px block at 1100x720, a test keeping `Needs outcome` on a short card at 1440x960, and the Week/Today chip-copy test at 1440x960. **The newer ruling stands**; the 2026-11-13 line "so the chips always stay visible" is superseded, and that ruling never fixed the window size. The three tests keep their assertions and run where the chip fits beside 48px: the `moved` test at 1280x800, the other two at 1920x1080. **What it means, measured** (titles of about eight characters or more): `Needs outcome` shows on a lone block only from a window about 1,744px wide, so not at 1100, 1280 or 1440 (it stays in the `…`, the Review bar, the accessible name and the tooltip); `moved` shows on a lone occurrence from about 1,191px; neither shows in a two-way overlap at 1100x720 to 1920x1080. A smaller title minimum beside a chip, or shorter chip words, would need a new owner ruling. Told the owner.
- H4c, from its review (2026-11-14): each block has one tooltip control, set while the block is compact or has dropped something and cleared otherwise; the compact style's tooltip setter is gone. A title shorter than 48px is never trimmed, so it reserves only its own width (the reviewer agreed this reads the owner's "trims to its 48px minimum").
- H6 (2026-11-14): a Drive item is told apart by `Resource.Drive`, in the order `Open` takes its paths (folder, Drive, other link, stored file). A name that points at a stream (`setup.exe:notes.txt`) logs the extension `(other)`. An address that does not parse logs no origin at all.
- H3a, controller rulings (2026-11-14): approval entries take the same undo path as every other entry (ruling 3), so the three tests that pinned the old path were rewritten to it. A refusal whose sentence tells the user what to do before retrying is the clearable kind (`UndoBlockedException : DomainException`, in Domain; `DomainException` unsealed, nothing else changed): its entry stays. Every other refusal is dead and removes its entry, including the owner's "has changed since" (corrected 2026-11-14 from "only for a change that can never succeed"). Today only two refusals can clear: an approval undo while another draft is active, and a restore onto a task completed since ("reopen it before scheduling more work").
- H3b, controller rulings (2026-11-14 and 15): a snapshot is taken inside the change's own transaction and returned by it; planning proposals are not restored, of any status (the only reader of a non-pending row is the approval undo, whose entry the delete already prunes); a project deleted since leaves restored rows with no project, checked just before the restore's transaction (every write comes from the UI thread); a restore or an outcome's undo never puts open work on a task completed since; Done's undo on a completed task is stale, Didn't happen's can clear.
- H3a-O1 (2026-11-15): undoing an approval is refused, with its existing "no longer matches its approval" sentence, when any session it would delete has an outcome, a ledger row or a note. Moves and resizes of an approved session stay undoable, as pinned before.
- H3c, controller's reading reported to the owner (2026-11-15): the session editor's Save, including a move of one occurrence staged in it, makes no ledger entry, as the owner ruled for the whole-task editor's task fields. The session editor's immediate Skip, Restore and Remove buttons do.
- H3c, controller rulings (2026-11-15): the 15 existing tests that pinned "no entry", "no toast" or an undo order after a ruling-6 change were rewritten to the entry each change now records (two more renamed because their names became false). A change that changes nothing writes nothing (a drop back on its own place, Change time saved unchanged), so it cannot make the entry before it stale; one test that relied on an unchanged Change time reaching a failing write now makes a real change.
- H3d, controller rulings (2026-11-15): the toast was raised above the drawers (ruling 10; its cost is the first open question below). A row's Undo is gated as `Ctrl+Z` is. The implementer's two additions stand: a row's Undo keeps focus in the list, and each Undo's help text is its row's words.
- H3e, controller ruling (2026-11-15): an editor's Save with nothing changed writes nothing, in both editors, for the same reason as H3c's fix. Built after H3d's fix round.
- H3e, controller rulings (2026-11-15): the check lives in the service (`UpdateSessionSchedule`, `UpdateTaskDetails`) so every caller gets it, and the editors learn there was no write through `out bool changed` overloads. The task's `OriginalEstimate` is not compared (only persistence and the undo snapshots read it), so an unchanged Save no longer backfills it. One existing test that counted an announcement from an unchanged Save now expects none.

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
- B3: the unranked order reads rank → deadline → (unranked only) larger shortfall → created.
- B4: a task that still has another pending session is not re-slotted and gets no notice.
- C4: the Desk's right column is a reading-only `DeskFileViewModel`; Materials and Cited are Desk-owned card view models; `Button.folio` moved into `Styles/Controls.axaml`; added copy `Open in Projects`, `Open`, `No resources in this File yet.` (owner's ruling).
- E2: navigated-period heading labels (copy beyond the table); `RankTrailRowViewModel` is new; `InboxViewModel` takes `PrioritySortService` and `ITaskRepository`.
- E3: two commits; scheduler order (code over the spec's list); `SortSurfaceViewModel` shared by both sorts; the project card is `ProjectSortCardViewModel`.
- E4: accessible name per the spec (hours spelled out, lower-case `no project`); the bar shares E3's row; `ShareWidthConverter` generalizes the B2 converter.
- D2: dismissals are applied inside `AiService.ExtractTasksAsync` (new optional `dismissed` set), before auto-add, not in the view model after the call; a dismissed project falls back to the scoped project. `ChatViewModel` takes three new dependencies (`CaptureModelSettings`, `IProjectRepository`, `ISettingsStore`), not two.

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
- C3: `CalendarViewModel.RecordOutcome` is a local try/catch that reports to the calendar's toast (pinned by `GuardedCallSiteTests`), not a `TryMutate` site. Avalonia 12 calls the watermark `PlaceholderText`.
- C4: `PrioritySortView` does not contain focus; the Desk uses `KeyboardNavigation.TabNavigation="Cycle"`. There is no shared project chip; the Desk uses the editor's project-picker look. The reused time-range text writes `9:00 – 10:30 AM` with spaces around the en dash. C4 added additive hooks to `CalendarViewModel` (`DeskRequested`, `NowRefreshed`) and `CalendarBlockViewModel`, which the plan's file list did not name.
- D3: none of the bundled fonts has U+21B5, so the Send button's ↵ is a small path icon (`IconReturn`). `CaptureModelSource` is in `BeBoosted.Application.Ai`.
- F1: the type is `PassageAnchor` (the spec's name); the plan's text calls it `Anchor(...)`. `IAiProvenanceRepository` also gains `Delete(AiProvenanceId)`, the Remove path the spec needs, which the plan does not list.

- F2: the plan said `RoutedAiProvider` compiles unchanged. It gains one member delegating `AnswerPassageAsync` to the heuristic, because production uses the router and would otherwise skip the owner's question-led ranking. The `AskAboutPassageAsync` signature differs from the spec's sketch (see Decisions).
- G3: the plan says "reuse `TaskDragData` with a `Deadline` payload kind" and "`TaskService.UpdateDetails`". Built: a separate format, `beboosted-deadline` (a shared format would let the Week grid schedule a deadline drag), and `CalendarService.UpdateTaskDetails` (there is no `TaskService`). "A drop on the current week is a no-op" is read as the deadline's own week; a target before today is a no-op too.
- H1 (code map, 2026-11-12): "Daily Change time on a repeating row routes to `MoveOccurrence` instead of the series edit" assumes an action that does not exist. Today's repeating rows have no `Change time`, and no series edit is reachable from Today. The action is added to repeating rows and moves that one occurrence.
- H2 (code map, 2026-11-12): `TimelineSurfaceView.OnDrop` handles only an Inbox task dropped on the grid. Moving an existing block is a pointer-capture gesture in `CalendarBlockView.axaml.cs` that raises no drop event. `SwapBlocks(a, b)` needs two existing sessions, which an Inbox drop does not have. Asked the owner (Open with the owner).
- H4 (code map, 2026-11-12): every date field is Avalonia's three-segment `DatePicker`, which has no `Watermark` property. "Watermark-free" is read as: no day/month/year placeholder words.
- F4b (2026-11-13, owner ruling): the mirror's extension list is an allowlist of 33 types, one constant beside `SupportedImports`; the 31-entry denylist is deleted (`e0b7db8`).
- F4b (2026-11-13, owner ruling, second message): the allowlist is 29 types; `.xml`, `.doc`, `.xls` and `.ppt` are off it (`0dc49c7`). The Desk row offers `Show in folder` for an item with no Open.

## Open with the owner

**Owner rulings on the two questions of 2026-11-15** (ruled 2026-11-15; the owner's words, from their message of 2026-11-16). `b2e2c5e` recorded these wrongly, from a question dialog whose answers did not match what the owner ruled; this entry replaces it.

1. **The toast: a × button, and Escape stays out of it.** "A × button on the toast, with a 32×32 hit area and the accessible name Dismiss. Escape does not touch the toast. Escape already steps through editor, sort, Desk, chat, Horizon and drawer. Someone pressing it to close the Inbox shouldn't need two presses because a toast happens to be showing. No click-to-dismiss on the words. The toast's text sits next to Undo, so a click aimed at one can easily land on the other, and nothing marks the text as clickable. Keyboard users lose nothing: Tab still reaches Plan… and Priority Sort beneath the toast, and Ctrl+Z still undoes." A test pins that Escape with the toast up and the Inbox open closes the Inbox and leaves the toast where it is.
2. **The approval refusal: two forms, not one.** "Single approval: “{title}” has changed since, so this can't be undone. Whole-plan approval: The approved plan has changed since, so this can't be undone. A plan approval covers several sessions and has no one title to name. Test both." Controller's reading of which form applies: it follows how the approval was recorded, matching the toast the user saw (one session: the title form; several: the plan form, even if pruning later narrowed the entry).

**On the close steps** (the owner, 2026-11-16): the migration check on the profile copy has to pass before `.\bb install`; if it fails, stop and report, and don't install. Merges stay local: `origin/main` is behind, and pushing is a separate decision; ask the owner before anything goes to GitHub. The final review's list goes to the owner in one message, answered in a single reply.

Both rulings are built as task H7 (two commits). Nothing else is waiting on the owner.

The owner settled this list on 2026-11-12, every question asked between then and 2026-11-14, and the two asked 2026-11-15 (above) ("Owner rulings, 2026-11-14" below). Told the owner, for the record:

- **G3 limitations, told the owner:** a dead approval entry can sit above a live deadline move and block `Ctrl+Z` from it; the drawer does not scroll during a drag; with both drawers open at 1100×720, a full Inbox and the composer's hint row showing, the Inbox covers the left third of the toast's `Undo`; the expanded chat covers the toast.
- **H1 rulings, told the owner 2026-11-12** (Decisions): skipped occurrences stay on Today as a muted row; Skip acts at once, Move is staged; dragging a moved occurrence moves only it; chip casing; no undo in H1.
- **H2 and H4 draft rulings, told the owner:** only one-off sessions with no recorded outcome can be displaced by a swap or a push; one shared style for every date field, the Today flyout included; an empty date shows `—`; a Week card is compact under 44px tall or when it shares its time with two or more others.
- **Grab cursor (told the owner 2026-11-13):** the owner asked that the ticks show no grab cursor over Projects and Settings. The deadline lines set no cursor in any section, so nothing changed.
- **H4, told the owner 2026-11-13 and 2026-11-14:** on a crowded card the session's checkbox (and a repeating occurrence's circle) is hidden as well: title only, as drawn. Enter on the block still completes it; a done crowded session can no longer be reopened by mouse from the grid, only from Today, the editor or the keyboard. A proposal keeps its button there, since it is the only way to act on that one block. A crowded card's accessible name will say "needs an outcome" as well as `conflict`, because its chip is hidden. The H4 review also found that a tooltip could open in the middle of a drag or a resize showing the old time; that is being fixed. All in H4's fix round. The compact card's tooltip reads `10:00 – 11:00 · 1 h · Lab app`: it reuses the block's own time text, so it carries the duration, where the mockup shows the range only.
- **H4 fix round, told the owner 2026-11-14:** a block's accessible name now says `, done` as well as `, conflict` (the fixer's extension of the controller's ruling for "needs an outcome"; on a crowded card the hidden checkbox was the only thing announcing a finished session). It applies to every conflicted block on the Week grid.
- **H2, told the owner 2026-11-14:** when a push's chain would run past midnight, the flyout still appears and Push is still offered, labelled from what the drop overlaps and with no ghost; choosing it shows the midnight sentence with nothing changed. (The service's preview of such a push can be empty, and a flyout keyed on it would have written the overlap silently.)


The rulings from 2026-11-12:

### Owner rulings, 2026-11-12

**Slice G spec** (`docs/superpowers/specs/2026-11-12-horizon-drawer-design.md`): approved, all five decisions as recommended, with four conditions and one clarification, all folded into the spec.
- One line per deadline inside a week, not one rule per week.
- Undoing a deadline move re-reads the task; a changed, gone or completed task refuses with `That deadline has changed since, so the move can't be undone.`
- The undo stack is `IUndoEntry { string Description; void Undo(); }`, the seed of H3's session ledger.
- A capture of the Horizon and the Inbox open together at 1100×720.
- Clarification: deadlines before the visible week's Monday are left out; an overdue deadline earlier in the current week still shows in week 1.

**Slice F leftovers.**
- **Executable list: extend.** The owner's 11, plus `.hta .cpl .pif .jse .vbe .wsh .msp .reg .url .appref-ms .application .jar .msc .scf .settingcontent-ms`, plus the installer family `.msix .msixbundle .appx .appxbundle .appinstaller`. One named constant.
- **Home folder or drive root.** A root that contains the data directory says `That folder contains BeBoosted's own data, so it can't be linked. Pick a folder inside it.` A root inside the data directory says `That folder is part of BeBoosted's own data, so it can't be linked.` If the data directory is unknown, the existing sentence stays.
- `What's in the folder appears here after a sync.` and `This folder is empty.`: approved.

**The rest of the list.**
- **B4 notices** move to the neutral toast (`ShowNotice`). An informational sentence in the failure accent reads as an error.
- **E2 trail read failure** gets its own sentence: `Couldn't load the comparisons for this rank.`
- **Coverage labels:** inside the label, `today` and `tomorrow` are lower case (`before today`). An overdue task shows no coverage rule at all.
- **Fully hatched rule** on an unscheduled task due within 14 days: kept. That case is what the signal exists for.
- **Plain Why line:** its durations go through the shared formatter.
- **E3 project re-sort:** when nothing is new, `Re-sort projects` starts a full sort from scratch instead of being disabled.
- **OneDrive online-only files:** a file with `Offline`, `RecallOnOpen` (0x40000) or `RecallOnDataAccess` (0x400000) set is not indexed. It is listed by title and path only, so a sync never triggers a download.
- **Migration backfill against real data:** allowed at Program close, on a copy only. Copy `beboosted.db` and any `-wal`/`-shm` files to a temp folder, point `BEBOOSTED_DATA_DIR` at the copy, and confirm migrations 15–19 apply cleanly with the expected ledger row count. Never against the live profile, and before `.\bb install`.

**Commits the owner asked for before G1:** the plain Why line and the OneDrive check, one small commit each; the re-sort change, the two notice moves, the coverage label rule and the two folder sentences in one commit, `fix: owner rulings from the open list`.

### Owner rulings, 2026-11-13

**H2 (swap or push on drop): approved as recommended, with the semantics pinned.**
- Both gestures are covered: moving an existing session onto another, and dropping an Inbox task onto a session.
- **Swap** exchanges the two sessions' date and start time. Each keeps its own duration. The dragged session lands at the target's start, not at the drop point.
- **Push** puts the dragged session at the drop point and moves the overlapped session to start where the dragged one ends. It chains through any later sessions it runs into, and is refused with the plan's midnight sentence if the chain doesn't fit.
- **Offered when:** Swap appears only when an existing session is dropped onto exactly one other session. An Inbox drop gets Push, Keep the overlap and Cancel. With several sessions overlapped, the Push line reads `Push {n} sessions later`.
- **Never moved:** external events, pending proposals and sessions that already have an outcome. If the only thing overlapped is one of those, no flyout appears and the drop behaves as it does today.
- **Third-party collisions:** if a swap leaves either session overlapping some other block, let it happen and hatch it. A swap that would cross midnight is refused.
- **Repeating targets:** Swap and Push move only that occurrence, through `MoveOccurrence`. The series is never touched.
- **One transaction, one undo entry:** each choice is a single `mutations.Execute` and records one `IUndoEntry` that restores every block it moved.
- Keyboard nudges onto another session keep today's behavior, with no flyout.

**Executable list: an allowlist.** This replaces the "extend" ruling. Open is offered only for: documents `.pdf .docx .doc .pptx .ppt .xlsx .xls .csv .txt .md .rtf .odt .ods .odp .tex .json .xml .yaml .yml .log .ipynb`; images `.png .jpg .jpeg .gif .webp .bmp`; audio and video `.mp3 .wav .m4a .mp4 .mov .mkv`. Everything else gets Show in folder. Scripts, `.html`, `.svg`, archives and macro-enabled Office files stay off it. One named constant beside `SupportedImports`; the trailing-dot and stream-suffix checks stay.

**Annotate the specs: yes.** A dated Amended block at the top of the Slice E, F and G specs lists each ruling that superseded the text. The bodies are not rewritten. The editor-scope spec's "amended 2026-08-21" notes are the precedent.

**On the Slice G report.**
- `Ctrl+Z` off under the editor and the sorts: approved.
- Deadline moves only on the Calendar: approved. Over Projects and Settings the ticks shouldn't show a grab cursor.
- **The dead approval entry that blocks `Ctrl+Z`: fix it in H3.** When undo hits an entry that can no longer run, remove it and show its "can't be undone" sentence. Don't fall through to the next entry on the same keypress.
- **The covered toast:** if raising the toast above the drawers in z-order fixes it, do that in H3. If it is a layout problem, leave it as a limitation.
- **The slow first launch:** the gate step waits for the main window (up to 60 s) and then runs the 5 seconds.

**H1.** Slice A's ledger and weekday figures key on `occurrence_date`. A moved occurrence keeps its original date as its identity for completion, notes and the ledger row. The weekday realization figures must resolve a moved occurrence to its effective date when they read, and its `planned_minutes` is the moved duration at outcome time. Required test: a moved, completed occurrence counts toward the weekday it actually happened on.

**Post-install checks.** The owner will run all three after the next install and report back: the deadline drag, the press then Alt+Tab, and `Didn't happen`.

**Second message, 2026-11-13.**
- **The allowlist drops four types, leaving 29.** `.xml` is the `.html` case under another extension. `.doc`, `.xls` and `.ppt` can carry macros just as `.docm` can; a list that admits one and refuses the other has no principle behind it. The cost is an extra double-click in Explorer for old lecture slides. No "open anyway" action. (This narrows the 33 listed above.)
- **Show in folder on the Desk row.** An off-list item on the Desk gets the existing Show in folder action in place of Open, with the accessible name the File view already uses. The Desk stays reading-only, since revealing a file edits nothing.
- **H2 copy, approved as proposed:** `Not enough room before midnight to swap these sessions.`; `Swapped “{a}” with “{b}”`; `Pushed “{title}” later` and `Pushed {n} sessions later`; `Those sessions have changed since, so the move can't be undone.`
- **H2 readings, confirmed:** a pushed session is left overlapping, hatched, when it meets something that can't move; dragging a repeating occurrence still moves its series, with no flyout; `Keep the overlap` records no undo entry in H2; undoing a Push from an Inbox drop removes the session the drop created.
- **For the final review:** after H1, dragging a repeating occurrence on Week still moves the whole series, while Today's Change time moves one occurrence. Changing the drag is out of scope for H2; the mismatch is on the Deferred list for the whole-branch review to decide.
- The stream-check test cases and the stale "executable" comments: fine to make between tasks (done in `0dc49c7`).

**Third to fifth messages, 2026-11-13 (the launch path).**
- **The Explorer fix is approved as built**, including the macOS argument change: `ProcessStartInfo.ArgumentList`, not a hand-built string. Routing every launch through one helper that refuses a bare name is approved (a future slip fails closed).
- **Every launch site was checked** (Decisions lists them). The two shell launches name no program and need nothing.
- **The macOS limit to record at Program close:** the macOS branch can only be checked by inspecting the `ProcessStartInfo` it builds, since nothing here runs on a Mac. It goes in the implementation report's macOS readiness notes.
- **The Desk help text** (the item's title on Show in folder) is approved. The accessible name stays the File view's.
- **Imports stay as they are.** `.doc` stays importable and openable; the F spec's Amended block records the distinction.
- **The refusal's sentence is replaced.** A notice never carries developer wording, however unlikely the case. The notice is `Couldn't show '{name}' in its folder.`; the detail (the refused bare name and the empty Windows folder lookup) is logged; the refusal is a distinct exception type that the view model maps without interpolating its message.
- **The macOS open-file corner:** approved as the controller proposed. That launch uses a constant full path and cannot refuse, so it has no sentence of its own; if it ever refused, the app's failure backstop would log it and show its generic notice.

**Sixth and seventh messages, 2026-11-13 (launch notices).**
- **No system text in either notice.** A failed Show in folder reads `Couldn't show '{name}' in its folder.`; a failed Open reads `Couldn't open '{name}'.` (approved as written). The operating system's error text goes to the log with the exception and never into the notice. The missing-file sentence stays, since it tells the user something they can act on.
- **Close the corner.** A refused Open is mapped to `Couldn't open '{name}'.` in the same place the refused reveal is mapped, so no launch path can reach the backstop with a refusal. The earlier Decisions entry is replaced, not amended.
- **The fatal window** showing an exception's own message on the fourth repeat stays as it is.
- Tests asked for: a failed Open and a failed reveal each show their exact sentence with the system text absent, and a refused Open shows the Open sentence.

**Eighth message, 2026-11-13.**
- **H1 is accepted.**
- **Failed-Open log entries leave the path and address out.** Log the resource id, its kind, the exception type and the system's error code. For a web address, log the scheme and host only. A Drive URL carries a document id and a local path carries folder names, and logs are the thing people attach to a bug report. This matches the reveal refusal, which already keeps the path out.
- Hiding "Nothing scheduled for this day." above a skipped row: approved. Restore on a done moved row: fine; the weekday figures follow the effective date at read time, so they correct themselves. The `, skipped` accessible name: fine.
- **The muted skipped row:** keep the title and time at the Completed opacity, but draw the `skipped` chip and the Restore button at full opacity. The chip is the only thing saying why the row is muted, and Restore is the row's one action; at 2.1:1 neither meets the app's own contrast floor. The Completed list's dimming is an old cost on the P2 backlog, and a new row shouldn't inherit it. (In H2b's first items.)
- **For the verification record:** the six wrong writes one line each in the Slice H section, with a statement that all six lived only in unreleased H1d code, if that is true; and tell the owner before H2b if any traces back to the installed 1.1.0 build. Done: none of the six does. One related, older defect does (the Week grid's double Enter on a repeating occurrence, since `4f16144`); the owner was told, and the record has it.
- The test gaps, the one-line restore fix and the Reopen gate are fine as H2b's first items.

**Ninth message, 2026-11-13 (H4).**
- **Two kinds of compact, approved.** Short cards keep their one-line status (session label, lock, `Needs outcome`, `moved`). The plan's "title only" came from a mockup that only drew crowded cards; hiding the only sign that a block is waiting or detached would cost information and gain nothing. Crowded cards are title-only, as drawn. The plan's H4 task and the mockup README's H4 row record that the frame shows the crowded case only.
- **In the short case the title is trimmed with an ellipsis first,** so the chips always stay visible; a test with a long title on a 42px block asserts `moved` still renders.
- **Date fields:** layering the text over the stock picker is fine; its hidden parts must stay out of the Tab order and must not be announced twice by a screen reader.
- **20-minute blocks:** left as they are.
- The owner had not received the H3 copy table or the note on the two optional log fields; both are now written out in full at the top of this section, and were pasted in the reply.

### Owner rulings, 2026-11-14

Copied verbatim from `docs/superpowers/plans/2026-11-14-owner-rulings.md`, which the owner wrote in the main checkout because two earlier replies had not reached the branch. That file is still in the main checkout, untracked; it can be deleted now that its content is here (the controller was not permitted to delete it).

#### 1. Session editor keyboard gap: fix it in this program

A small task of its own, before the Slice H gate.
- Enter or Space on a focused date or time field opens its picker.
- Escape closes the picker and returns focus to the field.
- Real key-event tests on all six fields (date, start, end, and the three move fields).
- The possible double announcement of "Deadline" can't be checked without a screen reader: record it in Known limitations.

#### 2. Squeezed Week block: Option A

Controls never give way, and a chip shows whole or not at all.
- Order of giving way: the title trims to its 48px minimum; then chips drop out, `Needs outcome` first and `moved` last. The checkbox and `…` never give way and are never covered.
- A dropped `Needs outcome` is still carried by the `…` button, the Review bar and the accessible name. A dropped `moved` is still in the accessible name. Both also go in the block's tooltip, so a mouse user can recover them.
- Layout test at 1100×720, 1280×800 and 1440×960, for a lone elapsed session and a two-way short overlap: no element on the block's line overlaps another, and a click on `…` opens the outcome menu (today a click there can land on the chip and open the session editor).
- The correction about where outcomes live (Desk, Review bar, Today; editors never offered them) is noted. No change needed.

#### 3. H3 copy table: approved with changes

Shortcut: Ctrl+Shift+L everywhere (⌘⇧L on macOS, where ⌘H hides the app). Check it against existing gestures. Footer text comes from `IKeymapService`, never a literal: `{Ctrl+Shift+L} toggles this list.` Note the change in the mockup README's H3 row.

Rows:
- 1 Scheduled: `Scheduled “{title}” · {Mon 9:00 AM}`
- 3 Other outcomes: `Marked “{title}” needs more time · {40 min} left` · `Marked “{title}” didn't happen`
- 4 Move: `Moved “{title}” to {Thu 4:00 PM}`, weekday on every move
- 5 Resize: `Resized “{title}” to {1 h 30}`
- 6 Unschedule (one session): `Unscheduled “{title}” · {Thu 4:00 PM}`
- 7 Delete: `Deleted “{title}” and 1 session` · `Deleted “{title}”`; a repeating schedule counts as one session
- 8 One occurrence: `Skipped “{title}” on {Tue, Nov 11}` · `Restored “{title}” on {Tue, Nov 11}` · `Moved “{title}” on {Tue, Nov 11} to {Wed 7:00 AM}`
- 9 Stale entry: `“{title}” has changed since, so this can't be undone.`

Corrections to rows already approved:
- Deadline row, toast and ledger: `Moved the deadline of “{title}” to {Fri, Nov 21}`
- Editor removals get rows: `Removed a session of “{title}” · {Thu 4:00 PM}` · `Removed the repeating schedule of “{title}”` · `Unscheduled all {n} sessions of “{title}”`. Saving task fields is not an entry.

Decisions:
- Approvals use the mockup's wording for toast and row: `Approved plan · {6} sessions` · `Approved “{title}”`. Edit the old toast tests; record the change as deliberate ("blocks" is internal vocabulary).
- Row time: the app's clock (`10:42 AM`).
- Skip, move and restore of one occurrence: included.

What undo must reverse:
- Delete task restores, with the same ids: the task, its blocks, occurrence completions, occurrence exceptions, ledger rows, notes, and its priority ranks in every period. Pending proposal blocks are not restored (drafts are transient; record it). Test: dump every table before the delete and after the undo; assert identical.
- Undoing Needs more time restores the previous estimate, removes the ledger row and the note, and discards B4's re-slot draft only if that draft is still the active one and untouched; otherwise the entry is stale.
- Undoing Marked done clears the outcome and the note typed with it.
- A stale entry is removed when its Undo is pressed and shows its sentence; the keypress never falls through to the next entry.

#### 4. Failed-launch log fields: both included

- Source: `mirrored folder`, `Drive`, `stored file` or `web link`.
- Extension: lower-cased when it is at most 10 ASCII letters and digits; otherwise `(other)`.
- Host: `Uri.Scheme` and `Uri.Host` only. Test with `https://user:pass@host:8443/path?token=x`: the entry contains `https` and `host`, and none of the user name, password, path or token.

#### Other items open at 6adb9ad

- UnplacedReason: through the shared duration formatter, as the Why line.
- A file first seen online-only is not content-indexed until edited: accepted; record as a limitation.
- Toast slot: once H3 lands the approval entry stays in the ledger, so a B4 sentence taking the toast costs nothing. Leave it.
- Crowded card hides its checkbox; a crowded proposal keeps its button with no room for a title; `…` hidden on crowded cards at 2,800px and up: accepted.
- `, done` in the accessible name; a push past midnight offered and then refused with the midnight sentence: fine.

### Owner answers to the final review, 2026-11-16

The final review (`docs/superpowers/plans/2026-11-06-reality-loop-final-review.md`) went to the owner as one numbered list (D, S, R, B). The owner's reply, verbatim:

> D1 yes · D2 yes · D3 yes · D4 yes · D5 reword now · S all except S2, S3, S6, S7 · R all, with notes on R72 and R81 · B all to backlog except B29 and B38

**Decisions**
- **D1:** keep the series drag for 1.2.0. Making a Week drag move one occurrence opens the next program.
- **D2:** build H8 and ship it in this install. "An editor Save that silently drops a completion, its ledger row and its note, on a path with no undo, is data loss."
- **D3:** keep the toast timer fix in H7.
- **D4:** move the main checkout's untracked files to `C:\Users\daria\BeBoosted_Remaster\untracked-backup-2026-11-16\`, keeping their paths; before moving, diff each untracked doc against the branch copy and note any difference here, "so nothing I wrote exists only in the backup". **Done 2026-11-16** (below).
- **D5:** reword in H7. "'Block' is internal vocabulary, and these are the last places it reaches a user":
  - "That block now repeats…" becomes `“{title}” now repeats, so undoing its approval would delete the whole series.`
  - "An approved block is no longer on the calendar…" and "Only an approved block can be reverted." both use the stale sentence, in its title or plan form.
  - The chat line becomes `…every session stays labeled and undoable ({Ctrl+Z}).`, with the key text from `IKeymapService` so macOS shows ⌘Z.
  - "Any further 'block' that H7 finds follows the same pattern: 'session' in plain copy, the stale sentence for a 'changed since' refusal. Send only the ones that fit neither."

**Strings**
- **S2:** `Close the undo list`. "'Close' alone tells a screen reader nothing, and 'Close This session' reads badly."
- **S3:** approved, but fix the plural on both sorts (`1 comparison`). That closes B29 too.
- **S6:** `Note from {Tue, Nov 4}: {note text}` as the spoken name. "Some screen readers spell capitals out letter by letter, and spoken names should be sentence case."
- **S7:** `Why {title} is rank {2} this week`. For a navigated period, `…rank {2} on {Tue, Nov 4}` or `…rank {2} in the week of {Nov 3}`. "The editor-scope rule applies: spoken names use words, not '#' or '·'."
- **S1, S4, S5, S8, S9, S10:** approved.

**The controller's rulings (R1–R159):** all approved. Two notes:
- **R72** (an unknown `link_kind` fails the whole project's load): fine for 1.2.0, since no third kind exists yet. A backlog item that **blocks project 3 (GitHub)**: before a third kind is added, an unknown kind must load as a read-only File with its own status line, so an older build opening a newer profile doesn't lose the whole project.
- **R81** (an 8.3 short name or a symlinked spelling passes the data-directory check): accepted; listed under Known limitations in the implementation report. The picker returns long names, so this takes deliberate effort to hit.

**Backlog:** everything else goes to backlog as sorted. B29 is fixed through S3. **B38 goes into H7:** after a failed trail read, the flyout says "Placed from an earlier sort", which is false; the failure notice is enough there, so drop that line. Two backlog items to keep visible when the next program is planned:
- **B39:** the current week is marked by color alone, which breaks the app's own rule. At minimum, the accessible name should say "this week".
- **B65:** focus is lost when the toast hides.

**For the close:** the order is H7 and H8 both reviewed and green, then the migration check on the profile copy, then `.\bb install`. If the migration check fails, stop and report. **B36:** the OneDrive check joins the post-install list (check 11).

**Controller's rulings during H7 (2026-11-17), told the owner:**
- Three double-click tests flaked under load (headless timestamps a press when the test sends it, so a slow first click splits a double click the real platform would not). Avalonia 12.1.1 offers no public seam, so a test-only helper (`HeadlessClicks`) widens the double-click window for one test by rebinding `IPlatformSettings` through Avalonia's locator by reflection; it fails loudly if the internals move, and is used only in the double-click tests. Commit 4 makes every other timing-bound toast and drawer test deterministic through an internal toast-time seam.
- **Correction told the owner:** squaring the × (`c7afd7c`) also squared its keyboard focus ring; commit 4 restores the rounded look and makes only an invisible 32×32 hit area square.
- Full Desktop runs use the owner's split (two halves, foreground, `MaxParallelThreads=2`), ruled 2026-11-17.

**Five copy questions for the owner (asked 2026-11-17; answered 2026-11-18, all five as recommended):**
1. Today's own rank, spoken: built as `Why {title} is rank {2} today` (the owner's S7 named "this week", which is false for a day). Recommended: keep "today"; the alternative is the owner's day form `… on Tue, Nov 17`.
2. `Calendar session {id} no longer exists.` shows an internal id to the user. Recommended: `That session no longer exists.`
3. `Overlaps another block on this day` (Today's conflict mark; the other item can be a synced event or a proposal). Recommended: `Overlaps something else on this day`.
4. The `another block` fallback in Today's Change time warning `Overlaps {title} (…).`, used only for an untitled synced event. Recommended: `an untitled event`.
5. `First uninterrupted open block` (the Why line's placement reason; "block" means a stretch of free time). Recommended: `First uninterrupted open stretch`.

**Owner's answers, 2026-11-18 (verbatim):**
> All five as you recommend. Make the changes, rerun the tests and the publish, then install.
>
> Why {title} is rank {2} today for today’s rank. The day form is for navigated days only, the same way this week works.
> That session no longer exists.
> Overlaps something else on this day. “Something” is right, because the other item can be an external event and not a session.
> an untitled event
> First uninterrupted open stretch
>
> The migration check stays valid, as you say.
>
> On the 3 completed repeating occurrences left out of the backfill: that’s what the A7 ruling asked for, and they aren’t lost. The weekday realization figures read occurrence completions directly (a de-duplicated union with the ledger), so those three still count there. They’re only missing from the duration ratio, which never used repeating occurrences before 1.2.0 anyway.
>
> The order after the install is right: report placeholders, then the local merges with nothing pushed, then the post-install checks.

Answer 1 needs no change: today's own rank already says "today" and a navigated day says "on Tue, Nov 17" (`RankTrailRowViewModel.SpokenName`, pinned by `RankFlyoutTests`). Answers 2–5 are made in one commit, red first: `SessionWordsTests` (2), `OccurrenceExceptionServiceTests` (3 cases), `PlanningServiceTests` and two new tests, `DailyListViewModelTests.ScheduleEditor_CallsAnUntitledSyncedEvent_AnUntitledEvent` and `DailyListUiTests.TheConflictMark_SaysItOverlapsSomethingElse`; all eight failed on the old words and pass on the new.

**Owner's decisions after the install, 2026-11-18 (verbatim):**
> 1.2.0 is shipped. The two decisions: hold the push until your checks pass, and keep the worktree until the push is done.
>
> Push after the eleven checks, not before. If a check fails, the fix should land on main first, so GitHub gets one clean history.
> When they pass: push main, and tag aab8d0a as v1.2.0, since that’s the commit the installed build reports. Tell the controller “push” and it can do both.
> Then remove the worktree. The feature/reality-loop branch stays in the repository, so nothing is lost. The backup folder of untracked files can go at the same time.

The same message sets how the checks run. The owner reports by letter (a–k are checks 1–11 below). The checks that change data use a throwaway task ("Test task", with a deadline and two sessions, deleted afterwards). Check k is skipped if BeBoosted isn't used with OneDrive folders, and then stays on the list as untested. If anything looks wrong after the first launch, the owner closes the app and reports before doing anything else in it, so the installer's backup stays a clean restore point. Next program: use 1.2.0 for a week first; the two named candidates are D1 (a Week drag that moves one repeating occurrence) and project 2 of the Drive spec.

**On "push", the controller does, in order:**
1. `git push origin main` from the main checkout.
2. Tags `aab8d0a` as `v1.2.0` (an annotated tag; the repository has no tags yet) and pushes the tag.
3. Removes the worktree `C:\Users\daria\wkspaces\BeBoosted-reality-loop` (clean at `411ca0c` on 2026-11-18); the branch `feature/reality-loop` stays.
4. Deletes `C:\Users\daria\BeBoosted_Remaster\untracked-backup-2026-11-16\` (22 files, each accounted for under D4 below).
None of this runs before the owner says "push". A failed check is fixed and gated on `main` first.

**2026-11-30, the owner:** "okay i want you to push all of this to github so i can work on this on my other computer". Step 1 is done (`main` fast-forwarded from `6bea83e`; the 210 commits were checked first for secrets and large files: none). Steps 2–4 are tied to the checks passing and stay open. Every other local branch is already contained in `main`, so none was pushed.

**D4, done 2026-11-16.** The main checkout held 22 untracked files. Each was compared with the branch before it moved:
- 15 identical to the branch: `docs/design/2026-11-06-mockup-prompts.md` and the 14 mockup PNGs.
- 3 are older versions the branch already has in its history (each matched a committed version byte for byte, line endings aside): `docs/design/mockups/reality-loop/README.md` and `docs/superpowers/plans/2026-11-06-reality-loop-program.md` (both as at `4983884`), `docs/superpowers/specs/2026-11-10-project-level-sort-design.md` (as at `098447e`).
- 2 stray copies with nothing of their own: `src/BeBoosted.Desktop/ViewModels/ProjectSortViewModel.cs` (empty) and `tests/BeBoosted.Desktop.Tests/ViewModels/ProjectSortViewModelTests.cs` (an exact copy of `PrioritySortView.axaml` as it was in 1.1.0, `13a3475`).
- 2 were not on the branch: `docs/superpowers/plans/2026-11-14-owner-rulings.md` (every ruling line in it is already copied verbatim into this file under "Owner rulings, 2026-11-14"; only its own header line is not) and `docs/superpowers/plans/2026-11-06-reality-loop-master-prompt.md` (the owner's master prompt, which existed nowhere else, so a verbatim copy is now committed on the branch at the same path).
All 22 were copied to the backup folder with their paths, each copy checked byte for byte, and only then removed from the main checkout, which now has no untracked files.


### Post-install checks for the owner (headless tests cannot show these; gathered 2026-11-14)

On Windows the drop flyout and every date or time picker are separate popup windows; the headless tests draw them inside the main window.
1. Drag a deadline on the Horizon to another week.
2. Press on a deadline line, then Alt+Tab away.
3. Click `Didn't happen` on a session once (the Slice C flyout fix, `4403eff`).
4. Drop a session onto another on the Week grid, choose with Enter, and keep holding Enter: nothing else happens and the session is not marked done; focus is on the block after the release.
5. The same, choosing Cancel with Enter.
6. With the Horizon open, close the drop flyout with Escape and hold Escape: the Horizon stays open.
7. In a window that is not maximised, drop a session on Sunday: note where the flyout appears (it flips at the screen's edge, not the window's).
8. `Ctrl+Z` while the drop flyout has focus.
9. In the session editor, open a date and a time with Enter, change every column with the arrows and Tab, press Escape: only the picker closes and focus is on the field.
10. In the whole-task editor, type a title, open the Deadline picker with Enter, press Escape: the editor stays open and the title is kept.
11. With the OneDrive client running, link a folder that holds an online-only `.txt`, sync it, and confirm the file isn't downloaded (B36, added 2026-11-16).

**Notes from the code for running these (2026-11-18):**
- The drop flyout (4–8) appears only when the session dropped onto has no outcome yet and its task isn't done. Dragging an ordinary repeating occurrence moves its whole series with no flyout, so use one-off sessions. Do 3 (`Didn't happen`) last, or on the session being dragged rather than the one dropped onto.
- 7 needs something on Sunday to drop onto: first move one Test task session to an empty Sunday slot (no flyout there), then drop the other onto it.
- 8: if `Ctrl+Z` gets past the flyout, it undoes the newest change on the undo list, so make that a Test task change first.
- The undo list (`Ctrl+Shift+L`) holds scheduling, moves and resizes, outcomes, skips, removals, task deletion, deadline moves, swaps and pushes, and approvals: the fifty newest, for as long as the app stays open (it is never stored). Not on it: creating a task, a whole-task editor Save, linking a folder.
- 10: use the Test task's editor and leave with Cancel; an editor Save has no undo.
- 11 adds a linked File to a project. Deleting that File afterwards removes only BeBoosted's list; its prompt says the folder itself is untouched.


### At Program close

- In the implementation report's macOS readiness notes, record that the reveal service's macOS branch is checked only by inspecting the `ProcessStartInfo` it builds (owner, 2026-11-13).
- The owner runs the three live checks after the install (ruling of 2026-11-13); nothing here is waiting on the controller for them.
- One more live check no test can make: in the installed app, drag one deadline on the Horizon to another week, and press on a deadline line and then Alt+Tab away. The tests replace the operating system's drag loop.
- Run the migration backfill check on a copy of the real profile (ruling above), before `.\bb install`.
- The owner asked for one click that no test can make: after the next install, click `Didn't happen` on a session once in the installed app, to confirm the Slice C flyout fix (`4403eff`) works for real. The installed app runs on the live profile, so confirm with the owner which session to use before clicking, or leave the click to the owner.

### Read by the owner on 2026-11-12, no ruling given; these stand as built

- B4: a remainder is placed whole or not at all, because the scheduler places a task all or nothing. A 2 h 30 remainder that only partly fits this week proposes nothing and shows the "No open time" sentence.
- B4: an overdue task that needs more time always gets the "No open time this week" sentence, since nothing is planned past a deadline.
- B4: a re-slot placed on a later day is visible on Today only through the draft banner; completing a task leaves its pending proposal behind. Both are true of every draft and predate this slice.
- Unity and the other Claude sessions were never closed (2026-11-10): both were in active use when the owner asked. Memory recovered on its own before the gate ran.
- Saving the whole-task editor on an open task used to clear every Done session, its ledger row, and its note (since `9bbf2d9`); fixed in `40875d5`.
- Flyout action buttons on Today rows and Week blocks closed their flyout before their command ran (since `8562aff` / `9bbf2d9`); fixed in `4403eff`. The live confirmation is the Program-close click above.
- C2 rulings: notes follow the ledger on clear and on move; a blank note leaves a stored note alone; an over-length note refuses the whole outcome; "earlier" means calendar time. C3: the tab is placed per loaded range, so Today and Week can tab different sessions.
- Machine: the Slice C gate's first two disposable launches took 42.6 s and 29.7 s to show a window (machine at about 71% CPU with Unity compiling); the third took 1.8 s.
- F3b: moving between an annotated and an unannotated note changes the list column's width (the split widens the pane while the margin column shows). The header `Ask about this` button is not in the Tab order; the keyboard route is the context menu.
- F4d: new accessible names `Linked to a folder on this computer` and `Sync this File with its folder now`. A folder that can't be read before any sync shows `That folder can't be read.`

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
- `CoverageService.ForAll` reads one task at a time (plus one read per repeating session) and expands occurrences day by day; batch only if profiling shows it.
- `CoverageService`: no test pins the equal-timestamp edge or a Done session with no timestamp; the "remaining ≤ 0 is not underfunded" test would pass even if `IsUnderfunded` ignored remaining.
- `CoverageDisplay` repeats the underfunded comparison (it shares the horizon constant, so the threshold cannot drift); `ICoverageRow` is public; `SpokenDay` re-derives the day buckets beside the existing formatter.
- `PlanningService` takes `CoverageService` as a trailing optional dependency, like `CalibrationService`; Desktop tests leave it null, so only the SQLite planning test exercises the wiring.
- Visual: at 2px the hatch reads as a fine dotted rule; the rule spans the title column, not the full row; the row meta writes `1 h 15 min` where the coverage label writes `1 h 15`.
- B4: the weekday in the Why SOURCE uses the current culture and no test assembly pins a culture (a codebase-wide pattern); `ProposeRemainder`'s summary comment does not mention the silent "session still ahead" case; the missing-task test's "nothing written" assertion cannot fail today because the throw precedes the only write.
- `Migration0015Tests` does not assert the same-day-ended case or the recurring / external exclusions of the backfill; the new `DurationText` theory largely duplicates the existing one.
- C2: `GetTaskIdsWithHandoff` runs a note query per task; an editor left open while its task is completed elsewhere still reopens it on save; no Desktop test unticks a completed task in the editor; the repository round-trip test does not assert the timestamp offset.
- C3: a refused occurrence tick rebuilds the rows and loses the row's draft (the Desk keeps its own); Week blocks under 123 px wide have no note field; `SqliteRig.Dispose` opens a connection to clear the pool.
- C4: Materials and Cited are rebuilt on every `DataChanged` (focus on a folio is lost); the open File is not re-read on refresh; moving the session's date in an editor over the Desk closes the Desk; a Desk opened while a calendar notice shows starts with none; the "no sync" test and the File-exists half of the cited filter cannot fail; no test asserts that a flyout closes after its action; four flyout actions have no real-click test.
- D1: `Spoken()` casts minutes unchecked; a project with an empty name gives a zero-length hint (as the old matching did); no direct `90 min` → `1 h 30` test.
- D2: one dismissal clears that attribute on every draft of a multi-sentence capture; a dismissed estimate is null rather than the heuristic's default; an empty Enter keeps dismissals; `PreferenceWriteGuard`'s doc says ten call sites (now eleven); the project-read failure logs on every keystroke; `ComposerDiscoverabilityTests` submits without awaiting; no test separates the context date from the clock date or covers plan/question routes clearing dismissals.
- D3: `IconReturn` lives in `MainWindow.axaml` rather than `Styles/Icons.axaml`; the collapsed `preview` tag and keyboard dismissal have no tests; Send precedes the input in Tab order (older than D3); the `×` focus ring overlaps the next chip; the expanded input draws the Fluent focus border inside its box (older than D3).
- E1: none beyond the test fix.
- E2: no keyboard-open test for the flyout; about 40 lines of flyout XAML and a presenter style are duplicated across the Inbox and Today views; the Today marker's tooltip lost the tier words (the accessible name keeps them).
- E3: "tier decided" means the tier ordered the pair, not that it changed the outcome; Advance next losing to Protect now still reads "advancing"; old project rank rows are kept when nothing is new; `decided_at` text ordering across DST (as the task repository); `ProjectComparisonDecision` lives in `ProjectRank.cs`.
- E3 part 2: `1 comparisons` on both sorts' result status (pluralize both together); `CanStartProjectSort` and the action-label refresh read the database outside a guard (as the task sort's gate does); `LiveProjectIds` and `ProjectSortCandidates` both compute projects with an open task; focus does not move onto a card when either sort opens; the retry undo also runs when the save succeeded and only the reload threw (add `&& !IsFinished`); the gate re-ask test's Inbox-count clause does not isolate that trigger.
- E4: widen `TestShell.CreateCalendarViewModel`'s projects parameter to `IProjectRepository` and drop the copied rig in `WeekAllocationTests`; a very small share can round to a 0 px segment (the accessible name still lists it); the converter's clamp at 0 has no test.
- F4d M7: the document and image panels still show Open and Reveal unconditionally; only the folder panel binds to availability.
- G0a review: no test for a file indexed while local that then goes online-only (M3); the never-opened proof depends on the one open site, and holding the file with `FileShare.None` during the walk would prove it regardless (N1). A live check with the OneDrive client running is still outstanding.
- G0b review: `ProjectComparisonSession.IsFromScratch` is a public `init`; a factory with a private setter would stop a seeded session being marked from-scratch (1.1). No test that a project with no open task stays out of a from-scratch sort (1.2). No test pins the look-alike folder case, `C:\Data` vs `C:\Database` (5.1). After a failed trail read the flyout still says `Placed from an earlier sort; no comparisons this time.`
- G1/G2 review nits: a stale comment at `ShellViewModel.cs` (~268) says the chip binds the flag directly; the open-with-failing-read test does not assert the calendar's mirrored flag; the "types nothing" half of the two text-box shortcut tests cannot fail headless; a project chip wider than 245px is clipped; the current week is marked by color alone; on a covered line the 1px tick rule and the 2px coverage rule look alike (told the owner).
- G3 re-review nits: the comment on the explicit pointer capture gives a reason that does not hold in Avalonia 12.1.1 (`HorizonDrawerView.axaml.cs` ~63; the capture is harmless); **in the toast, `Undo` now comes before the message among its children, so a screen reader reads the button first** (a `Grid` with `*,Auto` columns would keep the old order); no test calls `CalendarViewModel.MoveDeadline` directly with an own-week or before-today target (the Horizon refuses first); `HorizonViewModel`'s `movesAllowed` is optional and defaults to allowed (make it required when the test rig is next edited).
- G3 first-review nits left as they are: the ghost chip is not centred over its tick on Monday and Sunday (it is clamped inside the column); the Week grid's drop effect stays `Move` on drag-enter for a payload it rejects (a cursor flicker only).
- **For the whole-branch review to decide (owner, 2026-11-13):** after H1, two surfaces answer the same gesture differently. Dragging a repeating occurrence on the Week grid still moves the whole series; Today's `Change time` on a repeating row moves that one occurrence. Changing the drag was ruled out of scope for H2.
- H1a and H1b review leftovers not folded into a later brief: the H1a format test compares stored dates and times with literals instead of a `calendar_blocks` row (`SqliteOccurrenceExceptionRepositoryTests.cs` ~60); the H1b report cites a format log that holds the first, failing run (the gate after it passed format at `0dc49c7`).
- H1c and H1d review leftovers for the final review: `Coverage.ShortfallMinutes` wraps when pending is capped at `int.MaxValue` (its only reader is a sort key); Calibration reads completions even when its figure will be null; `OccurrenceExpansion.At`, `CalendarService.OccurrenceLength` and `PlaceOf` are three copies of one rule; the widened ledger read is bounded by the farthest moved occurrence, not the window; after a committed Skip, a reload failure reads as nothing changed (the editors' existing pattern); Skip and Move are offered when the editor falls back to a date that is not an occurrence, and are refused inline (the fallback predates H1); two occurrences of one session in one Week column have the same circle name; after Skip from a Week block nothing takes focus (as after Remove schedule); conflicts are per session, so one overlapping moved occurrence hatches its whole series in the week.
- Launch path: nothing pins that `DefaultFileRevealService` is the only class that starts a process (a source-scanning test would; the repository has none to copy).
- H1d re-review leftovers for the final review: unticking and re-ticking Repeats unticks a stored completion, and Save then reopens the occurrence (older than H1; the move no longer does this); for a moved occurrence, START or END typed while Repeats is unticked is discarded on the re-tick; whether Enter or Space opens a date or time picker that holds focus as a whole is unverified, and if it is a gap it is older than H1 and covers the three new move fields too.
- H1e review leftovers not folded into H2b: the extra keyboard step can wrap a moved occurrence past midnight when the series starts within one step of 24:00 (the old wrap, reached through one more door; it stays moved); two circles of one session at exactly the same time keep one name, and the Week grid's two circles in one column still share a name; after a Restore that fails on storage, focus moves from the button to its row.
- H2a re-review nits for the final review: `CanSwap` tells a refusal from a fault by `InvalidOperationException`, a general-purpose type, so a fault could read as "Swap not offered" with no log (none is reachable today; a private marker type would make it exact); nothing pins that anything but a refusal still throws from `CanSwap`.
- H4 review leftovers for the final review: the date field's face ignores `DayVisible`, `MonthVisible`, `YearVisible` and the format properties (no picker in the app sets them); a tall crowded card centres its title vertically (the mockup shows one-hour cards only); the compact card's tooltip reuses the block's whole time text, so it reads `10:00 – 11:00 · 1 h · Lab app` where the mockup shows the range only (on a crowded synced event its `Synced` is the last sighted cue).
- H5 re-review nit: Shift+Enter or Ctrl+Enter on a whole-task editor or Today flyout field opens the picker (Avalonia's button clicks on Enter whatever the modifier) but does not move focus into it; Tab then closes it. Dropping the modifier check would fix it.
- H2b re-review nit: `OnKey`'s handling of a held key's repeats is not pinned on its own (the inserted window binding already covers the window path); kept, as it covers repeats raised on the closed flyout's own content.
- H4c re-review nits for the final review: the width comment in `CalendarBlockView.axaml.cs` (~264–271) says the worked-out width is exact at 150%; it is exact at 100% and 200% only, and up to about 1px over at 125%, 150% and 175% (harmless: a chip is never clipped; the title gives up to about 1px of its 48). Optional: pin that a compact view with no view model has no tooltip, so a returned style setter would show.
- H6 review, for the owner's awareness (no change): a file name with no real extension logs the word after its last dot (`.gitignore` logs `gitignore`, `Letter to Prof.Lee` logs `lee`); that is the rule as written and how Windows reads a type. A refused Show in folder also gets the reveal service's own entry, without source or extension, and with no path.
- H3a review and re-review leftovers for the final review: the deadline entry's shape pin cannot tell a frozen description from a kept title field (none is kept); the one-session approval's title lookup assumes one draft at a time; `ApproveDraft` reads every pending session's title though only a one-session plan uses one.
- H3b review and re-review leftovers for the final review: some before-snapshots are read just before the transaction (and three changes have none); the old signatures read the title after their commit; the in-memory ledger does not cascade through a wrapped block repository; a move's undo is exact only in the one-row, one-note case; a task whose project id was already dangling comes back with none; the summaries of `RestoreSessions` and `UndoOutcome` omit the completed-task refusal and the cleared project; Needs more time's undo also tolerates a user who cleared the task's project before that project was deleted (the task's `ModifiedAt` then goes back to before the save); the completed-task check reads "completed now", which differs from "completed since" only for legacy data.
- Outside H3, for the final review: the chat's sentence saying every block stays labeled uses the word the owner called internal ("blocks").
- H3c re-review nit for the final review: the report's per-file test count was one off (the total was right).
- H3d review and re-review leftovers for the final review: the Calendar's copies of the ledger and right-drawer flags now serve only the toast and could bind to the shell's; a toast left up when the section changes mid-timer stays with no timer on return (older than H3d); a row's Undo remembers any key, modifiers included, and after a release lost to another window a later click can leave focus on nothing until the next input (nothing is undone twice; recording only Enter and clearing on deactivation or a pointer press would fix it); pressing the toast's Undo moves focus to the toast, and focus is lost when it hides (older than H3d).
- H3e review nits for the final review: the R-N1 UI test calls the flyout's Confirm directly rather than clicking the real flyout's Save, so where focus lands after a real popup closes is pinned by reading only; an unchanged Change time on a repeating row asks for no row focus (older than H3c, from `defe898`).
- Slice H gate observation: the editors' time fields keep Avalonia's stock three-part face (`7 00 AM` with thin dividers); H4 restyled the date fields only, as ruled.
- H3a-O1 re-review nit: the order test sets up Done and the newer draft directly rather than through Needs more time and its re-slot draft (equivalent at the service level).
- **Blocks project 3 (GitHub), from the owner's note on R72 (2026-11-16):** before a third `link_kind` is added, an unknown kind must load as a read-only File with its own status line, so an older build opening a newer profile doesn't lose the whole project.
- **Keep visible when the next program is planned (owner, 2026-11-16):** B39, the Horizon's current week marked by color alone (at minimum its accessible name should say "this week"); B65, focus is lost when the undo toast hides.
- **Opens the next program (owner, D1, 2026-11-16):** a Week drag of an ordinary repeating occurrence should move only that occurrence, as Today's Change time does.

## Carry-forward notes for later slices

- B4 (done): the re-slot calls `DeterministicScheduler.Plan` with the calibration lookup, so the one-sided band applies to the remainder block; the label and source still state the user's remaining time.
- C3 adds a note field to the outcome flyout that B4's Needs-more-time path also passes through; `CalendarViewModel.RecordOutcome` is the single funnel for both.
- E3 is migration 0017; Slice F took 0018 and 0019; Slice G starts at 0020.
- C1 is migration 0016. `Migration0015Tests` now asserts that version 15 is recorded rather than that it is the maximum.
- Commit trailers on every commit from this session on:
  `Co-Authored-By: Claude Fable 5.1 <noreply@anthropic.com>` and
  `Claude-Session: https://claude.ai/code/session_013skbTa3NRQK4NsvTBokLea`.
- Slice H: the rulings and code maps are in the workspace (`task-H-addendum.md`, `task-H1-code-map.md`, `task-H2-H4-code-map.md`). H1a holds migration 0020. H3 builds on `IUndoEntry` in `CalendarViewModel` (rename `UndoLastApproval` there; give the ledger per-row Undo, which removes the dead-approval limitation; consider entries for skip, move and restore of an occurrence and for swap and push). Map H3's mutation sites only after H1 and H2 land, since they add some.
