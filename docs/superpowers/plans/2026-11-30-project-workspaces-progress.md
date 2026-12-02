# Project Workspaces program: progress

Plan: `docs/superpowers/plans/2026-11-30-project-workspaces-program.md`
Spec: `docs/superpowers/specs/2026-11-30-project-workspaces-design.md`
Master prompt: `docs/superpowers/plans/2026-11-30-project-workspaces-master-prompt.md`
Verification record: `docs/superpowers/plans/2026-11-30-project-workspaces-program-verification.md` (created at the Slice A gate)
Branch: `feature/project-workspaces`, cut from `main` at `7c375bc`.
Worktree: `C:\Users\night\BeBoostedApp\project-workspaces`. The main checkout `C:\Users\night\BeBoostedApp\BEBOOSTED_REMASTER` stays on `main`.

Read this file first when resuming.

## Where things stand

- **Slice A: A1 (`5350c89`), A2 (`73833b6`), A3 (`3c339bb`, fix `67242fc`), A4 (`e204abf`), A5 (`1320e34`), A6 (`72a91b3`) done. Slice A gate green (captures `d8361e4`); owner follow-ups `d3a7bae`, `e3ba5b2`, `669e71b`. Slice B: B0 (inventory), B1 (`a8d8c77`) done. Next: Task B2.** After the follow-ups: BeBoosted.Tests 1589 passed; Desktop.Tests 2256 passed, 29 skipped; migration 21 applied on a disposable profile.
- **Baseline (2026-11-30, before A1, SDK 10.0.404):** `dotnet build BeBoosted.slnx -warnaserror` clean; BeBoosted.Tests 1561 passed; BeBoosted.Desktop.Tests 2173 passed, 25 skipped (2198).
- **Next free migration:** 0021 (0021–0024 assigned by the plan).
- **Waiting on the owner:** nothing. B0 read the laptop database copy on 2026-12-01; the owner marked every File and said go for B1.
IGHTBEBOOSTEDAPPaPTOP-PROFILE` (OUTSIDE EVERY REPO; NEVER THROUGH GIT). THE OWNER WILL CROSS-CHECK THE INVENTORY WITH THEIR OWN COUNT.

## Decisions and corrections

| When | What |
|---|---|
| 2026-11-30 | Spec, mockups (A1 and C1 without rings approved) and plan written in chat; owner decisions are recorded in the spec's table. |
| 2026-11-30 | The machine had only SDK 6.0.400; the owner installed SDK 10.0.404 before the baseline. |
| 2026-11-30 | Plan correction (A1): `DefaultAppDataPaths.CreateDefault` returns the `BEBOOSTED_DATA_DIR` override, so it can't name the real default profile. A1 adds a static platform-default-root method to `DefaultAppDataPaths` (outside the task's named files); `SeedFolderGuard.Prepare` takes the protected paths as inputs. |
| 2026-11-30 | Plan correction (A1): `TempDatabase` exists only in `BeBoosted.Tests`. `WorkspaceSeedTests` in Desktop.Tests build the real stack with `AddBeBoostedInfrastructure` over a temp profile folder instead, plus one test against `TestShell` services (what gate captures use). |
| 2026-11-30 | Plan correction (A1): pins need migration 0021 (A2), so the seeder pins its two cards in A2, not A1. |
| 2026-11-30 | A1 decision: the `.beboosted-seed` marker is written when the guard creates or empties the folder, not after `Populate`, so a crashed seed can be rerun. The guard also refuses a folder that contains a protected path, a path that is a file, and a folder another running copy holds. Refusal sentences other than the Copy row are Debug-only stderr text. |
| 2026-11-30 | A1 note: the drive-root refusal test was not watched failing during A1 (the session's permission check blocked the mutation run). |
| 2026-11-30 | Owner approved the marker-at-prepare behavior; the spec's "Test data and the real profile" section now says so. |
| 2026-11-30 | Drive-root red run (owner-approved): with only the drive-root rule disabled (`SeedFolderGuard.cs:109`), `SeedFolderGuardTests.DriveRoot_IsRefusedForBeingARoot_NotForBeingNonEmpty` failed: expected `Won't use C:\: it's a drive root.`, actual `Won't use C:\: it holds BeBoosted's real profile.` File restored with `git checkout`; `git diff` on `src` empty; the test passes again. |
| 2026-11-30 | A2: seeder pins move to A3 (no Application pin method until then; the seeder writes no SQL). `Migration0019Tests` now migrates only to 19, since 0021 changes the resources table's trailing columns. Two `Rehydrate` callers the plan didn't list (`ResourceGroupFixture`, `ResourceGroupRemovalTests`) gained the new parameters. The domain tests' red step was a compile failure (members absent); the persistence tests were watched failing on `no column named pinned_at`. |
| 2026-11-30 | A3: `GetBoard` reuses `SearchInProject` for the query path (a note's `index_text` holds its content). The in-memory `SearchInProject` double now matches `CustomTitle`. The seed pins "Final truss design" then "Spec sheet v2". Review fix: no null-forgiving operator in `GetBoard`. |
| 2026-11-30 | A4: the center column hosts the existing File shelf until A5 puts the Board there. Kept a `Projects ›` breadcrumb in the header: the icon rail's Projects button doesn't close an open project, so it is the only way back to the index. The right column is one task list with sessions on their rows, as Frame 05; `New task` sits at its foot. Accessible names `Project actions` (overflow) and `Save project name` are not in the Copy table. |
| 2026-11-30 | A5: until A6, `Add` holds the old File shelf's flyout and File chips have an `Open File`-only menu. A5 drew the File chips as 30px pills (`CornerRadius="15"`), as in frame A1. The A4 review's rail Ctrl+click and title-trimming fixes landed here. |
| 2026-11-30 | Plan correction (A6): `BoardCard` gains `OriginalFileName` and `ModifiedAt` so the Board stops reading each document row on reload (`BoardCard.cs` and `ProjectService.cs` are outside A6's named files). |
| 2026-11-30 | Owner ruling: File chips are not pills. They match `ToggleButton.horizonChip` in `CalendarView.axaml` (Height 28, `CornerRadius {DynamicResource RadiusButton}`, same padding): the Aug 11 spec avoids pill-shaped containers, and app styles beat the frames. Folded into A6. |
| 2026-11-30 | A6: Drive and folder linking moved under `New File…` in the Add flyout. File chips mirror `horizonChip`'s values (that style targets ToggleButton). `BoardCard` gained `OriginalFileName`, `ModifiedAt` and `GroupId`. Four notices are not in the Copy table and wait for the owner: `That search didn't run. The cards shown are from before it.`; `'{title}' isn't where it was. Sync the File to see where it went.`; `That File's groups couldn't be read.`; `That File couldn't be read.` |
| 2026-11-30 | Owner rulings after the Slice A gate, landed in `d3a7bae`: the four A6 notices use the "Couldn't …" pattern and joined the spec's Copy table (the missing-file one reuses `The stored file for '{Title}' is missing from disk.`, now one shared string); the right column drops `Nothing in this project yet.` (on `main` it was only Frame 05's empty TASKS line, never the index, so it now appears nowhere); File chips never scroll or clip: search shrinks to 160px, then chips wrap to a second row with `Add` on the first; blank thumbnails were a test-double gap (no bytes), fixed in the doubles. Eye check (owner's method): seeded profile, then Add → Image of a Windows wallpaper JPG into Photos through the real UI; the card shows the photo. Lab Drive grey-out and capture pin order deferred to the final review. |
| 2026-12-01 | Owner rulings, search field (`e3ba5b2`): keep `Search this project`; minimum width = the measured placeholder plus icon, padding and border (174px), not 160px; when the chips wrap, the search field fills row 1 up to `Add` and all chips go to row 2. |
| 2026-12-01 | Divider between the chips and `Add` removed (`669e71b`, owner's optional tweak): three Files then fit on one row at 1280×800 (669px of 680px; 684px with the divider). Correction: `e3ba5b2` measured the placeholder in the 14px box font (182px); the minimum is now measured in the 13px placeholder font, 174px. Carried to B6: while the field holds text the measurement falls back to 182px. Owner ruling: the minimum is one constant, the measured 174px, whether or not anything is typed, so the toolbar never rearranges on the first keystroke. |
| 2026-12-01 | B0 File inventory (`tools/inventory.sql`; anonymised table in `2026-11-30-project-workspaces-file-inventory.md`): 6 projects, 6 Files (2 Drive-linked, 4 ordinary) in 2 of the projects, 0 groups, 19 cards, 10 open tasks; laptop schema at migration 20. Owner marks: every File "whole", none split; one test-data File will be deleted, not moved. The seeder's Slice B split sample stays synthetic, and no bulk task move is needed. Reading: a 0-byte `-wal` and a `-shm` sat beside the copy, so all three were copied to a temp folder and that copy was opened normally; the originals' hashes were the same before and after. |
| 2026-12-01 | Privacy ruling (the repo is public): the full inventory with real titles lives only at `C:\Users\night\BeBoostedApp\laptop-profile\file-inventory.md`, outside every repo. No real project, File or card names or titles go into any commit, test, seed data or capture. |
| 2026-12-01 | B1: migration 0022, `Area`, and `Project.AreaId` / `Status` / `TargetDate` with `MoveToArea`, `SetStatus`, `SetTargetDate`. `TargetDate` is stored as `DateOnly` text (`yyyy-MM-dd`, invariant), like calendar block dates. `SetStatus` to the same status is allowed and touches `ModifiedAt`, like rename. The three error-path tests (blank area name on create and rename, status outside the enum) were watched failing with their guards removed, then the files were restored. After B1: BeBoosted.Tests 1606 passed; Desktop.Tests 2256 passed, 29 skipped. |
| 2026-12-01 | Plan corrections (Slice B): no task seeds Slice B's sample, so B2 extends `WorkspaceSeed` (areas, statuses, target date, a Done and a Paused project, and one fictional broad project for the move captures). B4's storage failure hooks go on the `IResourceStorage` double `BeBoosted.Tests` already uses, not Desktop's `FakeResourceStorage`. |
| 2026-11-30 | Plan reading (A5): `StretchGridPanel` owns the 24px side padding; the plan's 888/728/400px test widths are the panel's outer width. Only that reading makes 4×198 and 3×216 true. |

## History

| When | What |
|---|---|
