# Project Workspaces Program: the Board, narrow projects, and sections

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking. Work one slice at a time, in order. Each slice ends at a green gate and a commit; do not start the next slice on a red gate.

**Date:** 2026-11-30

**Goal:** Turn broad Projects into narrow workspaces. A project opens on a searchable Board of cards; projects sit under areas with a status; Files and single cards move between projects; and four section kinds (Tracker, Sequence, Log, Writing) hold project-shaped work, with tasks optionally linked to a Tracker item or Sequence step. Four slices (A–D), each shippable alone.

**Spec:** `docs/superpowers/specs/2026-11-30-project-workspaces-design.md`. It is the authority for behavior, copy (its Copy table) and owner decisions. This plan says how and in what order. Where they disagree, the spec wins and the progress file records the correction.

**Reference frames:** `docs/design/mockups/project-workspaces/` (14 frames; the README there says what each frame is the reference for and what to ignore). A1 and C1 (no rings) are approved; the rest are references subject to the README's rules.

**Architecture:** the house shape, unchanged. Domain stays pure. New persistence is additive SQL in `Persistence/Migrations/NNNN_*.sql`, applied by `MigrationRunner` (embedded by the `Persistence\Migrations\*.sql` glob in the Infrastructure csproj). Byte moves go through `ResourceLayoutReconciler`, never around it. Desktop view models extend `GuardedViewModelBase` when they mutate, report through `INoticeSink`, and end every mutation in exactly one reload and one `DataChanged`. No new colors, fonts, radii or shadows.

**Tech stack:** C# / .NET 10, Avalonia 12 (headless xUnit for UI), CommunityToolkit.Mvvm, Microsoft.Data.Sqlite, xunit.v3.

## Global constraints

- `TreatWarningsAsErrors` is on solution-wide. Compiled bindings are on: a binding to a missing member is a build error. Nullable is on; no `!` in new production code.
- Foreign keys are enforced. Rely on `ON DELETE CASCADE` and `SET NULL` as the migrations declare them.
- Next free migration is **0021**. This plan assigns 0021–0024 in slice order. If another branch lands first, renumber here and in the spec in the same commit.
- Every new column appears in every column list of its repository (for `resources`: the shared column list, `Update`, `SearchInProject`, and `Map`) and in the in-memory doubles' `Clone` helpers in `tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs`. `Rehydrate` overloads gain new parameters with **no default**, the house rule `Resource.Rehydrate` documents.
- Desktop references Infrastructure only in `App.axaml.cs`. Register new services in `Infrastructure/ServiceCollectionExtensions.cs`. `TestShell.Create` is updated whenever a view-model constructor gains a dependency.
- Every new mutation on a view model goes through `TryMutate` / `TryMutateAsync` and reports into the injected `INoticeSink`. Every successful mutation reloads and announces `DataChanged` exactly once.
- A view model never constructs an `AvaloniaObject` (brushes, controls, timers). Use `ProjectsViewModel.BrushFor` or let the view build them; plain tests run view models on pool threads beside the headless UI session.
- Copy is verbatim from the spec's Copy table. `DomainException` messages reach the user unchanged; `SqliteException` never does.
- Type floor 11px (`TextSizeMeta`). IBM Plex Mono (`FontMono`) for dates, times, counts, numbers and small labels. Newsreader (`FontSerif`) for card titles and inside File reading surfaces.
- Product exclusions hold: no progress displays of any kind (no percentages, rings or bars), no dashboards, no streaks. If a task seems to need one, stop and ask.
- Tests are sentence-named xunit.v3 facts. SQLite tests use `TempDatabase`; Desktop tests use the in-memory doubles. Every error-path test is watched failing before it is trusted.
- Test file names below say where new tests go. Repository round-trips live in `tests/BeBoosted.Tests/Persistence/` (as `FolderColumnsRoundTripTests` does). If an existing class already covers the code under test, extend it instead and note that in the progress file.
- Gate captures are opt-in headless tests in the style of `FeatureScreenshotCaptureTests` (skipped unless `BEBOOSTED_SCREENSHOT_DIR` is set). They build their data by running `WorkspaceSeed.Populate` against the `TestShell` services, so captures and `bb seed` show the same projects.
- Never launch against the real profile. Every manual run uses `bb seed <folder>` (Task A1) or `BEBOOSTED_DATA_DIR=<temp>`.
- Close the running app before building (MSB3027 file lock). Run each test project on its own, in the foreground.

## Slice map

