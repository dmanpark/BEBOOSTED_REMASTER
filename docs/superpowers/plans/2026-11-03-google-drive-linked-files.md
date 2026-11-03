# Google Drive Linked Files Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A project File that mirrors one Google Drive folder, read-only, kept current, with
each Google-native document's text stored in the existing search index.

**Architecture:** Drive items are ordinary `ResourceKind.Link` rows, so search, citations,
provenance, and "Open in browser" work unchanged. Drive subfolders are ordinary groups, and
the File, its groups, and its items each carry nullable Drive metadata (migration 0014). A
pure planner diffs the stored mirror against a fetched Drive tree, and the sync service
applies the plan in one transaction. BeBoosted's own small REST client and an installed-app
OAuth flow (PKCE plus a loopback receiver) talk to Google, and the tokens are protected by
the existing `ISecretProtector`.

**Tech Stack:** C# / .NET 10, Avalonia 12, CommunityToolkit.Mvvm, SQLite
(Microsoft.Data.Sqlite), xUnit v3, Avalonia.Headless. No new NuGet packages.

**Spec:** `docs/superpowers/specs/2026-11-03-google-drive-linked-files-design.md`

## Global Constraints

- Scope requested: exactly `https://www.googleapis.com/auth/drive.readonly`. Nothing ever writes to Drive.
- Nothing in an existing profile changes unless the user connects Drive and links a folder.
- No new NuGet packages.
- Never register a second `HttpClient` singleton; Drive uses its own `GoogleDriveHttp` wrapper with a 30 s timeout.
- Ollama's shared `HttpClient` keeps its 60 s timeout.
- No test contacts Google. HTTP is faked with a `StubHandler`. The loopback receiver is tested against `127.0.0.1` only.
- Catch filters on network paths use `when (!cancellationToken.IsCancellationRequested)`, never `is not OperationCanceledException`, because an `HttpClient` timeout surfaces as `TaskCanceledException`.
- Raw exception text is never shown to the user. Details go to the log.
- The Drive sync path never uses `ConfigureAwait(false)`, so a sync started on the UI thread resumes there for every repository write, folder reservation, and `Refresh()`.
- Every repository write and `ReserveFolderSegment` call happens on the UI thread, one at a time.
- Linked Files, and the groups they own, always hold a non-empty reserved folder segment.
- Drive items have `stored_path` NULL. `index_text` is written only through `SetIndexText`.
- Drive items are updated in place by Drive id, so `ResourceId` stays stable across syncs.
- `Rehydrate` methods take the new Drive argument with **no default value**.
- Every new resource column appears in all three of `SqliteResourceRepository`'s `Columns`, `Update`, and `SearchInProject`, and in both test doubles' `Clone` helpers.
- Stored text cap: `1_048_576` characters per item, cut at the last line break at or before the cap (a hard cut if there is none).
- Open-throttle: 2 minutes, measured from the later of `LastSyncedAt` and `ProblemAt`. Sync now ignores it.
- Settings keys: `drive.google.clientId`, `drive.google.clientSecret` (protected), `drive.google.refreshToken` (protected), `drive.google.account`, and `drive.google.signInExpired`.
- Refusal copy for every mutation on a linked File: `This File mirrors a Google Drive folder, so its contents can only change in Drive.`
- Drive connection is unavailable when `ISecretProtector.IsAvailable` is false.
- Gates before every commit of a task: that task's tests green and `dotnet build BeBoosted.slnx -warnaserror` clean. The final task adds both full suites and `dotnet format BeBoosted.slnx --verify-no-changes`.

## Review Focus

1. **The user leaves the File, or opens another, while a sync is still running.** The sync
   finishes and applies to *its* File, and the open screen shows the right File without
   crashing. Pinned in Task 12, `SyncFinishingAfterNavigatingAway_DoesNotTouchTheNewFile`.
2. **The user renames the linked File in BeBoosted.** The next sync must not reset the title
   to the Drive folder's name. Pinned in Task 7, `Sync_KeepsTheBeBoostedTitleOfTheFile`.
3. **Two top-level subfolders share a name, or a name is unsafe for a folder** (`Q1/Q2: notes?`).
   Each still becomes its own group, keyed by Drive id. The title is kept verbatim and the
   segment is sanitized and unique. Pinned in Task 7,
   `Sync_DuplicateAndUnsafeSubfolderNames_BecomeDistinctGroups`.
4. **Google omits `webViewLink` on an item.** It still gets a working URL,
   `https://drive.google.com/open?id={id}`, and the listing does not fail. Pinned in Task 9,
   `ListChildren_MissingWebViewLink_FallsBackToOpenUrl`.
5. **The user presses Cancel (or closes the tab), then presses Connect again.** The second
   attempt works, and the first one's loopback port is released. Pinned in Task 8,
   `Authorize_CancelledThenRetried_SecondAttemptSucceeds`.

---

## File map

