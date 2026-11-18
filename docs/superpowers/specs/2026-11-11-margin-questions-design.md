# Margin questions and the local-folder linked File

Date: 2026-11-11

Status: Approved by the owner on 2026-11-12 — all seven decisions as recommended, with five amendments and one allowed fallback folded in (marked **Amendment** below). Gates Slice F of `docs/superpowers/plans/2026-11-06-reality-loop-program.md`

**Amended 2026-11-12 and 2026-11-13.** Later owner rulings supersede the text below where they differ; the body is left as approved.
- **Amendment — no executables launched from a mirror** (page 2, the eleven-extension list): superseded. On 2026-11-12 the list was extended to 31 extensions (`0f8f941`). On 2026-11-13 it was replaced by an allowlist, because a denylist on Windows cannot be completed (`e0b7db8`), and narrowed the same day to 29 types (`0dc49c7`). Open is offered only for these types, and everything else offers `Show in folder`:
  - Documents: `.pdf .docx .pptx .xlsx .csv .txt .md .rtf .odt .ods .odp .tex .json .yaml .yml .log .ipynb`
  - Images: `.png .jpg .jpeg .gif .webp .bmp`
  - Audio and video: `.mp3 .wav .m4a .mp4 .mov .mkv`

  Scripts, `.html`, `.svg`, archives and macro-enabled Office files stay off it. So do `.xml` (the `.html` case under another extension) and `.doc`, `.xls`, `.ppt` (they can carry macros as `.docm` can). There is no "open anyway" action. The list is one constant beside `SupportedImports`, and the trailing-dot and stream-suffix name checks stay. On the Desk, an item with no Open offers `Show in folder` in its place.
- **Imports and the mirror keep different lists, on purpose** (owner, 2026-11-13). An import is a single file the user picked deliberately; a mirror lists whatever a folder happens to hold. So `SupportedImports` still accepts `.doc`, and an imported `.doc` still opens, while a mirrored `.doc` offers only `Show in folder`. The difference is a decision, not an oversight.
- **Show in folder** (owner, 2026-11-13): Explorer is started by its full path in the Windows folder, never by the bare name `explorer.exe`, which Windows would look up in the app's folder and the current directory first (`cdf4662`). Every launch goes through one helper that refuses a program without its full path. A launch notice never carries the platform's words or a developer's: when Open or Show in folder does not happen, whether the platform failed it or the helper refused it, the notice reads `Couldn't open '{name}'.` or `Couldn't show '{name}' in its folder.`, and the detail goes to the log (`def09fb`, `97c6408`). `The stored file for '{Title}' is missing from disk.` stays for a missing file. The log entry for a failed launch holds the resource id, its kind, the exception's type and the system's error code; it leaves out the file's path, and keeps only the scheme and host of a web address, because a log is what people attach to a bug report (`f652670`).
- **Sync** (page 2, "`.txt` and `.md` … are read into `index_text`"): narrowed on 2026-11-12. A file that is online-only (`Offline`, `RecallOnOpen` or `RecallOnDataAccess` set) is listed by title and path and never read, so a sync never triggers a download. Built in `964fd7c`.
- **Copy (page 2), the flyout's error:** on 2026-11-12 a folder that holds the app's own data, or sits inside it, got sentences of its own instead of `That folder can't be read.`: `That folder contains BeBoosted's own data, so it can't be linked. Pick a folder inside it.` and `That folder is part of BeBoosted's own data, so it can't be linked.` Built in `d6e0559`.
- **Copy (page 2), added and approved on 2026-11-12:** `What's in the folder appears here after a sync.` and `This folder is empty.`

Two pages. Page 1 is margin questions (F1–F3): the anchor model and the selection UX. Page 2 is the local-folder linked File (F4): how the Drive sync generalizes. Each page ends with the points the owner decides; each point has a recommendation.

---

# Page 1 — Margin questions

## Problem