| Slice | Delivers | Migration | Depends on |
|---|---|---|---|
| A | `bb seed`; project page shell (header, rail, right column); the Board: cards, pins, search, custom titles, Add chooser | 0021 | none |
| B | Areas, project status and target date; Projects index by area; Move File; move cards (single and multi-select) | 0022 | A; **the File inventory (B0) with the owner's marks** |
| C | Sections and Tracker items; item panel; task ↔ item link; the completion offer | 0023 | A (B recommended first) |
| D | Sequence, Log, Writing; card attachments; Desk materials order | 0024 | C |

---

# Slice A: the Board

## Design, in brief

Spec sections: "Test data and the real profile", "Project page", "The Board". The project page replaces Frame 05's two columns with a header, a 220px section rail (only `Board` in this slice), the Board in the center, and the 280px `THIS PROJECT` column holding what Frame 05 shows today. `ProjectDetailViewModel` stays the host and keeps its tasks, Files and header actions; the Board is a child view model. Opening a card opens Frame 06 at that resource through `ProjectsViewModel.OpenFile` and `FileDetail.SelectResource`; Back keeps the Board's chip, search and scroll because `Detail` survives while `FileDetail` is open.

## Copy

The spec's Copy table rows for: Board search placeholder, Board no cards, Board no search results, Pinned row label, Add flyout File question, Add flyout linked File row, Rename linked card hint, `bb seed` refused. Plus the selection-free context menu labels: `Rename`, `Pin`, `Unpin`, `Move to…`, `Open source`, `Remove`, and the result line `{n} CARDS MATCH` (`1 CARD MATCHES` for one).

### Task A1: `bb seed` and the seed-folder guard

**Files:**
- Create: `src/BeBoosted.Desktop/Seeding/SeedFolderGuard.cs`, `src/BeBoosted.Desktop/Seeding/WorkspaceSeed.cs`
- Modify: `src/BeBoosted.Desktop/Program.cs`, `src/BeBoosted.Desktop/App.axaml.cs`, `bb.cmd`
- Test: `tests/BeBoosted.Desktop.Tests/Seeding/SeedFolderGuardTests.cs`, `tests/BeBoosted.Desktop.Tests/Seeding/WorkspaceSeedTests.cs`

**Behavior:** `bb seed <folder>` runs `dotnet run -c Debug -- --seed-workspaces "<folder>"`. Under `#if DEBUG` only, `Program.Main` sees the flag before `SingleInstanceGate`, calls `SeedFolderGuard.Prepare(folder)`, and sets `BEBOOSTED_DATA_DIR` for the process. `Prepare` creates a missing folder, accepts an empty one, and empties one that holds `.beboosted-seed` at its root. It refuses, touching nothing, when the folder is non-empty without the marker, or resolves (full path, case-insensitive) to `DefaultAppDataPaths`' default root, the repository root (the folder holding `BeBoosted.slnx`), a drive root, or the user profile folder, marker or not. After migrations, `App` runs `WorkspaceSeed.Populate` through the normal services and writes the marker. Release builds compile none of this.

- [x] **Step 1: Failing guard tests**, one per rule: missing folder is created; empty accepted; marker folder emptied; non-empty without marker refused with the Copy text and nothing deleted; default profile, repo root, drive root and user profile refused even with a marker present.
- [x] **Step 2: Failing seed test:** populating a `TempDatabase`-backed service set creates the Slice A sample: "Physics Bridge" with Files "Reference" and "Photos" (and a Drive-linked "Lab Drive" row with no sync), and the A1 frame's cards (two images, three PDFs, a DOCX, two links, a note), two of them pinned. Stored documents and images are small generated files written through `ProjectService` import, so the reconciler owns their paths. Plus "Overgrome" and "Stock Bot" as bare projects.
- [x] **Step 3: Implement.** The seeder only calls Application services; it never writes SQL.
- [x] **Step 4:** Suites green. Run `bb seed %TEMP%\bb-seed` once by hand, then once more (marker path). Commit: `feat: bb seed with a guarded disposable profile`.

### Task A2: Migration 0021 and the card fields

**Files:**
- Create: `src/BeBoosted.Infrastructure/Persistence/Migrations/0021_board_cards.sql`
- Modify: `src/BeBoosted.Domain/Projects/Resource.cs`, `src/BeBoosted.Infrastructure/Projects/SqliteProjectRepositories.cs`, `tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs` (`InMemoryResourceRepository`)
- Test: `tests/BeBoosted.Tests/Persistence/Migration0021Tests.cs`, `tests/BeBoosted.Tests/Persistence/BoardColumnsRoundTripTests.cs`, extend `tests/BeBoosted.Tests/Domain/ResourceTests.cs` and `tests/BeBoosted.Tests/Projects/ProjectServiceTests.cs` (search)

