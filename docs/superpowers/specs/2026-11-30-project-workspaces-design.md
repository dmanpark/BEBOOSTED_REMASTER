# Project Workspaces: narrow projects, the Board, and sections

Date: 2026-11-30

Status: Draft for owner review. Gates the program plan (not yet written). Branch `feature/project-workspaces`, cut from `main` at `7c375bc`.

Mockup prompts: `docs/design/2026-11-30-project-workspaces-mockup-prompts.md`. Approved frames go to `docs/design/mockups/project-workspaces/`.

## Problem

A Project today is a name and an accent color. Its summary in `Domain/Projects/Project.cs` calls it "a broad area of work (DECA, College Admissions, AP Economics). Deliberately simple." Everything else hangs three levels below it: Project → File → Group → Resource.

**Finding material is a walk.** A spec sheet for the physics bridge sits in a File inside "School", maybe inside a group, and ends in Frame 06's flat list. Resources already carry a user-chosen `Title`, and `IResourceRepository.SearchInProject` already searches titles and `index_text` case-insensitively. Only the AI's retrieval (`LocalHeuristicAiProvider`) calls it. There is no search box.

**Broad projects can't hold project-shaped work.** The bridge has materials, a build procedure and load tests. Overgrome has areas, mobs and a story. The stock bot has indicators and backtests. Today all of that is a task title or a note inside a File, and nothing ties a calendar session to "Spore Crawler" or "Glue the gussets".

## Goals

- A project page that opens on a grid **Board** of every resource in the project, searchable, with pinned cards first.
- **Narrow projects** (one bridge, one game) grouped under **areas**, with a status so finished projects leave the working list.
- **Sections** inside a project, from a fixed set of four kinds that the owner names per project: Tracker, Sequence, Log, Writing.
- Tasks unchanged except for one optional link to a section **item**, so finished sessions accumulate against the item.

## Non-goals

- No user-defined fields, databases, views or formulas. Four section kinds with fixed shapes.
- No section templates in this program. Revisit after the owner has set up a few projects by hand.
- No change to scheduling, Priority Sort, the project-level sort's mechanics, or the calendar.
- No progress display of any kind: no percentages, no numeric progress, no rings.
- No automatic status changes. Completing a task or finishing a session never changes an item's status or a step's check; the owner sets those (see "Item status and tasks").
- No cross-project search box. Board search is scoped to one project.
- No text extraction from PDFs. Documents stay searchable by title and filename, as `SimpleLocalIndexer` indexes them today.
- No free-position corkboard. The Board is a grid.

## Exclusion check

The approved design (`2026-08-11-beboosted-remaster-design.md`) excludes "Project progress percentages or project-health scores", says progress metrics must not "reappear indirectly", and calls Projects "deliberately simple contexts".

- **This program reverses "deliberately simple".** Projects become workspaces. On approval, the Aug 11 spec gets a dated Amended block that says so. Two rules from it stay: the calendar remains the primary surface (Projects is its own section and never shares the window with the calendar), and Files remain the storage and sync unit.
- **No rings.** Section rings were mocked both ways (C1). The owner chose the frame without them on 2026-11-30: item statuses already show what is done, and a ring adds a progress measure without helping decide what to work on. So the exclusion on progress metrics stands unamended; the Amended block covers only the workspace change above.
- **Item evidence** ("4 sessions · 5 h 30 · last Tue, Nov 24") reports what happened on the calendar, read from `session_outcomes`. It is the same kind of fact the session ledger (H3) and the allocation bar (E4) already show, not a score.

## Owner decisions

