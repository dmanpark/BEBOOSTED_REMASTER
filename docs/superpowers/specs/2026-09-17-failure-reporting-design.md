# Failure reporting: a place to say "that didn't work"

Date: 2026-09-17

Status: Approved design, ready for implementation planning

## Problem

BeBoosted has no way to tell the user an action failed, unless an editor happens to
be open.

The Application layer throws. `CalendarService.Require` and `RequireTask` throw
`DomainException` when an id no longer resolves; the domain throws on invalid
transitions; SQLite throws. `CalendarViewModel` catches this seventeen times, and
every one of those catches routes to `editor.Error` — which works, because those
operations run inside an open editor that has somewhere to put a sentence.

The actions with no editor open have nowhere. Ticking a task on Today, dragging from
the Inbox onto the timeline, completing a row — these reach a throwing service with
no surface to report into, which is plausibly why they were never guarded. There are
four notice properties in the entire application, three of them in one file.
`CalendarViewModel`, `DailyListViewModel`, `ProjectDetailViewModel`, `InboxViewModel`
and `ChatViewModel` have none.

Behind that, nothing catches what escapes. `Program.cs` is a bare
`StartWithClassicDesktopLifetime`; there is no `Dispatcher.UnhandledException`
handler, no `TaskScheduler.UnobservedTaskException` handler, and no
`AppDomain.CurrentDomain.UnhandledException` handler anywhere in the solution. An
exception from any unguarded call site kills the process with no dialog and no line
in the log — the one failure mode that leaves a user with nothing to report and a
developer with nothing to read.

This was not hypothetical. A recent change wired a completion control to a service
call the domain rejects; the crash was caught in review, and the reason it would have
been a crash rather than a notice is everything above.

## Goals

- An action that fails outside an editor **says so**, in words the user can act on.
- An exception that escapes everything is **logged and reported**, not silent.
- The app **keeps running** where continuing is defensible, and **stops** where it is
  not — with the boundary written down rather than assumed.
- Guarding a mutation is **easy enough that new code does it by default**, and
  omitting the plumbing is a compile error rather than a silent no-op.

## Non-goals

- **No change to where editor errors are reported.** `editor.Error`,
  `ScheduleNotice`, `GroupNotice`, `ImportNotice` and `OpenNotice` stay exactly as
  they are, and nothing that reports into them is moved to the shell bar. They are
  better placed than a shell bar: they sit beside the field that failed.

  This preserves the *surfaces*, not the `catch` clauses. Nine sites currently catch
  `DomainException` and let `SqliteException` through, and those clauses do change —
  they gain the storage half and keep reporting exactly where they already do. The
  eighteen sites that already catch both are untouched.
- **No change to what any service does.** No new service method, no changed
  signature, no domain change. This is Desktop-layer only.
- **No retry, no undo, no crash reporting upload.** The log file is the record; the
  user is told where it is.
- **No focus-trapped modal.** The app has none today and this design does not add
  one.

## Behavior

### Where the failure bar goes

There is no shared header to put it under. The review notice lives **inside**
`CalendarView`, near the top of that one section; the shell's main column is a
two-row grid whose first row is a `ContentControl` swapping the whole section view,
with the Inbox scrim and drawer overlaying that same row.

So the failure bar becomes a **new `Auto` row in the shell's main column, above the
section `ContentControl`**. One bar, outside every section, serving Calendar,
Projects and Settings identically — rather than three copies inside three views.

This is what keeps it off the review notice. A sibling row above the section cannot
cover anything inside it: when a failure arrives the section content shifts down as a
unit, header and review bar together, and shifts back when it clears. An overlay at
the top of row 0 — the pattern the scrim and drawer use — would have covered exactly
the calendar header and review notice we need to leave alone.

On Calendar it therefore appears immediately above the calendar's own header and the
review notice below that, which is visually the region originally wanted. On Projects
it sits above the breadcrumb, on Settings above the page title.

### Two notices, independent

The **review notice** — "*N* previous blocks need an outcome" — is persistent chrome
belonging to the calendar. It is derived from data, it stays until the data changes,
and nothing in this design reads, writes, hides or re-derives its state.