```sql
-- 0021: Board cards. A pin and, for linked cards, a name that sync never overwrites.
-- Additive only: existing rows read as unpinned with no custom title.
ALTER TABLE resources ADD COLUMN pinned_at TEXT NULL;
ALTER TABLE resources ADD COLUMN custom_title TEXT NULL;
```

**Interfaces:** `Resource.PinnedAt`, `Resource.CustomTitle`, `Pin(now)`, `Unpin(now)`, `SetCustomTitle(string? title, now)` (blank clears), `DisplayTitle => CustomTitle ?? Title`. `UpdateFromDrive` and `UpdateFromFolder` leave both fields alone. `SearchInProject` adds `OR r.custom_title LIKE $query COLLATE NOCASE`.

- [x] **Step 1: Failing tests:** migration from 20 → 21 keeps every resource row and adds two NULL columns; `UpdateFromDrive` and `UpdateFromFolder` keep `PinnedAt` and `CustomTitle`; repository round-trips both; `SearchInProject` finds a card by its custom title only.
- [x] **Step 2: Implement**, including every `Rehydrate` call site.
- [x] **Step 3:** Suites green. Commit: `feat: migration 0021 card pins and custom titles`.

### Task A3: The board query and card mutations

**Files:**
- Create: `src/BeBoosted.Application/Projects/BoardCard.cs`
- Modify: `src/BeBoosted.Application/Projects/ProjectService.cs`
- Test: `tests/BeBoosted.Tests/Projects/ProjectServiceBoardTests.cs`

**Interfaces:**

```csharp
public sealed record BoardCard(
    ResourceId Id, ProjectFileId FileId, string FileTitle, LinkedSourceKind? FileLink,
    ResourceKind Kind, string Title, string? Extension, string? Url, string? NotePreview,
    string? StoredPath, DateTimeOffset AddedAt, DateTimeOffset? PinnedAt);

public sealed record BoardView(IReadOnlyList<BoardCard> Pinned, IReadOnlyList<BoardCard> Cards);

// ProjectService
BoardView GetBoard(ProjectId projectId, ProjectFileId? fileId, string? query);
void PinResource(ResourceId id);
void UnpinResource(ResourceId id);
Resource RenameCard(ResourceId id, string title); // ordinary → RenameResource; linked → SetCustomTitle
```

`GetBoard` with a non-blank query returns everything in `Cards` and an empty `Pinned`. Otherwise pinned cards in pin order, then the rest newest first. `Title` is `DisplayTitle`. `NotePreview` is the first two non-empty lines. `Extension` is the upper-case extension of `OriginalFileName` for documents.

- [x] **Step 1: Failing tests:** ordering (pins by `PinnedAt`, rest by `AddedAt` descending); File filter; query filter across title, custom title and note text, ignoring the pinned split; `RenameCard` on a linked card sets `CustomTitle` and leaves `Title`, then survives a simulated `UpdateFromDrive`; blank clears it; `RenameCard` on an ordinary card renames `Title` as today.
- [x] **Step 2: Implement.** Pin and rename go through `resources.Update`; no reconcile, no provenance invalidation (identity and bytes are unchanged).
- [x] **Step 3:** Suites green. Commit: `feat: board query, pins and card renames`.

### Task A4: The project page shell

**Files:**
- Create: `src/BeBoosted.Desktop/Views/ProjectWorkspaceView.axaml(.cs)`
- Modify: `src/BeBoosted.Desktop/Views/ProjectsView.axaml` (the Frame 05 region hosts the new view), `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs`
- Test: `tests/BeBoosted.Desktop.Tests/Ui/ProjectWorkspaceUiTests.cs`, `tests/BeBoosted.Desktop.Tests/ViewModels/ProjectWorkspaceViewModelTests.cs`; keep `ProjectDetailSingleListTests` and `ProjectEntryPointTests` green

Header (52px, thin rule beneath): a 3px vertical bar in `AccentBrush` beside the title, the name, "Ask BeBoosted about this project" as today, overflow with Rename and Delete (moved from where Frame 05 has them). Left rail 220px: `Board`, selected. Right column 280px: `THIS PROJECT` with the task rows and upcoming sessions Frame 05 renders today, condensed, same view models. The File shelf is gone from this page; its actions move to the Board's chips (A6). Area chip, status and target date arrive in Slice B.

