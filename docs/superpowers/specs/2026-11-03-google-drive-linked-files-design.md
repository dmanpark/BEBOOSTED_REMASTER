# Google Drive linked Files: a read-only File that mirrors a Drive folder

Date: 2026-11-03

Status: Design approved in conversation (approach + three sections); this written spec
awaits review

## Problem

The user's team keeps its high-level documentation for a project in Google Drive — today
the folder **NASA Spaceapp 2026**, owned by a teammate and shared with the user, holding
two native Google Docs ("Dancing with the SARS" and "Track Ideas"). BeBoosted's Files can
only hold what the user adds by hand: imported documents (bytes copied into the app's
store), links, notes, and images. Keeping a BeBoosted project in step with the team's
folder means pasting each doc's link by hand, and nothing notices when the team adds or
renames a doc.

The user also wants BeBoosted's AI to be able to read those documents. Two facts shape
how:

- **A native Google Doc has no file content on disk.** Google Drive for desktop
  represents it as a small `.gdoc` pointer with no text, so a sync-folder approach would
  give the AI nothing to read. The text is only reachable through the Drive API's export
  endpoint.
- **The app reads no document content today** (BB-QA-010): `SimpleLocalIndexer` indexes
  titles, file names, note bodies and link URLs, and project Q&A is the keyword
  heuristic in `LocalHeuristicAiProvider`.

## Decomposition

The request splits into independent projects, each with its own spec, plan, and
implementation. Order agreed with the user:

1. **This spec — Google Drive linked Files.** A File that mirrors one Drive folder,
   read-only, kept current, with each Google-native document's text stored in the
   existing search index.
2. **Next — document content and AI answers (BB-QA-010).** Text extraction for PDFs and
   Word files (imported and Drive-hosted), and project questions answered by the local
   Ollama model with passage citations. It consumes the text this spec stores.
3. **Later — GitHub.** A linked File over a repository (a local clone or the GitHub
   API). The "linked File" shape defined here is meant to carry over.

## Goals

- A project File can be **linked to one Google Drive folder** and then shows exactly that
  folder's contents, **kept current**, without the user adding anything by hand.
- Drive **subfolders appear as the File's groups**; anything nested deeper folds into its
  top-level subfolder's group, labelled with its path.
- Each item **opens in the browser** with one click, exactly as links do today.
- The **text of every Google Doc, Slides deck, and Sheet (first tab)** is stored locally
  and found by project search, so questions can cite those documents now.
- **Strictly read-only**: BeBoosted requests the `drive.readonly` scope and never writes
  to Drive.
- **Optional and opt-in.** The app is fully usable with no Google account; nothing in
  the existing experience changes unless the user connects Drive and links a folder.
- **Never lose the list to a failure.** A failed sync shows the last good list and says
  why in one plain sentence.

## Non-goals

- **No writing to Drive** — no upload, rename, move, or delete, ever.
- **No PDF/Word text extraction**, including for PDFs and Word files that live in Drive:
  they are listed and open in the browser, but only their title and path are searchable
  until project 2.
- **No model-backed answers.** Project Q&A stays on the keyword heuristic; this spec only
  feeds it better text.
- **No Drive for desktop dependency** and no reading of local sync folders.
- **No multiple Google accounts.** One connection per profile.
- **No background polling or push notifications.** Sync happens on open (throttled) and
  on demand.
- **No macOS secret storage.** As with the Claude key, connection is unavailable where
  `ISecretProtector.IsAvailable` is false.
- **No GitHub** (project 3).
- **No following folder shortcuts** inside a linked folder (avoids cycles and folders
  the user did not link).

## Approach

Three options were weighed:

- **A. BeBoosted's own small Drive client (chosen).** The app needs a handful of Google
  endpoints: authorize, exchange/refresh/revoke a token, read the account, get a folder,
  list children, and export text. They are made directly with `HttpClient`, the way `OllamaCaptureModel` talks to Ollama. Tokens
  are protected with the existing `ISecretProtector`, and every Google response can be
  faked with the `StubHandler` pattern the capture-model tests already use.