The **failure notice** is transient and belongs to the shell. It holds one message,
fades after its display window, and clears on the next navigation. When it goes, the
review notice is untouched and exactly where it was.

### One message at a time

The sink holds a single message. A new report replaces the current one, so stacking
is impossible by construction and the most recent failure is the one on screen.

A repeat of an identical message inside the display window resets the dismiss timer
but does not re-raise the accessibility announcement. An ongoing problem should not
fade out on schedule; it also should not shout twice.

### What the user reads

A `DomainException`'s message is already a sentence written for a person — "That
session was already removed" — and passes through unchanged.

Everything else gets a written message. A `SqliteException` in particular never
reaches the user verbatim: the user is told the action did not save and where the log
is, and the raw detail goes to the log alone.

### The guard

A guarded mutation logs the exception with its stack, reports a message, refreshes,
and returns a result describing **the mutation** — never the refresh.

**It refreshes after a recoverable failure, not only after success.** This is the
motivating case, not an edge: a tick fails *because* the row is stale, so the moment
the write is rejected is exactly when the list needs rebuilding. A guard that only
refreshed on success would leave the user staring at the row that just failed.

Constraints on that refresh:

- **The refresh is itself guarded.** A refresh that throws would escape the guard
  meant to contain it, which defeats the purpose.
- **A refresh is not retried after a SQLite error.** If the store is what failed, a
  second read of the same store is how one error becomes a loop. The failure is
  reported and the stale view is left in place, described as stale.

### Three outcomes, not two

A mutation failure and a refresh failure are different events and must not share a
message. Saying "that didn't save" when the write committed is both false and
dangerous — it invites the user to do it again, and a duplicate write is worse than
a stale row.

| Mutation | Refresh | Returns | What the user is told |
| --- | --- | --- | --- |
| Succeeded | Succeeded | `true` | Nothing. |
| Succeeded | **Threw** | `true` | The change **was saved**, but the view could not be updated — reopen or navigate away and back. The refresh exception goes to the log. |
| **Threw** | Succeeded | `false` | The mutation's own message. The view is now current. |
| **Threw** | **Threw** | `false` | **The original mutation error**, not the refresh's. Both go to the log. |

The last row is the one that needs stating. When a refresh fails while recovering
from a mutation failure, the mutation error is the one that explains what the user
just tried to do; the refresh error is a second-order symptom. Reporting the refresh
instead would replace a message about the user's action with one about our internals.

The return value follows the mutation throughout, because callers use it to decide
whether the action happened — and a refresh that failed does not un-happen a write.

### When the backstop continues, and when it stops

Three hooks, with different powers:

| Hook | Continuation | Behavior |
| --- | --- | --- |
| `Dispatcher.UnhandledException` | Available — `Handled = true` | Log, report, continue on a **best-effort** basis, subject to the stop conditions below. |
| `TaskScheduler.UnobservedTaskException` | `SetObserved()` | **Log and mark observed.** No user-facing notice. |
| `AppDomain.CurrentDomain.UnhandledException` | None | Log, attempt the fatal window, exit. |

**The fatal window is best effort; logging and termination are the reliable path.**
This handler can run during startup — before `Log.Logger` is assigned, when a log call
is silently dropped into Serilog's no-op default — and it can run on a thread that
cannot show an Avalonia window at all. So the order is: attempt to log, attempt the
window only when the UI can actually support it (Avalonia's lifetime is running and
we are on, or can get to, the UI thread), and terminate regardless of whether either
succeeded. Neither attempt may block or prevent the exit.

Continuing from the dispatcher hook is **best effort, not safe**. `Handled = true`
keeps the process alive; it does not make the interrupted operation's state coherent,
and Avalonia is explicit that the failed operation may have left inconsistent state.
The stop conditions below are mandatory, not the only circumstances under which
continuing carries risk.

`SetObserved()` prevents escalation and nothing more — it does not resume the
abandoned task. By the time this hook fires the operation is long finished and
garbage-collected, there is no user action to attribute it to, and there is nothing
to refresh. A notice would be noise about something that already did not happen.

**Three mandatory stop conditions.** On any of these the app logs, *attempts* the
fatal window, and exits — the same best-effort rule as above, so termination never
depends on the window appearing:

1. **Corrupted-state exceptions** — `OutOfMemoryException`, `AccessViolationException`,
   `SEHException`. Continuing after an out-of-memory condition means the next
   allocation fails too. `StackOverflowException` cannot be caught and is not part of
   this design.
2. **SQLite corruption** — `SQLITE_CORRUPT` and `SQLITE_NOTADB`. Every subsequent
   write is suspect, and compounding damage to a term's work is worse than stopping.
3. **Repetition** — the same exception type reaching the backstop more than three
   times within thirty seconds. At that point "continue" has become a loop: a broken
   render or a re-entrant refresh spinning. Without this rule the other two are not
   enough, because the dangerous case is not one bad exception but the same one
   forever.

### What the dispatcher hook actually covers, proven first

Avalonia documents `Dispatcher.UnhandledException` as covering "execution of a
delegate by way of `Dispatcher.Invoke` or `Dispatcher.InvokeAsync`". It does **not**
say whether an exception thrown inside a synchronous routed input handler — a pointer
release, a key-down, a drop — travels the same path.

That mattered more than any other unknown here, because most of the 39 unguarded
sites are reached from input handlers rather than from a posted delegate. This was
settled empirically rather than assumed:
`tests/BeBoosted.Desktop.Tests/Ui/DispatcherScopeProbeTests.cs` wires a `Button.Click`
handler that throws, drives it with a real `MouseDown`/`MouseUp` pair routed through
Avalonia's input pipeline (not a direct call to the handler), and checks which hook
observes the exception.

**Result: input-handler exceptions reach the dispatcher hook.** The click's exception
arrived at `Dispatcher.UIThread.UnhandledException` — the same hook a posted
delegate's exception reaches — and did not escape to
`AppDomain.CurrentDomain.UnhandledException` in any of several repeated runs. So for
the input-driven cases that make up most of bucket A, the backstop works as
described: report, continue best-effort, stop on the three conditions below. It is
not degraded to logging-and-terminating for these sites.

**Caveat: this measured one event shape, and the Inbox→timeline OLE drop is the case
where generalizing from it is least safe.** The probe exercises exactly one thing: a
`Button.Click` raised by a routed `MouseDown`/`MouseUp` pointer pair. Ordinary
pointer-button and keyboard routed events plausibly share that dispatch path, and two
of bucket A2's three sites are exactly that: block moves
(`CalendarBlockView.axaml.cs:252`'s `OnPointerReleasedHandler`, feeding
`CalendarBlockViewModel.cs:303` into `CalendarViewModel.cs:1075 MoveBlock`) are a
hand-rolled drag built from ordinary `PointerPressed`/`PointerMoved`/
`PointerReleased`, and unschedule (`UnscheduleCommand` on an ordinary `Button` at
`CalendarBlockView.axaml:119` and `DailyTaskListView.axaml:394`, feeding
`CalendarViewModel.cs:1176 UnscheduleBlock`) is a plain click — the same shape this
probe already validates. Neither needs this caveat.

What does is the one bucket-A2 site that is not an ordinary routed event at all:
scheduling from the Inbox, feeding `CalendarViewModel.cs:1068 ScheduleTask`. Its drag
side, `InboxDrawerView.axaml.cs:57`, awaits `DragDrop.DoDragDropAsync` — the only call
to it anywhere in the codebase — and on Windows that enters a native, COM-driven OLE
drag loop nested beneath the handler. Its drop side,
`TimelineSurfaceView.axaml.cs:262`'s `OnDrop`, is the call site where `ScheduleTask`
actually runs, and it is not separately safe merely for looking like an ordinary
`Drop` handler: the OS calls back into that routed event from inside the same nested
loop, so the receiving side inherits the initiator's uncertainty rather than escaping
it. Whether an exception raised while that loop is running reaches
`Dispatcher.UnhandledException`, falls through to
`AppDomain.CurrentDomain.UnhandledException`, or unwinds some other way has not been
checked. This design does **not** extend the click-based result above to
`ScheduleTask`'s drag/drop path without that separate verification. Until it exists,
treat that one site as covered by the guard only — the backstop's ability to continue
past it is unproven, not confirmed.