| Date | Question | Decision |
|---|---|---|
| 2026-11-30 | Board layout | Grid. Cards snap to columns. |
| 2026-11-30 | Existing broad projects | Not migrated in this branch. Development runs use a disposable profile seeded with sample narrow projects (see Test data). |
| 2026-11-30 | Progress display | None. C1 without rings chosen; no rings on sections or index cards. |
| 2026-11-30 | Tracker fields | One prominent number per item with a per-section label. Secondary values (a mob's damage) go in the spec text. |
| 2026-11-30 | Renaming linked cards | Approved: `custom_title`, because sync rewrites a linked resource's `Title`. |
| 2026-11-30 | Sequence steps and tasks | Linkable, like Tracker items. "Glue the gussets" is the case. |
| 2026-11-30 | Log summary | `Latest` and `Best` only; no trend line in this program. |
| 2026-11-30 | File move | Settled as the recovery design under "Moving a File between projects" before Slice B is planned. |
| 2026-11-30 | Card moves | Whole-File moves may not split a broad File cleanly, so single cards (and a multi-selection) can move to another File or project too. |
| 2026-11-30 | Board Add | Keep the explicit "Add to which File?" chooser, last-used File preselected. |
| 2026-11-30 | Item status | Stays manual and separate from task and session outcomes. Links stay optional; the app may offer a one-click update but never makes one. |
| 2026-11-30 | Before Slice B | Inventory the real Files first, to see which ones mix material for several new projects. |
| 2026-11-30 | Project accent | A 3px vertical bar beside the project title, not a rule under the header. |
| 2026-11-30 | Mockup A1 | Approved as the layout reference, with the corrections in the mockups README. |

The 2026-11-30 rows after "Existing broad projects" come from a design review the owner forwarded that day.

## Test data and the real profile

"Overwritten in the new branch" is implemented as a seeded disposable profile, never as a destructive migration. Every migration in this program is additive, because the same migrations run against the real profile the day this branch merges into `main`. On that day, existing projects become Active projects with no area and no sections, and their Files appear on their Boards. The owner reorganizes them by hand with Move File (Slice B).

- `bb seed <folder>` sets `BEBOOSTED_DATA_DIR` to `<folder>` and starts the Debug build with `--seed-workspaces`. The marker file `.beboosted-seed` is written at the profile root as soon as the folder is prepared (created or emptied), before seeding, so a seed that crashes part-way can be rerun. The flag then runs migrations, inserts the sample set, and leaves the app open. Release builds ignore the flag.
- **What it will clear.** `bb seed` only ever clears a folder it made itself. It proceeds when `<folder>` doesn't exist (it creates it), when it exists and is empty, or when it contains `.beboosted-seed` at its root (it then deletes the folder's contents and seeds again). Anything else is refused with the folder's path and the reason, and nothing is touched. On top of that, it refuses outright when `<folder>` resolves to the default profile path from `DefaultAppDataPaths`, to the repository, or to a drive root or the user's home folder, marker or not.
- The seeder grows with the slices: each slice adds the sample data its screens need, so gate screenshots show populated states.
- Sample set:
  - Area **School**. "Physics Bridge" (Active, target Dec 12): Files "Reference" and "Photos"; cards for a truss diagram image, "Spec sheet v2.pdf", "Grading rubric.pdf", a note "Glue cure times", a link "Balsa supplier"; Tracker "Materials" (label "Qty"); Sequence "Build procedure" (8 steps, 3 done); Log "Load tests" (result "Failure load", unit "kg", 4 entries). "Econ Unit 4 Review" (Done).
  - Area **Personal**. "Overgrome" (Active): Trackers "Areas" and "Mobs" (label "HP"); Writing "Story"; concept-art image cards. "Stock Bot" (Paused): Tracker "Indicators"; Log "Backtests" (result "Sharpe", no unit).
  - Tasks: six or so, three linked to items, with Done outcomes in `session_outcomes` across the last two weeks so item evidence has data.

## Design

### Projects index (Slice B)

- Projects group by area, in area order. Projects with no area sit last under "No area". Each group header is mono uppercase with a count: `SCHOOL  3`.
- Within a group: Active first, then Paused, drawn at reduced opacity with a mono `PAUSED` tag. Done projects leave their groups and gather in one collapsed row at the bottom, `Done · 4`. Expanding it shows them dimmed, still grouped by area.
- A card keeps today's content (accent edge, name, `3 open tasks · 2 Files`) and adds the target date in mono when set.
- New project gains an Area field (existing areas, or "New area…"). An area header's context menu offers Rename, Move up, Move down, Delete. Deleting an area moves its projects to "No area" and deletes nothing else.

### Project page (Slices A to D)

Frame 05's two columns become a header and three columns.

- **Header, 52px:** a 3px vertical bar in the project's accent color beside the title, the name, area chip, status button (`Active ▾` → Active, Paused, Done; a quiet button, not a lime fill), target date, the existing "Ask BeBoosted about this project", and an overflow with Rename and Delete.
- **Left rail, 220px:** `Board` first, then the sections in order, each with its kind glyph. `+ Section` at the foot. Drag to reorder sections.
- **Center:** the selected entry. Opening a project always lands on the Board.
- **Right column, 280px:** `THIS PROJECT` with open tasks and upcoming sessions, the content Frame 05 shows today, condensed. An item panel (below) covers this column while open.