- **B. Google's official .NET client libraries** (`Google.Apis.Drive.v3`,
  `Google.Apis.Auth`). They would handle OAuth and paging, but they are heavy, their
  default token store writes unencrypted files outside the profile (breaking
  `BEBOOSTED_DATA_DIR` isolation unless replaced), and they are awkward to stub.
- **C. A separate table of Drive items beside the resources table.** Rejected: search
  (`SearchInProject`), citations (`CitationChipViewModel` → `ShowResource`), provenance,
  and "Open in browser" all already work for rows in `resources`. Storing Drive items as
  ordinary Link resources gets all of it unchanged.

Two other paths were considered and dropped before the approaches:

- **Google Drive for desktop + a local-folder link.** It cannot provide Google Docs' text
  (see Problem), and folders "shared with me" do not appear in it without the user first
  adding a shortcut to My Drive.
- **The `drive.file` scope with the desktop Google Picker.** It is a non-sensitive scope,
  but Google's documentation does not promise that picking a folder grants access to its
  current and future children, so it cannot keep a mirror current.

## Behavior

### Connecting Google Drive (Settings)

Settings gains a **Google Drive** section:

- Two fields, **Client ID** and **Client secret**, filled once from the user's own Google
  Cloud OAuth client (see Appendix A). Google documents a desktop client secret as not
  confidential; it is still stored protected, like everything in this section.
- **Connect** opens the system browser at Google's consent page and shows "Waiting for
  your browser…" with **Cancel**. The user approves (clicking past Google's "unverified
  app" screen once). The browser lands on a short BeBoosted page that says the user can
  close the tab; Settings then shows **Connected as name@example.com** and
  **Disconnect**.
- The wait times out after 5 minutes with "Connection timed out — try again."
- **Disconnect** revokes the token with Google on a best-effort basis, deletes the stored
  token, and clears the account name. Linked Files keep their last list and show the
  not-connected line.
- Where `ISecretProtector.IsAvailable` is false, the section is shown disabled with one
  sentence explaining that Drive connection is Windows-only for now.

### Linking a folder

The project's **New File** flyout gains **Link a Google Drive folder**:

- One field: the folder's link. Accepted forms are
  `https://drive.google.com/drive/folders/<id>` (with or without `/u/<n>/` and query
  strings), `https://drive.google.com/open?id=<id>`, and a bare folder id.
- If Drive is not connected, the flyout says "Connect Google Drive in Settings first"
  with a button that opens Settings.
- On submit the app fetches the folder. If the link does not parse, or the id is not a
  folder, it says "That isn't a Google Drive folder link." and nothing is created.
- On success a File is created, **titled with the folder's Drive name**, linked to it,
  opened, and synced immediately.

### The linked File

- A small **Drive badge** next to the title, a status line (**Syncing…**, **Synced 3 min
  ago**, or the current problem), and a **Sync now** button, disabled while a sync runs.