- [x] **Step 1: Failing UI tests:** opening a project shows the three columns; the accent bar takes the project's color; the right column lists the project's open tasks with the existing checkbox and completes one through the existing path; Rename and Delete still work from the overflow.
- [x] **Step 2: Implement.** Keep `ProjectDetailViewModel`'s public surface where other code uses it (`Refresh`, `Tasks`, `Files`, `Project`).
- [x] **Step 3:** Suites green. Commit: `feat: project page shell with section rail`.

### Task A5: The Board view

**Files:**
- Create: `src/BeBoosted.Desktop/ViewModels/BoardViewModel.cs`, `src/BeBoosted.Desktop/ViewModels/BoardCardViewModel.cs`, `src/BeBoosted.Desktop/Views/BoardView.axaml(.cs)`, `src/BeBoosted.Desktop/Controls/StretchGridPanel.cs`
- Modify: `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs`, `src/BeBoosted.Desktop/ViewModels/ProjectsViewModel.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/BoardViewModelTests.cs`, `tests/BeBoosted.Desktop.Tests/Ui/BoardUiTests.cs`

Toolbar: search field (200ms debounce after the last key), File chips (`All` plus one per File; linked Files carry the `DRIVE` / `FOLDER` badge Frame 05 uses), `Add`. Pinned row under `PINNED`, hidden when empty or searching. Grid: `StretchGridPanel` lays out fixed-height (176px) cards with a 192px minimum width, 16px gutters and 24px side padding, as many columns as fit, stretched to fill. Card: the folio treatment from Frame 05's File cards, mono kind label (`PDF`, `DOCX`, `IMAGE`, `NOTE`, `LINK`), body by kind (image thumbnail decoded from the stored file by the view; note preview; link domain; document filename in mono), serif title up to two lines, footer File title and mono date, pin glyph when pinned. Click opens Frame 06 at the resource; Back returns to the same Board state.

- [x] **Step 1: Failing view-model tests:** chip and query drive `GetBoard`; the debounce fires once for a burst of keys (inject the delay so the test controls it); `{n} CARDS MATCH` copy for 0, 1 and 3; opening a card calls `OpenFile` then `SelectResource`; Back keeps chip and query.
- [x] **Step 2: Failing layout tests for `StretchGridPanel`:** 888px → 4 columns of ~198px; 728px → 3 of ~216px; 400px → 1 column; children keep 176px height.
- [x] **Step 3: Failing UI test:** the seeded Physics Bridge renders two pinned cards and the rest in the grid at 1440×960.
- [x] **Step 4: Implement.** Thumbnails are built in the view from `StoredPath` (never in the view model), at card size, cached per resource id and `ModifiedAt`.
- [x] **Step 5:** Suites green. Commit: `feat: the Board`.

### Task A6: Card menu, File chip menu, and Add

**Files:**
- Modify: `BoardViewModel.cs`, `BoardCardViewModel.cs`, `BoardView.axaml`
- Test: extend `BoardViewModelTests.cs`, `BoardUiTests.cs`