A project answer today lives only in the chat transcript, which is in memory. The answer is saved (`ai_answers`, migration 0007), but nothing reloads it; in the File view it appears only as a `Cited in "…"` line under PROVENANCE. A question about a specific passage of a note has nowhere to go: the note pane is a plain `TextBlock` (`ProjectsView.axaml` ~816) with no selection, and the chat cannot say which sentence it is asking about.

## Goals

- In a note's reading pane, select a passage, choose **Ask about this**, type a question, and get an answer that stays beside that passage — across reopening the File and restarting the app.
- The passage is highlighted in lime wash while its annotation exists.
- An annotation is marked Needs review when its note changes, through the existing invalidation path, and can be removed.
- Model-backed answers stay in project 2. Until then the answer comes from `LocalHeuristicAiProvider`, as chat answers do.

## Non-goals

- Annotating anything but **notes** in Slice F. Drive and folder items have no rendered text in the app yet (their extracted text lives in the write-only `resources.index_text`); they join when project 2 renders text.
- Annotations on the Desk's reading column (reading-only, Slice C ruling) or in the chat transcript.
- Editing notes. There is no note editor in the app today (`ProjectService.UpdateNote` has no Desktop caller). Invalidation is built and tested at the service level; it shows in the UI the day notes become editable, or when a note is changed by any other path.
- Re-anchoring heuristics beyond exact text (below).

## Anchor model

An annotation is an `ai_answers` row with an anchor. Migration `0018_answer_anchors.sql`, as the plan writes it:

```sql
ALTER TABLE ai_answers ADD COLUMN anchor_resource_id TEXT REFERENCES resources (id) ON DELETE CASCADE;
ALTER TABLE ai_answers ADD COLUMN anchor_text TEXT;
ALTER TABLE ai_answers ADD COLUMN anchor_offset INTEGER;
CREATE INDEX idx_ai_answers_anchor ON ai_answers (anchor_resource_id);
```

plus one trigger, so that a cascaded answer does not leave its provenance behind (today the cascade only runs provenance → answer):

```sql
CREATE TRIGGER trg_ai_answers_drop_provenance AFTER DELETE ON ai_answers
WHEN old.anchor_resource_id IS NOT NULL
BEGIN
  DELETE FROM ai_provenance WHERE id = old.provenance_id;
END;
```

Existing rows are unchanged (all three columns null; a chat answer is an answer without an anchor).

- **Domain.** `AiAnswer` gains `PassageAnchor? Anchor`; `PassageAnchor(ResourceId ResourceId, string Text, int Offset)`. Offset is a UTF-16 index into the note's `Content` at the time of asking. `Text` is the selected passage, trimmed, 1–1,000 characters (longer selections are refused before asking: `Select a shorter passage — up to 1,000 characters.`).
- **Sources.** The anchor note is always the first source in `ai_provenance_sources`, followed by the provider's citations. That is what makes the existing `InvalidateForResource` flag the annotation when its note changes — no new invalidation code.
- **Needs review** stays on `ai_provenance.needs_review`; `GetAnnotations(ResourceId)` joins it in and returns `Annotation(AiAnswer Answer, bool NeedsReview, IReadOnlyList<ResourceId> Citations)` ordered by offset, then creation time.
- **Placing the highlight.** At render, the passage is found at `Offset` if the text there still equals `Text`; otherwise at the first exact occurrence of `Text`; otherwise the annotation shows unhighlighted at the top of the column. Matching is exact and case-sensitive; no fuzzy matching.
- **Remove** deletes the answer's provenance row, which cascades the answer and its sources (existing FKs). The trigger then fires for the cascaded answer and deletes a provenance row that is already gone, which SQLite treats as a no-op. **Amendment:** because Remove is the path people use most, this is tested directly (`RemovingAnAnnotation_CompletesAndLeavesNoRows`, beside the cascade test): Remove completes and leaves no answer, provenance, or source row.
- **Deleting the note** cascades the annotation (anchor FK) and the trigger removes its provenance. Deleting a cited *other* resource keeps today's behavior: the annotation is flagged Needs review.

## Asking