| Path | Responsibility |
|---|---|
| `src/BeBoosted.Domain/Projects/DriveLink.cs` (new) | `DriveSyncProblem`, `DriveLink`, `DriveItem` value types |
| `src/BeBoosted.Domain/Projects/ProjectFile.cs`, `Resource.cs`, `ResourceGroup.cs` | Nullable Drive state, factories, sync bookkeeping |
| `src/BeBoosted.Infrastructure/Persistence/Migrations/0014_drive_linked_files.sql` (new) | Additive columns and partial unique indexes |
| `src/BeBoosted.Infrastructure/Projects/SqliteProjectRepositories.cs` | Read/write the new columns |
| `src/BeBoosted.Application/Projects/ProjectService.cs` | `CreateLinkedFile`, `GetFile`, linked-File guards |
| `src/BeBoosted.Application/Projects/ResourceLayoutReconciler.cs` | Skip linked Files |
| `src/BeBoosted.Application/Drive/*` (new) | Link parsing, types, index text, connection settings, client port, tree reader, planner, sync service, connection service |
| `src/BeBoosted.Infrastructure/Drive/*` (new) | `GoogleDriveHttp`, `Pkce`, `GoogleOAuth`, `LoopbackAuthorizationListener`, `GoogleDriveAuthorizer`, `GoogleDriveClient` |
| `src/BeBoosted.Infrastructure/ServiceCollectionExtensions.cs` | DI registrations |
| `src/BeBoosted.Desktop/Services/DriveServices.cs` (new) | DI aggregate handed to the Projects view models |
| `src/BeBoosted.Desktop/ViewModels/DriveSettingsViewModel.cs` (new), `SettingsViewModel.cs`, `Views/SettingsView.axaml` | Settings → Google Drive |
| `src/BeBoosted.Desktop/ViewModels/DriveStatusText.cs` (new) | Every status sentence |
| `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs`, `ProjectsViewModel.cs`, `ShellViewModel.cs`, `Views/ProjectsView.axaml(.cs)` | Linking flow, badge, navigation to Settings |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs`, `ResourceGroupViewModel.cs`, `Views/ProjectsView.axaml` | Linked mode |

---

### Task 1: Domain — Drive state on File, resource, and group

**Files:**
- Create: `src/BeBoosted.Domain/Projects/DriveLink.cs`
- Modify: `src/BeBoosted.Domain/Projects/ProjectFile.cs`, `Resource.cs`, `ResourceGroup.cs`
- Modify (call sites of `Rehydrate`, mechanical): `src/BeBoosted.Infrastructure/Projects/SqliteProjectRepositories.cs:215,392,536` (pass `null` for now; Task 2 maps the real columns), `src/BeBoosted.Application/Projects/ProjectService.cs:565`, `tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs:320,451,502` (pass the source object's `Drive` / `DriveFolderId`), and every test `Rehydrate` call (`grep -rn "Rehydrate(" tests`; pass `null`)
- Test: `tests/BeBoosted.Tests/Domain/DriveLinkedDomainTests.cs`

**Interfaces:**
- Produces:
  - `enum DriveSyncProblem { None = 0, NotConnected = 1, Unreachable = 2, SignInExpired = 3, NoAccess = 4, UnreadableReply = 5 }`
  - `sealed record DriveLink(string FolderId, DateTimeOffset? LastSyncedAt, DriveSyncProblem Problem, DateTimeOffset? ProblemAt)`
  - `sealed record DriveItem(string FileId, string MimeType, DateTimeOffset? ModifiedTime, string? Path)`
  - `ProjectFile`: `DriveLink? Drive`, `bool IsLinked`, `static ProjectFile CreateLinked(ProjectId projectId, string title, string driveFolderId, DateTimeOffset now)`, `void RecordSyncSucceeded(DateTimeOffset now)`, `void RecordSyncFailed(DriveSyncProblem problem, DateTimeOffset now)`, `Rehydrate(..., string folderSegment, DriveLink? drive)`
  - `Resource`: `DriveItem? Drive`, `static Resource CreateFromDrive(ProjectFileId fileId, string title, string url, DriveItem drive, ResourceGroupId? groupId, DateTimeOffset now)`, `void UpdateFromDrive(string title, string url, DriveItem drive, ResourceGroupId? groupId, DateTimeOffset now)`, `Rehydrate(..., ResourceGroupId? groupId, DriveItem? drive)`
  - `ResourceGroup`: `string? DriveFolderId`, `static ResourceGroup CreateForDrive(ProjectFileId fileId, string title, int sortOrder, string driveFolderId, DateTimeOffset now)`, `Rehydrate(..., string folderSegment, string? driveFolderId)`

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void CreateLinked_IsLinkedWithNoSyncYet()
{   var f = ProjectFile.CreateLinked(projectId, "NASA Spaceapp 2026", "1Tzt", now);
    Assert.True(f.IsLinked); Assert.Equal(new DriveLink("1Tzt", null, DriveSyncProblem.None, null), f.Drive);
    Assert.Equal("", f.FolderSegment); }
[Fact] public void CreateLinked_BlankFolderId_Throws()   // DomainException
[Fact] public void RecordSyncSucceeded_SetsTimeAndClearsProblem()
{   f.RecordSyncFailed(DriveSyncProblem.Unreachable, t1); f.RecordSyncSucceeded(t2);
    Assert.Equal(t2, f.Drive!.LastSyncedAt); Assert.Equal(DriveSyncProblem.None, f.Drive.Problem); Assert.Null(f.Drive.ProblemAt); }
[Fact] public void RecordSyncFailed_KeepsLastSyncedAt()
{   f.RecordSyncSucceeded(t1); f.RecordSyncFailed(DriveSyncProblem.NoAccess, t2);
    Assert.Equal(t1, f.Drive!.LastSyncedAt); Assert.Equal((DriveSyncProblem.NoAccess, t2), (f.Drive.Problem, f.Drive.ProblemAt)); }
[Fact] public void RecordSync_OnAnOrdinaryFile_Throws()            // DomainException for both methods
[Fact] public void RecordSyncFailed_WithNone_Throws()               // DomainException
[Fact] public void SyncBookkeeping_DoesNotTouchModifiedAt()
[Fact] public void CreateFromDrive_IsALinkWithNoStoredPath()
{   var r = Resource.CreateFromDrive(fileId, "Track Ideas", "https://docs.google.com/x", item, null, now);
    Assert.Equal(ResourceKind.Link, r.Kind); Assert.Null(r.StoredPath); Assert.Equal(item, r.Drive); }
[Fact] public void UpdateFromDrive_ChangesInPlaceAndKeepsId()
[Fact] public void UpdateFromDrive_OnAnOrdinaryResource_Throws()
[Fact] public void CreateForDrive_CarriesTheFolderIdAndAnUnclaimedSegment()
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~DriveLinkedDomainTests"`
Expected: build failure, because `DriveLink` and the factories don't exist yet.

- [ ] **Step 3: Implement the value types, members, and factories above, then update every `Rehydrate` call site**

`RecordSync*` replace `Drive` with a `with` copy and don't touch `ModifiedAt`, because sync
bookkeeping is not a user edit. `UpdateFromDrive` validates the title the way `Rename` does,
then calls `Touch(now)`. `CreateFromDrive` validates a non-blank url and leaves
`IndexState` at `Pending`.

- [ ] **Step 4: Run the domain tests, then build the whole solution**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~Domain"` then `dotnet build BeBoosted.slnx -warnaserror`
Expected: PASS; 0 errors.

- [ ] **Step 5: Commit** — `feat: Drive state on File, resource, and group`

---

### Task 2: Persistence — migration 0014 and the new columns