- Each Drive item is a row whose type line names its Drive type ("Google Doc", "Google
  Sheet", "Google Slides", "PDF", "Word document", or "File"). Items in nested folders
  also show their path ("Research / Notes").
- Items directly in the linked folder are loose rows. Each **top-level subfolder is a
  group**, named after it and sorted by name. Items nested deeper sit in their top-level
  subfolder's group with their path shown. Empty subfolders appear as empty groups.
- Selecting a row shows the existing link reading pane; **Open in browser** opens the
  item's Drive page.
- Shortcuts to files are listed and open their target. Shortcuts to folders are listed
  as a single row that opens in Drive and are not descended into.
- **Read-only.** The header's Document / Link / Note / Image / New group buttons, group
  Rename / Ungroup / Delete, Move to, resource Rename, and Remove from File are not shown.
  The File itself can still be **renamed** (BeBoosted's title only) and **deleted**;
  deleting removes BeBoosted's copy of the list and never touches Drive.
- **Opening the File syncs it** unless a sync was attempted in the last 2 minutes, with
  the attempt counted whether it succeeded or failed (the later of `drive_last_synced_at`
  and `drive_problem_at`), so an offline user opening the File repeatedly does not retry
  each time. **Sync now** ignores the throttle.
  Navigating away does not cancel a sync; if the File was deleted in the meantime, the
  sync's result is discarded.

### Search and citations

A synced item's index text is its title, its path, and, for Google-native types, its
exported text: Docs and Slides as `text/plain`, and Sheets as `text/csv` (first sheet
only, a limit of Drive's export). Stored text is capped at 1,048,576 characters per item,
cut at a line break. Project questions find those words through the existing
`SearchInProject` and cite the item; the citation opens the File and selects the row as
it does for any resource.

### When a sync fails

The problem is shown on the linked File's status line (not the transient failure bar),
stays until a later sync succeeds, and survives a restart. The last good list is always
kept.

| Cause | Status line |
|---|---|
| Drive not connected | "Not connected to Google Drive — connect in Settings." |
| No network, timeout, Google 429 or 5xx | "Couldn't reach Google Drive — showing the list from {time}." |
| Refresh token rejected (`invalid_grant`) | "Drive sign-in expired — reconnect in Settings." |
| Folder 403/404 | "You no longer have access to this folder, or it was deleted." |
| Unparseable or unexpected reply | "Google Drive sent a reply BeBoosted couldn't read — showing the list from {time}." |

Raw exception text is never shown; details go to the log. A rejected refresh token also
clears the stored token, so Settings shows "Not connected — sign-in expired."

## Sync, stated precisely

1. **Preconditions.** A connection exists and the File is linked. Only one sync per File
   runs at a time; a request while one runs is ignored.
2. **Fetch (async, network only).** Obtain an access token (in memory, refreshed when
   expired). List the linked folder's children with paging, excluding trashed items, then
   breadth-first through every subfolder, using a visited set of folder ids. Every list
   call passes `supportsAllDrives=true` and `includeItemsFromAllDrives=true`, so Shared
   Drives work too. For each Google-native item that is **new, or whose `modifiedTime`
   differs from the stored one**, export its text. Unchanged items are not exported again.
3. **All-or-nothing listing.** If any list call fails, the sync stops, applies nothing,
   and records the problem. An **export** failure for one item does not fail the sync:
   that item is still added or updated, keeps its previous index text and previous
   `modifiedTime` (a new item gets a null `modifiedTime` and title-and-path index text),
   so it is retried next sync, and the sync records no problem.
4. **Plan (pure).** `DriveSyncPlanner` compares the stored mirror with the listing, keyed
   by Drive id, and produces group adds/renames/removes and item adds/updates/removes.
   Items are **updated in place**, so `ResourceId` stays stable for citations and
   provenance. A renamed subfolder renames its group's title and keeps its reserved
   folder segment. An item reachable through more than one parent (legacy multi-parent
   files) is kept once, at the first place breadth-first order reaches it.
5. **Apply (UI thread, one transaction).** Back on the UI thread, re-check that the File
   still exists and is still linked to the same folder, then apply the plan in a single
   transaction through the shared-connection repositories (the `SqliteProjectMutations`
   pattern):
   - New groups reserve a folder segment with `ReserveFolderSegment`. Group rows require a
     segment (`RequireReservedSegment`), and the backfill would otherwise claim one at
     launch. This creates an empty directory and nothing else.
   - Items are written as `ResourceKind.Link` rows with `url` = the item's Drive web link,
     `stored_path` null, and the Drive metadata columns. Index text is set through
     `SetIndexText`.
   - The File's `last_synced_at` is set and its problem is cleared.
6. **After commit.** Through `AfterCommit`, invalidate provenance for every removed item
   and every item whose text changed (`IProvenanceInvalidator.InvalidateForResource`),
   then refresh the open File view if it is still showing this File.

## Data model

Migration `0014_drive_linked_files.sql`, additive only:

```sql
ALTER TABLE project_files ADD COLUMN drive_folder_id TEXT NULL;       -- null = ordinary File
ALTER TABLE project_files ADD COLUMN drive_last_synced_at TEXT NULL;
ALTER TABLE project_files ADD COLUMN drive_sync_problem INTEGER NOT NULL DEFAULT 0;
ALTER TABLE project_files ADD COLUMN drive_problem_at TEXT NULL;
ALTER TABLE resource_groups ADD COLUMN drive_folder_id TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_file_id TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_mime_type TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_modified_time TEXT NULL;
ALTER TABLE resources ADD COLUMN drive_path TEXT NULL;
CREATE UNIQUE INDEX ix_resources_drive_item ON resources(file_id, drive_file_id)
  WHERE drive_file_id IS NOT NULL;
CREATE UNIQUE INDEX ix_groups_drive_folder ON resource_groups(file_id, drive_folder_id)
  WHERE drive_folder_id IS NOT NULL;
```

The problem is stored as a `DriveSyncProblem` code (None, NotConnected, Unreachable,
SignInExpired, NoAccess, UnreadableReply), so the wording can change without a
migration.

Domain changes:

- `ProjectFile` gains a nullable `DriveLink` value: `DriveFolderId`, `LastSyncedAt`,
  `Problem`, `ProblemAt`. Also `IsLinked`, and a `CreateLinked(...)` factory.
  `Rehydrate` takes it with **no default**, following `Resource.Rehydrate`'s rule.
- `Resource` gains a nullable `DriveItem` value: `DriveFileId`, `MimeType`,
  `ModifiedTime`, `Path`. Also `CreateDriveItem(...)` (kind Link, null stored path), and
  an `UpdateFromDrive(...)` that changes title, url, group, and Drive metadata in place.
- `ResourceGroup` gains a nullable `DriveFolderId`.

Each new column must appear in all three of `SqliteResourceRepository`'s column lists
(`Columns`, `Update`, `SearchInProject`), and in the in-memory test doubles' `Clone`
helpers.

## Components

### `BeBoosted.Application` — `IDriveClient`

The port the sync uses. Async, cancellable, and without UI:

- `GetFolderAsync(folderId)` returns the name and mime type.
- `ListChildrenAsync(folderId)` returns every page of `id, name, mimeType, modifiedTime,
  webViewLink, shortcutDetails`.
- `ExportTextAsync(fileId, mimeType)` returns the exported text.
- `GetAccountAsync()` returns the account email.

Failures surface as a `DriveClientException` carrying a `DriveSyncProblem`.

### `BeBoosted.Application` — `DriveFolderLink`

`TryParse(string)` returns the folder id for the accepted link forms, or null.

### `BeBoosted.Application` — `DriveSyncPlanner` and `DriveSyncService`

The planner is a pure diff, the bulk of the unit tests. The service orchestrates fetch →
plan → apply → after-commit, and owns the one-sync-per-File rule and the 2-minute
open-throttle.

### `BeBoosted.Application` — `DriveConnection`

Settings-backed state, keyed under `drive.google.*` (client id, protected client secret,
protected refresh token, account email). It follows `CaptureModelSettings`' pattern of
storing ciphertext only.

### `BeBoosted.Application` — `ProjectService` guards

`CreateGroup`, `RenameGroup`, `MoveResourceToGroup`, `UngroupGroup`, `DeleteGroup`,
`AddLink`, `AddNote`, `ImportFile`, `RenameResource`, `DeleteResource`, and `UpdateNote`
throw `DomainException("This File mirrors a Google Drive folder, so its contents can only
change in Drive.")` on a linked File. `RenameFile` and `DeleteFile` stay allowed.
`CreateLinkedFile(projectId, title, folderId)` reserves a folder segment as `CreateFile`
does.

### `BeBoosted.Application` — reconciler guard

`ResourceLayoutReconciler` skips linked Files explicitly. Their items already have null
stored paths, which the reconciler skips; this guard is insurance against a future cache.

### `BeBoosted.Infrastructure` — `GoogleDriveClient` and `GoogleOAuth`

Raw REST over a **dedicated `HttpClient` with a 30 s timeout, wrapped in its own type**.
It is never registered as a second `HttpClient` singleton, which would silently replace
Ollama's 60 s client. Endpoints:

- `https://www.googleapis.com/drive/v3/files/{id}`
- `/files?q='{id}' in parents and trashed=false`
- `/files/{id}/export`
- `/about?fields=user`
- `https://oauth2.googleapis.com/token`
- `https://oauth2.googleapis.com/revoke`

`GoogleOAuth` runs the installed-app flow: PKCE S256, `state` check, `access_type=offline`,
`prompt=consent`, scope `https://www.googleapis.com/auth/drive.readonly`, and a loopback
listener on `http://127.0.0.1:{random free port}/` that accepts exactly one matching
redirect. Settings shows "Not connected — sign-in expired." until the next successful
Connect, which is tracked by a stored flag. Errors are classified by HTTP status and OAuth error code, never by exception
type alone. Catch filters use `when (!cancellationToken.IsCancellationRequested)`,
because an `HttpClient` timeout surfaces as `TaskCanceledException` (the bug that once
crashed capture).

### `BeBoosted.Desktop`

- **Settings section**: fields, Connect/Cancel/Disconnect, status. Wired through
  `PersistRequestedChange` as the Claude key is.
- **New File flyout**: "Link a Google Drive folder".
- **`FileDetailViewModel` linked mode**: `IsLinked` hides the mutation affordances. The
  view model adds a status line, a `SyncNowCommand` (async, guarded), and sync on open.
  Sync status lives in its own properties, so `Refresh()` clearing `GroupNotice` does not
  erase it.
- **`FolioCardViewModel`**: shows the Drive badge on the project's File cards.

The async sync command must be observed. `FailureBackstop` only logs unobserved task
exceptions, so a fire-and-forget sync would fail silently.

## Dependencies

No new NuGet packages. The code uses `System.Net.Http`, `System.Net.Sockets.TcpListener`
(a one-request loopback receiver; `HttpListener` can need a URL ACL on Windows),
`System.Security.Cryptography` (PKCE), and the existing `ISecretProtector`.

## Risks

- **Restricted scope, unverified app.** `drive.readonly` is a restricted scope. The
  user's own unverified OAuth client works for personal use behind a one-time warning
  screen and a 100-user cap. While the consent screen is left in "Testing", refresh
  tokens expire after 7 days; Appendix A publishes it to avoid that. A refresh token
  unused for six months also expires. Both cases surface as "sign-in expired".
- **Content leaves Drive onto this PC.** Teammates' document text is stored in the local
  database (`%LOCALAPPDATA%\BeBoosted`). It is never sent anywhere by this spec. Project
  Q&A is local, and capture never reads resources.
- **Drive API quotas.** The per-user quota far exceeds a manual, throttled sync of a
  small folder. A 429 is treated as "couldn't reach", with no retry loop.
- **Large folders.** Listing is paged and exports run only for changed items. A first
  sync of a very large folder may take a while; the status line says "Syncing…" in the
  meantime.
- **Export limit.** Drive caps export size; an oversized export is an export failure for
  that item only (see Sync step 3).

## Testing

No test contacts Google. HTTP is faked with a `StubHandler` (per the capture-model
tests), and the OAuth loopback listener is tested against `127.0.0.1` locally.

- **`DriveFolderLink`**: every accepted form; rejects other Google URLs and junk.
- **`GoogleDriveClient` / `GoogleOAuth`**:
  - paging, query and parameter shape (including `supportsAllDrives`), export mime types,
    and token refresh;
  - the PKCE challenge derivation and a `state` mismatch rejected;
  - each failure mapped to its `DriveSyncProblem`;
  - a timeout classified as Unreachable, not crashing.
- **`DriveSyncPlanner`**:
  - adds, updates in place with a stable id, and removes;
  - top-level subfolder → group; deeper nesting folds into it with a path;
  - an empty subfolder → an empty group; a removed subfolder removes its group;
  - folder shortcuts are not descended into, and a cycle terminates;
  - an item listed under two parents is kept once.
- **`DriveSyncService`**:
  - a failed listing applies nothing and records the problem;
  - one failed export keeps that item's old text and `modifiedTime`, and records no
    problem;
  - an unchanged item is not exported again;
  - removed or changed items invalidate provenance;
  - a File deleted mid-sync discards the result; a concurrent request is ignored;
  - the 2-minute throttle counts failed attempts, and Sync now bypasses it.
- **`ProjectService` guards**: every listed mutation refused on a linked File;
  `RenameFile` and `DeleteFile` allowed; deleting a linked File never calls the Drive
  client.
- **Layout safety**: the reconciler and `FolderIdentityBackfill` leave linked Files and
  their groups untouched and never defer the library because of them.
- **Migration 0014**: applies over a database seeded at version 13; existing rows read
  back unchanged.
- **Repositories**: the new columns round-trip through all three resource column lists;
  search finds exported text.
- **Desktop**:
  - linked-mode affordances hidden; badge, status line, and Sync now disabled while
    running;
  - each status sentence;
  - the Settings connect/cancel/disconnect states, and disabled when
    `IsAvailable` is false;
  - the New File flyout's not-connected path and bad-link path.
- **Gates**: both full suites, `-warnaserror`, and `dotnet format --verify-no-changes`.
- **Live check** (manual, after Appendix A):
  1. Connect, and link NASA Spaceapp 2026; see both docs. Ask a project question using a
     word that appears only in "Track Ideas", and get it cited.
  2. Go offline and confirm the "couldn't reach" line, with the list kept.
  3. In a test folder of the user's own (not the teammate's folder): add, rename, and
     remove a doc and a subfolder, and confirm each sync.
  4. Disconnect and confirm the not-connected line.
  5. Then `.\bb install` to update the installed app; its installer backs up the
     database first.

## Known limitations

- PDFs and Word files in Drive are searchable by title and path only until project 2.
- Sheets contribute their first tab only (a limit of Drive's export).
- A sync shows changes only when the File is opened or Sync now is pressed.
- One Google account per profile.
- Windows-only connection until a macOS secret protector exists.

## Appendix A — one-time Google setup (for the user)

About 10 minutes, in the browser, signed in to the Google account that can see the
folder.

1. Go to <https://console.cloud.google.com/>, accept the terms if asked, and create a
   project named **BeBoosted**.
2. **APIs & Services → Library**: search for **Google Drive API** and click **Enable**.
3. **Google Auth Platform → Branding** (or "OAuth consent screen"): app name
   **BeBoosted**, your email as the support and developer contact. If publishing later
   asks for a homepage and privacy-policy URL, any page you control will do.
4. **Audience**: user type **External**. Add your own address under **Test users**, then
   click **Publish app** and confirm. Publishing avoids the 7-day sign-in expiry; it does
   not make anything public, and nobody else can use the client unless you share its ID.
5. **Data access**: add the scope `https://www.googleapis.com/auth/drive.readonly`.
6. **Clients → Create client**: application type **Desktop app**, name **BeBoosted
   desktop**. Copy the **Client ID** and **Client secret**.
7. In BeBoosted, **Settings → Google Drive**: paste both, click **Connect**, and approve in
   the browser. On "Google hasn't verified this app", choose **Advanced → Go to BeBoosted
   (unsafe)**; this is your own app.

## Sources

- Google OAuth 2.0 overview (refresh-token expiry, desktop clients):
  <https://developers.google.com/identity/protocols/oauth2>
- Installed-app flow (loopback, PKCE, optional client secret):
  <https://developers.google.com/identity/protocols/oauth2/native-app>
- Drive scopes and their classification:
  <https://developers.google.com/workspace/drive/api/guides/api-specific-auth>
- Export formats: <https://developers.google.com/workspace/drive/api/guides/ref-export-formats>
- Desktop Google Picker (`drive.file`):
  <https://developers.google.com/workspace/drive/picker/guides/desktop-mobile-picker>
- Personal-use publishing of an unverified client (rclone):
  <https://rclone.org/drive/>