In Slice A, before sections exist, the rail holds only `Board`.

### The Board (Slice A)

- **Toolbar:** search field on the left; File chips (`All`, then one per File with the project accent dot; linked Files keep their `DRIVE` or `FOLDER` badge); `Add` on the right.
- **Pinned row:** pinned cards in pin order under a mono `PINNED` label. Hidden when nothing is pinned and while a search is active.
- **Grid:** every other card, most recently added first. Cards are 176px tall with a 192px minimum width, 16px gutters and 24px padding on each side of the center column. The column count is as many as fit; the cards then stretch to fill the row. The center column is the window minus the 52px icon rail, the 220px section rail and the 280px right column: 888px at 1440 gives 4 columns of about 198px, and 728px at 1280 gives 3 columns of about 216px.
- **Card:** the folio treatment that Files carry today (the app's one physical-depth element). Mono kind label top left: `PDF`, `DOCX` and so on for documents (the original file's extension), `LINK`, `NOTE`, `IMAGE`. Body: thumbnail for images, the first two lines for notes, the domain for links, the original filename in mono for documents. Title in Newsreader, at most two lines. Footer: File name in pencil gray, added date in mono. A pin glyph top right when pinned, and on hover.
- **Open:** clicking a card opens the existing reading surface (Frame 06) at that resource. Back returns to the Board with scroll position, chip and search kept.
- **Context menu:** Rename, Pin or Unpin, Move to…, Open source (linked cards), Remove (existing rules: linked cards can't be removed here). In Slice A, Move to… offers what exists today, the groups of the card's own File (`MoveResourceToGroup`); Slice B widens it (see "Moving cards").
- **Search:** filters as you type, 200 ms after the last key, using `SearchInProject` extended to match `custom_title`. Respects the selected File chip.
- **Rename:** an ordinary resource renames its `Title`, as it does today. A linked resource writes `custom_title`, which sync never touches; the card shows `custom_title` when set, else `Title`. Clearing the field restores the synced name.
- **Add:** with an ordinary File's chip selected, adds go to that File. With `All` selected, the Add flyout first asks which File, preselecting the last one used, with "New File…" at the end. Linked Files appear in that list disabled, because their contents come from Drive or the folder; with a linked File's chip selected, Add is disabled.
- **Files stay reachable:** a chip's context menu has Open File, which opens Frame 06 for linking, groups, rename and delete. The File shelf on the project page is replaced by the chips.

### Moving a File between projects (Slice B)

`ProjectFile.ProjectId` is get-only today, and a File's stored documents sit in a folder segment under its project's segment (`2026-08-19-named-resource-folders-design.md`). Moving a File therefore moves bytes, one document at a time, and a filesystem move can't commit together with a database write.

The move does not invent a new mechanism. It is `RenameFile` with a different parent, and it leans on the same two invariants `ResourceLayoutReconciler` already keeps:

- **A File row names where its documents should be.** The File's `project_id` and `folder_segment` change together in one row update. From that moment the File belongs to the target, even while bytes are still in the old folder.
- **A resource row names where its bytes are.** Each document is moved first and its `stored_path` updated only after the move succeeds, so a resource never points at a file that isn't there and stays openable at every step.

Sequence in `ProjectService.MoveFile(fileId, targetProjectId)`:

1. **Refuse unsafe shapes before writing anything.** The File, its project and the target must all hold claimed folder segments. `ResourceLayout.FolderFor` returns segments verbatim, so an unclaimed parent would resolve to the resources root and the reconciler would flatten documents into it; this is the hazard `RenameFile` and `RequireClaimedGroupParent` already guard. Also refused: moving into the File's own project, and moving into a Done project.
2. **Reserve the File's folder under the target** with `ReserveFolderSegment(target.FolderSegment, preferred, claimed)`, where `claimed` is the target's existing File segments. A name collision is settled here: "Photos" next to an existing "Photos" becomes "Photos (2)", the same rule as today.
3. **One atomic mutation through `IProjectMutations.Execute`:** `ProjectFile.MoveTo(target, reservedSegment, now)` sets both fields and the File row is updated; from Slice D on, the same unit deletes `item_attachments` rows that tie this File's resources to items in the source project. This is the move's commit point. Group rows don't change, because a group's segment is relative to its File's folder. Tasks are untouched; a task's project is its own.
4. **Reconcile the target**, best-effort, through the existing swallow-after-commit helper: `reconciler.ReconcileProject(target)`. The reconciler moves each document into `ResourceLayout.FolderFor(target, file, group)`, honoring group folder claims and collisions exactly as after a rename.
5. **Report what didn't move.** Afterwards, count the File's resources whose `stored_path` is not under the new folder. Zero: a plain success notice. More than zero: the move still succeeded, and the notice says how many documents are waiting.

Interruptions and failures, case by case:

| What happens | State left behind | How it converges |
|---|---|---|
| Refused at step 1 | nothing written | the user sees why |
| Crash before step 3 commits | an empty reserved folder under the target that no row claims | harmless; left in place |
| Crash after step 3, before or during step 4 | File in the target; some documents still in the old folder, each recorded where it actually is | the next launch's `ResourceLayoutStartup` sweep moves the rest |
| Crash between one document's byte move and its row update | bytes at the new path, row at the old path | `FindUnrecordedPlacement` adopts the file at the desired slot on the next reconcile, never one another resource has recorded |
| A document is open in another app (locked) | that document stays in the old folder, still openable | retried on every later reconcile and launch; the notice names the count |
| The startup sweep is deferred (`FolderIdentityBackfill` skipped a row anywhere) | documents stay in the old folder, openable | they move once the backfill completes; `ReconcileProject` on any later rename in the target also catches them |
| Linked File (Drive or folder) | the row moves; no bytes exist to move (the reconciler skips linked Files) | done at step 3 |
| Empty group | the group's directory doesn't exist under the new folder until a member arrives | the same accepted state as after a File rename today |

The emptied folder under the source project is left as `RenameFile` leaves its old folder. Resource ids never change, so AI provenance and citations still resolve; the source project's chat stops retrieving from the File, and the target's starts.

Entry points: a File chip's context menu (`Move File to…`) and Frame 06's header. The target picker lists projects grouped by area, with Paused projects tagged and Done projects not offered.

### Moving cards between Files and projects (Slice B)

A broad File like "Physics notes" may hold material for three future projects, so moving whole Files isn't enough. Cards move individually, and in batches.

- **Selecting:** Ctrl+click toggles a card, Shift+click extends a range. With a selection, a bar replaces the toolbar's right side: `{n} selected · Move to… · Clear`. Escape clears.
- **Move to…** lists, in order: the groups of the card's File (today's targets, single card only), the other Files in this project, then `Another project…`, which opens the project picker (grouped by area, Done projects not offered) and then that project's Files, with `New File…` at the end.
- **Mechanism:** `MoveResourceToGroup` with a wider target. `ProjectService.MoveResources(ids, targetFileId, targetGroupId?)` validates every card first, then updates every row in one `IProjectMutations.Execute` unit, then reconciles the target project after commit. Each row's `file_id` (and `group_id`) is its commit point; its `stored_path` still names where its bytes are until the reconciler moves them. Every interruption case in the File-move table applies unchanged, one card at a time.
- **Refused, whole batch, before writing:** cards from a linked File (their source owns them), a linked target File (`RequireUnlinked`), a group that isn't in the target File (the existing rule), and an unclaimed target project or File. The notice names the first refused card.
- **Cheap cases:** notes and links have no bytes, so their move is the row update alone.
- **Side effects:** a card attached to items in the source project is detached when it leaves the project (Slice D onward), in the same unit. Pins move with the card. Resource ids don't change, so AI provenance still resolves.