**Files:**
- Create: `src/BeBoosted.Infrastructure/Persistence/Migrations/0014_drive_linked_files.sql` (exact SQL in the spec's Data model section)
- Modify: `src/BeBoosted.Infrastructure/Projects/SqliteProjectRepositories.cs`. Files: `Columns`, insert, `Update`, `Bind`, and `Map`. Resources: `Columns`, insert, `Update`, `Bind`, `SearchInProject`'s SELECT list, and `Map`. Groups: `Columns`, insert, `Update`, `Bind`, and `Map`.
- Test: `tests/BeBoosted.Tests/Persistence/DriveLinkedFilesMigrationTests.cs`, `tests/BeBoosted.Tests/Persistence/DriveColumnsRoundTripTests.cs`

**Interfaces:**
- Consumes: Task 1's types.
- Produces: persisted Drive state. Timestamps use ISO `"O"` with the invariant culture, like every other column. `drive_sync_problem` is stored as `(long)DriveSyncProblem`.

- [ ] **Step 1: Write the failing tests**

```csharp
// Migration (seed at version 13 the way ResourceGroupsMigrationTests does)
[Fact] public void Migration14_ExistingRowsReadBackUnchanged()   // a File, a group, a document, a link
{   ... Assert.Null(file.Drive); Assert.Null(group.DriveFolderId); Assert.Null(doc.Drive); }
[Fact] public void Migration14_DuplicateDriveItemInOneFile_IsRejected()   // SqliteException on 2nd insert, same (file_id, drive_file_id)
[Fact] public void Migration14_SameDriveItemInTwoFiles_IsAllowed()
// Round trip
[Fact] public void LinkedFile_RoundTripsItsDriveLink()            // CreateLinked → RecordSyncFailed → Update → GetById equals
[Fact] public void DriveItem_RoundTripsThroughAddAndUpdate()      // incl. null ModifiedTime and null Path
[Fact] public void DriveGroup_RoundTripsItsFolderId()
[Fact] public void SearchInProject_FindsDriveItemIndexTextAndReadsItsDriveColumns()
{   resources.SetIndexText(item.Id, "Track Ideas\nasteroid deflection");
    var hit = Assert.Single(resources.SearchInProject(projectId, "deflection")); Assert.Equal(item.Drive, hit.Drive); }
[Fact] public void Update_LeavesIndexTextAlone()                  // existing invariant, now with Drive columns
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~DriveLinkedFilesMigration|FullyQualifiedName~DriveColumnsRoundTrip"`
Expected: FAIL, because there is no migration 14 and the columns are unread.

- [ ] **Step 3: Add the migration and map the columns in all listed places**

Set the `Map` column ordinals by name order in each `Columns` constant. A File's
`DriveLink` is null when `drive_folder_id` is NULL.

- [ ] **Step 4: Run the persistence tests**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~Persistence"`
Expected: PASS, including the existing `ResourceGroupsCompositionTests` version-13 assertion.

- [ ] **Step 5: Commit** — `feat: migration 0014 persists Drive state`

---

### Task 3: ProjectService — create linked Files, refuse edits, keep the layout away

**Files:**
- Modify: `src/BeBoosted.Application/Projects/ProjectService.cs`, `src/BeBoosted.Application/Projects/ResourceLayoutReconciler.cs:45` (the per-File loop)
- Test: `tests/BeBoosted.Tests/Projects/LinkedFileGuardTests.cs`

**Interfaces:**
- Consumes: Task 1, Task 2.
- Produces:
  - `ProjectFile CreateLinkedFile(ProjectId projectId, string title, string driveFolderId)`, which reserves a segment exactly like `CreateFile`.
  - `ProjectFile? GetFile(ProjectFileId id)`.
  - A private `RequireUnlinked(ProjectFileId fileId)` that throws `DomainException("This File mirrors a Google Drive folder, so its contents can only change in Drive.")`.

- [ ] **Step 1: Write the failing tests** (use `ResourceGroupFixture` and `f.CreateService()`)

```csharp
[Fact] public void CreateLinkedFile_ReservesAFolderSegmentAndIsLinked()
[Theory] [MemberData(nameof(RefusedMutations))]   // CreateGroup, RenameGroup, MoveResourceToGroup, UngroupGroup, DeleteGroup,
public void EveryContentMutation_OnALinkedFile_IsRefused(string name, Action<ProjectService, LinkedSeed> act)
{   var e = Assert.Throws<DomainException>(() => act(service, seed));   // AddLink, AddNote, ImportFile, RenameResource,
    Assert.Equal(LinkedRefusal, e.Message); }                            // DeleteResource, UpdateNote
[Fact] public void RenameFile_OnALinkedFile_IsAllowed()
[Fact] public void DeleteFile_OnALinkedFile_RemovesItsRowsAndLeavesDiskAlone()   // no storage.Delete, provenance invalidated
[Fact] public void Reconcile_SkipsLinkedFiles()   // a linked File whose item row has a (forged) StoredPath is not moved
[Fact] public void Backfill_LeavesLinkedFilesAloneAndDefersNothing()   // FolderIdentityBackfill: Skipped == 0
```

`LinkedSeed` is a test-local record holding a linked File plus one Drive group and one Drive
item, written directly through the fixture's repositories. Sync doesn't exist yet.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~LinkedFileGuardTests"`
Expected: FAIL.

- [ ] **Step 3: Implement `CreateLinkedFile`, `GetFile`, and the guard at the top of each of the 11 methods, and add `if (file.IsLinked) continue;` in the reconciler's per-File loop**

Resource-scoped methods resolve the resource, then its `FileId`. Group-scoped methods
resolve the group, then its `FileId`.

- [ ] **Step 4: Run the Projects tests**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~Projects"`
Expected: PASS.

- [ ] **Step 5: Commit** — `feat: linked Files can be created and refuse every content edit`

---

### Task 4: Drive basics — link parsing, types, index text, connection settings

**Files:**
- Create: `src/BeBoosted.Application/Drive/DriveFolderLink.cs`, `DriveTypes.cs`, `DriveIndexText.cs`, `DriveConnection.cs`
- Modify: `src/BeBoosted.Application/Settings/SettingKeys.cs` (the five keys in Global Constraints, named `DriveClientId`, `DriveClientSecret`, `DriveRefreshToken`, `DriveAccount`, `DriveSignInExpired`)
- Test: `tests/BeBoosted.Tests/Drive/DriveBasicsTests.cs`

**Interfaces:**
- Produces (namespace `BeBoosted.Application.Drive`):
  - `static string? DriveFolderLink.TryParse(string? text)`
  - `DriveTypes`: constants `Folder = "application/vnd.google-apps.folder"`, `Shortcut = "application/vnd.google-apps.shortcut"`, `Doc = "application/vnd.google-apps.document"`, `Sheet = "application/vnd.google-apps.spreadsheet"`, `Slides = "application/vnd.google-apps.presentation"`; `static string LabelFor(string mimeType)`; `static string? ExportMimeFor(string mimeType)`.
  - `DriveIndexText`: `const int MaxTextLength = 1_048_576`; `static string Build(string title, string? path, string? text)`, which joins the non-null parts with `\n` and caps `text` first; `static string Cap(string text)`.
  - `DriveConnection(ISettingsStore store)`:
    - `string? ClientId`, `string? ProtectedClientSecret`, `string? ProtectedRefreshToken`, `string? AccountEmail`. Each `get`/`set` stores and removes the way `CaptureModelSettings.ProtectedClaudeKey` does.
    - `bool SignInExpired`.
    - `bool IsConnected => ProtectedRefreshToken is not null`.
    - `void Clear(bool signInExpired)`, which removes the token and account and sets the flag, but keeps the client id and secret.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("https://drive.google.com/drive/folders/1TztDxLbDeEKwPFz0wxkh-op9WavGTore", "1TztDxLbDeEKwPFz0wxkh-op9WavGTore")]
[InlineData("https://drive.google.com/drive/u/0/folders/1Tzt_x-9?usp=sharing", "1Tzt_x-9")]
[InlineData("https://drive.google.com/open?id=1Tzt_x-9", "1Tzt_x-9")]
[InlineData("  1TztDxLbDeEKwPFz0wxkh-op9WavGTore  ", "1TztDxLbDeEKwPFz0wxkh-op9WavGTore")]
public void TryParse_AcceptedForms(string text, string id)
[Theory]
[InlineData("https://docs.google.com/document/d/1uL6/edit")] [InlineData("https://example.com/folders/1Tzt")]
[InlineData("")] [InlineData("not a link")] [InlineData("https://drive.google.com/drive/my-drive")]
public void TryParse_Rejects(string text)                 // bare ids must match ^[A-Za-z0-9_-]{10,}$
[Theory]
[InlineData(DriveTypes.Doc, "Google Doc")] [InlineData(DriveTypes.Sheet, "Google Sheet")]
[InlineData(DriveTypes.Slides, "Google Slides")] [InlineData("application/pdf", "PDF")]
[InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "Word document")]
[InlineData(DriveTypes.Folder, "Folder")] [InlineData(DriveTypes.Shortcut, "Shortcut")] [InlineData("image/png", "File")]
public void LabelFor(string mime, string label)
[Fact] public void ExportMimeFor_DocsAndSlidesAsPlainText_SheetsAsCsv_OthersNull()
[Fact] public void Cap_CutsAtTheLastLineBreakAtOrBeforeTheLimit()
[Fact] public void Cap_WithNoLineBreak_CutsHard()           // length == MaxTextLength
[Fact] public void Build_JoinsTitlePathAndText_SkippingNulls()
[Fact] public void Connection_StoresCiphertextOnlyAndClearKeepsTheClient()
[Fact] public void Connection_ClearMarksExpiry_AndSettingATokenClearsTheMark()
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~DriveBasicsTests"`
Expected: build failure.

- [ ] **Step 3: Implement the four types and the keys**

Setting `ProtectedRefreshToken` to a non-null value also removes `drive.google.signInExpired`.

- [ ] **Step 4: Run them**

Expected: PASS.

- [ ] **Step 5: Commit** — `feat: Drive link parsing, type labels, index text, and connection settings`

---

### Task 5: The client port and the tree reader