Card context menu: `Rename` (flyout; for a linked card, the hint from the Copy table), `Pin` / `Unpin`, `Move to…` (this slice: groups of the card's own File via `MoveResourceToGroup`, as Frame 06 offers today), `Open source` (linked cards only, through `ResourceOpener`), `Remove` (existing rules and confirmation). File chip context menu: `Open File` (Frame 06), `Rename`, `Delete` (existing File actions and confirmations). `Add`: with an ordinary File's chip selected, the existing add actions for that File; with `All`, the "Add to which File?" flyout (A3 frame): ordinary Files as radio rows with the last-used File preselected (remembered per project for the app session), linked Files disabled with their sentence, `New File…`, then `Document` `Link` `Note` `Image`. With a linked File's chip selected, `Add` is disabled.

- [x] **Step 1: Failing tests:** `Open source` hidden on ordinary cards; Pin moves a card into the pinned row and Unpin back, each with one reload; Rename on a linked card writes the custom title and the card shows it; the Add flyout preselects the last-used File and never offers a linked File; Add disabled on a linked chip.
- [x] **Step 2: Implement.**
- [x] **Step 3:** Suites green. Commit: `feat: card and File menus and the Add chooser`.

### Slice A gate

- [x] `dotnet format BeBoosted.slnx --verify-no-changes`; `dotnet build BeBoosted.slnx -warnaserror`; each test project on its own; disposable-profile launch logs migration 21 and exits 0; captures of A1, A2, A3 states from the seeded profile at 1440×960 and 1280×800 into `docs/implementation/screenshots/PW-A/`, compared against the frames and the mockups README. Record in `docs/superpowers/plans/2026-11-30-project-workspaces-program-verification.md` under "Slice A".

---

# Slice B: narrow projects and moving material

## Design, in brief

Spec sections: "Projects index", "Moving a File between projects", "Moving cards between Files and projects", "Status and the rest of the app". The two moves are the slice's risk. Both reuse the existing order: the owning row commits first (the File's `project_id` + `folder_segment`, or the card's `file_id` + `group_id`); each document's `stored_path` keeps naming where its bytes actually are until `ResourceLayoutReconciler` moves it. Every row of the spec's interruption table is a test.

### Task B0: The File inventory (stop for the owner)

**Files:**
- Create: `tools/inventory.sql`, `docs/superpowers/plans/2026-11-30-project-workspaces-file-inventory.md`

- [x] **Step 1:** The owner copies the laptop's `beboosted.db` (app closed) to a folder outside the repo and gives the path. Never open it read-write: run `tools/inventory.sql` through the sqlite3 CLI with `file:<path>?mode=ro`, or Python's `sqlite3.connect("file:<path>?mode=ro", uri=True)`, whichever this machine has.
- [x] **Step 2:** `inventory.sql` lists every project, its Files (title, linked kind, group count) and each File's card count by kind, plus each group's card count. Write the result as a table into the inventory doc with an empty "Owner: whole / split" column.
- [x] **Step 3: STOP.** Ask the owner to mark each File. Do not start B1 until the inventory doc has every File marked and the owner says go. Then extend the seeder's Slice B sample so one seeded broad project mirrors a real "split" File's shape (counts and kinds, never real titles).
- [x] **Step 4:** Commit: `docs: project workspaces File inventory`.

### Task B1: Migration 0022, areas and project status

**Files:**
- Create: `0022_areas_and_project_status.sql`, `src/BeBoosted.Domain/Projects/Area.cs`, `src/BeBoosted.Domain/Projects/ProjectStatus.cs`
- Modify: `Project.cs`, `Repositories.cs` (`IAreaRepository`), `SqliteProjectRepositories.cs`, `ServiceCollectionExtensions.cs`, `TestDoubles.cs`, `IProjectMutations.cs` and both implementations if the area repository must join a mutation
- Test: `Persistence/Migration0022Tests.cs`, extend `Domain/ProjectTests.cs`, `Persistence/AreaRepositoryRoundTripTests.cs`

```sql
-- 0022: areas group projects; projects gain a status and an optional target date.
-- Additive: existing projects read as Active with no area and no date.
CREATE TABLE areas (
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL,
    sort_order INTEGER NOT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
ALTER TABLE projects ADD COLUMN area_id TEXT NULL REFERENCES areas (id) ON DELETE SET NULL;
ALTER TABLE projects ADD COLUMN status INTEGER NOT NULL DEFAULT 0;
ALTER TABLE projects ADD COLUMN target_date TEXT NULL;
```

- [x] **Step 1: Failing tests:** migration keeps every project as Active with NULL area and date; deleting an area sets its projects' `area_id` NULL and deletes nothing else; `Project.SetStatus`, `MoveToArea`, `SetTargetDate` round-trip.
- [x] **Step 2: Implement.** Commit: `feat: migration 0022 areas and project status`.

### Task B2: Area and status in the services

**Files:** `ProjectService.cs`, the code that builds `liveProjects` for `ProjectSortService` (find its caller), the task editor's project option list (`ProjectOptionViewModel` source)
**Test:** `ProjectServiceAreaTests.cs`, extend the project-sort caller's tests, extend the task editor tests

- [x] **Step 1: Failing tests:** area create, rename, reorder, delete (projects fall to no area); Paused and Done projects are left out of `liveProjects` for new sorts while existing period ranks stay; the task editor lists Active, then Paused, and a Done project only for a task already in it.
- [x] **Step 2: Implement.** Commit: `feat: areas and status in sorting and pickers`.

### Task B3: Projects index by area, and the header controls

**Files:** `ProjectsView.axaml`, `ProjectsViewModel.cs`, `ProjectWorkspaceView.axaml`, `ProjectDetailViewModel.cs`
**Test:** `ProjectsIndexUiTests.cs`, extend `ProjectWorkspaceUiTests.cs`

Index per the B1 frame and spec: area groups with mono headers and counts, `No area` last, Paused dimmed with `PAUSED`, Done gathered in the collapsed `Done · {n}` row; `New project` gains an Area field; area header context menu. Project header gains the area chip, the quiet `Active ▾` status button, and the mono target date.

- [x] **Step 1: Failing tests** for grouping, ordering, the Done row's count and expansion, and status changes from the header (one reload each).
- [x] **Step 2: Implement.** Commit: `feat: projects index by area and project status`.

### Task B4: `MoveFile`

**Files:** `ProjectFile.cs` (`MoveTo`), `ProjectService.cs`, `TestDoubles.cs` (`FakeResourceStorage` gains the failure hooks the tests need)
**Test:** `tests/BeBoosted.Tests/Projects/ProjectServiceMoveFileTests.cs`

Follow the spec's numbered sequence exactly: refuse unsafe shapes; `ReserveFolderSegment` under the target; one `IProjectMutations.Execute` unit updates the File row; `AfterCommit(() => reconciler?.ReconcileProject(target))`; count documents not yet under the new folder and return it for the notice.

- [x] **Step 1: Failing tests, one per interruption-table row:** refused shapes (unclaimed File, source or target; same project; Done target) write nothing; a crash after the row commit (reconcile throws) converges on the next `ResourceLayoutStartup.Run`; a byte move with no row update is adopted by `FindUnrecordedPlacement`, never into a slot another resource records; a locked document stays at its old path, stays openable, and is counted; a deferred startup sweep leaves documents in place; a linked File moves with zero storage calls. Plus: "Photos" into a project that has "Photos" lands as "Photos (2)"; grouped, loose and an empty group all end correct; a provenance reference still resolves.
- [x] **Step 2: Implement.** Commit: `feat: move a File between projects`.

### Task B5: `MoveResources`

**Files:** `Resource.cs` (`MoveToFile`, private setter on `FileId`), `ProjectService.cs`
**Test:** `tests/BeBoosted.Tests/Projects/ProjectServiceMoveResourcesTests.cs`

Validate every id first; refuse the whole batch on a linked source card, a linked target File, a group outside the target File, or an unclaimed target; then one `IProjectMutations.Execute` unit updates every row; then reconcile the target project after commit.

- [x] **Step 1: Failing tests:** a mixed batch with one linked card writes nothing and names that card; notes and links move with zero storage calls; documents follow the File-move interruption cases per card; pins survive; moving into a group of the target File files them there.
- [x] **Step 2: Implement.** Commit: `feat: move cards between Files and projects`.

### Task B6: Move UI

**Files:** `BoardViewModel.cs`, `BoardCardViewModel.cs`, `BoardView.axaml`
**Test:** extend `BoardViewModelTests.cs`, `BoardUiTests.cs`

File chip menu gains `Move File to…` with the B2 picker and confirmation (and the attachments line from Slice D on). Cards gain selection (Ctrl+click toggles, Shift+click extends, Escape clears); with a selection, the selection bar replaces the toolbar's right side; `Move to…` cascades per the B3 frame (this project's Files, `Another project…` → project → its Files and `New File…`). Notices per the Copy table, including the documents-waiting count.