### Status and the rest of the app (Slice B)

- Paused and Done projects are left out of new weekly project sorts. Existing ranks for the current period stay as they are. The allocation bar is unchanged, since it reports scheduled minutes.
- The task editor's project picker lists Active projects, then Paused. Done projects appear only when the task already belongs to one.
- Marking a project Done changes nothing about its tasks or sessions.

### Sections (Slices C and D)

| Kind | Holds | Item fields |
|---|---|---|
| Tracker | named items | title; status (Planned, In progress, Done, Dropped); one number whose label is set per section ("Qty", "HP"); spec text |
| Sequence | ordered steps | title; done flag; spec text |
| Log | dated entries | date; title; result number, with label, unit and "higher is better" set per section; note |
| Writing | one Note resource | the note itself |

- **Tracker view:** a list with columns for status glyph, title, number (mono, right-aligned, headed by the section's label), last worked (mono, from linked sessions) and attached-card count. Status filter chips: All, Planned, In progress, Done. Dropped items hide behind a `Show dropped` toggle. An inline `Add item` row at the bottom. Drag to reorder.
- **Sequence view:** numbered steps (`01`, `02` in mono), the Daily list's round checkbox, title, spec text that expands under the step, attached cards as small chips at the row's end (kind label and title, as in D1). Drag to reorder.
- **Log view:** a mono summary line under the header, `Latest 28 kg · Best 31 kg` (best follows the section's direction). Entries newest first: date in mono, title, result in mono right-aligned, note on a second line. An `Add entry` row prefilled with today's date.
- **Writing view:** opens the section's Note in the existing note reading surface, margin questions (F1) included. Creating a Writing section creates a Note in the project's first ordinary File, or in a new File called "Notes" when there is none. Because Notes are indexed in full, the project's chat can cite the writing.
- **Item panel:** clicking a Tracker item or Sequence step opens a 360px panel over the right column. It holds the editable title, status (segmented) or done flag, the number field with its label, spec text, an evidence line, `LINKED TASKS` (each with its own sessions done and planned) and `ATTACHED` cards with `Attach card` (picks from the Board). Evidence counts Done outcomes in `session_outcomes` for tasks linked to the item: `4 sessions · 5 h 30 · last Tue, Nov 24`. With none: `No finished sessions yet.`
- **Managing sections:** `+ Section` opens a flyout with the four kinds (one line each), a name, and for Tracker and Log the label (plus unit and direction for Log). The rail's context menu offers Rename, Edit labels, Delete. Delete is a two-step confirmation; it deletes the section's items and entries, unlinks any linked tasks, and never deletes Board cards or the Writing section's Note.

### Tasks and the Desk (Slices C and D)

- The whole-task editor gains an `Item` field under Project, enabled once a project is set. The picker lists Tracker items and Sequence steps grouped by section, Done and Dropped last. Optional.
- Changing a task's project clears its item. Deleting an item clears it on linked tasks.

### Item status and tasks (Slice C)

The likeliest source of Notion-style upkeep is keeping an item's status in step with its tasks by hand. The rule is that the two stay separate and the link stays optional, with one offer to save a click:

- An item's status, and a step's check, change only when the owner changes them.
- When the owner completes a task that links to an item, and no other open task links to that item, BeBoosted offers one action: `Mark "{item}" done` (Tracker) or `Check off "{step}"` (Sequence). Completing a task shows no notice today, so this is the only case that shows one:
  - Completed from a Calendar surface (Today list, Week): the Calendar's existing toast shows `Completed "{task}".` with the offer as its action button and no Undo (unticking the task already reverses it). It times out after the toast's usual 10 seconds.
  - Completed from the project page's right column: the offer appears as a text button under the completed row until the page is left or another row changes.
  - Ignoring it changes nothing.
- No offer appears for an item already Done or Dropped, a step already checked, or a task with no item.
- The item panel shows both sides plainly: the status the owner set, and the evidence line from sessions. They are allowed to disagree.
- Task rows on Daily, Inbox and Week are unchanged in this program.
- The Desk's `MATERIALS` column lists the linked item's attached cards first (Slice D), then the project's Files as today.
- AI capture keeps suggesting a project only; it does not suggest items in this program.

## Components

### Migrations (next free is 0021)

- **0021_board_cards.sql (A):** `resources.pinned_at TEXT NULL`, `resources.custom_title TEXT NULL`.
- **0022_areas_and_project_status.sql (B):** `areas (id, name, sort_order, created_at, modified_at)`; `projects.area_id TEXT NULL REFERENCES areas (id) ON DELETE SET NULL`; `projects.status INTEGER NOT NULL DEFAULT 0` (0 Active, 1 Paused, 2 Done); `projects.target_date TEXT NULL`.
- **0023_sections.sql (C):** `project_sections (id, project_id → projects ON DELETE CASCADE, kind, title, number_label, sort_order, created_at, modified_at)`; `section_items (id, section_id → project_sections ON DELETE CASCADE, title, status, number REAL, spec TEXT, sort_order, done_at, created_at, modified_at)`; `tasks.section_item_id TEXT NULL REFERENCES section_items (id) ON DELETE SET NULL`.
- **0024_logs_writing_attachments.sql (D):** `log_entries (id, section_id → project_sections ON DELETE CASCADE, logged_on, title, result REAL, note TEXT, created_at, modified_at)`; `project_sections.note_resource_id TEXT NULL REFERENCES resources (id) ON DELETE SET NULL`; `project_sections.result_unit TEXT NULL`; `project_sections.higher_is_better INTEGER NOT NULL DEFAULT 1`; `item_attachments (item_id → section_items ON DELETE CASCADE, resource_id → resources ON DELETE CASCADE, sort_order, PRIMARY KEY (item_id, resource_id))`.

All four are additive. No backfill beyond defaults.

### Domain

- `Resource`: `PinnedAt`, `CustomTitle`, `Pin`, `Unpin`, `SetCustomTitle`, `DisplayTitle`. `UpdateFromDrive` and `UpdateFromFolder` never touch the two new fields.
- `Area` (new). `Project`: `AreaId`, `Status`, `TargetDate`, `MoveToArea`, `SetStatus`, `SetTargetDate`.
- `ProjectFile.MoveTo`. `Resource.MoveToFile(fileId, groupId, now)`; `Resource.FileId` gains a private setter.
- `ProjectSection`, `SectionKind`, `SectionItem`, `ItemStatus`, `LogEntry` (new, under `Domain/Projects/Sections/`).
- `TaskItem.SectionItemId`, `LinkItem`, `UnlinkItem`; `AssignToProject` clears the item when the project changes.

### Application

- `ProjectService`: board query (cards for a project, optional File, optional search), pin and rename, `MoveFile`, `MoveResources`, area and status operations, section and item CRUD, item evidence, and the completion offer's eligibility check.
- `IResourceRepository.SearchInProject`: also matches `custom_title`.

### Desktop

- `ProjectsView.axaml` is 1,123 lines. New surfaces go in their own views: `ProjectWorkspaceView` (header, rail, right column) replacing the Frame 05 region, `BoardView`, `TrackerSectionView`, `SequenceSectionView`, `LogSectionView`, `ItemPanelView`. Frame 06 stays where it is.
- View models follow the program rules from Reality Loop: mutations through `TryMutate`, one `DataChanged` per success, no `AvaloniaObject` built in a view model.

## Copy

| Where | Text |
|---|---|
| Board search placeholder | `Search this project` |
| Board, no cards | `Nothing here yet. Add a document, link, note, or image.` |
| Board, no search results | `No cards match "{query}".` |
| Pinned row label | `PINNED` |
| Board search failed | `Couldn't search this project. The cards shown are from before the search.` |
| Open source, file missing | `The stored file for '{Title}' is missing from disk.` (the existing Frame 06 and Desk wording) |
| A File's groups couldn't be read | `Couldn't read that File's groups.` |
| A File couldn't be read | `Couldn't read that File.` |
| Add flyout, File question | `Add to which File?` |
| Add flyout, linked File row | `Synced from {Drive / the folder}. Add files there.` |
| Rename, linked card hint | `Sync won't change this name. Clear it to use the name from {Drive / the folder}.` |
| Move File confirmation | `Move "{File}" to {Project}? Its documents move with it.` |
| Move File, attachments | `{n} cards attached to items in {Project} will be detached.` |
| Move File, done | `Moved "{File}" to {Project}.` |
| Move File, documents waiting | `Moved "{File}" to {Project}. {n} documents are in use and will move the next time BeBoosted starts.` |
| Move File, unclaimed folder | `This project's folder isn't set up yet. Restart BeBoosted, then try again.` |
| Move File, same project (guard; the picker never lists the File's own project) | `That File is already in {Project}.` |
| Move File, Done target | `{Project} is marked Done. Set it to Active or Paused first.` |
| `bb seed`, refused | `Won't clear {path}: it isn't empty and wasn't made by bb seed.` |
| Status menu | `Active` · `Paused` · `Done` |
| Done row on the index | `Done · {n}` |
| No-area group | `No area` (group header shows it uppercase: `NO AREA`) |
| Project header, no target date | `Target date` (button; opens the date picker) |
| Project header, target date | bare mono date, `DEC 12` (year added outside the current year: `JAN 15, 2027`), tooltip `Target date`; never `DUE` |
| Index card, target date | `TARGET DEC 12` |
| New project, area field label | `AREA` |
| New area prompt | title `New area` · field label `Area name` · buttons `Cancel` · `Create` |
| Delete area, with projects | `Delete '{Area}'? Its {n} projects move to No area. Nothing else is deleted.` (one project: `Its 1 project moves to No area.`) |
| Delete area, empty | `Delete '{Area}'? It's empty, so nothing else goes with it.` |
| Area rename, area delete confirmation buttons | `Save` · `Keep` |
| Area group header | mono uppercase name and count, including zero for an empty area: `SCHOOL 0` |
| New section kinds | `Tracker · Named items with a status` · `Sequence · Steps in order` · `Log · Dated entries with a result` · `Writing · One long note` |
| Item evidence | `{n} sessions · {duration} · last {day}` (one: `1 session · 45 min · last Tue, Nov 24`) |
| Item evidence, none | `No finished sessions yet.` |
| Completion offer, notice text | `Completed "{task}".` |
| Completion offer, Tracker | `Mark "{item}" done` |
| Completion offer, Sequence | `Check off "{step}"` |
| Selection bar | `{n} selected` · `Move to…` · `Clear` |
| Move to…, other project | `Another project…` |
| Move to…, this project's Files heading | `THIS PROJECT` |
| Move File confirmation button | `Move` (beside `Keep`) |
| Move picker, read failed | `Couldn't read your projects.` |
| Move cards, documents waiting | `Moved {n} cards to {File} in {Project}. {w} documents are in use and will move the next time BeBoosted starts.` |
| Move cards, empty selection (guard) | `Select at least one card to move.` |
| Move cards, group outside the target File (guard) | `That group isn't in the File you're moving to.` (Frame 06's existing `Resources can only move to groups in the same File.` stays where it already appears) |
| Counts in any notice or confirmation | singular for one: `1 card`, `1 document`, `1 project` (FileDetailViewModel's `count == 1` pattern); the waiting sentence becomes `1 document is in use and will move the next time BeBoosted starts.` |
| Target-date picker, remove link | `Remove`, accessible name `Remove target date` (like the whole-task editor's `Remove` link) |
| Move cards, done | `Moved {n} cards to {File} in {Project}.` |
| Move cards, refused | `"{card}" is synced from {Drive / a folder}, so it can't move. Nothing was moved.` |
| Delete section, several items | `Delete '{Section}'? Its {n} items go with it. Tasks linked to them stay, unlinked. Board cards stay.` |
| Delete section, one item | `Delete '{Section}'? Its 1 item goes with it. Tasks linked to it stay, unlinked. Board cards stay.` |
| Delete section, no items | `Delete '{Section}'? It's empty, so nothing else goes with it.` |
| Delete section buttons | `Delete section` beside `Keep` |
| Item link guards | `A task can link only to an item in its own project.` · `Only a Tracker or a Sequence holds items.` · `That task no longer exists.` |
| Item panel, linked task sessions when no planned count (repeating task) | `{n} sessions done` (`1 session done`), no "of" |
| Item panel, linked task sessions | `{done} of {planned} sessions done` (one planned: `0 of 1 session done`) |
| Item panel headings and empty lines | `SPEC` · `SESSIONS` · `LINKED TASKS` · `ATTACHED` · `No linked tasks.` · `No cards attached.` |
| Item panel, number not a number | `Enter a number.` (`A number must be a finite value.` stays only as the domain guard) |
| Item panel accessible names | `Close {item}` · `Item title` · `Spec` · `Status: {word}` · `Number` |
| Tracker view | `TRACKER` · columns `NAME` · `{number label}` · `LAST WORKED` (`NOT YET` when none) · `CARDS` · `Show dropped` · `Add item` |
| Item status words | `Planned` · `In progress` · `Done` · `Dropped` (Dropped: barred circle, row at 0.55 opacity, struck through) |
| Section rail | `+ Section`; context menu `Rename` · `Edit labels` · `Delete` |
| Section flyouts | `New section` · `Section name` · `Number label` · `Cancel` · `Create`; `Rename section` · `Save`; `Edit labels` · `Save` |
| Section read failed | `Couldn't read that section.` |
| Task editor field | label `ITEM` · placeholder `None`; Done items last under `DONE`, dimmed; Dropped items left out unless one is the task's current item, then last under `DROPPED` |
| Sequence view | `SEQUENCE` · `Add step` · done flag `Done` |
| Sequence step accessible names (no quotes; only the visible completion-offer button quotes) | `Check off {step}` · `Uncheck {step}` · `Show details of {step}` · `Hide details of {step}` · `Open {step}` |
| Sequence linked-task line | `{task} · {DAY} {time range}`, the day as mono capitals and the time range in the app's existing session format (`THU 3:00 – 4:30 PM`) |
| Log view | `LOG` · summary `LATEST {x} {unit} · BEST {y} {unit}` (uppercase labels, unit case kept) · add-entry placeholder `Add entry` · `Entry title` · `Result` · `Add` · `Entry date` |
| Log entry note field (optional) | placeholder `Note` · accessible name `Entry note` (owner-approved 2026-12-07) |
| Log labels flyout | `Result label` (a Log's label field; Tracker and Sequence keep `Number label`) · `Unit` · `Higher is better` · `Lower is better` · `Save labels` |
| Log guards | `A log entry needs a title.` · `That entry no longer exists.` · `Only a Log holds entries.` |
| Delete section, Log | `Delete '{Section}'? Its {n} entries go with it.` (one: `Its 1 entry goes with it.`; none: `Delete '{Section}'? It's empty, so nothing else goes with it.`) |
| Writing view | `WRITING · EDITED {DATE}` · the new Note's File `Notes` · `This section's note was deleted.` |
| Writing edit toggle | `Edit` · `Done`; accessible names `Edit {Section}` · `Done editing {Section}`; the editor's accessible name `Note text` (owner-approved 2026-12-07) |
| Delete section, Writing | `Delete '{Section}'? Its note stays in {File}.` (Note already gone: `Delete '{Section}'? Nothing else is deleted.`) |
| Writing note, move to another project (guard; whole batch refused) | `'{Note}' is the note for the '{Section}' section, so it can't move to another project.` |
| Attachments | `Attach card` · accessible names `Attach {card}` · `Detach {card}` · `Open {card}` · guard `A card can attach only to an item in its own project.` |
| Card move, attachments detached | `{n} cards were detached from items in {Project}.` (one: `1 card was detached from items in {Project}.`) |
| Delete an item or a step | row context menu `Delete`; confirmation `Delete '{Item}'? Tasks linked to it stay, unlinked. Attached cards stay on the Board.` with `Delete` beside `Keep` |
| Log entry row | context menu `Edit` · `Delete`; Edit turns the row into its fields in place (`Entry date` · `Entry title` · `Result` · `Entry note`) |
| Delete a Log entry | `Delete '{Entry}'? Nothing else is deleted.` with `Delete` beside `Keep` |
| Remove a card that is a Writing section's note (Board and Frame 06) | the existing `Remove '{Title}' from this File?` sentence, then `It's the note for the '{Section}' section, which will be empty.` |
| Leaving after a save failed twice | `Leave without saving? Your edits to '{Section}' will be lost.` · `Leave` · `Stay` |

## Testing

Per slice, as in Reality Loop: migration tests on a `TempDatabase` seeded at the previous version; domain tests for every new rule (the move order, `custom_title` surviving a sync, the item cleared on project change, the completion offer appearing only for the last open linked task and never changing status by itself); view-model tests through `TestShell`; headless render captures at 1440×960 and 1280×800, built from the same sample set `bb seed` writes; the disposable-profile launch confirming each migration. Slice B's move gets one test per row of the interruption table: refused shapes write nothing; a crash after the row commit converges on the next `ResourceLayoutStartup.Run`; a byte move without its row update is adopted, never at a slot another resource has recorded; a locked document stays openable and is counted in the notice; a deferred startup sweep leaves documents in place; a linked File moves with no byte operations. Plus a name collision at the target ("Photos" → "Photos (2)"), a File with grouped and loose documents and one empty group, and AI provenance that still resolves after the move. Card moves get the same interruption cases per card, plus a mixed batch where one linked card refuses the whole batch with nothing written, and a note moving with no byte operations. `bb seed` gets tests for each refusal: a non-empty folder without the marker, the default profile path, the repository root.

## Known limitations

- A move whose documents are locked, or that lands while the startup sweep is deferred, leaves those documents in the source project's folder until a later reconcile. They stay openable and the row is correct; only the on-disk folder lags.

- One number per Tracker item. A mob's damage goes in its spec text.
- Tracker statuses are fixed (Planned, In progress, Done, Dropped) and not renamable per section.
- The Board orders by date added; there is no manual card ordering.
- PDF contents aren't searchable, and `SearchInProject` passes `%` and `_` through to `LIKE` unescaped.
- Section items and log entries aren't indexed for the project chat; only the Writing note is.
- Project target dates don't appear on the Horizon.

## Before Slice B is planned

Inventory the real Files on the laptop profile (`%LOCALAPPDATA%\BeBoosted\beboosted.db`, copied with the app closed): every project, File and group with its card count by kind. For each File, the owner marks it "moves whole" or "splits", and the plan's Slice B test data mirrors the splits.
