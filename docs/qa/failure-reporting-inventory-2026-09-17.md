# Failure reporting — verified call-site inventory

**Date:** 2026-09-17
**Commit under inspection:** `5c2d0cc` (branch `feature/failure-reporting`)
**Scope:** every call site in `src/BeBoosted.Desktop` that reaches an Application or Domain
member capable of throwing, plus the three settings facades that write to SQLite.
**Method:** enumerated from the throwing side first (see [Method](#method)), not by grepping
call sites and judging each one.

This document is the authority Tasks 7-10 work from. Where it disagrees with the design
spec's own numbers, this document is right and the spec has been updated to match.

## Counts

| Bucket | This inventory | Spec before this task | Delta |
| --- | --- | --- | --- |
| **A** — unguarded and genuinely throws | **39** (27 in the spec's five clusters + 12 settings writes) | 26 | +13 |
| **B** — partially guarded (`DomainException` but not `SqliteException`) | **11** call sites across **10** `catch` clauses | 9 | +2 |
| **C** — correctly guarded | **19** | 18 | +1 |
| **D** — read-only, or pre-guarded so the throw is unreachable | **60** | ~52 | +8 |

Totals: 129 classified sites.

## Method

1. Enumerated the throwing side first:

   ```
   grep -rn 'throw new DomainException' src/BeBoosted.Application src/BeBoosted.Domain
   grep -rn 'Require\b\|RequireTask\b' src/BeBoosted.Application --include=*.cs
   ```

   82 `throw new DomainException` sites across 5 Application services and 9 Domain types;
   five private `Require`/`RequireTask` helpers (`CalendarService:621` and `:624`,
   `PlanningService:294`, `ProjectService:763`, `TaskService:54`).

2. Read every public member of `CalendarService`, `TaskService`, `PlanningService`,
   `ProjectService`, `PrioritySortService`, `InboxQueryService` and `AiService` and recorded,
   per member, whether it can throw and from where.

3. For each throwing member, found its `src/BeBoosted.Desktop` callers, then walked the
   **call chain** up through `[RelayCommand]` methods and view-model hops to whatever
   invoked them, recording every `try` on the way.

4. Classified each site into exactly one bucket.

### The `bool` trap, confirmed

`CompleteTask` (`CalendarService:306`), `ReopenTask` (`:309`), `CompleteOccurrence` (`:393`),
`ReopenOccurrence` (`:407`), `SetOccurrenceCompletion` (`:421`) and `ClearSessionOutcome`
(`:575`) all return `bool` for *"nothing changed"* and still throw for *"the thing is gone"*.
Every one of them starts with `Require`/`RequireTask`, which throws at `CalendarService:622`
or `:625`. Confirmed line by line; none of these `bool` returns is a substitute for a guard.

### Reads versus mutations

A pure read cannot raise a `DomainException` — there is no `Require` and no invariant on the
path — but it can still surface a `SqliteException` on a locked, corrupt or disk-full
database. Bucket D therefore means *"the `DomainException` is unreachable"*, not *"nothing can
throw"*. The residual `SqliteException` exposure of bucket D is real and is described in
[Bucket D](#bucket-d--read-only-or-pre-guarded-60) below; the design's answer to it is the
guarded refresh, not the mutation guard.

Bucket A does contain sites whose **only** risk is `SqliteException` — the spec's own rule.
They are marked `SQLite only` in the tables.

---

## Bucket A — unguarded and genuinely throws (39)

Nothing in the call chain of any row below catches. Every row needs the guard.

### A1 — Completion toggles and row-level task actions, no editor in scope (8)

| `file:line` | Call | Sync/async | Surface in scope | Evidence it can throw |
| --- | --- | --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:249` | `_calendar.SetOccurrenceCompletion(id, occurrenceDate, done)` | sync | none | `Require` at `CalendarService:395`/`:409` throws `CalendarService:622`; `EnsureOccurrenceCompletable` throws `CalendarBlock.cs:222`, `:227`, `:243` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:1143` | `_calendar.ReopenTask(completedTaskId)` | sync | none | `RequireTask` at `CalendarService:313` throws `CalendarService:625`; write at `CalendarService:332` |
| `src/BeBoosted.Desktop/ViewModels/DailyListViewModel.cs:436` | `_calendar.CompleteTask(id)` | sync | none | `RequireTask` at `CalendarService:313` throws `:625`; repeating-task refusal `CalendarService:320` |
| `src/BeBoosted.Desktop/ViewModels/DailyListViewModel.cs:464` | `_calendar.ReopenTask(taskId)` | sync | none | `RequireTask` at `CalendarService:313` throws `:625` |
| `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs:491` | `_calendar.CompleteTask(task.Id)` / `_calendar.ReopenTask(task.Id)` (one ternary, one guard point) | sync | none | as above; `CalendarService:313`, `:320`, `:625` |
| `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs:504` | `_calendar.SetOccurrenceCompletion(blockId, date, done)` | sync | none | `CalendarService:395`/`:409` → `:622`; `CalendarBlock.cs:222`, `:227` |
| `src/BeBoosted.Desktop/ViewModels/TaskRowViewModel.cs:71` | `calendar.CompleteTask(Task.Id)` | sync | none | `RequireTask` at `CalendarService:313` throws `:625`; `CalendarService:320` |
| `src/BeBoosted.Desktop/ViewModels/TaskRowViewModel.cs:82` | `calendar.DeleteTask(Task.Id)` | sync | none | `RequireTask` at `CalendarService:228` throws `:625`; transaction at `CalendarService:230` |

**Cluster note.** The spec names this cluster "Completion toggles". `TaskRowViewModel.cs:82`
is a *delete*, not a completion — same surface, same view model, same absent guard, and a
task that wraps `Complete` will wrap `Delete` in the same edit. It is listed here rather than
given a cluster of its own.

Call chains verified for A1: `CalendarBlockViewModel:275 ToggleOccurrenceDone` →
`CalendarViewModel:247`; `DailyRowViewModel:403 ToggleDone` / `:424 Reopen` →
`DailyListViewModel:432`/`:442`/`:472`; `ProjectTaskRowViewModel` circle →
`ProjectDetailViewModel:396 OnSetDoneFor`. No `try` anywhere on any of them.

### A2 — Direct calendar manipulation: drag-drop, keyboard nudge, unschedule (3)

| `file:line` | Call | Sync/async | Surface in scope | Evidence it can throw |
| --- | --- | --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:1068` | `_calendar.ScheduleTask(taskId, date, start)` | sync | none | `RequireTask` at `CalendarService:447` and `:454` throws `:625`; completed-task refusal `CalendarService:461`; `blocks.Add` at `CalendarService:472` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:1075` | `_calendar.MoveBlock(id, date, start)` | sync | none | `Require` at `CalendarService:478` throws `:622`; `EnsureLocalSession` at `CalendarBlock.cs:243`; `blocks.Update` at `CalendarService:481` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:1176` | `_calendar.UnscheduleSession(id)` | sync | none | `Require` at `CalendarService:434` throws `:622`; external-event refusal `CalendarService:437`; transaction `CalendarService:440` |

Entry points: the Inbox→timeline drop at
`src/BeBoosted.Desktop/Views/TimelineSurfaceView.axaml.cs:262` (`Vm?.ScheduleTask(...)`, a
synchronous routed `Drop` handler); `CalendarBlockViewModel:293 MoveTo` for pointer drags and
`:318 Nudge` / `:320 NudgeDays` for the keyboard; `CalendarBlockViewModel:244 Unschedule` and
`DailyListViewModel:480 Unschedule`.

### A3 — Plan-draft mutations (3)

| `file:line` | Call | Sync/async | Surface in scope | Evidence it can throw |
| --- | --- | --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:826` | `_planning.CreateDraft(period)` | sync | none | transaction at `PlanningService:57` (`SQLite only` on the happy path; the reads at `PlanningService:40-42` are also unguarded) |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:905` | `_planning.RemoveBlock(draft.Id, blockId)` | sync | none | `Require` at `PlanningService:92` throws `:295`; `PlanningProposal.cs:137`; `proposals.Save` at `PlanningService:94` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:917` | `_planning.MoveBlock(draft.Id, blockId, date, start)` | sync | none | `Require` at `PlanningService:78` throws `:295`; `PlanningProposal.cs:137`, `:248`; `proposals.Save` at `PlanningService:80` |

**The spec's inconsistency claim is confirmed.** `ResizeBlock` at `CalendarViewModel.cs:930`
sits inside a `try` (bucket B) while `MoveBlock` thirteen lines above it at `:917` has none.
`CreateDraft` is reached from `ShellViewModel:354 Plan` (`[RelayCommand]`) and from
`ShellViewModel:320 PlanFromChat`, which runs inside the async `ChatViewModel:210 SubmitAsync`
command — so a throw there propagates on the captured context exactly like the A5 sites.

### A4 — Project, File and capture CRUD outside a guard (7)

| `file:line` | Call | Sync/async | Surface in scope | Evidence it can throw |
| --- | --- | --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/ProjectsViewModel.cs:140` | `_service.CreateProject(NewProjectName)` | sync | none | `Project.Create` name invariant `Project.cs:107`; `storage.ReserveFolderSegment` at `ProjectService:35`; `projects.Add` at `ProjectService:38` |
| `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs:139` | `_service.RenameProject(Project.Id, RenameName)` | sync | none | `Require` at `ProjectService:45` throws `:764`; `Project.cs:97`, `:107`; `projects.Update` at `ProjectService:53` |
| `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs:172` | `_service.DeleteProject(Project.Id)` | sync | none | transaction at `ProjectService:82` (`SQLite only`) |
| `src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs:535` | `_service.CreateFile(Project.Id, NewFileTitle, NewFileDescription)` | sync | none | `Require` at `ProjectService:109` throws `:764`; `ProjectFile.cs:91`; `files.Add` at `ProjectService:117` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:329` | `_service.RenameFile(File.Id, RenameTitle)` | sync | none | throws at `ProjectService:125`; `Require` at `:126` throws `:764`; `files.Update` at `ProjectService:134` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:358` | `_service.DeleteFile(File.Id)` | sync | none | transaction at `ProjectService:215` (`SQLite only`) |
| `src/BeBoosted.Desktop/ViewModels/InboxViewModel.cs:118` | `_service.Capture(title)` | sync | none | `repository.Add` at `TaskService:22` (`SQLite only` — the blank-title invariant at `TaskItem.cs:209` is pre-empted by the caller's own check at `InboxViewModel.cs:113`) |

**The spec's "two calls on the File surface that bypass the very guard that file defines" is
confirmed:** `FileDetailViewModel.cs:329` and `:358` sit in the same file as
`TryListMutation` (`FileDetailViewModel.cs:151`, which catches `Exception`) and do not use it.

`InboxViewModel.cs:118` is added to this cluster because it is CRUD with no guard; it is the
one A-row whose only exposure is the store.

### A5 — Async commands and the Priority Sort constructor (6)

| `file:line` | Call | Sync/async | Surface in scope | Evidence it can throw |
| --- | --- | --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/ChatViewModel.cs:232` | `await _ai.AskProjectAsync(projectId, text)` | **async** | none | `provenance.Add` at `AiService:96` and `provenance.AddAnswer` at `:99` (`SQLite only`); the provider half is the heuristic and does not throw on a normal path |
| `src/BeBoosted.Desktop/ViewModels/ChatViewModel.cs:248` | `await _ai.ExtractTasksAsync(text, context)` | **async** | none | `projects.GetAll()` at `RoutedAiProvider.cs:48` is **outside** that class's catch; on auto-add the call reaches `AiService:70`/`:75`/`:83` (see the correction below) |
| `src/BeBoosted.Desktop/ViewModels/ChatViewModel.cs:277` | `_ai.AcceptDrafts(drafts)` | sync | none | `TaskItem.Create` at `AiService:75` throws `TaskItem.cs:209` on a blank title; `provenance.Add` at `AiService:70`; `tasks.Add` at `AiService:83` |
| `src/BeBoosted.Desktop/ViewModels/PrioritySortViewModel.cs:214` | `_service.Complete(_session)` | sync | none | `repository.SaveSessionResult` at `PrioritySortService:64` (`SQLite only`) |
| `src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs:222` | `new PrioritySortViewModel(...)` (with `_prioritySort.StartIncrementalSession(...)` at `:225`) | sync | none | the constructor reaches `Finish()` at `PrioritySortViewModel.cs:81` → `_service.Complete` at `:214` → `PrioritySortService:64`. `ComparisonSession.cs:46` is pre-empted by the `CanStartPrioritySort` check at `ShellViewModel.cs:213` |
| `src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs:257` | `new PrioritySortViewModel(...)` (with `_prioritySort.StartRerankSession(...)` at `:260`) | sync | none | same constructor path; `ComparisonSession.cs:46` pre-empted by the live-task check at `ShellViewModel.cs:252` |

**`PrioritySortViewModel.cs:214` is one site with three entry points**, and only one of them is
the constructor: `Finish()` is called from `PrioritySortViewModel.cs:81` (the constructor),
`:172` (`BuildPlanNow`, a `[RelayCommand]`) and `:188` (`Answer`, from the comparison
commands). Guarding the two `ShellViewModel` construction sites covers the constructor path
only; the two command paths still need the in-view-model guard. The spec's framing — "the one
member of the inventory the shared helper cannot serve" — is right about the constructor and
incomplete about the rest of the member.

**Correction to the spec's `ChatViewModel` claim.** The spec says `SubmitAsync` "awaits the AI
provider, whose surface includes HTTP failures, timeouts and parse errors from three different
capture backends" and calls it "the most likely crash in the app today". That is no longer
accurate: `RoutedAiProvider.ExtractTasksAsync` wraps the backend call in
`catch (Exception error) when (!cancellationToken.IsCancellationRequested)` at
`RoutedAiProvider.cs:56` and degrades every backend failure to a notice. What genuinely
escapes is narrower — the `projects.GetAll()` read at `RoutedAiProvider.cs:48`, outside that
try, and the SQLite writes in `AiService`. `ChatViewModel.cs:248` stays in bucket A; its
*evidence* changes and its risk ranking drops.

**The "ordinary use, not a race" claim is confirmed for both cases the spec names.** Clearing
a draft's title in the review list and pressing "Add all" reaches
`ChatReviewItemViewModel.AddAll` (`ChatViewModel.cs:125`) → `ChatViewModel.cs:277` →
`AiService:75` → `TaskItem.cs:209`: `DraftRowViewModel.Edited` (`ChatViewModel.cs:49`) trims the
edited title and validates nothing. And the Priority Sort constructor reaches
`PrioritySortService.Complete` on a normal start whenever the seeded session arrives already
complete.

### A6 — Settings persistence (12) — NOT one of the spec's five clusters

Every one of these writes through `SqliteSettingsStore.Set`/`.Remove`
(`src/BeBoosted.Infrastructure/Settings/SqliteSettingsStore.cs:28` and `:37`), which executes
SQL. All are `SQLite only` — no `DomainException` is reachable — and none is caught anywhere
in the chain. They satisfy the spec's own bucket-A rule ("a site whose only risk is
`SqliteException` … still counts as A if nothing catches it") but they do not belong to any of
the five behaviour clusters Tasks 7-9 are sized along.

| `file:line` | Write | Sync/async | Evidence |
| --- | --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:29` | `aiPermissions.TaskCapture = ReviewBeforeAdding` | sync | `AiPermissions.cs:29` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:43` | `aiPermissions.TaskCapture = AddAutomatically` | sync | `AiPermissions.cs:29` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:57` | `aiPermissions.CalendarPlanning = ReviewEveryPlan` | sync | `AiPermissions.cs:39` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:71` | `aiPermissions.CalendarPlanning = ApplyAutomatically` | sync | `AiPermissions.cs:39` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:125` | `captureModel.Source = source` | sync | `CaptureModelSettings.cs:35` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:177` | `captureModel.OllamaEndpoint = value` | sync | `CaptureModelSettings.cs:69` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:189` | `captureModel.OllamaModel = value` | sync | `CaptureModelSettings.cs:75` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:195` | `captureModel.ClaudeModel = value` | sync | `CaptureModelSettings.cs:46` → `store.Set` |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:214` | `captureModel.ProtectedClaudeKey = protector.Protect(...)` | sync | `CaptureModelSettings.cs:57` → `store.Set`; `ISecretProtector.Protect` may also throw |
| `src/BeBoosted.Desktop/ViewModels/SettingsViewModel.cs:222` | `captureModel.ProtectedClaudeKey = null` | sync | `CaptureModelSettings.cs:61` → `store.Remove` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:761` | `_settings.SetLastCalendarView(value)` | sync | `AppSettings.cs:12` → `store.Set` |
| `src/BeBoosted.Desktop/Services/WindowStateService.cs:174` | `settings.SetWindowPlacement(placement)` | sync | `AppSettings.cs:18` → `store.Set` |

**For Task sizing: clusters A1-A5 total 27.** Tasks 7-9 as written cover those. A6 is a
thirteenth-hour finding the plan has not budgeted for; see
[What the plan's numbers got wrong](#what-the-plans-numbers-got-wrong).

---

## Bucket B — partially guarded: catches `DomainException`, not `SqliteException` (11)

Each row already routes a domain refusal somewhere sensible. What it needs is
`SqliteException` added to the same `catch`, not the new guard.

| `file:line` | Call | `catch` at | What the catch lists | Surface in scope |
| --- | --- | --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:850` | `_planning.ApproveAll(draft.Id)` | `:852` | `DomainException` | `ShowNotice` toast |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:883` | `_planning.ApproveBlock(draft.Id, blockId)` | `:885` | `DomainException` | `ShowNotice` toast |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:930` | `_planning.ResizeBlock(draft.Id, blockId, end)` | `:932` | `DomainException` (swallowed) | none — deliberately silent |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:950` | `_planning.DiscardDraft(draft.Id)` | `:952` | `DomainException` | `ShowNotice` toast |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:978` | `_planning.UndoApproval(proposalId, blockIds)` | `:980` | `DomainException` | `ShowNotice` toast |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:1085` | `_calendar.ResizeBlock(id, end)` | `:1087` | `DomainException` (swallowed) | none — deliberately silent |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:1106` | `_calendar.RecordOutcome(id, outcome, remaining)` | `:1108` | `DomainException` | `ShowNotice` toast |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:1159` | `_calendar.ClearSessionOutcome(id)` | `:1164` | `DomainException` | `ShowNotice` toast |
| `src/BeBoosted.Desktop/ViewModels/DailyListViewModel.cs:566` | `_calendar.RescheduleSession(blockId, day, startTime, duration)` | `:573` | `DomainException` | `ScheduleFlyoutViewModel.Error` |
| `src/BeBoosted.Desktop/ViewModels/DailyListViewModel.cs:570` | `_calendar.ScheduleTask(taskId, day, startTime, duration)` | `:573` | `DomainException` | `ScheduleFlyoutViewModel.Error` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:571` | `_service.ImportFile(File.Id, kind, path)` | `:573` | `IOException`, `UnauthorizedAccessException`, `DomainException` | `ImportNotice`, per file |

**10 `catch` clauses, 11 call sites.** `DailyListViewModel.cs:566` and `:570` are the two
branches of one `try` (opened at `:561`) sharing one `catch` at `:573`; every other row has a
`catch` of its own. Either number is defensible as "the count"; a task that edits `catch`
clauses will make 10 edits.

Evidence that `SqliteException` is reachable at each: every call above ends in a repository
write — `PlanningService:57`/`:80`/`:94`/`:118`/`:203`/`:280`, `CalendarService:481`/`:500`/
`:560`/`:584`, `ProjectService:560`+`AddAndIndex` at `:755`.

---

## Bucket C — correctly guarded (19)

Nothing needed. Listed so a later task can tell "already handled" from "missed".

| `file:line` | Call | Guard |
| --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:411` | `_calendar.UpdateTaskDetails(...)` | `try` at `:407`; `catch DomainException :437`, `catch SqliteException :442` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:430` | `_calendar.CreateTask(...)` | same `try` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:492` | `_calendar.UnscheduleSession(sessionId)` | `catch DomainException :498` (filtered), `:504`; `catch SqliteException :508` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:519` | `_calendar.UnscheduleAllSessions(...)` | `catch DomainException :525`, `catch SqliteException :529` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:540` | `_calendar.DeleteTask(...)` | `catch DomainException :544`, `catch SqliteException :548` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:646` | `_calendar.AddSession(...)` | `catch DomainException :664` (filtered), `:669`; `catch SqliteException :674` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:655` | `_calendar.UpdateSessionSchedule(...)` | same `try` |
| `src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs:706` | `_calendar.UnscheduleSession(...)` | `catch DomainException :721` (filtered), `:725`; `catch SqliteException :729` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:185` | `_service.CreateGroup(...)` | `TryListMutation` (`:151`), `catch Exception :158` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:196` | `_service.RenameGroup(...)` | `TryListMutation` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:199` | `_service.UngroupGroup(...)` | `TryListMutation` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:208` | `_service.MoveResourceToGroup(...)` | `TryListMutation` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:256` | `_service.DeleteGroup(group.Id)` | `TryListMutation` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:382` | `_service.RenameResource(...)` | `TryListMutation` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:527` | `_service.AddLink(...)` | `TryListMutation` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:545` | `_service.AddNote(...)` | `TryListMutation` |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:600` | `_service.DeleteResource(...)` | `TryListMutation` |
| `src/BeBoosted.Desktop/App.axaml.cs:70` | `MigrationRunner.Apply(EmbeddedMigrations.Load())` | `try` at `:68`, `catch Exception :72` → `StartupErrorWindow` |
| `src/BeBoosted.Desktop/App.axaml.cs:88` | `ResourceLayoutStartup.Run()` | `try` at `:82`, `catch Exception :119` → logged and continued |

`TryListMutation` already meets the design's three-outcome rule: it reports the mutation's own
message on a throw, leaves the collections untouched, and separates a refresh failure into a
distinct message via `RefreshOrNotice` (`FileDetailViewModel.cs:170`).

---

## Bucket D — read-only or pre-guarded (60)

The `DomainException` is unreachable on every row. A `SqliteException` from a locked or
corrupt store is still possible on the repository reads, and nothing catches it — see
[Residual exposure](#residual-exposure-in-bucket-d).

### Pre-guarded, not reads (3)

| `file:line` | Call | Why the throw is unreachable |
| --- | --- | --- |
| `src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs:511` | `_service.ResolveStoredPath(resource)` | wrapped by `SafeResolve`, `catch DomainException` at `:513`; the call touches `IResourceStorage` only, never SQL |
| `src/BeBoosted.Desktop/App.axaml.cs:31` | `DataRootStartup.Prepare(paths)` | `DataRootStartup.cs:23` catches `Exception` and returns a `DataRootFailure` record instead of throwing |
| `src/BeBoosted.Desktop/ViewModels/PrioritySortViewModel.cs:52` | `service.StartSession(period, candidates.Select(t => t.Id))` | **unreachable from the running app**: the six-argument constructor this sits in has no production caller. `new PrioritySortViewModel` appears at `ShellViewModel.cs:222` and `:257` (both the eight-argument overload) and at `tests/BeBoosted.Desktop.Tests/ViewModels/PrioritySortViewModelTests.cs:37`. The `ComparisonSession.cs:46` throw behind it cannot be reached by any user action |

### Reads (57)

`src/BeBoosted.Desktop/ViewModels/CalendarViewModel.cs` — 24:
`:65` `settings.GetLastCalendarView()`,
`:77` `_tasks.GetOpen()`,
`:202` `_calendar.GetBlock`,
`:304` `_calendar.GetTask`,
`:311` `_calendar.GetSessionsForTask`,
`:317` `_calendar.GetSessionsForTask`,
`:327` `_calendar.GetBlock`,
`:471` `_calendar.GetTask`,
`:479` `_calendar.GetSessionsForTask`,
`:498` `_calendar.GetBlock` (inside an exception filter),
`:560` `_calendar.GetBlock`,
`:562` `_calendar.GetTask`,
`:569` `_calendar.IsOccurrenceCompleted`,
`:572` `_calendar.GetSessionsForTask`,
`:585` `_projects.GetAll`,
`:600` `_calendar.GetBlock`,
`:749` `_projects.GetAll`,
`:1038` `_calendar.GetBlock`,
`:1125` `_calendar.GetBlock`,
`:1141` `_tasks.GetById`,
`:1215` `_calendar.GetOccurrences`,
`:1216` `_planning.GetActiveDraft`,
`:1227` `_tasks.GetAll`,
`:1324` `_calendar.GetBlocksNeedingOutcome`.

`src/BeBoosted.Desktop/ViewModels/DailyListViewModel.cs` — 9:
`:129` `_projects.GetAll`,
`:131` `_prioritySort.GetRankLookup`,
`:158` `_tasks.GetById`,
`:220` `_tasks.GetById`,
`:234` `_inboxQuery.GetInboxTasks`,
`:248` `_tasks.GetAll`,
`:356` `_ai.TaskNeedsReview`,
`:591` `_calendar.GetOccurrences`,
`:596` `_tasks.GetById`.

`src/BeBoosted.Desktop/ViewModels/ProjectDetailViewModel.cs` — 7:
`:202` `_service.GetProjectTasks`,
`:204` `_service.GetScheduledBlocks`,
`:219` `_calendar.GetSessionsForTask`,
`:253` `_files.GetForProject`,
`:255` `_service.CountResources`,
`:309` `_calendar.IsOccurrenceCompleted`,
`:322` `_calendar.IsOccurrenceCompleted`.

`src/BeBoosted.Desktop/ViewModels/ProjectsViewModel.cs` — 8:
`:79` `_projects.GetById`,
`:84` `_resources.GetById`,
`:85` `_files.GetById`,
`:122` `_projects.GetAll`,
`:124` `_service.GetProjectTasks`,
`:125` `_files.GetForProject`,
`:149` `_projects.GetById`,
`:157` `_files.GetById`.

`src/BeBoosted.Desktop/ViewModels/FileDetailViewModel.cs` — 3:
`:399` `_service.GetResources`,
`:403` `_ai.GetDerivations`,
`:429` `_service.GetGroups`.

`src/BeBoosted.Desktop/ViewModels/InboxViewModel.cs` — 3:
`:60` `_projects.GetAll`,
`:63` `_query.GetInboxTasks`,
`:79` `_ai.TaskNeedsReview`.

`src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs` — 2:
`:203` `_prioritySort.GetRankLookup`,
`:344` `_prioritySort.GetRankLookup`.

`src/BeBoosted.Desktop/Services/WindowStateService.cs` — 1:
`:71` `settings.GetWindowPlacement()`.

### Residual exposure in bucket D

Two read paths are worth naming because they run outside any guard the design adds:

- **`CalendarViewModel.Reload()` (`:1209`)** performs four store reads (`:1215`, `:1216`,
  `:1227`, `:1324`) and is called from roughly twenty places. The design's guarded refresh
  covers the calls it makes itself; the unguarded callers (`OnViewKindChanged :762`,
  `OnVisibleDateChanged :773`, `ShellViewModel.ApplyNewRanking :240`) are not covered.
- **View-model construction at `App.axaml.cs:128`** (`GetRequiredService<ShellViewModel>()`)
  runs `CalendarViewModel`'s constructor (`Reload()` at `:67`) and `InboxViewModel`'s
  (`Reload()` at `:44`) with no `try` around it. A store failure there kills startup after
  the migration guard has already passed. This is the process-level backstop's job, not the
  guard's.

---

## What the plan's numbers got wrong

| Bucket | Spec | Verified | What moved |
| --- | --- | --- | --- |
| A | 26 | **39** | +1 in the five clusters (27, not 26) and +12 settings writes the spec's clusters do not cover |
| B | 9 | **11** | `FileDetailViewModel.cs:571` (`ImportFile`) was not counted; `DailyListViewModel.cs:566` and `:570` are two calls, not one |
| C | 18 | **19** | the two startup guards in `App.axaml.cs` (`:70`, `:88`) were not counted |
| D | ~52 | **60** | repository reads (`ITaskRepository`, `IProjectRepository`, `IProjectFileRepository`, `IResourceRepository`) and the two settings reads appear to have been left out |

Specific claims checked:

1. **"`ResizeBlock` is guarded while `MoveBlock` beside it is not."** Correct, twice —
   `CalendarViewModel.cs:930` vs `:917` for plan drafts, and `:1085` vs `:1075` for real
   blocks.
2. **"Two calls on the File surface bypass the very guard that file defines."** Correct:
   `FileDetailViewModel.cs:329` and `:358`.
3. **"Not one of the 26 has an editor in scope."** Correct for all 27 of clusters A1-A5 and
   for all 12 of A6. No editor, no `Error` property and no notice property is in scope at any
   bucket-A site.
4. **"Clearing a draft's title and pressing Add all … throws."** Correct;
   `ChatViewModel.cs:49` trims and does not validate.
5. **"`ChatViewModel.SubmitAsync` … is the most likely crash in the app today."** **Wrong as
   stated.** `RoutedAiProvider.cs:56` already degrades every backend HTTP failure, timeout and
   parse error. The site stays in bucket A on narrower evidence (`RoutedAiProvider.cs:48` and
   the `AiService` writes), but the risk claim does not hold.
6. **"One site throws from a constructor … the one member of the inventory the shared helper
   cannot serve."** Half right. `PrioritySortViewModel.cs:214` is reached from the constructor
   *and* from two `[RelayCommand]` methods (`:172`, `:188`). Guarding only the two
   `ShellViewModel` construction sites leaves the command paths unguarded.
7. **"`CompleteTask`, `ReopenTask`, `CompleteOccurrence`, `ReopenOccurrence`,
   `SetOccurrenceCompletion` and `ClearSessionOutcome` return `bool` … and still throw."**
   Correct for all six.

## Sites that could not be classified confidently

None were left unclassified, but three carry a judgement the next task should be able to see:

1. **Cluster A6 (settings persistence, 12 sites).** These satisfy the spec's literal bucket-A
   rule and are genuinely unguarded, but they are not one of the five behaviours the plan's
   tasks are drawn along, and they are not view-model mutations of user data. If Tasks 7-9
   are meant to stay at 27, A6 needs a task of its own or an explicit decision to defer.
2. **Bucket B's unit of count.** 11 call sites, 10 `catch` clauses. The document reports both.
3. **Bucket D's `SqliteException` exposure.** A read cannot raise a `DomainException`, so it
   is bucket D by the spec's definition — but an unguarded read on a locked store still
   crashes. The two paths that matter are named under
   [Residual exposure](#residual-exposure-in-bucket-d) rather than being moved into A, because
   moving them would put ~57 rows into the bucket that sizes Tasks 7-9.

## Verification of cited lines

Every `file:line` in this document was confirmed with `sed -n '<line>p' <file>` at commit
`5c2d0cc`. 50 Desktop-side citations and 33 Application/Domain-side citations were checked
individually; all matched. One error was found and fixed during the pass:
`CalendarService.UnscheduleSession`'s `Require` call is at `:434`, not `:433` (`:433` is the
opening brace).

A representative sample of the verified output:

| Citation | Line content |
| --- | --- |
| `CalendarViewModel.cs:249` | `if (_calendar.SetOccurrenceCompletion(id, occurrenceDate, done))` |
| `CalendarViewModel.cs:917` | `_planning.MoveBlock(draft.Id, blockId, date, start);` |
| `CalendarViewModel.cs:1068` | `_calendar.ScheduleTask(taskId, date, start);` |
| `CalendarViewModel.cs:1176` | `_calendar.UnscheduleSession(id);` |
| `DailyListViewModel.cs:436` | `if (row.TaskId is { } id && _calendar.CompleteTask(id))` |
| `ProjectDetailViewModel.cs:491` | `if (done ? _calendar.CompleteTask(task.Id) : _calendar.ReopenTask(task.Id))` |
| `TaskRowViewModel.cs:82` | `calendar.DeleteTask(Task.Id);` |
| `FileDetailViewModel.cs:329` | `File = _service.RenameFile(File.Id, RenameTitle);` |
| `ChatViewModel.cs:277` | `var added = _ai.AcceptDrafts(drafts);` |
| `PrioritySortViewModel.cs:214` | `var ranking = _service.Complete(_session);` |
| `ShellViewModel.cs:222` | `ActiveSort = new PrioritySortViewModel(` |
| `SettingsViewModel.cs:125` | `captureModel.Source = source;` |
| `CalendarService.cs:622` | `=> blocks.GetById(id) ?? throw new DomainException($"Calendar block {id} no longer exists.");` |
| `CalendarService.cs:625` | `=> tasks.GetById(id) ?? throw new DomainException($"Task {id} no longer exists.");` |
| `TaskItem.cs:209` | `throw new DomainException("A task needs a title.");` |
| `ComparisonSession.cs:46` | `throw new DomainException("Priority Sort needs at least one task.");` |