`AiService.AskAboutPassageAsync(ResourceId noteId, string passage, int offset, string question, CancellationToken)` loads the note, calls the provider, records provenance (operation `ProjectAnswer`, sources as above) and the anchored answer in one transaction, and returns the annotation.

`IAiProvider` gains `AnswerPassageAsync(Resource resource, string passage, string question, AiContext context, CancellationToken)` with a **default interface body** that calls `AnswerQuestionAsync(projectId, question)`, so `RoutedAiProvider` and the five test implementations compile unchanged. `LocalHeuristicAiProvider` overrides it: **Amendment:** resources are ranked by the question's terms; the passage's terms only break ties between resources the question scores equally (a passage of up to 1,000 characters would otherwise outweigh a ten-word question and match nearly everything). A resource that matches only the passage's terms is not cited. The anchor note is never cited to itself, and the answer text uses the existing format and no-match sentence. It is honest about being a search, as chat answers are; project 2 replaces the body.

## Selection UX (mockup F1)

- The note pane's `TextBlock` becomes a `SelectableTextBlock` built from inlines; each annotated passage is a `Run` with the `BrushLimeWash` background. Same serif, size, and line height.
- The reading pane becomes two columns: the note and a **280px annotation column**. The column is shown only while the note has annotations or a passage is pinned, so an unannotated note looks exactly as today.
- **Amendment — selecting never reflows the note.** **Ask about this** sits in the reading pane's header row, enabled while a selection exists (and in the note's context menu). Selecting text does not show the column. Pressing **Ask about this** **pins** the selection — the pinned passage takes the lime wash, so it is easy to find after the note rewraps beside the column that now appears — and focuses the field `Ask about the selected passage…` at the column's foot. Enter asks; Escape unpins and clears the field (and the column hides again when the note has no annotations). While the answer is pending the field is disabled and its button reads `Asking…`.
- Each annotation is a card: header `NOV 6` (mono, `TextSizeMeta`), or `NOV 6 · NEEDS REVIEW` when flagged; the answer text (UI font); citation chips as chat's; actions `Open source` (opens the first citation the way a chat chip does; hidden when there is none) and `Remove`. Cards are placed level with their passage's first line and pushed down to avoid overlapping; an unplaced annotation sits at the top.
- Clicking a highlighted passage focuses its card; clicking a card scrolls the note to its passage.
- **Allowed fallback (owner, 2026-11-12).** Placing each card level with its passage depends on text-layout hit-testing in `SelectableTextBlock`. If that proves fragile, F3 ships the cards stacked in offset order, with click-to-scroll in both directions (passage → card, card → passage), and records the fallback in the progress file and the verification record. F3 does not stall on it.
- Failures: `AskAboutPassageAsync` runs under `TryMutateAsync`; a failure reports through the notice sink and keeps the pinned passage and the typed question.

## Copy (page 1)

| Where | Text |
|---|---|
| Selection action | `Ask about this` |
| Question placeholder | `Ask about the selected passage…` |
| Annotation header | `{Nov 6}` / `{Nov 6} · Needs review` (mono caps as drawn) |
| Annotation actions | `Open source` · `Remove` |
| Pending | `Asking…` *(new)* |
| Over-long selection | `Select a shorter passage — up to 1,000 characters.` *(new)* |

## Owner decisions (page 1)