**Caveat: proven under Avalonia.Headless, not the real platform.** The probe runs on
Avalonia's headless input pipeline, which dispatches synthetic pointer input through
its own platform implementation rather than through Win32's message pump and WndProc.
That the dispatcher hook sits above the platform-specific input source in Avalonia's
architecture makes it plausible that Win32 behaves the same way, but this design does
not claim that identity has been verified against a running Windows build — only
against the headless test host. If a real-platform run is ever observed to differ,
the guard (not the backstop) is still what keeps the app alive, exactly as it would be
if this probe had gone the other way.

There is also an earlier hook, `Dispatcher.UnhandledExceptionFilter`, which fires
first-chance before the stack unwinds and whose `RequestCatch` can suppress
`UnhandledException` entirely. This design does not use it; it exists as a debugging
escape hatch and adding it would only widen the surface.

**Disk-full and I/O errors may allow continuation.** `SQLITE_FULL` and `SQLITE_IOERR`
are reported and the app keeps running, because the user can sometimes act on the
message. This design does not assert that the file on disk is intact: `SQLITE_IOERR`
means an operating-system I/O operation failed, and what that implies depends on which
operation failed.

### The asymmetry between guard and backstop

**The guard refreshes. The backstop does not.**

The guard knows which action it attempted, so rebuilding that view's state is
meaningful. The backstop has no idea what is consistent — a refresh there could throw
again and trip the repetition breaker for a fault that is not the real one. It logs,
reports, and stays out of the way.

## Components

### `BeBoosted.Desktop` — `INoticeSink`

One method: `Report(string message)`. Defined in Desktop, because a notice is a
presentation concern.

### `BeBoosted.Desktop` — `FailureNotice`, a standalone sink

`FailureNotice` implements `INoticeSink` and owns the current message and the time it
arrived. Replacement, identical-repeat handling and expiry live here, so the rules are
in one place and testable without a window.

**It is its own object, not the shell.** `ShellViewModel`'s constructor already
receives `CalendarViewModel`, `InboxViewModel`, `ProjectsViewModel`,
`SettingsViewModel` and `ChatViewModel` — so making the shell the sink would be a
dependency cycle: the guarded view models would need the shell to construct, and the
shell needs them.

`FailureNotice` is registered in DI and injected into both the guarded view models,
which report into it, and the shell, which exposes it for binding. It depends on
nothing, so it can be constructed first and handed to everyone.

### `BeBoosted.Desktop` — `GuardedViewModelBase`

A subclass of `ViewModelBase` whose **only constructor takes an `INoticeSink`**,
exposing:

```csharp
protected bool TryMutate(Action mutation, Action? refresh = null)
protected Task<bool> TryMutateAsync(Func<Task> mutation, Action? refresh = null)
```

The required constructor parameter is the point. A default sink would let a guard
report into nothing, which is the silent no-op this codebase has repeatedly had to
remove; making it a compile error means the plumbing cannot be forgotten. View models
that do not guard keep the plain `ViewModelBase` and need no change.

Both overloads behave identically: log, report, refresh, return `false` on failure;
run `refresh` on success.

### `BeBoosted.Desktop` — `Program` and `App`

The three handlers are registered in `Program.Main` before
`StartWithClassicDesktopLifetime`, so a failure during startup is covered too.

Logging is available from the moment `Log.Logger` is assigned in `App`. A handler
firing before that point writes through Serilog's silent default, so the fatal window
carries the exception text itself rather than relying on a log file that may not
exist yet.

### `BeBoosted.Desktop` — the fatal window

`StartupErrorWindow` is reused as a **type** — two strings, no DI, no view model, no
coupling to the data root — but not as a mechanism. Today it is assigned to
`desktop.MainWindow` before the lifetime starts and is never shown; its Close button
calls `Close()`, which ends the app only because it *is* the main window. A runtime
fatal must show it explicitly and then shut the application down, rather than
dismissing back to a shell whose state is unknown.

### `BeBoosted.Desktop` — async commands, not `async void`

**No `async void` handler in this app calls an Application method.** The two that
exist are view plumbing: the drag handler awaits `DoDragDropAsync`, and the
file-picker handlers await `OpenFilePickerAsync` while their actual import call is
already guarded per file.

