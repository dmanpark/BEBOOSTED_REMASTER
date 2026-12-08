# Project Workspaces program: verification

Plan: `docs/superpowers/plans/2026-11-30-project-workspaces-program.md`. One section per slice gate.

## Slice A (2026-11-30)

Head at the gate: `d8361e4` (captures), code through `72a91b3` (A6).

| Step | Result |
|---|---|
| `dotnet format BeBoosted.slnx --verify-no-changes` | exit 0 |
| `dotnet build BeBoosted.slnx -warnaserror` | 0 warnings, 0 errors |
| BeBoosted.Tests | 1589 passed, 0 failed |
| BeBoosted.Desktop.Tests | 2247 passed, 0 failed, 25 skipped (2272) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%\bb-gate-A-551594bd`. Main window after 4.9 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 21 board_cards`. |
| Captures | `ProjectWorkspacesSliceACaptureTests` (opt-in; 3 skip without `BEBOOSTED_SCREENSHOT_DIR`, 3 pass with it), data from `WorkspaceSeed.Populate` on `TestShell` services. Files in `docs/implementation/screenshots/PW-A/`. |

### Captures compared with the frames

| Capture | Frame | Matches | Differs |
|---|---|---|---|
| `A1-board-1440x960.png` | A1 | Header with the 3px accent bar beside the title and the overflow; 220px rail with `Board` selected; toolbar (search, `All`/File chips with accent dots, `DRIVE` badge on Lab Drive, `Add`); `PINNED` row with pin glyphs; 4-column folio grid; document bodies show the original filename in mono; links show the domain; footer File name and mono date; right column `THIS PROJECT`. | Pinned order shows "Spec sheet v2" before "Final truss design" although the seed pins the truss first (see finding 1). Image thumbnails are empty (finding 2). Area chip, status and target date are Slice B. Right column empty: the seed has no tasks until Slice C. |
| `A1-board-1280x800.png` | A1 | 3 columns of ~216px; same structure. | The chip row overflows: the Lab Drive chip is cut and its badge hidden, with a horizontal scroll indicator under the chips (finding 3). |
| `A2-search-card-menu-1440x960.png` / `-1280x800.png` | A2 | Query `es`: `3 CARDS MATCH`; pinned row hidden; the pinned card keeps its glyph in the grid; clear (×) in the field; card menu `Rename`, `Pin`, `Move to…` (disabled: Photos has no groups), `Remove`; no `Open source` on an ordinary card. | The menu renders at the window's top-left: headless `ContextMenu.Open` places it there; contents are correct. |
| `A3-add-flyout-1100x720.png` | A3 (flyout only) | `Add to which File?`; Reference preselected; Photos; Lab Drive with `DRIVE` and `Synced from Drive. Add files there.`; `New File…`; `Document` `Link` `Note` `Image`. | Add actions are text buttons (the app has no icons for these kinds). The Lab Drive row is not visibly dimmed, though it can't be chosen (finding 4). |

### Findings (none blocks the gate)