1. **Note deleted → annotation deleted** (the plan's cascade, plus the provenance trigger) — *recommended*, because an annotation has nowhere to render without its note. The alternative is `ON DELETE SET NULL`, which keeps an anchorless answer that no surface shows.
2. **Notes only in Slice F** — *recommended*; Drive/folder text has no rendered surface yet.
3. **Two new sentences** (`Asking…`, the over-long selection) — approve or replace.

---

# Page 2 — The local-folder linked File

## Problem

A File can mirror a Google Drive folder (`project_files.drive_folder_id`, migration 0014; `DriveSyncService`: read tree → plan → apply in one transaction; 2-minute throttle; one sync per File). People also keep course material in a folder on disk. The plan generalizes the sync so the same File shape mirrors a local folder.

## What the code changes about the plan's sketch

- The planner and tree reader read Drive types directly (`DriveEntry`, `DriveTypes`, `WebViewLink`), and `Resource.CreateFromDrive` / `ResourceGroup.CreateForDrive` / `ProjectFile.CreateLinked` require Drive identity. A rename alone does not generalize them.
- Every persisted link column is named `drive_*`, with a unique index on `resources(file_id, drive_file_id)`. Migrations are additive, so columns cannot be renamed.
- `OpenUrl` prefixes `https://` to anything that is not http(s), so a `file://` URL breaks. The reveal service's `OpenFile(path)` already opens a local path.
- There is no "folder not found" problem today: Drive maps missing, trashed, and forbidden to `NoAccess`.
- `IsLinked` means "has Drive"; the guard sentence, the DRIVE badge, the empty-state hint, and the delete prompt are Drive-worded.

## Design

- **Kind.** `LinkedSourceKind { Drive, Folder }`. Migration `0019_linked_source_kind.sql`:
  `ALTER TABLE project_files ADD COLUMN link_kind TEXT; UPDATE project_files SET link_kind = 'drive' WHERE drive_folder_id IS NOT NULL;` (the plan's SQL; it updates only rows that are linked, setting a new column) plus `ALTER TABLE project_files ADD COLUMN folder_root TEXT;`, `ALTER TABLE resources ADD COLUMN folder_item_path TEXT;`, `ALTER TABLE resource_groups ADD COLUMN folder_item_path TEXT;` and unique partial indexes on `(file_id, folder_item_path)` for both. Folder identity lives in its own columns; the `drive_*` columns keep meaning Drive. The sync-status columns (`drive_last_synced_at`, `drive_sync_problem`, `drive_problem_at`) are reused for both kinds — they describe the link, not Drive — and the domain names them neutrally (`LinkStatus`).
- **Domain.** `ProjectFile.Link : LinkedSource?` (kind, root, status), with `Drive` kept as today's accessor for Drive Files; `IsLinked => Link is not null`. `DriveSyncProblem` keeps its name (it is stored as an integer and the Drive tests use it) and gains `SourceMissing = 6`. `Resource.CreateFromFolder` / `UpdateFromFolder` with `FolderItem(string RelativePath, DateTimeOffset ModifiedTime)`; `ResourceGroup.CreateForFolder`.
- **Planner.** A source-neutral core, `LinkedSyncPlanner`, over `LinkedEntry(string Key, string Title, bool IsFolder, string? TopFolderKey, string? Path, DateTimeOffset? Modified, string Open, string IndexText)`. `DriveSyncPlanner` keeps its public signature and becomes an adapter that maps `DriveTree` to entries and back; the folder side has its own small adapter. Same tree shape for both: top-level subfolders become groups, deeper folders flatten into their group with `Path = "A / B"`, root items are loose.
- **Sync.** `FolderSyncService` beside `DriveSyncService`, sharing the throttle, the one-sync rule, and the apply step through an internal `LinkedSyncApply`. No connection gate for folders. The walk uses `System.IO` off the UI thread, skips hidden and system entries, and does not follow symlinks or junctions. `.txt` and `.md` (≤ 1 MB, UTF-8) are read into `index_text` (so chat search finds them); everything else is title and relative path. A root that does not exist records `SourceMissing` and keeps the last list; an unreadable root records `NoAccess`.
- **Rows.** Folder items are Link-kind resources whose `Url` is the absolute local path; they open through `IFileRevealService.OpenFile` and offer `Show in folder`, not `Open in browser`. The badge reads `FOLDER`.
- **Amendment — one open path for resources.** Any surface that calls `OpenUrl` on a Link resource would put `https://` in front of a folder item's local path. Before the F4 UI work, every "open this resource" call goes through one dispatcher that branches on `FolderItem` (folder item → `OpenFile`; otherwise today's behavior): File rows, Desk materials and cited rows, the margin card's `Open source`, and chat citations. The `OpenUrl(` call sites are listed in the progress file, and each surface gets one test showing a folder item reaches `OpenFile`.
- **Amendment — no executables launched from a mirror.** Imports are limited to `SupportedImports`, but a mirrored folder lists everything. A folder item with extension `.exe .msi .bat .cmd .ps1 .vbs .js .wsf .scr .com .lnk` (case-insensitive) offers `Show in folder` and no Open, on every surface the dispatcher serves, and the dispatcher itself refuses to open one. No new copy: the Open action is simply absent.
- **Creating.** The New File flyout gains `Link a folder on this computer` with a folder picker (`StorageProvider.OpenFolderPickerAsync`, the import picker's pattern). `ProjectService.CreateLinkedFile(projectId, title, LinkedSourceKind, root)` replaces the Drive-only overload; the one caller moves over.
- **Unchanged.** Every Drive behavior. The reconciler already skips `IsLinked` Files; the guard (`RequireUnlinked`) applies to both kinds with a kind-specific sentence. Nothing is ever written to the folder.

## Copy (page 2)

| Where | Text |
|---|---|
| Flyout | `Link a folder on this computer`; error `That folder can't be read.` |
| Status | `Synced just now` / `Synced {3} min ago` (existing format) / `Folder not found — it was moved or deleted.` |
| Guard *(new)* | `This File mirrors a folder on this computer, so its contents can only change there.` |
| Delete prompt *(new)* | `… Nothing in the folder is changed.` (same sentence as Drive's, folder-worded) |
| Badge *(new)* | `FOLDER` |
| Unreadable root, status *(new)* | `That folder can't be read — showing the list from {time}.` |

## Testing (both pages)

F1: migration applies over 17 and changes no row; trigger removes provenance on cascade and not otherwise; `RemovingAnAnnotation_CompletesAndLeavesNoRows`; `GetAnnotations` order and Needs-review join. F2: the answer persists with its anchor and the note as first source; `UpdateNote` flags it; deleting the note removes answer, provenance and sources; deleting a cited other resource flags it; the default interface body compiles the five test providers unchanged; the heuristic ranks by the question's terms, with the passage's terms breaking ties only. F3: selection enables the header-row action without showing the column or changing the note's layout; pinning shows the column and survives focus; asking adds a card with the header; the passage renders in lime wash; Needs review shows the flag; Remove deletes; a moved passage is found by text; real pointer clicks; captures `margin-questions-*` (1440×960, 1280×800). F4: **every existing Drive planner, tree-reader, and sync-service test passes unedited** (counted before and after); one test per open surface showing a folder item reaches `OpenFile` (written before the F4 UI work); an executable folder item offers `Show in folder` and no Open, and the dispatcher refuses it; a folder with two files and a subfolder mirrors to two loose rows and one group; a `.md` file's text is indexed; a moved root records `SourceMissing` and keeps the list; the reconciler ignores folder Files; the guard refuses edits with the folder sentence; captures `folder-linked-file-*`.

## Known limitations

- No live watching: a folder File refreshes on open (throttled) and with Sync now, like Drive.
- A very large folder is walked in full; there is no item cap.
- Annotations survive edits only by exact text; a reworded passage loses its highlight (the card stays, flagged).

## Owner decisions (page 2)

4. **Keep the Drive types as adapters** over a neutral core, so every Drive test passes **unedited** — *recommended* — rather than renaming `DriveSyncPlanner` / `DriveSyncService` to `Linked…` as the plan says, which would edit the Drive tests and make "no behavior change" harder to show.
5. **Folder identity in new `folder_*` columns**, sync status shared in the existing `drive_*` status columns — *recommended* — rather than storing local paths in `drive_folder_id` / `drive_file_id`.
6. **Local paths, not `file://` URLs**, opened through `OpenFile` — *recommended*; the plan's `file://` would need `OpenUrl` changed for every link.
7. **The four new sentences** on page 2 (guard, delete prompt, badge, unreadable status) — approve or replace.