**Files:**
- Create: `src/BeBoosted.Application/Drive/IDriveClient.cs` (the port, `DriveEntry`, and `DriveClientException`), `src/BeBoosted.Application/Drive/DriveTreeReader.cs` (the reader, `DriveTree`, `DriveTreeFolder`, and `DriveTreeItem`)
- Test: `tests/BeBoosted.Tests/Drive/DriveTreeReaderTests.cs`, using a test-local `FakeDriveClient` in `tests/BeBoosted.Tests/Support/FakeDriveClient.cs`. It keeps a dictionary of folder id → children, plus per-id export text or a throw, and records calls.

**Interfaces:**
- Produces:
  - `interface IDriveClient`:
    - `Task<DriveEntry> GetItemAsync(string id, CancellationToken ct)`
    - `Task<IReadOnlyList<DriveEntry>> ListChildrenAsync(string folderId, CancellationToken ct)`, which returns every page
    - `Task<string> ExportTextAsync(string fileId, string exportMimeType, CancellationToken ct)`
    - `Task<string> GetAccountEmailAsync(CancellationToken ct)`
  - `sealed record DriveEntry(string Id, string Name, string MimeType, DateTimeOffset? ModifiedTime, string WebViewLink, string? ShortcutTargetId, string? ShortcutTargetMimeType)`
  - `sealed class DriveClientException(DriveSyncProblem problem, string message, Exception? inner = null) : Exception`, with a `DriveSyncProblem Problem` property
  - `static Task<DriveTree> DriveTreeReader.ReadAsync(IDriveClient client, string rootFolderId, CancellationToken ct)`
  - `sealed record DriveTree(IReadOnlyList<DriveTreeFolder> TopFolders, IReadOnlyList<DriveTreeItem> Items)`
  - `sealed record DriveTreeFolder(string FolderId, string Name)`, top-level subfolders only, in listing order
  - `sealed record DriveTreeItem(DriveEntry Entry, string? TopFolderId, string? Path)`. `Path` is the folder chain below the root joined with `" / "`, or null for items directly in the root.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task RootItems_AreLooseWithNoPath()
[Fact] public async Task TopLevelSubfolder_BecomesATopFolder_AndItsChildrenPointAtIt()   // Path == "Research"
[Fact] public async Task DeeperItems_FoldIntoTheirTopFolderWithTheFullPath()             // TopFolderId == research, Path == "Research / Notes"
[Fact] public async Task EmptySubfolder_IsStillATopFolder()
[Fact] public async Task FolderShortcut_IsAnItemAndIsNotDescended()                     // no ListChildren call for its target
[Fact] public async Task FileShortcut_IsAnItem()
[Fact] public async Task Cycle_Terminates()                                              // A → B → A via a second parent
[Fact] public async Task ItemUnderTwoParents_IsKeptOnceAtItsFirstBreadthFirstPlace()
[Fact] public async Task ListFailure_Propagates()                                        // DriveClientException(Unreachable) surfaces
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~DriveTreeReaderTests"`
Expected: build failure.

- [ ] **Step 3: Implement the port types and `ReadAsync` as a breadth-first walk with a visited set of folder ids and a seen set of item ids**

Real folders (mime `DriveTypes.Folder`) are descended into. Everything else, including
folder shortcuts, is an item. No `ConfigureAwait(false)`.

- [ ] **Step 4: Run them**

Expected: PASS.

- [ ] **Step 5: Commit** — `feat: Drive client port and breadth-first tree reader`

---

### Task 6: DriveSyncPlanner — the pure diff

**Files:**
- Create: `src/BeBoosted.Application/Drive/DriveSyncPlanner.cs` (the planner and the plan records)
- Test: `tests/BeBoosted.Tests/Drive/DriveSyncPlannerTests.cs`

**Interfaces:**
- Consumes: Tasks 1, 4, and 5.
- Produces:
  - `static IReadOnlyList<DriveTreeItem> NeedsExport(IReadOnlyList<Resource> existing, DriveTree tree)`. These are Google-native items (`ExportMimeFor != null`) that are new, whose stored `ModifiedTime` is null or differs, or whose title or path changed.
  - `static DriveSyncPlan Plan(IReadOnlyList<ResourceGroup> groups, IReadOnlyList<Resource> resources, DriveTree tree, IReadOnlyDictionary<string, string> exportedTexts)`
  - `sealed record DriveSyncPlan(IReadOnlyList<PlannedGroup> GroupsToAdd, IReadOnlyList<GroupChange> GroupsToChange, IReadOnlyList<ResourceGroupId> GroupsToRemove, IReadOnlyList<PlannedItem> ItemsToAdd, IReadOnlyList<ItemChange> ItemsToChange, IReadOnlyList<ResourceId> ItemsToRemove)`, plus `bool IsEmpty`
  - `sealed record PlannedGroup(string DriveFolderId, string Title, int SortOrder)`
  - `sealed record GroupChange(ResourceGroup Group, string Title, int SortOrder)`
  - `sealed record PlannedItem(string Title, string Url, DriveItem Drive, string? TopFolderId, string IndexText)`
  - `sealed record ItemChange(Resource Resource, string Title, string Url, DriveItem Drive, string? TopFolderId, string? IndexText)`, where a null `IndexText` means "keep the stored text"

Rules:
- Group `SortOrder` is the index of the top folder after an ordinal-ignore-case sort by name, then by folder id.
- A group change is emitted only when the title or order differs.
- `Url` is the entry's `WebViewLink`.
- An exported text present in `exportedTexts` becomes `IndexText = DriveIndexText.Build(name, path, text)`, and the item takes the entry's `ModifiedTime`.
- A native item that needed export but has no text keeps its stored `ModifiedTime`, or null for a new item. A new item gets `IndexText = Build(name, path, null)`. A changed item gets `IndexText = null`.
- Non-native items get `ModifiedTime` from the entry. Their `IndexText` is `Build(name, path, null)` when new or when the title or path changed, and null otherwise.
- An `ItemChange` is emitted only when something stored would differ.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void EmptyMirror_AddsEveryGroupAndItem()
[Fact] public void UnchangedTree_ProducesAnEmptyPlan()
[Fact] public void RenamedDoc_ChangesInPlace_KeepingTheResource()          // ItemChange.Resource.Id == existing id
[Fact] public void MovedDoc_ChangesTopFolderAndPath()
[Fact] public void RemovedDoc_IsRemoved()
[Fact] public void RemovedSubfolder_RemovesItsGroup()
[Fact] public void RenamedSubfolder_ChangesTheGroupTitleOnly()
[Fact] public void GroupsSortByName_DuplicatesByFolderId()
[Fact] public void NewDocWithText_IndexesTitlePathAndText()
[Fact] public void NewDocWhoseExportFailed_HasNullModifiedTimeAndTitleOnlyText()
[Fact] public void ChangedDocWhoseExportFailed_KeepsItsModifiedTimeAndText()  // IndexText null, Drive.ModifiedTime == stored
[Fact] public void NeedsExport_SkipsUnchangedNativeItemsAndAllNonNativeItems()
[Fact] public void NeedsExport_RetriesAnItemWhoseLastExportFailed()        // stored ModifiedTime null
[Fact] public void Pdf_IsIndexedByTitleAndPathOnly()
```

- [ ] **Step 2: Run them and see them fail**, then **Step 3: implement**, then **Step 4: run them** with `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~DriveSyncPlannerTests"` and expect PASS.

- [ ] **Step 5: Commit** — `feat: pure Drive sync planner`

---

### Task 7: DriveSyncService — fetch, plan, apply, record

**Files:**
- Create: `src/BeBoosted.Application/Drive/DriveSyncService.cs`
- Test: `tests/BeBoosted.Tests/Drive/DriveSyncServiceTests.cs` (`ResourceGroupFixture`, which is also the `IClock`; `FakeDriveClient`; `RecordingProvenanceInvalidator` as a test-local double)