The async hazard is the **command**. `[RelayCommand]` on an `async Task` method
generates an `AsyncRelayCommand` with default options, which awaits the returned task
and rethrows on the captured synchronization context — documented as "propagate the
exception on the calling context", implemented by `AwaitAndThrowIfFailed`. The
exception surfaces from a continuation, so the button that invoked it cannot catch it,
and the behavior matches `async void` exactly.

`ChatViewModel.SubmitAsync` is the case that matters, though not for the reason first
written here. `RoutedAiProvider.cs:56` already catches every backend HTTP failure,
timeout and parse error and degrades it to a notice, so those do not escape. What does
escape is the `projects.GetAll()` read at `RoutedAiProvider.cs:48` — outside that
catch — and the SQLite writes inside `AiService` (`:70`, `:83`, `:96`, `:99`). Both
`await` sites guard internally with `TryMutateAsync`.

### `BeBoosted.Desktop` — the constructor case

One site throws from a **constructor**: `PrioritySortViewModel`'s constructor reaches
`PrioritySortService.Complete`, and the shell constructs it in two places
(`ShellViewModel.cs:222` and `:257`). A helper that wraps a method body cannot cover a
throw from `new`, so that path is guarded at its construction sites in `ShellViewModel`
rather than inside the view model.

**That is the constructor path only.** `_service.Complete` at
`PrioritySortViewModel.cs:214` is also reached from `BuildPlanNow` (`:172`) and from
`Answer` (`:188`), both ordinary command paths — so the member needs the in-view-model
guard as well. The shared helper cannot serve the `new`; it serves the rest of the
member normally.

## The inventory

Independently re-verified at commit `5c2d0cc`, from the throwing side first. The full
list — every site with its `file:line`, the call, sync/async, the surface in scope, and
one line of evidence that it can throw — lives in
[`docs/qa/failure-reporting-inventory-2026-09-17.md`](../../qa/failure-reporting-inventory-2026-09-17.md).
**That document is the authority; these numbers follow it.**

| Category | Count | What it needs |
| --- | --- | --- |
| Unguarded and genuinely throws | **39** (27 + 12) | The new guard |
| Partially guarded — catches `DomainException`, not `SqliteException` | **11** (across 10 `catch` clauses) | The storage half only |
| Correctly guarded | 19 | Nothing |
| Reads, or pre-guarded so the throw is unreachable | 60 | Nothing |

A trap worth stating, because it inflates or deflates any count done by eye: **a
`bool` return does not mean a method cannot throw.** `CompleteTask`, `ReopenTask`,
`CompleteOccurrence`, `ReopenOccurrence`, `SetOccurrenceCompletion` and
`ClearSessionOutcome` all return `bool` for *"nothing changed"* and still throw for
*"the thing is gone"*. Verified for all six.

**27 of the 39 cluster into the five behaviors below, and not one has an editor in
scope** — the design's whole premise, confirmed rather than assumed. Tasks 7-9 are
sized against these 27:

1. **Completion toggles and row-level task actions** — the Today checkbox, the Week
   occurrence circle, the project row circle, Inbox row completion, and the Inbox
   row's Delete. The largest group, at 8.
2. **Direct calendar manipulation** — the Inbox-to-timeline drop, block moves,
   keyboard nudges, unschedule. 3 sites.
3. **Plan-draft mutations** — inconsistent with their own siblings, confirmed twice:
   `ResizeBlock` is guarded while `MoveBlock` beside it is not, both for draft blocks
   (`CalendarViewModel.cs:930` vs `:917`) and for real ones (`:1085` vs `:1075`).
   3 sites.
4. **Project, File and capture CRUD outside `TryListMutation`** — including two calls
   on the File surface that bypass the very guard that file defines
   (`FileDetailViewModel.cs:329` and `:358`), plus the Inbox's `Capture`. 7 sites.
5. **Async AI and Priority Sort** — the command-propagation cases above. 6 sites.

**The remaining 12 are settings persistence** — ten property writes in
`SettingsViewModel`, `CalendarViewModel.cs:761` and `WindowStateService.cs:174`. Each
goes through `SqliteSettingsStore.Set`/`.Remove`, so each can raise a `SqliteException`
that nothing catches; none can raise a `DomainException`. They meet the bucket's rule
but belong to none of the five behaviors, so **Tasks 7-9 do not cover them** and they
need either a task of their own or an explicit decision to defer.