- [x] **Step 1: Failing tests** for selection rules, the cascade's contents (Done projects absent, Paused tagged), the confirmation copy, and the waiting-count notice.
- [x] **Step 2: Implement.** Commit: `feat: move Files and cards from the Board`.

### Slice B gate

- [x] As Slice A; migration 22 logged; captures of B1, B2, B3 states into `docs/implementation/screenshots/PW-B/`. Record under "Slice B".

---

# Slice C: sections, Tracker items, and the task link

## Design, in brief

Spec sections: "Sections", "Tasks and the Desk", "Item status and tasks". Tracker and Sequence items share one table (`section_items`); a Sequence step stores its check as status Done (2) or Planned (0). Item status changes only through the owner's own action; the completion offer is an action the owner takes, not an automatic change.

### Task C1: Migration 0023 and the section model

**Files:** `0023_sections.sql`; `src/BeBoosted.Domain/Projects/Sections/{ProjectSection,SectionKind,SectionItem,ItemStatus}.cs`; `TaskItem.cs`; repositories, DI, doubles; `SqliteTaskRepository.cs`
**Test:** `Persistence/Migration0023Tests.cs`, `Domain/SectionItemTests.cs`, extend `Domain/TaskItemTests.cs`, `Persistence/SectionsRoundTripTests.cs`