**Interfaces:**
- Consumes: Tasks 1–6.
- Produces:
  - `DriveSyncService(IDriveClient client, DriveConnection connection, IProjectRepository projects, IProjectFileRepository files, IResourceRepository resources, IResourceGroupRepository groups, IProjectMutations mutations, IResourceStorage storage, IClock clock, IProvenanceInvalidator? invalidator = null)`
  - `static readonly TimeSpan OpenThrottle = TimeSpan.FromMinutes(2)`
  - `Task<DriveSyncOutcome> SyncAsync(ProjectFileId fileId, bool force, CancellationToken ct)`
  - `bool IsSyncing(ProjectFileId fileId)`
  - `enum DriveSyncOutcome { Synced, Throttled, AlreadyRunning, Failed, FileGone }`

Sequence (spec "Sync, stated precisely"):
1. Load the File. If it's missing or not linked, return `FileGone`.
2. If it's already running, return `AlreadyRunning`. If `!force` and within `OpenThrottle` of `max(LastSyncedAt, ProblemAt)`, return `Throttled`.
3. If `!connection.IsConnected`, record `NotConnected` and return `Failed`.
4. `DriveTreeReader.ReadAsync`. A `DriveClientException` records its `Problem` and returns `Failed`, with nothing applied.
5. Export each `NeedsExport` item. A `DriveClientException` for one item skips it.
6. `Plan` from fresh reads.
7. In `mutations.Execute`:
   - Re-read the File. If it's gone or the folder id changed, return `FileGone` without writing.
   - Reserve a segment for each new group with `storage.ReserveFolderSegment(ResourceLayout.FolderFor(project, file), ResourceLayout.Sanitize(title, group.Id.ToString()), siblingSegments)`. Add the groups, apply the changes, and remove items, then groups.
   - Add or update items, resolving `TopFolderId` to group ids.
   - `SetIndexText` for every non-null `IndexText`, then `MarkIndexed`.
   - `file.RecordSyncSucceeded(clock.Now)` and `Update`.
8. After commit, call `InvalidateForResource` for removed items and for changes with a non-null `IndexText`. Each call goes through its own try/catch.

The service never changes `file.Title`. `IsSyncing` is cleared in a `finally`. Only
`DriveClientException` is caught; anything else propagates.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task FirstSync_MirrorsTheFolder()        // 2 docs + 1 subfolder: items are Links with Drive set, StoredPath null; group has a segment on disk
[Fact] public async Task Sync_IsSearchableByExportedText()   // f.Resources.SearchInProject(project, "deflection") finds "Track Ideas"
[Fact] public async Task SecondSync_UpdatesInPlace_IdsStable()
[Fact] public async Task FailedListing_AppliesNothingAndRecordsTheProblem()
{   // first sync ok; then client throws Unreachable on ListChildren; add a doc to the fake
    Assert.Equal(DriveSyncOutcome.Failed, outcome);
    Assert.Equal(before, f.Resources.GetForFile(fileId).Select(r => r.Id));
    var file = f.Files.GetById(fileId)!; Assert.Equal((DriveSyncProblem.Unreachable, f.Now), (file.Drive!.Problem, file.Drive.ProblemAt)); }