Two are reachable by ordinary use rather than by a race. Clearing a draft's title and
pressing "Add all" reaches `TaskItem.Create` with an empty title, which throws
(`ChatViewModel.cs:49` trims and validates nothing); the draft row's edit path does not
validate. And the Priority Sort constructor throw happens on a normal start of a sort
session.

Two earlier claims in this spec did not survive verification and have been corrected
above and in the QA document:

- **`ChatViewModel.SubmitAsync` is not "the most likely crash in the app today".**
  `RoutedAiProvider.cs:56` already catches every backend HTTP failure, timeout and
  parse error and degrades it to a notice. The site stays unguarded on narrower
  evidence — the `projects.GetAll()` read at `RoutedAiProvider.cs:48`, outside that
  catch, and the SQLite writes in `AiService`.
- **The Priority Sort constructor is not the whole of that site.**
  `PrioritySortViewModel.cs:214` (`_service.Complete`) is reached from the constructor
  *and* from two `[RelayCommand]` methods (`:172` and `:188`). Guarding the two
  `ShellViewModel` construction sites covers the constructor path only; the command
  paths still need the in-view-model guard.

The 11 partially-guarded sites already route a domain refusal somewhere sensible. They
need `SqliteException` added to the same `catch` — 10 `catch` clauses to edit, because
`DailyListViewModel.cs:566` and `:570` share one — not the new guard. A smaller,
separate change that the plan keeps separate.

## Risks

- **A guard that reports into nowhere.** Addressed by construction — the sink is a
  required constructor parameter — with a wiring test as a second check.
- **The repetition breaker firing on unrelated failures.** Three of the same type
  within thirty seconds is deliberately loose; a user hitting three genuinely
  different faults that fast has a broken app anyway.
- **The transient bar being missed.** Accepted. It is the surface chosen over a
  persistent banner and a modal, on the grounds that most of these messages describe
  something that is already over.
- **Refreshing into a second failure.** The refresh is guarded and is not retried
  after a store error, so the worst case is a stale view described as stale.

## Testing

- The sink: latest wins; stacking is impossible; an identical repeat resets the timer
  without re-announcing; the message expires.
- The two bars: a failure notice does not dismiss or alter the review notice, and the
  review notice is unchanged after the failure notice clears.
- The guard, one test per row of the outcomes table: a throwing mutation reports and
  returns `false` without the exception escaping; a succeeding one runs `refresh`;
  **a failing one also runs `refresh`**; a throwing `refresh` after a **successful**
  mutation returns `true` and says the change was saved, never "did not save"; a
  throwing `refresh` after a **failed** mutation reports the original mutation error
  and not the refresh's; a throwing `refresh` does not escape; a SQLite failure does
  not refresh; the async overload matches the sync one on every point above.
- The bar's placement: it occupies its own row above the section host, and the review
  notice is still visible and unmoved-relative-to-its-own-section while a failure
  notice is showing.
- Message policy: a `DomainException`'s sentence reaches the user; a
  `SqliteException`'s does not, and no SQL appears in the notice.
- The backstop, by invoking the handlers directly with crafted exceptions rather than
  throwing on a live dispatcher: each stop condition goes fatal; an ordinary exception
  continues; four of one type inside the window trips the breaker; the unobserved-task
  hook logs without reporting.
- Every one of these has its subject broken and is watched failing before it is
  trusted. This codebase has found seven tests that passed without witnessing
  anything; a test for an error path that cannot fail is worth less than none.

## Known limitations

- The failure notice is transient, so a user who looks away misses it. The log keeps
  the record.
- Continuing from the dispatcher hook is best effort. A user who continues after an
  unhandled exception may be working against a view model in an odd state; the message
  says the last action may not have been saved.
- The repetition breaker is per exception **type**, not per site. Two different bugs
  throwing the same type in quick succession will trip it and stop the app. Judged
  acceptable: stopping is the safe direction.
- `StackOverflowException` and a hard process kill remain uncoverable.