```sql
-- 0023: sections inside a project and the items in them; tasks may point at one item.
CREATE TABLE project_sections (
    id TEXT PRIMARY KEY NOT NULL,
    project_id TEXT NOT NULL REFERENCES projects (id) ON DELETE CASCADE,
    kind INTEGER NOT NULL,
    title TEXT NOT NULL,
    number_label TEXT NULL,
    sort_order INTEGER NOT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
CREATE INDEX idx_project_sections_project ON project_sections (project_id);
CREATE TABLE section_items (
    id TEXT PRIMARY KEY NOT NULL,
    section_id TEXT NOT NULL REFERENCES project_sections (id) ON DELETE CASCADE,
    title TEXT NOT NULL,
    status INTEGER NOT NULL DEFAULT 0,
    number REAL NULL,
    spec TEXT NULL,
    sort_order INTEGER NOT NULL,
    done_at TEXT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
CREATE INDEX idx_section_items_section ON section_items (section_id);
ALTER TABLE tasks ADD COLUMN section_item_id TEXT NULL REFERENCES section_items (id) ON DELETE SET NULL;
```

- [x] **Step 1: Failing tests:** cascades (project → sections → items; item delete nulls the task link); `TaskItem.AssignToProject` to a different project clears `SectionItemId`, to the same project keeps it; `LinkItem` refuses an item outside the task's project (service-level test in C2).
- [x] **Step 2: Implement.** Commit: `feat: migration 0023 sections and items`.

### Task C2: Section and item services, evidence

**Files:** `src/BeBoosted.Application/Projects/SectionService.cs` (new, or `ProjectService` if it stays small), `ItemEvidence.cs`
**Test:** `SectionServiceTests.cs`

CRUD and reorder for sections and items; `LinkTaskToItem` / `UnlinkTask` (same-project rule); `GetEvidence(itemId)` from `session_outcomes` (Done outcomes of linked tasks: count, summed `planned_minutes`, latest `occurrence_date`) and per linked task (sessions done of planned); `LastWorked` per item for the Tracker column.

- [x] **Step 1: Failing tests** including: evidence ignores Needs-more-time and Didn't-happen rows; deleting a section unlinks tasks and never touches resources.
- [x] **Step 2: Implement.** Commit: `feat: sections, items and item evidence`.

### Task C3: Rail sections and the Tracker view

**Files:** `ProjectWorkspaceView.axaml`, `ProjectDetailViewModel.cs`, new `TrackerSectionViewModel.cs`, `TrackerSectionView.axaml`, `AddSectionFlyout` (in the workspace view)
**Test:** `TrackerSectionViewModelTests.cs`, `TrackerUiTests.cs`