[Fact] public async Task OneFailedExport_KeepsOldTextAndRecordsNoProblem()
[Fact] public async Task UnchangedItem_IsNotExportedAgain()   // FakeDriveClient.ExportCalls
[Fact] public async Task RemovedAndChangedItems_InvalidateProvenance()
[Fact] public async Task NotConnected_RecordsNotConnected()
[Fact] public async Task Throttle_CountsFailedAttempts_AndForceBypassesIt()
[Fact] public async Task ConcurrentRequest_ReturnsAlreadyRunning()      // FakeDriveClient gate: a TaskCompletionSource held open
[Fact] public async Task FileDeletedMidSync_DiscardsTheResult()         // delete via service while the gate is held, then release
[Fact] public async Task Sync_KeepsTheBeBoostedTitleOfTheFile()         // Review Focus 2
[Fact] public async Task Sync_DuplicateAndUnsafeSubfolderNames_BecomeDistinctGroups()   // Review Focus 3: two "Notes" + "Q1/Q2: notes?"
{   var gs = f.Groups.GetForFile(fileId);
    Assert.Equal(3, gs.Select(g => g.FolderSegment).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    Assert.Contains(gs, g => g.Title == "Q1/Q2: notes?"); Assert.All(gs, g => Assert.True(Directory.Exists(f.Storage.ResolvePath(...)))); }
[Fact] public async Task Reconcile_AfterSync_MovesNothing()             // f.Reconciler().Reconcile() == 0
```

- [ ] **Step 2: Run them and see them fail**, then **Step 3: implement**, then **Step 4: run them** with `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~DriveSyncServiceTests"` and expect PASS.

- [ ] **Step 5: Commit** — `feat: Drive sync service applies a folder mirror in one transaction`

---

### Task 8: Sign-in — PKCE, OAuth, loopback receiver, authorizer, connection service

**Files:**
- Create: `src/BeBoosted.Infrastructure/Drive/GoogleDriveHttp.cs`, `Pkce.cs`, `GoogleOAuth.cs`, `LoopbackAuthorizationListener.cs`, `GoogleDriveAuthorizer.cs`
- Create: `src/BeBoosted.Application/Drive/IDriveAuthorizer.cs`, `src/BeBoosted.Application/Drive/DriveConnectionService.cs`
- Test: `tests/BeBoosted.Tests/Drive/GoogleOAuthTests.cs`, `LoopbackAuthorizationListenerTests.cs`, `DriveConnectionServiceTests.cs`

**Interfaces:**
- Produces:
  - `GoogleDriveHttp(HttpMessageHandler? handler = null)`, with `static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30)` and `HttpClient Client`.
  - `Pkce`: `static (string Verifier, string Challenge) Create()` and `static string ChallengeFor(string verifier)`. The challenge is Base64Url(SHA256(ASCII verifier)) with no padding. The verifier is 64 random URL-safe characters.
  - `GoogleOAuth(GoogleDriveHttp http)`:
    - `const string Scope = "https://www.googleapis.com/auth/drive.readonly"`
    - `Uri BuildAuthorizationUri(string clientId, Uri redirectUri, string challenge, string state)`. It targets `https://accounts.google.com/o/oauth2/v2/auth` with `response_type=code`, `scope`, `code_challenge`, `code_challenge_method=S256`, `access_type=offline`, `prompt=consent`, and `state`.
    - `Task<GoogleTokens> ExchangeCodeAsync(string clientId, string clientSecret, string code, string verifier, Uri redirectUri, CancellationToken ct)`
    - `Task<GoogleAccessToken> RefreshAsync(string clientId, string clientSecret, string refreshToken, CancellationToken ct)`
    - `Task RevokeAsync(string token, CancellationToken ct)`
    - Token calls POST to `https://oauth2.googleapis.com/token` and revoke to `https://oauth2.googleapis.com/revoke`.
  - `sealed record GoogleTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt)` and `sealed record GoogleAccessToken(string Token, DateTimeOffset ExpiresAt)`.
  - `sealed class GoogleOAuthException(string? errorCode, int status) : Exception`. `errorCode` comes from the JSON `error` field.
  - `LoopbackAuthorizationListener : IDisposable`:
    - `static LoopbackAuthorizationListener Start()`, which uses a `TcpListener(IPAddress.Loopback, 0)`
    - `Uri RedirectUri`, which is `http://127.0.0.1:{port}/`
    - `Task<AuthorizationRedirect> WaitAsync(CancellationToken ct)`. It reads one request line per connection and answers every request with `200 text/html` and the body "You can close this tab and return to BeBoosted." It ignores any path other than `/`, and returns the first `/` request's query.
  - `sealed record AuthorizationRedirect(string? Code, string? State, string? Error)`.
  - `interface IDriveAuthorizer`:
    - `Task<string> AuthorizeAsync(string clientId, string clientSecret, Action<Uri> openBrowser, CancellationToken ct)`, which returns the refresh token
    - `Task RevokeAsync(string refreshToken, CancellationToken ct)`
  - `enum DriveConnectFailure { MissingClient, TimedOut, Denied, Rejected, Unreachable }` and `sealed class DriveConnectException(DriveConnectFailure failure) : Exception`.
  - `DriveConnectionService(DriveConnection connection, ISecretProtector protector, IDriveAuthorizer authorizer, IDriveClient client)`:
    - `static readonly TimeSpan AuthorizationTimeout = TimeSpan.FromMinutes(5)`
    - `bool IsAvailable`
    - `Task ConnectAsync(string clientId, string clientSecret, Action<Uri> openBrowser, CancellationToken ct)`
    - `Task DisconnectAsync(CancellationToken ct)`
    - An internal constructor overload takes a `TimeSpan authorizationTimeout` for tests.

`GoogleDriveAuthorizer` maps outcomes as follows:
- A redirect with `Error == "access_denied"` (or any other error) is `Denied`.
- A redirect whose state doesn't match is ignored, and the receiver keeps waiting.
- An exchange `invalid_client` or `unauthorized_client` is `Rejected`.
- `HttpRequestException`, or a timeout while `!ct.IsCancellationRequested`, is `Unreachable`.

`DriveConnectionService.ConnectAsync`:
1. Blank fields throw `MissingClient`.
2. Store the client id and the protected secret.
3. Authorize under a linked CTS that cancels after `AuthorizationTimeout`. Expiry of that CTS alone throws `TimedOut`. Cancellation by the caller propagates as `OperationCanceledException`.
4. Store the protected refresh token.
5. Call `client.GetAccountEmailAsync`, catching `DriveClientException` (the email stays null).

`DisconnectAsync` revokes on a best-effort basis (any exception except caller cancellation
is swallowed), then calls `connection.Clear(signInExpired: false)`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Pkce_ChallengeMatchesRfc7636Example()   // verifier "dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk" → "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM"
[Fact] public void AuthorizationUri_CarriesEveryRequiredParameter()
[Fact] public async Task Exchange_PostsCodeVerifierAndRedirect_AndReadsTokens()
[Fact] public async Task Refresh_InvalidGrant_ThrowsWithThatCode()
[Fact] public async Task Listener_ReturnsTheRootRedirect_IgnoringFavicon()   // real TcpClient to RedirectUri
[Fact] public async Task Listener_DisposeReleasesThePort()
[Fact] public async Task Authorize_StateMismatch_IsIgnoredUntilTheRealRedirect()
[Fact] public async Task Authorize_AccessDenied_IsDenied()
[Fact] public async Task Authorize_CancelledThenRetried_SecondAttemptSucceeds()   // Review Focus 5
[Fact] public async Task Connect_StoresOnlyCiphertext_AndTheAccount()
[Fact] public async Task Connect_TimesOut_AsTimedOut()                            // internal ctor with 50 ms
[Fact] public async Task Connect_CallerCancel_PropagatesAsCancellation()
[Fact] public async Task Connect_BlankFields_AreMissingClient()
[Fact] public async Task Disconnect_RevokesBestEffortAndClears()                  // revoke throws → still cleared
```

The authorizer tests drive the real listener by passing an `openBrowser` callback that
issues the redirect with `HttpClient` to the given `redirect_uri`, using a `StubHandler`
for Google's token endpoint.

- [ ] **Step 2: Run them and see them fail**, then **Step 3: implement**, then **Step 4: run them** with `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~GoogleOAuth|FullyQualifiedName~LoopbackAuthorization|FullyQualifiedName~DriveConnectionService"` and expect PASS.

- [ ] **Step 5: Commit** — `feat: Google sign-in with PKCE and a loopback receiver`

---

### Task 9: GoogleDriveClient and DI

**Files:**
- Create: `src/BeBoosted.Infrastructure/Drive/GoogleDriveClient.cs`
- Modify: `src/BeBoosted.Infrastructure/ServiceCollectionExtensions.cs`
- Test: `tests/BeBoosted.Tests/Drive/GoogleDriveClientTests.cs`, `tests/BeBoosted.Desktop.Tests/Composition/DriveRegistrationTests.cs`

**Interfaces:**
- Consumes: Tasks 4, 5, and 8.
- Produces: `GoogleDriveClient(GoogleDriveHttp http, GoogleOAuth oauth, DriveConnection connection, ISecretProtector protector, IClock clock, ILogger<GoogleDriveClient> logger) : IDriveClient`.

Request shape:
- The base URL is `https://www.googleapis.com/drive/v3/`.
- **List:** `files?q='{id}' in parents and trashed=false`, with `fields=nextPageToken,files(id,name,mimeType,modifiedTime,webViewLink,shortcutDetails(targetId,targetMimeType))`, `pageSize=1000`, `supportsAllDrives=true`, and `includeItemsFromAllDrives=true`. Follow `nextPageToken`.
- **Get:** `files/{id}?fields=id,name,mimeType,modifiedTime,webViewLink,shortcutDetails(targetId,targetMimeType)&supportsAllDrives=true`.
- **Export:** `files/{id}/export?mimeType=...`.
- **About:** `about?fields=user(emailAddress)`.
- Bearer token. The access token is cached in memory until `ExpiresAt - 60 s`.

Error mapping. Every failure leaves as `DriveClientException`, and each wrapped exception is
logged first.

| Condition | Mapped to |
|---|---|
| No client id, no token, or `TryUnprotect` returns null | `NotConnected` |
| Refresh `invalid_grant` | `connection.Clear(signInExpired: true)`, then `SignInExpired` |
| 401 | Refresh once and retry. A second 401 is `SignInExpired` |
| 403 with an error reason of `rateLimitExceeded` or `userRateLimitExceeded` | `Unreachable` |
| Any other 403, or a 404 | `NoAccess` |
| 429 or 5xx | `Unreachable` |
| `HttpRequestException`, or `TaskCanceledException` while `!ct.IsCancellationRequested` | `Unreachable` |
| `JsonException`, or a missing `id` / `name` / `mimeType` | `UnreadableReply` |

A missing `webViewLink` falls back to `https://drive.google.com/open?id={id}`.

DI registers the following as singletons: `GoogleDriveHttp`, `GoogleOAuth`, `DriveConnection`,
`IDriveClient → GoogleDriveClient`, `IDriveAuthorizer → GoogleDriveAuthorizer`,
`DriveConnectionService`, and `DriveSyncService`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task ListChildren_FollowsPagesAndSendsTheSharedDriveFlags()
[Fact] public async Task ListChildren_MissingWebViewLink_FallsBackToOpenUrl()      // Review Focus 4
[Fact] public async Task Export_SendsTheMimeTypeAndReturnsTheBody()
[Fact] public async Task AccessToken_IsCachedUntilNearExpiry()                       // one token POST for two list calls
[Fact] public async Task Status401_RefreshesOnceThenSucceeds()
[Theory] [InlineData(404, DriveSyncProblem.NoAccess)] [InlineData(403, DriveSyncProblem.NoAccess)]
[InlineData(429, DriveSyncProblem.Unreachable)] [InlineData(503, DriveSyncProblem.Unreachable)]
public async Task Status_MapsToProblem(int status, DriveSyncProblem expected)
[Fact] public async Task RateLimit403_IsUnreachable()
[Fact] public async Task Timeout_IsUnreachable_NotACrash()          // handler throws TaskCanceledException, caller token not cancelled
[Fact] public async Task GarbledJson_IsUnreadableReply()
[Fact] public async Task InvalidGrant_ClearsTheConnectionAndIsSignInExpired()   // connection.SignInExpired == true, IsConnected == false
[Fact] public async Task NoToken_IsNotConnected_WithoutAnyRequest()
// Desktop composition
[Fact] public void SharedHttpClient_StillHasOllamasTimeout()        // provider.GetRequiredService<HttpClient>().Timeout == OllamaCaptureModel.RequestTimeout
[Fact] public void DriveServices_Resolve()
```

- [ ] **Step 2: Run them and see them fail**, then **Step 3: implement**, then **Step 4: run them** with `dotnet test tests/BeBoosted.Tests --filter "FullyQualifiedName~GoogleDriveClientTests"` and `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~DriveRegistrationTests"`, and expect PASS.

- [ ] **Step 5: Commit** — `feat: Google Drive REST client and DI wiring`

---

### Task 10: Settings — the Google Drive section

**Files:**
- Create: `src/BeBoosted.Desktop/ViewModels/DriveSettingsViewModel.cs`
- Modify: `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs` (new primary-constructor parameter `DriveSettingsViewModel drive`, exposed as `public DriveSettingsViewModel Drive => drive;`; update the three `new SettingsViewModel(` sites), `src/BeBoosted.Desktop/App.axaml.cs` (`AddDesktopServices` registers `DriveSettingsViewModel`), `src/BeBoosted.Desktop/Views/SettingsView.axaml` (a section after the capture model block, following its `metaLabel` / `focusRing` / `PasswordChar="•"` pattern)
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/DriveSettingsViewModelTests.cs`

**Interfaces:**
- Consumes: Task 8's `DriveConnectionService` and `DriveConnectFailure`; Task 4's `DriveConnection`.
- Produces: `DriveSettingsViewModel(DriveConnectionService service, DriveConnection connection, IFileRevealService opener)`, with:
  - `ClientIdEntry` and `ClientSecretEntry`. `ClientIdEntry` is prefilled from the connection; the secret is never read back.
  - `IsAvailable`, `IsConnected`, `IsWaiting`, `StatusLine`.
  - `ConnectCommand` (async), `CancelCommand`, and `DisconnectCommand` (async).

Exact copy:

| State | `StatusLine` |
|---|---|
| Unavailable | `Google Drive connection is Windows-only for now.` |
| Waiting | `Waiting for your browser…` |
| Connected | `Connected as {email}` (or `Connected` when the email is null) |
| Not connected, never | empty |
| Not connected, expired | `Not connected — sign-in expired.` |
| `TimedOut` | `Connection timed out — try again.` |
| `Denied` | `Google didn't grant access — try again.` |
| `Rejected` | `Google rejected the Client ID or secret — check them and try again.` |
| `Unreachable` | `Couldn't reach Google — check your connection and try again.` |
| `MissingClient` | `Paste the Client ID and Client secret first.` |
| Cancel | Returns to the not-connected line with no error |

`openBrowser` is `opener.OpenUrl`. A `SqliteException` from persisting is caught and shown
as `That didn't save — try again.`

- [ ] **Step 1: Write the failing tests** (use a fake `IDriveAuthorizer` and `FakeDriveClient` behind a real `DriveConnectionService`, `InMemorySettingsStore`, and `ReversibleTestProtector`)

```csharp
[Fact] public async Task Connect_ShowsWaitingThenConnectedAs()
[Theory] [MemberData(nameof(Failures))] public async Task Connect_Failure_ShowsItsSentence(DriveConnectFailure failure, string line)
[Fact] public async Task Cancel_WhileWaiting_ReturnsToNotConnectedSilently()
[Fact] public async Task Disconnect_ClearsAndShowsNotConnected()
[Fact] public void ExpiredConnection_ShowsSignInExpired()
[Fact] public void Unavailable_DisablesConnect()
[Fact] public async Task Connect_OpensTheBrowserThroughTheOpener()      // FakeFileReveal.Opened contains accounts.google.com
```

- [ ] **Step 2: Run them and see them fail**, then **Step 3: implement the view model and the section**, then **Step 4: run them** with `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~DriveSettingsViewModelTests|FullyQualifiedName~CaptureModelSettingsUiTests"` and expect PASS.

- [ ] **Step 5: Commit** — `feat: Settings connects and disconnects Google Drive`

---

### Task 11: Linking a folder from a project

**Files:**
- Create: `src/BeBoosted.Desktop/Services/DriveServices.cs`, which is `public sealed record DriveServices(DriveConnection Connection, IDriveClient Client, DriveSyncService Sync)`, registered in `AddDesktopServices`
- Create: `src/BeBoosted.Desktop/ViewModels/DriveStatusText.cs`
- Modify: `src/BeBoosted.Desktop/ViewModels/ProjectsViewModel.cs` (new constructor parameter `DriveServices drive`; pass it to `ProjectDetailViewModel`; `public event Action? SettingsRequested` and `internal void RequestSettings()`); `src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs` (subscribe `Projects.SettingsRequested += () => Navigate(AppSection.Settings)`, the way it wires `NewTaskRequested`); `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs` (the `FolioCardViewModel` gains `IsLinked`); `src/BeBoosted.Desktop/Views/ProjectsView.axaml` (the New File flyout gains a "Link a Google Drive folder" block under "Create", and the File card gains a "Drive" badge bound to `IsLinked`); `ProjectsView.axaml.cs` (a click handler that awaits `TryLinkDriveFolderAsync` and closes the flyout on true); `tests/BeBoosted.Desktop.Tests/Support/TestDoubles.cs:786` (`TestShell.Create` builds `DriveServices` over a `FakeDriveClient` copied into the Desktop test project's Support folder and an `InMemorySettingsStore`)
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/DriveLinkingViewModelTests.cs`, `tests/BeBoosted.Desktop.Tests/ViewModels/DriveStatusTextTests.cs`

**Interfaces:**
- Consumes: Tasks 3, 4, 5, 7, and 9.
- Produces:
  - `ProjectDetailViewModel`: `NewDriveFolderLink`, `DriveLinkError`, `IsLinkingDrive`, `IsDriveConnected`, `Task<bool> TryLinkDriveFolderAsync()`, and `[RelayCommand] OpenDriveSettings()`, which calls `_owner.RequestSettings()`.
  - `static class DriveStatusText`:
    - `string For(DriveLink link, bool syncing, DateTimeOffset now)`
    - `string ForProblem(DriveSyncProblem problem, DateTimeOffset? lastSyncedAt, DateTimeOffset now)`, with the copy below

`TryLinkDriveFolderAsync`:
1. If not connected, `DriveLinkError = "Connect Google Drive in Settings first."` and return false.
2. If `TryParse` returns null, or `GetItemAsync` returns a non-folder, show `"That isn't a Google Drive folder link."`.
3. A `DriveClientException` shows `ForProblem(e.Problem, null, now)`.
4. Otherwise `CreateLinkedFile(Project.Id, entry.Name, id)` through `TryMutate(..., refresh: Refresh)`, then `_owner.OpenFile(id)`, and return true.

`IsLinkingDrive` is true during the await.

`DriveStatusText` copy uses the invariant culture. `{time}` is `h:mm tt` on the same local
day as `now`, and `MMM d` otherwise. When `lastSyncedAt` is null, the
` — showing the list from {time}` clause is dropped and the sentence ends with `.`.

| Condition | Sentence |
|---|---|
| Syncing | `Syncing…` |
| Never synced and no problem | `Not synced yet` |
| Synced under 1 min ago | `Synced just now` |
| Synced under 60 min ago | `Synced {n} min ago` |
| Synced earlier the same day | `Synced at {h:mm tt}` |
| Synced on an earlier day | `Synced {MMM d}` |
| `NotConnected` | `Not connected to Google Drive — connect in Settings.` |
| `Unreachable` | `Couldn't reach Google Drive — showing the list from {time}.` |
| `SignInExpired` | `Drive sign-in expired — reconnect in Settings.` |
| `NoAccess` | `You no longer have access to this folder, or it was deleted.` |
| `UnreadableReply` | `Google Drive sent a reply BeBoosted couldn't read — showing the list from {time}.` |

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public async Task Link_NotConnected_SaysConnectFirst_AndCreatesNothing()
[Fact] public async Task Link_BadText_SaysNotAFolderLink()
[Fact] public async Task Link_ADocNotAFolder_SaysNotAFolderLink()
[Fact] public async Task Link_Unreachable_ShowsTheProblemWithoutTime()   // "Couldn't reach Google Drive."
[Fact] public async Task Link_Success_CreatesALinkedFileNamedAfterTheFolderAndOpensIt()
[Fact] public void OpenDriveSettings_NavigatesTheShellToSettings()
[Fact] public void FileCard_ShowsTheDriveBadgeOnlyForLinkedFiles()
// DriveStatusText
[Theory] [MemberData(nameof(Cases))] public void For_EveryState(DriveLink link, bool syncing, DateTimeOffset now, string expected)
```

- [ ] **Step 2: Run them and see them fail**, then **Step 3: implement**, then **Step 4: run them** with `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~DriveLinking|FullyQualifiedName~DriveStatusText|FullyQualifiedName~ProjectsViewModelTests"` and expect PASS.

- [ ] **Step 5: Commit** — `feat: link a Google Drive folder as a new File`

---

### Task 12: The linked File screen

**Files:**
- Modify: `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs` (constructor gains a trailing `DriveSyncService? driveSync = null`; `ResourceRowViewModel` gains `TypeLabel`, `PathLabel`, and `IsEditable`); `src/BeBoosted.Desktop/ViewModels/ResourceGroupViewModel.cs` (`IsEditable`); `src/BeBoosted.Desktop/ViewModels/ProjectsViewModel.cs:164-170` (`OpenFile` passes `_drive.Sync` and starts `FileDetail.SyncOnOpenAsync()`); `src/BeBoosted.Desktop/Views/ProjectsView.axaml`:
  - header buttons at 497–571: `IsVisible="{Binding IsEditable}"`, plus a Drive badge, `DriveStatus`, and a "Sync now" button bound to `SyncNowCommand`
  - group Rename/Ungroup/Delete at 661–712, Move to at 60–83, and resource Rename / Remove from File at 858–877: `IsVisible="{Binding IsEditable}"`
  - the row meta line shows `TypeLabel` and, when not empty, `PathLabel`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/LinkedFileDetailTests.cs`, `tests/BeBoosted.Desktop.Tests/Ui/LinkedFileUiTests.cs`

**Interfaces:**
- Consumes: Tasks 7 and 11.
- Produces on `FileDetailViewModel`:
  - `bool IsLinked`, `bool IsEditable => !IsLinked`, `string DriveStatus`, `bool IsSyncing`
  - `IAsyncRelayCommand SyncNowCommand`, with CanExecute `!IsSyncing`
  - `Task SyncOnOpenAsync()`, which is a non-forced sync

The sync body:
1. Set `IsSyncing`.
2. `await driveSync.SyncAsync(File.Id, force, CancellationToken.None)`.
3. Then, **only if `_owner.FileDetail == this`**, reload `File = _service.GetFile(File.Id)` and `Refresh()`.
4. Recompute `DriveStatus`.

Any non-`DriveClientException` is logged with `Log.Error`, and `DriveStatus` becomes
`Sync failed unexpectedly — details are in the log.` The method never throws, so the
`OpenFile` fire-and-forget is safe.

For a resource with `Drive` set:
- `TypeLabel = DriveTypes.LabelFor(mime)`.
- `PathLabel = Drive.Path` when it contains `" / "`, otherwise empty.
- Ordinary resources keep today's meta line.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void LinkedFile_HidesEveryEditingAffordance()              // IsEditable false on file, every group and row
[Fact] public async Task OpeningALinkedFile_SyncsAndShowsItsItems()
[Fact] public async Task SyncNow_IsDisabledWhileSyncing()
[Fact] public async Task FailedSync_KeepsTheListAndShowsTheSentence()
[Fact] public async Task SyncFinishingAfterNavigatingAway_DoesNotTouchTheNewFile()   // Review Focus 1: open linked File A (gate held), open File B, release; B's rows unchanged, no throw
[Fact] public async Task UnexpectedSyncException_IsLoggedAndShown_NotThrown()
[Fact] public void DriveRow_ShowsTypeAndDeepPath()
[Fact] public void OrdinaryFile_IsUnchanged()                              // IsLinked false, IsEditable true, no DriveStatus
// Ui (AvaloniaFact)
[AvaloniaFact] public void LinkedFileHeader_ShowsBadgeStatusAndSyncNow_AndNoAddButtons()
[AvaloniaFact] public void LinkedRow_OpenInBrowser_OpensTheDriveUrl()      // FakeFileReveal.Opened
```

- [ ] **Step 2: Run them and see them fail**, then **Step 3: implement**, then **Step 4: run them** with `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~LinkedFile|FullyQualifiedName~FileDetailViewModelTests|FullyQualifiedName~ResourceGroups"` and expect PASS.

- [ ] **Step 5: Commit** — `feat: the linked File screen is a read-only, syncing mirror`

---

### Task 13: Gates, install, and the live check

**Files:**
- Create: `docs/superpowers/plans/2026-11-03-google-drive-linked-files-verification.md`, a record of the gate outputs and of each live-check step with its result
- Modify: `src/BeBoosted.Desktop/BeBoosted.Desktop.csproj` (`<Version>1.1.0</Version>`)

- [ ] **Step 1: Run the full gates**

Run: `dotnet build BeBoosted.slnx -warnaserror`, then `dotnet format BeBoosted.slnx --verify-no-changes`, then `dotnet test BeBoosted.slnx`
Expected: 0 errors; format exit 0; both suites `Failed: 0`. The Desktop suite still skips only its pre-existing opt-in tests.

- [ ] **Step 2: Do a disposable-profile startup check**

Run the Release build with `BEBOOSTED_DATA_DIR` set to a scratch copy of the live database. Confirm migration 14 applies (logged "Applied migration 14 drive_linked_files"), and that every existing project and File opens unchanged.

- [ ] **Step 3: Live check.** This is blocked until the user completes spec Appendix A, so don't fake it. Ask the user before each step that touches their account.

1. Connect, and link NASA Spaceapp 2026. Both docs appear.
2. Ask a project question using a word that appears only in "Track Ideas"; it is cited.
3. Go offline and Sync now. You see "Couldn't reach Google Drive — showing the list from …", and the list is kept.
4. In a folder the user owns, add, rename, and remove a doc and a subfolder, syncing after each change.
5. Disconnect. You see the not-connected line.

Record each result in the verification doc.

- [ ] **Step 4: Update the installed app**

Run: `.\bb install` (the user closes BeBoosted first, or the installer closes it)
Expected: setup exit 0, and a new `%LOCALAPPDATA%\BeBoosted\backups\<timestamp>\beboosted.db`.

- [ ] **Step 5: Commit** — `docs: verification record for Google Drive linked Files`, bump the version, and leave the merge to the user