1. **Pinned order in captures.** `TestShell`'s clock is fixed, so both seeded pins get the same `PinnedAt` and the tie falls to `AddedAt`. With a real clock the two pins differ and order correctly. Deferred (A3 review minor).
2. **Empty thumbnails in captures.** The in-memory storage double holds no bytes, so image cards have no path to decode. Real-profile seeding imports real PNGs. Capture limitation, not a product defect.
3. **Chip row at 1280 and below.** The chips scroll horizontally; the last chip is cut. No frame covers this width. For the owner.
4. **Disabled linked row in the Add flyout** is not dimmed like frame A3. Minor.
5. **Right column empty text.** `Nothing in this project yet.` (Frame 05's existing text for no tasks) now sits beside a Board full of cards and reads as wrong. For the owner.
6. **Copy outside the table** (A6), waiting for the owner: `That search didn't run. The cards shown are from before it.`; `'{title}' isn't where it was. Sync the File to see where it went.` (Frame 06 and the Desk say `The stored file for '{Title}' is missing from disk.` for the same case); `That File's groups couldn't be read.`; `That File couldn't be read.`

Gate: **green**.

### Follow-up after the owner's review (`d3a7bae`, 2026-11-30)

Owner rulings 1–4, landed as `fix: Slice A gate follow-ups` and reviewed clean. Suites after: BeBoosted.Tests 1589 passed; Desktop.Tests 2255 passed, 29 skipped (opt-in captures), 0 failed. Format and `-warnaserror` build clean.

1. **Notices** use the app's "Couldn't …" pattern and are in the spec's Copy table: `Couldn't search this project. The cards shown are from before the search.`, `The stored file for '{Title}' is missing from disk.` (now one shared string for the Desk, Frame 06 and the Board), `Couldn't read that File's groups.`, `Couldn't read that File.` (finding 6 closed)
2. **Right column** no longer shows `Nothing in this project yet.` with no tasks. On `main` that sentence was only Frame 05's empty TASKS line (`ProjectsView.axaml:353`), never on the Projects index, so it now appears nowhere. (finding 5 closed)
3. **File chips** no longer scroll or clip. The search field gives way first, down to 160px; then the chips wrap onto a second row with `Add` right-aligned on the first. New capture `A1-board-five-files-1280x800.png`: five Files, every chip fully visible on the second row. When the chips wrap, the search field returns to its full 240px. At the narrowest one-row width the placeholder clips to "Search this projec". (finding 3 closed; two owner calls open, below)
4. **Thumbnails.** Cause: the test storage double kept no bytes, so captures had no file to decode. The seed already draws a truss and a joint on graph paper. Fixed in the test doubles only; every capture in `PW-A/` now shows the drawings. Eye check (redone at the owner's direction; an earlier attempt that temporarily edited the seed is superseded): a fresh scratch profile seeded from unmodified source (the Debug exe with `--seed-workspaces <folder>`, the flag `bb seed` passes), then through the real UI: Projects → Physics Bridge → `Photos` chip → `Add` → `Image`, choosing `C:\Windows\Web\Wallpaper\Spotlight\img14.jpg` in the app's own "Add images" picker. The Board showed a new `IMAGE` card "img14" with the photo as its thumbnail, beside the seeded truss and joint drawings. This also exercises the import path. Nothing to revert; `git status` clean. In the seeded profile the pinned cards also appear in seed order (truss first), so finding 1 is a fixed-clock artifact of the captures. (finding 2 closed)

Search field (owner rulings, `e3ba5b2`, re-reviewed clean): the placeholder stays `Search this project`. The field's minimum is now measured at layout time from the placeholder's own text and font plus the field's padding (icon and clear button) and border: 174px, replacing the fixed 160px. When the chips wrap, the search field fills row 1 up to `Add` (14px gap) and every chip sits on row 2. Tests fail on the old code (placeholder had 98px for 112px of text; wrapped gap 183px and 363px instead of 14px). Suites after: BeBoosted.Tests 1589 passed; Desktop.Tests 2255 passed, 29 skipped, 0 failed. Consequence: at 1280×800 the seed's three Files wrapped too.

Divider removed (`669e71b`, owner's optional tweak, re-reviewed clean). With the divider between the chips and `Add`, three Files needed 684px of the 680px toolbar at 1280×800; without it, 669px. The divider and its margins are gone, and `Add` sits one 14px gutter from the last chip. `A1-board-1280x800.png` is one row again, with the whole placeholder showing. Correction: `e3ba5b2` measured the placeholder in the field's 14px font, which gave 182px, though the template draws it at 13px. The minimum is now measured in the font the placeholder is drawn with: 174px (112px text, 30px padding each side, 1px border each side). Suites after: BeBoosted.Tests 1589 passed; Desktop.Tests 2256 passed, 29 skipped, 0 failed. Open minor, carried to B6: while the field holds text, the placeholder block is hidden, the measurement falls back to the 14px font, and the minimum reads 182px. That can shift the toolbar near a wrap threshold, though not at 1280×800 (11px of slack against an 8px jump). Deferred to the final review by the owner: finding 1 (pin order in captures) and finding 4 (Lab Drive row not dimmed).

## Slice B (2026-12-01)

Head at the gate: `6dcb7cd` (captures); code through `e8969c3` (B6 fix round 2).

| Step | Result |
|---|---|
| `dotnet format BeBoosted.slnx --verify-no-changes` | exit 0 |
| `dotnet build BeBoosted.slnx -warnaserror` | 0 warnings, 0 errors |
| BeBoosted.Tests | 1673 passed, 0 failed |
| BeBoosted.Desktop.Tests | 2334 passed, 0 failed, 29 skipped (2363) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%\bb-gate-B-2b3f203f`. Main window after 4.5 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 21 board_cards`, `Applied migration 22 areas_and_project_status`. |
| Captures | `ProjectWorkspacesSliceBCaptureTests` (opt-in; 6 skip without `BEBOOSTED_SCREENSHOT_DIR`, 6 pass with it), data from `WorkspaceSeed.Populate` on `TestShell` services. 11 files in `docs/implementation/screenshots/PW-B/`. |

### Captures compared with the frames

| Capture | Frame | Matches | Differs |
|---|---|---|---|
| `B1-projects-index-1440x960.png` / `-1280x800.png` / `-done-open-1440x960.png` | B1 | Area groups in order with mono headers and counts (`SCHOOL 1`, `PERSONAL 2`, `NO AREA 1` last); Stock Bot dimmed with `PAUSED`; `TARGET AUG 22` in mono on Physics Bridge (the test clock's day + 11); the collapsed `Done · 1` row; expanded, Econ Unit 4 Review dimmed under `SCHOOL`; `New project` keeps the app's button style. | Cards keep today's small accent mark rather than the frame's full-height edge (the spec: "a card keeps today's content"). The `Done · 1` string carries its spaces, which the font draws narrow. Counts read 0 open tasks: the seed adds tasks in Slice C. |
| `B1-project-header-1440x960.png` / `-1280x800.png` | A1/A2 header | Area chip `School`, the quiet `Active ▾` button, the bare mono `AUG 22` (no `DUE`), the 3px accent bar. A project with no area shows `No area` and `Target date`. | — |
| `B2-move-file-menu-1100x720.png`, `B2-move-file-picker-1100x720.png`, `B2-move-file-confirm-1100x720.png` | B2 | Chip menu `Open File`, `Rename`, `Move File to…`, `Delete`; picker grouped by area (`SCHOOL`, `PERSONAL`), Stock Bot tagged `PAUSED`, the Done project and the File's own project absent; confirmation `Move "Class Notes" to Overgrome? Its documents move with it.` with `Keep` and `Move`. | The confirmation is the page's existing prompt banner across the top rather than a centered dialog (the house pattern). The frame's picker heading (`Move "Photos" to…`) has no Copy row and isn't shown. |
| `B3-selection-bar-1440x960.png` / `-1280x800.png`, `B3-move-to-cascade-1100x720.png` | B3 | Four selected cards with the lime outline and check; the bar `4 selected` · `Move to…` · `Clear` replaces `Add`; the cascade `Another project…` → projects by area (Done absent, Stock Bot `PAUSED`) → Physics Bridge's ordinary Files `Reference`, `Photos` and `New File…` (the Drive-linked File is correctly not offered). Nested menus render beside their anchors. | No `THIS PROJECT` section: the seeded broad project has a single File, so there is no other File in it to offer (the view-model tests cover the section). |

### Findings (none blocks the gate)

1. Copy outside the Copy table: resolved after the gate (owner rulings, 2026-12-01; `847efe5`, reviewed clean). Approved as built: `THIS PROJECT`, `Move`, `Couldn't read your projects.`, the card-move waiting notice. Changed: singular counts everywhere (`1 card`, `1 document`, `1 project`; `1 document is in use…`), `Select at least one card to move.`, the card-move group guard `That group isn't in the File you're moving to.` (Frame 06's message unchanged), and the target-date link `Remove` (accessible name `Remove target date`). All in the spec's Copy table. After: BeBoosted.Tests 1673 passed; Desktop.Tests 2337 passed, 35 skipped.
2. The B3 frame's `THIS PROJECT` section isn't shown in a capture (the seed's broad project has one File).
3. Deferred to after the program (owner): moving a linked File mid-sync can leave empty group folders under the old project; `Move File to…` is disabled while that File syncs.

Gate: **green**.

## Slice C (2026-12-06)

Head at the gate: `63ec229` (gate fix: item panel beside the section); captures `e825873`, C2 captures regenerated in `63ec229`; code through `8d0c031` (C6 fix round).

| Step | Result |
|---|---|
| `dotnet format BeBoosted.slnx --verify-no-changes` | exit 0 |
| `dotnet build BeBoosted.slnx -warnaserror` | 0 warnings, 0 errors |
| BeBoosted.Tests | 1771 passed, 0 failed (the first run was stopped by the harness for low system memory; retried once under the owner's standing permission) |
| BeBoosted.Desktop.Tests, non-Ui | 1649 passed, 0 failed (`-- xUnit.MaxParallelThreads=2`) |
| BeBoosted.Desktop.Tests, Ui A–M | 352 passed, 0 failed, 15 skipped (367) |
| BeBoosted.Desktop.Tests, Ui N–Z | 495 passed, 0 failed, 26 skipped (521) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%\bb-gate-C-38185633`. Main window after 7.5 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 21 board_cards`, `Applied migration 22 areas_and_project_status`, `Applied migration 23 sections`. |
| Captures | `ProjectWorkspacesSliceCCaptureTests` (opt-in; 6 skip without `BEBOOSTED_SCREENSHOT_DIR`, 6 pass with it), data from `WorkspaceSeed.Populate` on `TestShell` services. 8 files in `docs/implementation/screenshots/PW-C/`. |

### Captures compared with the frames

| Capture | Frame | Matches | Differs |
|---|---|---|---|
| `C1-tracker-1440x960.png` / `-1280x800.png` | C1 (no rings) | `Mobs TRACKER`; filter chips `All` · `Planned` · `In progress` · `Done` and `Show dropped`; columns `NAME` · `HP` · `LAST WORKED` · `CARDS` in mono; glyphs: half-filled circle (In progress), empty circle (Planned), lime check (Done); `NOT YET`; `Add item`; the rail lists `Board`, `Areas`, `Mobs`, `+ Section`. No rings or bars. | The seed holds 3 Mobs rather than the frame's 6, and cards read 0 (attachments are Slice D). `LAST WORKED` reads `AUG 9` from the test clock. |
| `C1-tracker-dropped-1440x960.png` | C1 | With `Show dropped` on, Puffcap shows the barred circle, struck through, at 0.55 opacity. | Dropped is set inside the capture test; the seed has no Dropped item. |
| `C2-item-panel-1440x960.png` / `-1280x800.png` | C2 | 360px panel: title, segmented status with `In progress` lit, `HP 40`, `SPEC`, `SESSIONS` with `2 sessions · 2 h 30 · last Sun, Aug 9`, `LINKED TASKS` with `2 of 2 sessions done`, `ATTACHED` with `No cards attached.`; the selected row's lime left edge; the table narrowed beside the panel with every column and the filter row visible (after the gate fix). | No `+ Attach card` (Slice D, owner). No checkboxes on linked tasks (owner). The panel shows Spore Crawler rather than Mycelium Knight, which the seed doesn't link. |
| `C3-task-editor-item-1100x720.png` | C3 | The app's WHOLE TASK editor over the Week view; `ITEM` field with `None`, groups `AREAS` and `MOBS`, then `DONE` with Puffcap dimmed and its section name `Mobs` in pencil gray. | Sections in the app's order (Areas before Mobs). The selected row has the app's highlight rather than a check. |
| `C4-completion-offer-1440x960.png` | C4 | Today list after completing the item's last open linked task: the Calendar toast `Completed "Sketch the Spore Crawler".` with `Mark "Spore Crawler" done` and no Undo. | The toast keeps the app's existing dark style with a lime action button; the frame drew a light notice with a plain link. The surrounding Today screen is the app's, as the README notes. |
| `C4-completion-offer-inline-1440x960.png` | none | The project page's right column: the completed row struck through, with the quiet text button `Mark "Spore Crawler" done` under it. | No frame for this state. |

### Findings (none blocks the gate)

1. Fixed at the gate (`63ec229`, reviewed clean): the 360px item panel covered the Tracker table's right edge (at 1440×960 the `CARDS` column was hidden and `Show dropped` read `Show`). The middle column now ends where the panel begins; the closed layout is unchanged.
2. Test runs now follow the owner's memory rules (2026-12-04 and 2026-12-06): xUnit at 2 threads, the Ui half split A–M / N–Z, one retry after a memory kill. The only kill at this gate was BeBoosted.Tests, stopped by the harness while the session was idle; the retry passed.
3. Minor findings carried to the final whole-branch review are listed in the SDD ledger (among them: no headless UI test for the inline offer button; the covered right column stays in the focus order while the panel is open).

Gate: **green**.

## Slice D (2026-12-06)

Head at the gate: `24cec20` (captures); seed `43d4c70`; code through `c3fc96a` (D5).

| Step | Result |
|---|---|
| `dotnet format BeBoosted.slnx --verify-no-changes` | exit 0 |
| `dotnet build BeBoosted.slnx -warnaserror` | 0 warnings, 0 errors |
| BeBoosted.Tests | 1834 passed, 0 failed |
| BeBoosted.Desktop.Tests, non-Ui | 1745 passed, 0 failed (`-- xUnit.MaxParallelThreads=2`) |
| BeBoosted.Desktop.Tests, Ui A–M | 365 passed, 0 failed, 15 skipped (380) |
| BeBoosted.Desktop.Tests, Ui N–Z | 511 passed, 0 failed, 32 skipped (543) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%\bb-gate-D-d41a6ae8`. Main window after 7.5 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 21 board_cards` … `Applied migration 24 logs_writing_attachments`. |
| Captures | `ProjectWorkspacesSliceDCaptureTests` (opt-in; 6 skip without `BEBOOSTED_SCREENSHOT_DIR`, 6 pass with it), data from the full `WorkspaceSeed.Populate` on `TestShell` services. 9 files in `docs/implementation/screenshots/PW-D/`. |

### Captures compared with the frames

| Capture | Frame | Matches | Differs |
|---|---|---|---|
| `D1-sequence-1440x960.png` / `-1280x800.png` | D1 | Build procedure, `SEQUENCE`; steps `01`–`08` in mono; three checked with the round checkbox and receded titles; step 08 expanded with its spec text and the linked task `Write the lab report intro · THU 3:00 – 4:30 PM`; the `PDF Gusset template` chip on step 03; `Add step`. | The expanded step is 08 (the one with a linked task), not the frame's 04. Chips use a mono kind label instead of a glyph. |
| `D2-log-1440x960.png` / `-1280x800.png` | D2 | Load tests, `LOG`; `LATEST 28 kg · BEST 31 kg` in mono; the add-entry row with today's date (`AUG 11`), `Add entry`, `kg`, `Add`; four entries newest first, dates and results in mono, the note on a second line. | Placeholder `Add entry` rather than the frame's `What did you test?` (pending the owner). |
| `D3-writing-1440x960.png` / `-1280x800.png` | D3 | Story in the existing note reader (Newsreader), `WRITING · EDITED AUG 11`, `Ask about this`. Placeholder prose. | No margin question: the seed can't create one without the AI path. The reader is read-only (no note editor exists; owner decision pending). |
| `D4-item-attached-1440x960.png` | C2 | Mycelium Knight's panel: `ATTACHED` with two tiles (`IMAGE` · title, each with a detach ×) and `+ Attach card`; the Tracker's `CARDS` column reads 2. | Tiles show kind and title without thumbnails. |
| `D5-move-file-attachments-1100x720.png` | B2 | `Move "Concept art" to Physics Bridge? Its documents move with it. 2 cards attached to items in Overgrome will be detached.` with `Keep` and `Move`. | The page's prompt banner rather than a centered dialog (the house pattern, as at Slice B). |
| `D6-section-flyout-1100x720.png` | — | `New section` with all four kinds: `Tracker · Named items with a status`, `Sequence · Steps in order`, `Log · Dated entries with a result`, `Writing · One long note`; `Section name`, `Number label`, `Cancel`, `Create`. | — |

### Findings (none blocks the gate)

1. The full seed broke about 60 earlier tests that build their own Slice D sections or assert exact rails. `WorkspaceSeed.Populate` gained a `throughSliceC` switch, and those 18 test files seed the Slice C data they were written against; `bb seed`, the seed tests and the Slice D captures use the full set. On the final-review list.
2. The seed links four tasks to items (the spec says three): `Write the lab report intro` fits step 08 of Build procedure.
3. Open for the owner: note editing for Writing sections and Log entries (no editor exists); a Writing section's Note moved to another project by a card move; the Slice D wording (D1–D5 lists in the progress file).
4. Minor review findings carried to the final whole-branch review are in the SDD ledger.

Gate: **green**.

## Program close (2026-12-07)

Head at the gate: `d27aebd`. Close-out work after the Slice D gate: Copy table rows `f65714d`; E1 `334c50e`; E2 `21a78a9`; E3 `26910a1`, `bf10eff`, fix `e0f2a32`; final-review fixes `c65d7b8`, `d27aebd`.

| Step | Result |
|---|---|
| `dotnet format --verify-no-changes` | exit 0 |
| `dotnet build -warnaserror` | 0 warnings, 0 errors (Debug and Release) |
| BeBoosted.Tests | 1838 passed, 0 failed |
| BeBoosted.Desktop.Tests, non-Ui | 1796 passed, 0 failed (`-- xUnit.MaxParallelThreads=2`) |
| BeBoosted.Desktop.Tests, Ui A–M | 367 passed, 0 failed, 15 skipped (382) |
| BeBoosted.Desktop.Tests, Ui N–Z | 518 passed, 0 failed, 32 skipped (550) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%\bb-gate-close-bc961df5`. Main window after 3.2 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 21 board_cards`, `22 areas_and_project_status`, `23 sections`, `24 logs_writing_attachments`. |
| Memory | No run was killed at this gate. |

### Reviews

- E1, E2: spec ✅, quality Approved (minors in the SDD ledger).
- E3: Needs fixes (Escape double-acting with an open drawer; a failed save's notice wiped on leaving Projects); fixed in `e0f2a32`, re-review clean.
- Final whole-branch review (`7c375bc..e0f2a32`): With fixes, 0 Critical, 4 Important. Three fixed in `c65d7b8` and `d27aebd` (item panel number precision, Writing save on window close, Board thumbnail cache memory) with the minors listed in the progress file; scoped re-review clean. The fourth (no delete for items, steps and entries; no Log entry edit) is parked for the owner.

### Not captured

E3's editing mode and the Log note field have no gate captures; the Slice D captures predate them.

Gate: **green**.

## Program close, second pass (2026-12-07)

Owner rulings after the first close gate added: Copy table rows `2900373`; F1 migration 0025 indexes `be9eb86`; F2 Writing-note removal warning `f623c97`; F3 leave prompt `215a255`, fix `bf18536`; F4 deletes and Log entry editing `a4e6bad`, `77f2116`, fixes `94df4c9`, `a22e44d` (the Tracker header no longer overlaps its filter chips at 1100px); F5 captures `cd39fe4`. Every task had an independent review; F3 and F4 each needed one fix round, re-reviewed clean.

| Step | Result |
|---|---|
| `dotnet format --verify-no-changes` | exit 0 |
| `dotnet build -warnaserror` | 0 warnings, 0 errors (Debug and Release) |
| BeBoosted.Tests | 1849 passed, 0 failed |
| BeBoosted.Desktop.Tests, non-Ui | 1835 passed, 0 failed (`-- xUnit.MaxParallelThreads=2`) |
| BeBoosted.Desktop.Tests, Ui A–M | 374 passed, 0 failed, 15 skipped (389) |
| BeBoosted.Desktop.Tests, Ui N–Z | 524 passed, 0 failed, 38 skipped (562) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%\bb-gate-close2-fa1c2791`. Main window after 5.3 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 21 board_cards` … `Applied migration 25 section_indexes`. |
| Captures | `ProjectWorkspacesSliceDCaptureTests` gained D7–D12 (Writing editing at both sizes, the Log note field at both sizes, a Log entry in edit mode, the delete-item card, the leave prompt, the Writing-note removal card). D2, D3, D5, D6 regenerated for the UI that changed since Slice D; D10 regenerated after the header fix. |
| Memory | No run was killed. |

Controller eye check: D7, D9, D10 (after the fix) and D11 match the Copy table. D11's failure banner shows the test's injected failure text, not app wording. (Correction, pre-merge pass: D10 is the only 1100px capture that shows a Tracker, so none predated the fix.)

Gate: **green**.

## Pre-merge pass (2026-12-07)

Owner items before the merge: the File chip ruling corrected in the program record `d09f1ca`; a task editor opened from the Horizon drawer offers on the Calendar toast `67afb8b`; the Tracker captures retaken `c4538ba` (C1, C1 dropped, D4 and D10 came out byte-identical; C2 changed for the item panel's `ATTACHED` block); one branch-wide review of `a4e6bad` onward plus `67afb8b`, focused on Escape as Keep. It found 0 Critical and 2 Important issues, both fixed in `99d7b50`: Escape now keeps Frame 06's cards (delete group, Move File, Delete File, Remove with the Writing-note warning) and the index's area-delete card, and seven view-model tests press Escape through the shell. The controller reviewed the fix. Eight Minors are deferred (see the progress file).

| Step | Result |
|---|---|
| `dotnet format --verify-no-changes` | exit 0 |
| `dotnet build -warnaserror` | 0 warnings, 0 errors (Debug and Release) |
| BeBoosted.Tests | 1849 passed, 0 failed |
| BeBoosted.Desktop.Tests, non-Ui | 1844 passed, 0 failed (`-- xUnit.MaxParallelThreads=2`) |
| BeBoosted.Desktop.Tests, Ui A–M | 374 passed, 0 failed, 15 skipped (389) |
| BeBoosted.Desktop.Tests, Ui N–Z | 524 passed, 0 failed, 38 skipped (562) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%b-gate-premerge-ad013c99`. Main window after 5.8 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: `Applied migration 1 initial` … `Applied migration 25 section_indexes`. |
| Memory | No run was killed. |

Gate: **green** at `99d7b50`.

## Pre-merge fix round (2026-12-08)

Owner rulings on the pre-merge review's Minors: confirmation cards open with focus on Keep (`Stay` on the leave prompt), so Enter right after a card opens keeps (`fea636f`); text typed in a Log row survives a refresh from outside the Log (`340e817`); the Tracker header re-decides its layout when its width changes (`d150e44`). An independent review approved all three: 0 Critical, 0 Important, 4 Minors deferred to issue #3. The remaining deferred items are in issue #3, linked from PR #2.

| Step | Result |
|---|---|
| `dotnet format --verify-no-changes` | exit 0 |
| `dotnet build -warnaserror` | 0 warnings, 0 errors (Debug and Release) |
| BeBoosted.Tests | 1849 passed, 0 failed |
| BeBoosted.Desktop.Tests, non-Ui | 1848 passed, 0 failed (`-- xUnit.MaxParallelThreads=2`) |
| BeBoosted.Desktop.Tests, Ui A–M | 375 passed, 0 failed, 15 skipped (390) |
| BeBoosted.Desktop.Tests, Ui N–Z | 530 passed, 0 failed, 38 skipped (568) |
| Disposable-profile launch | Release `BeBoosted.exe`, `BEBOOSTED_DATA_DIR` = fresh `%TEMP%b-gate-fixround-f71a453b`. Main window after 6.4 s; ran 5 s; `CloseMainWindow` exited gracefully, exit code 0. Log: 25 migrations applied, the last `Applied migration 25 section_indexes`. |
| Memory | No run was killed. |

Gate: **green** at `d150e44`.