Per the approved C1 frame (no rings): header with mono `TRACKER`, filter chips, `Show dropped`; columns status glyph, name, number (headed by the section's label), `LAST WORKED` (`NOT YET` when none), `CARDS` (0 until Slice D); inline `Add item`; drag to reorder. The `+ Section` flyout offers Tracker only in this slice; the other kinds appear in Slice D.

- [x] **Step 1: Failing tests** for filters, dropped toggle, add, reorder, and status change by clicking the glyph (one reload).
- [x] **Step 2: Implement.** Commit: `feat: Tracker sections`.

### Task C4: The item panel

**Files:** `ItemPanelViewModel.cs`, `ItemPanelView.axaml`, workspace view
**Test:** `ItemPanelViewModelTests.cs`, `ItemPanelUiTests.cs`

Per the C2 frame with C1's glyphs: title, segmented status, number with label, spec text, evidence line (Copy table), `LINKED TASKS` with per-task session counts, `ATTACHED` (empty until D). Covers the right column while open; × or Escape closes.

- [x] **Step 1: Failing tests** for each field's save (one reload each) and the evidence copy with and without sessions.
- [x] **Step 2: Implement.** Commit: `feat: the item panel`.

### Task C5: The Item field in the whole-task editor

**Files:** `WholeTaskEditorViewModel.cs`, `WholeTaskEditorView.axaml`, `PickerFields.cs` if the picker lives there
**Test:** extend the editor's view-model and UI tests

Per C3: `Item` under `Project`, disabled without a project; `None`, groups by section, Done and Dropped last and dimmed. Changing the project clears the field.

- [x] **Step 1: Failing tests.** **Step 2: Implement.** Commit: `feat: link a task to an item`.

### Task C6: The completion offer

**Files:** `CalendarViewModel.cs` (toast gains an optional action: label + command; Undo hidden for it), `DailyListViewModel.cs`, the Week completion path, `ProjectDetailViewModel.cs` (inline offer under the completed row), `SectionService.cs` (`OfferFor(taskId)` returns the item to offer or null)
**Test:** `CompletionOfferTests.cs` (service), extend `DailyListViewModelTests` and `ProjectWorkspaceViewModelTests`, a UI test for the toast beside `CompletionParityTests`

Rules from the spec: offer only when the completed task links to an item, no other open task links to it, and the item is not Done or Dropped (step not checked). Calendar toast text `Completed "{task}".`, action `Mark "{item}" done` / `Check off "{step}"`, no Undo, 10-second window. Project page: inline text button under the row. Taking it sets the status through the same path as the panel; ignoring it changes nothing.

- [x] **Step 1: Failing tests:** no offer with another open linked task; no offer for a Done item; no toast at all when no offer applies (completion stays silent as today); taking the offer changes status once; ignoring and timing out changes nothing.
- [x] **Step 2: Implement.** Commit: `feat: offer to mark an item done after its last task`.

### Slice C gate

- [x] As before; migration 23; seeder adds Overgrome's Areas and Mobs and linked tasks with Done outcomes; captures of C1–C4 states into `docs/implementation/screenshots/PW-C/`. Record under "Slice C".

---

# Slice D: Sequence, Log, Writing, attachments

## Design, in brief

Spec sections: "Sections" (Sequence, Log, Writing, item panel's `ATTACHED`), "Tasks and the Desk". Attachments tie cards to items within one project; Slice B's moves detach them across projects.

### Task D1: Migration 0024

```sql
-- 0024: log entries, the Writing section's note, log labels, and cards attached to items.
CREATE TABLE log_entries (
    id TEXT PRIMARY KEY NOT NULL,
    section_id TEXT NOT NULL REFERENCES project_sections (id) ON DELETE CASCADE,
    logged_on TEXT NOT NULL,
    title TEXT NOT NULL,
    result REAL NULL,
    note TEXT NULL,
    created_at TEXT NOT NULL,
    modified_at TEXT NOT NULL
) STRICT;
CREATE INDEX idx_log_entries_section ON log_entries (section_id, logged_on);
ALTER TABLE project_sections ADD COLUMN note_resource_id TEXT NULL REFERENCES resources (id) ON DELETE SET NULL;
ALTER TABLE project_sections ADD COLUMN result_unit TEXT NULL;
ALTER TABLE project_sections ADD COLUMN higher_is_better INTEGER NOT NULL DEFAULT 1;
CREATE TABLE item_attachments (
    item_id TEXT NOT NULL REFERENCES section_items (id) ON DELETE CASCADE,
    resource_id TEXT NOT NULL REFERENCES resources (id) ON DELETE CASCADE,
    sort_order INTEGER NOT NULL,
    PRIMARY KEY (item_id, resource_id)
) STRICT;
```

- [ ] Failing migration and repository tests; implement; commit `feat: migration 0024 logs, writing and attachments`.

### Task D2: Sequence sections

Per D1: numbered mono steps, the app's checkbox, expandable spec text, linked-task line, attached cards as chips at the row's end; `Add step`; drag to reorder. Steps link to tasks exactly like Tracker items (C5's picker already lists them).

- [ ] Failing tests; implement; commit `feat: Sequence sections`.

### Task D3: Log sections

Per D2: `LATEST {x} {unit} · BEST {y} {unit}` (best by `higher_is_better`), add-entry row prefilled with today, entries newest first. Section settings flyout edits label, unit and direction.

- [ ] Failing tests (best in both directions, entries without a result excluded from the summary); implement; commit `feat: Log sections`.

### Task D4: Writing sections

Creating one creates a Note in the project's first ordinary File, or in a new File named "Notes". Selecting it opens the existing note reader for that Note, margin questions included. Deleting the section keeps the Note.

- [ ] Failing tests; implement; commit `feat: Writing sections`.

### Task D5: Attachments, the Desk, and cross-project detach

`Attach card` in the item panel (picks from the project's Board); chips on Sequence rows; the Tracker `CARDS` column counts. The Desk's `MATERIALS` (`DeskViewModel.RefreshMaterials`) lists the linked item's attached cards first. `MoveFile` and `MoveResources` delete attachments that would cross projects inside their mutation unit, and the B2 confirmation gains its attachments line.

- [ ] Failing tests (including both moves' detach counts); implement; commit `feat: attach cards to items`.

### Slice D gate

- [ ] As before; migration 24; seeder completes the sample set (Build procedure, Load tests, Story); captures of D1–D3 states into `docs/implementation/screenshots/PW-D/`. Record under "Slice D".

---

# Program close

- [ ] Update `docs/implementation/BEBOOSTED_IMPLEMENTATION_REPORT.md` with what shipped.
- [ ] Draft the Amended block for `2026-08-11-beboosted-remaster-design.md` (projects become workspaces; Files stay the storage unit; the progress-metric exclusion stands). **STOP** for the owner's approval of its wording before committing it.
- [ ] Full gate on the program branch. Report the counts.
