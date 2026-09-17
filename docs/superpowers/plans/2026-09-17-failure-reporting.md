# Failure Reporting Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the app a way to tell the user an action failed, and a net that logs and reports what escapes instead of killing the process silently.

**Architecture:** A standalone `FailureNotice` owns one transient message and is injected into both the shell, which renders it in its own row above the section host, and a `GuardedViewModelBase` whose constructor requires it. Three process-level handlers form the backstop, with written-down conditions for when the app may continue and when it must stop.

**Tech Stack:** C# 13 / .NET 10, Avalonia 12.1.1, CommunityToolkit.Mvvm 8.4.2, Serilog, Microsoft.Data.Sqlite, xUnit v3 with Avalonia.Headless.

**Spec:** `docs/superpowers/specs/2026-09-17-failure-reporting-design.md`

## Global Constraints

- **TDD, always.** Failing test first, run it, watch it fail for the right reason, then implement.
- **Desktop layer only.** No Application, Domain or Infrastructure file changes. No new service method, no changed service signature.
- **The editor surfaces do not move.** `editor.Error`, `ScheduleNotice`, `GroupNotice`, `ImportNotice`, `OpenNotice` keep reporting exactly where they do. Task 10 changes nine `catch` clauses without moving where they report.
- **The return value follows the mutation, never the refresh.** A refresh that failed does not un-happen a write.
- **A `bool` return does not mean a method cannot throw.** `CompleteTask`, `ReopenTask`, `CompleteOccurrence`, `ReopenOccurrence`, `SetOccurrenceCompletion` and `ClearSessionOutcome` return `bool` for "nothing changed" and still throw for "the thing is gone".
- **No `SqliteException` message reaches the user.** Raw storage detail goes to the log only.
- **Gates before every commit:** `dotnet test BeBoosted.slnx` green (both suites), `dotnet build BeBoosted.slnx -warnaserror` clean, `dotnet format BeBoosted.slnx --verify-no-changes` clean. `charset = utf-8`, **no BOM**.
- **Repo analyzers:** xUnit1051 wants a CancellationToken on async test calls — the local idiom is `TestContext.Current.CancellationToken`. CA1416 wants `[SupportedOSPlatform("windows")]` on tests touching Windows-only APIs.
- **Every test gets its subject broken once.** This codebase has found seven tests that passed without witnessing anything and deleted two more that could not fail. Break it, watch the right red, revert, and say so in the report.

---

## File Structure

**Create — Desktop:**
- `src/BeBoosted.Desktop/ViewModels/INoticeSink.cs` — the one-method interface
- `src/BeBoosted.Desktop/ViewModels/FailureNotice.cs` — the single-slot message holder and its rules
- `src/BeBoosted.Desktop/ViewModels/GuardedViewModelBase.cs` — `TryMutate` / `TryMutateAsync`
- `src/BeBoosted.Desktop/FailureBackstop.cs` — classification, the repeat breaker, and handler installation

**Modify — Desktop:**
- `src/BeBoosted.Desktop/Program.cs` — install the backstop before the lifetime starts
- `src/BeBoosted.Desktop/App.axaml.cs:48-60` — register `FailureNotice`; hand the backstop its UI-ready signal
- `src/BeBoosted.Desktop/Views/MainWindow.axaml:93-95` — a new `Auto` row for the bar
- `src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs:18` — take and expose `FailureNotice`
- The view models holding the 26 sites — Tasks 7-9
- The nine partially-guarded `catch` clauses — Task 10

**Create — tests:**
- `tests/BeBoosted.Desktop.Tests/ViewModels/FailureNoticeTests.cs`
- `tests/BeBoosted.Desktop.Tests/ViewModels/GuardedViewModelBaseTests.cs`
- `tests/BeBoosted.Desktop.Tests/FailureBackstopTests.cs`
- `tests/BeBoosted.Desktop.Tests/Ui/FailureBarTests.cs`
- `tests/BeBoosted.Desktop.Tests/Ui/DispatcherScopeProbeTests.cs`

**Create — docs:**
- `docs/qa/failure-reporting-inventory-2026-09-17.md` — Task 1's verified site list, which Tasks 7-10 work from

---

### Task 1: Verify the inventory before touching anything

**Files:**
- Create: `docs/qa/failure-reporting-inventory-2026-09-17.md`
- Modify (only if the counts differ): `docs/superpowers/specs/2026-09-17-failure-reporting-design.md`

**Interfaces:**
- Consumes: nothing.
- Produces: the site list Tasks 7-10 work from. Each entry is `file:line`, the call, its category, and the evidence it can throw.

**Why this is first.** The spec's counts — 26 unguarded, 9 partially guarded, 18 correct, ~52 reads — came from one analysis that has not been independently checked. A previous assessment of this same codebase had its central claim disproved on contact, and an earlier count of these very sites was wrong in both number and kind. Everything downstream is sized by this, so it gets verified before a line is written.

- [ ] **Step 1: Enumerate the throwing side first**

Do not grep call sites and guess. Start from what throws, then find its callers — the reverse is how the previous count went wrong.

Run:

```bash
grep -rn 'throw new DomainException' src/BeBoosted.Application src/BeBoosted.Domain
grep -rn 'Require\b\|RequireTask\b' src/BeBoosted.Application --include=*.cs
```

Record every Application method that can throw, and note which ones return `bool` for "nothing changed" while still throwing for "gone" — that distinction is the one that inflates or deflates the count.

- [ ] **Step 2: Find the Desktop callers of each**

For each throwing method, find its `src/BeBoosted.Desktop` call sites. For each site record: the enclosing member, whether it is sync or `async`, whether any `try` in the **call chain** (not just the enclosing line) catches it, which exception types that `catch` lists, and whether an editor or notice property is in scope.

- [ ] **Step 3: Classify every site into exactly one bucket**

- **A — unguarded and genuinely throws.** Needs the guard.
- **B — partially guarded.** Catches `DomainException` but not `SqliteException`.
- **C — correctly guarded.** Needs nothing.
- **D — read-only or pre-guarded.** The throw is unreachable; needs nothing.

A site whose only risk is `SqliteException` on a corrupt or locked database still counts as A if nothing catches it.

- [ ] **Step 4: Write the inventory**

Create `docs/qa/failure-reporting-inventory-2026-09-17.md` with a table per bucket: `file:line`, the call, sync/async, surface in scope, and one line of evidence that it can throw (the `Require` line number, the domain invariant, or the repository write).

Group bucket A into the five behaviour clusters the spec names, because Tasks 7-9 are drawn along those lines:

1. Completion toggles with no editor
2. Direct calendar manipulation — drag-drop and keyboard nudge
3. Plan-draft mutations
4. Project and File CRUD outside `TryListMutation`
5. Async commands and the Priority Sort constructor

- [ ] **Step 5: Verify every cited line actually says what you claim**

For each entry, confirm the cited line contains the cited call. A stale line number makes the whole document untrustworthy to the tasks that consume it.

Run, for a sample of at least ten entries across buckets:

```bash
sed -n '<line>p' <file>
```

- [ ] **Step 6: Reconcile with the spec**

If your counts differ from 26 / 9 / 18 / ~52, **the inventory is right and the spec is stale.** Update the spec's inventory section to your numbers and note what moved and why. Do not adjust your count to match the spec.

If a site in bucket A turns out to be unreachable, say so explicitly — a smaller verified number is a better result than a larger assumed one.

- [ ] **Step 7: Commit**

```bash
git add docs/qa/failure-reporting-inventory-2026-09-17.md docs/superpowers/specs/2026-09-17-failure-reporting-design.md
git commit -m "docs: verify the failure-reporting site inventory"
```

---

### Task 2: Prove what the dispatcher hook actually covers

**Files:**
- Create: `tests/BeBoosted.Desktop.Tests/Ui/DispatcherScopeProbeTests.cs`
- Modify: `docs/superpowers/specs/2026-09-17-failure-reporting-design.md` (record the finding)

**Interfaces:**
- Consumes: nothing.
- Produces: the answer Task 6 designs against.

**Why this is second.** Avalonia documents `Dispatcher.UnhandledException` as covering delegates run via `Invoke`/`InvokeAsync`, and says nothing about synchronous routed input handlers. Most of bucket A is reached from input handlers. If they are not covered, the backstop cannot keep the app alive for exactly the cases that matter, and the spec says so rather than claiming otherwise.

- [ ] **Step 1: Write the probe**

```csharp
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;

namespace BeBoosted.Desktop.Tests.Ui;

/// <summary>
/// Avalonia documents Dispatcher.UnhandledException as covering delegates run through
/// Invoke/InvokeAsync. Most of this app's unguarded call sites are reached from
/// synchronous routed input handlers instead, and whether those travel the same path
/// is undocumented. This probe answers it rather than assuming.
/// </summary>
public sealed class DispatcherScopeProbeTests
{
    [AvaloniaFact]
    public void APostedDelegatesThrow_ReachesTheDispatcherHook()
    {
        Exception? seen = null;
        void Handler(object? _, DispatcherUnhandledExceptionEventArgs e)
        {
            seen = e.Exception;
            e.Handled = true;
        }

        Dispatcher.UIThread.UnhandledException += Handler;
        try
        {
            Dispatcher.UIThread.Post(() => throw new InvalidOperationException("posted"));
            Dispatcher.UIThread.RunJobs();
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Handler;
        }

        Assert.NotNull(seen);
        Assert.Equal("posted", seen!.Message);
    }

    [AvaloniaFact]
    public void AnInputHandlersThrow_EitherReachesTheHookOrEscapes()
    {
        var window = new Window { Width = 400, Height = 300 };
        var button = new Button { Content = "throw" };
        button.Click += (_, _) => throw new InvalidOperationException("from input");
        window.Content = button;
        window.Show();

        Exception? seen = null;
        void Handler(object? _, DispatcherUnhandledExceptionEventArgs e)
        {
            seen = e.Exception;
            e.Handled = true;
        }

        Dispatcher.UIThread.UnhandledException += Handler;
        Exception? escaped = null;
        try
        {
            window.MouseDown(new Avalonia.Point(10, 10), MouseButton.Left);
            window.MouseUp(new Avalonia.Point(10, 10), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
        catch (Exception error)
        {
            escaped = error;
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Handler;
        }

        // One of these is true, and which one decides what the backstop can promise.
        Assert.True(
            seen is not null || escaped is not null,
            "the throw vanished entirely, which would mean the probe did not run the handler");
    }
}
```

- [ ] **Step 2: Run the probe and read the result**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~DispatcherScopeProbeTests"`

Both facts should pass. What matters is **which** branch the second one took. Add a temporary `TestContext.Current.TestOutputHelper?.WriteLine($"hook={seen is not null} escaped={escaped is not null}")` before the assertion and read it, then remove the line.

- [ ] **Step 3: Record the finding in the spec**

In the spec's "What the dispatcher hook actually covers, proven first" section, replace the conditional wording with what you measured, and say plainly whether the backstop can keep the app alive for input-driven failures.

**State the headless caveat honestly.** Avalonia.Headless dispatches input through its own platform implementation, which may differ from Win32. If the probe shows input handlers reaching the hook, note that it was proven under headless and not on the real platform. **If the probe is inconclusive, take the conservative branch** — assume input handlers are not covered, which makes the guard the primary mechanism and the backstop the last-resort logger. Design for the worse case; the better one costs nothing if true.

- [ ] **Step 4: Commit**

```bash
git add tests/BeBoosted.Desktop.Tests/Ui/DispatcherScopeProbeTests.cs docs/superpowers/specs/2026-09-17-failure-reporting-design.md
git commit -m "test: prove which exceptions the dispatcher hook actually sees"
```

---

### Task 3: `INoticeSink` and `FailureNotice`

**Files:**
- Create: `src/BeBoosted.Desktop/ViewModels/INoticeSink.cs`
- Create: `src/BeBoosted.Desktop/ViewModels/FailureNotice.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/FailureNoticeTests.cs`

**Interfaces:**
- Consumes: `BeBoosted.Application.Abstractions.IClock` (already in DI).
- Produces: `INoticeSink.Report(string)`; `FailureNotice` with `Message` (`string?`), `HasMessage` (`bool`), `Tick(DateTimeOffset now)`, `Clear()`, and `const double DisplaySeconds = 8`.

- [ ] **Step 1: Write the failing tests**

```csharp
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// One slot, so stacking is impossible by construction and the newest failure is the
/// one on screen. An identical repeat keeps the message alive without announcing it
/// twice — an ongoing problem should not fade on schedule, nor shout.
/// </summary>
public sealed class FailureNoticeTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 9, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheNewestMessageReplacesTheOldOne()
    {
        var notice = new FailureNotice();

        notice.Report("first", Start);
        notice.Report("second", Start);

        Assert.Equal("second", notice.Message);
        Assert.True(notice.HasMessage);
    }

    [Fact]
    public void AnIdenticalRepeat_DoesNotReAnnounce()
    {
        var notice = new FailureNotice();
        var announcements = 0;
        notice.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FailureNotice.Message))
            {
                announcements++;
            }
        };

        notice.Report("the same thing", Start);
        notice.Report("the same thing", Start.AddSeconds(2));

        Assert.Equal(1, announcements);
    }

    [Fact]
    public void AnIdenticalRepeat_ResetsTheDismissTimer()
    {
        var notice = new FailureNotice();
        notice.Report("still broken", Start);
        notice.Report("still broken", Start.AddSeconds(6));

        // Without the reset this would be past the window and cleared.
        notice.Tick(Start.AddSeconds(12));

        Assert.Equal("still broken", notice.Message);
    }

    [Fact]
    public void AMessageExpiresOnItsOwn()
    {
        var notice = new FailureNotice();
        notice.Report("transient", Start);

        notice.Tick(Start.AddSeconds(FailureNotice.DisplaySeconds + 1));

        Assert.Null(notice.Message);
        Assert.False(notice.HasMessage);
    }

    [Fact]
    public void ClearingIsImmediate()
    {
        var notice = new FailureNotice();
        notice.Report("gone on navigate", Start);

        notice.Clear();

        Assert.Null(notice.Message);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~FailureNoticeTests"`
Expected: FAIL to build — `FailureNotice` does not exist.

- [ ] **Step 3: Write the implementation**

`INoticeSink.cs`:

```csharp
namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// Somewhere to say an action failed. One method, because a guard that has to decide
/// how to present a failure is a guard nobody uses.
/// </summary>
public interface INoticeSink
{
    void Report(string message);
}
```

`FailureNotice.cs`:

```csharp
using CommunityToolkit.Mvvm.ComponentModel;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The app's one transient failure message. It is its own object rather than part of
/// ShellViewModel because the shell's constructor already receives every view model
/// that reports into this — making the shell the sink would be a dependency cycle.
/// </summary>
public sealed partial class FailureNotice : ObservableObject, INoticeSink
{
    /// <summary>How long a message stays before it fades.</summary>
    public const double DisplaySeconds = 8;

    private DateTimeOffset _shownAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;

    /// <summary>
    /// The sink entry point. Uses the caller's clock so expiry is testable without a
    /// timer; the shell's tick supplies the real one.
    /// </summary>
    public void Report(string message) => Report(message, DateTimeOffset.Now);

    internal void Report(string message, DateTimeOffset now)
    {
        // The timer restarts either way: a problem that is still happening should not
        // fade on the original schedule. Assigning an identical string raises no
        // PropertyChanged, so a repeat does not announce itself a second time.
        _shownAt = now;
        Message = message;
    }

    /// <summary>Clears the message once its window has passed.</summary>
    public void Tick(DateTimeOffset now)
    {
        if (Message is not null && (now - _shownAt).TotalSeconds > DisplaySeconds)
        {
            Message = null;
        }
    }

    /// <summary>Drops the message now — navigation, or the user moving on.</summary>
    public void Clear() => Message = null;
}
```

Note why `AnIdenticalRepeat_DoesNotReAnnounce` passes without special-casing: `[ObservableProperty]` raises `PropertyChanged` only when the value actually changes, so assigning the same string is silent. The test pins that behaviour rather than a branch, which is why there is no `if (message == Message)` in the code.

- [ ] **Step 4: Run them to verify they pass**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~FailureNoticeTests"`
Expected: PASS, 5 tests.

- [ ] **Step 5: Confirm each test discriminates**

Break each subject once and watch the right red, then revert:
- Make `Report` ignore a second call when `Message` is already set → the replacement test fails.
- Make `Report` assign `Message = null` before the new value → the re-announce test fails with 3 announcements.
- Remove the `_shownAt = now` line → the timer-reset test fails.
- Make `Tick` compare `>=` against `0` → the expiry test still passes; instead make `Tick` a no-op → it fails.

- [ ] **Step 6: Commit**

```bash
git add src/BeBoosted.Desktop/ViewModels/INoticeSink.cs src/BeBoosted.Desktop/ViewModels/FailureNotice.cs tests/BeBoosted.Desktop.Tests/ViewModels/FailureNoticeTests.cs
git commit -m "feat: add the app's one transient failure notice"
```

---

### Task 4: `GuardedViewModelBase`

**Files:**
- Create: `src/BeBoosted.Desktop/ViewModels/GuardedViewModelBase.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/GuardedViewModelBaseTests.cs`

**Interfaces:**
- Consumes: `INoticeSink` from Task 3.
- Produces: `protected bool TryMutate(Action mutation, Action? refresh = null)` and `protected Task<bool> TryMutateAsync(Func<Task> mutation, Action? refresh = null)`.

**The outcomes table this implements.** The return value describes the **mutation**, never the refresh:

| Mutation | Refresh | Returns | Reported |
| --- | --- | --- | --- |
| ok | ok | `true` | nothing |
| ok | threw | `true` | "saved, but the view could not update" |
| threw | ok | `false` | the mutation's message |
| threw | threw | `false` | **the mutation's** message, not the refresh's |

- [ ] **Step 1: Write the failing tests**

```csharp
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

public sealed class GuardedViewModelBaseTests
{
    private sealed class Sink : INoticeSink
    {
        public List<string> Reports { get; } = [];

        public void Report(string message) => Reports.Add(message);
    }

    private sealed class Subject(INoticeSink notices) : GuardedViewModelBase(notices)
    {
        public bool Run(Action mutation, Action? refresh = null) => TryMutate(mutation, refresh);

        public Task<bool> RunAsync(Func<Task> mutation, Action? refresh = null)
            => TryMutateAsync(mutation, refresh);
    }

    [Fact]
    public void ASucceedingMutation_RefreshesAndSaysNothing()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = new Subject(sink).Run(() => { }, () => refreshed = true);

        Assert.True(ok);
        Assert.True(refreshed);
        Assert.Empty(sink.Reports);
    }

    [Fact]
    public void AFailingMutation_ReportsAndStillRefreshes()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = new Subject(sink).Run(
            () => throw new DomainException("That session was already removed."),
            () => refreshed = true);

        Assert.False(ok);
        Assert.True(refreshed, "the list is stale precisely because the write was refused");
        Assert.Equal("That session was already removed.", Assert.Single(sink.Reports));
    }

    [Fact]
    public void AFailingRefreshAfterASuccessfulMutation_DoesNotClaimItDidNotSave()
    {
        var sink = new Sink();

        var ok = new Subject(sink).Run(
            () => { },
            () => throw new InvalidOperationException("view blew up"));

        Assert.True(ok, "the write committed; returning false would invite a duplicate");
        var reported = Assert.Single(sink.Reports);
        Assert.Contains("saved", reported, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("didn't save", reported, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WhenBothFail_TheMutationsErrorIsTheOneReported()
    {
        var sink = new Sink();

        var ok = new Subject(sink).Run(
            () => throw new DomainException("That task no longer exists."),
            () => throw new InvalidOperationException("and the refresh broke too"));

        Assert.False(ok);
        var reported = Assert.Single(sink.Reports);
        Assert.Equal("That task no longer exists.", reported);
    }

    [Fact]
    public void ASqliteFailure_DoesNotRefreshAndDoesNotLeakSql()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = new Subject(sink).Run(
            () => throw new SqliteException("SQLITE_BUSY: database is locked", 5),
            () => refreshed = true);

        Assert.False(ok);
        Assert.False(refreshed, "re-reading the store that just failed is how one error becomes a loop");
        var reported = Assert.Single(sink.Reports);
        Assert.DoesNotContain("SQLITE", reported, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database", reported, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheAsyncOverload_BehavesTheSameOnFailure()
    {
        var sink = new Sink();
        var refreshed = false;

        var ok = await new Subject(sink).RunAsync(
            () => throw new DomainException("Gone."),
            () => refreshed = true);

        Assert.False(ok);
        Assert.True(refreshed);
        Assert.Equal("Gone.", Assert.Single(sink.Reports));
    }

    [Fact]
    public async Task TheAsyncOverload_DoesNotClaimItDidNotSaveWhenOnlyRefreshFailed()
    {
        var sink = new Sink();

        var ok = await new Subject(sink).RunAsync(
            () => Task.CompletedTask,
            () => throw new InvalidOperationException("view blew up"));

        Assert.True(ok);
        Assert.Contains("saved", Assert.Single(sink.Reports), StringComparison.OrdinalIgnoreCase);
    }
}
```

- [ ] **Step 2: Run them to verify they fail**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~GuardedViewModelBaseTests"`
Expected: FAIL to build — `GuardedViewModelBase` does not exist.

- [ ] **Step 3: Write the implementation**

```csharp
using BeBoosted.Domain;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A view model that can report a failure. The sink is a required constructor
/// parameter on purpose: a default would let a guard report into nothing, which is the
/// silent no-op this codebase keeps having to remove. Making it a compile error means
/// the plumbing cannot be forgotten.
/// </summary>
public abstract class GuardedViewModelBase(INoticeSink notices) : ViewModelBase
{
    /// <summary>
    /// Runs a mutation, reports what went wrong, and refreshes. The result describes
    /// the MUTATION, never the refresh — a refresh that failed does not un-happen a
    /// write, and saying "that didn't save" when it did invites a duplicate.
    /// </summary>
    protected bool TryMutate(Action mutation, Action? refresh = null)
    {
        Exception? mutationError = null;
        try
        {
            mutation();
        }
        catch (Exception error)
        {
            mutationError = error;
            Log.Error(error, "A guarded mutation failed");
        }

        return Settle(mutationError, refresh);
    }

    /// <inheritdoc cref="TryMutate"/>
    protected async Task<bool> TryMutateAsync(Func<Task> mutation, Action? refresh = null)
    {
        Exception? mutationError = null;
        try
        {
            await mutation();
        }
        catch (Exception error)
        {
            mutationError = error;
            Log.Error(error, "A guarded async mutation failed");
        }

        return Settle(mutationError, refresh);
    }

    private bool Settle(Exception? mutationError, Action? refresh)
    {
        // Not after a storage failure: re-reading the store that just failed is how one
        // error becomes a loop.
        if (refresh is not null && mutationError is not SqliteException)
        {
            try
            {
                refresh();
            }
            catch (Exception refreshError)
            {
                Log.Error(refreshError, "A guarded refresh failed");

                if (mutationError is null)
                {
                    notices.Report(
                        "Your change was saved, but this view could not be updated. "
                        + "Move away and back to see the current state.");
                    return true;
                }

                // Otherwise the mutation's error is the one that explains what the user
                // was trying to do; the refresh failure is a second-order symptom.
            }
        }

        if (mutationError is not null)
        {
            notices.Report(MessageFor(mutationError));
            return false;
        }

        return true;
    }

    /// <summary>
    /// A DomainException is already a sentence written for a person. Everything else —
    /// a SqliteException above all — gets a written message, with the detail in the log.
    /// </summary>
    private static string MessageFor(Exception error) => error switch
    {
        DomainException => error.Message,
        _ => "That didn't save. Settings → About shows where the log file is.",
    };
}
```

- [ ] **Step 4: Run them to verify they pass**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~GuardedViewModelBaseTests"`
Expected: PASS, 7 tests.

- [ ] **Step 5: Confirm each test discriminates**

Break and revert, one at a time:
- Return `false` when only the refresh failed → the "does not claim it did not save" test fails.
- Report the refresh error instead of the mutation error → the both-fail test fails.
- Drop the `is not SqliteException` condition → the SQLite test fails on `refreshed`.
- Pass `error.Message` through for every type → the SQLite test fails on the leak assertion.
- Skip the refresh when the mutation threw → the "still refreshes" test fails.

- [ ] **Step 6: Commit**

```bash
git add src/BeBoosted.Desktop/ViewModels/GuardedViewModelBase.cs tests/BeBoosted.Desktop.Tests/ViewModels/GuardedViewModelBaseTests.cs
git commit -m "feat: add a guard that reports failures and refreshes stale views"
```

---

### Task 5: The failure bar

**Files:**
- Modify: `src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs:18` (constructor and a property)
- Modify: `src/BeBoosted.Desktop/Views/MainWindow.axaml:93-95` (a new row)
- Modify: `src/BeBoosted.Desktop/App.axaml.cs:48-60` (register the sink)
- Test: `tests/BeBoosted.Desktop.Tests/Ui/FailureBarTests.cs`

**Interfaces:**
- Consumes: `FailureNotice` from Task 3.
- Produces: `ShellViewModel.Failures` (a `FailureNotice`), and the bar's `Name="FailureBar"` for tests to find.

**Placement, and why.** The review notice lives *inside* `CalendarView`; the shell's main column is `RowDefinitions="*,Auto"` with the section `ContentControl` at row 0 and the Inbox scrim and drawer overlaying that same row. The bar becomes a new `Auto` row **above** the section host — so it serves Calendar, Projects and Settings from one place, and being a sibling row rather than an overlay it cannot cover the review notice. The section shifts down as a unit and back again.

- [ ] **Step 1: Write the failing test**

```csharp
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Desktop.Views;

namespace BeBoosted.Desktop.Tests.Ui;

public sealed class FailureBarTests
{
    private static (MainWindow Window, ShellViewModel Shell) Show()
    {
        var shell = TestShell.Create();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 960 };
        window.Show();
        window.CaptureRenderedFrame();
        return (window, shell);
    }

    private static Control? Bar(MainWindow window)
        => window.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(c => c.Name == "FailureBar");

    [AvaloniaFact]
    public void TheBarIsAbsentUntilSomethingFails()
    {
        var (window, _) = Show();

        Assert.True(Bar(window) is null or { IsEffectivelyVisible: false });
    }

    [AvaloniaFact]
    public void AReportedFailure_RendersItsMessage()
    {
        var (window, shell) = Show();

        shell.Failures.Report("That session was already removed.");
        window.CaptureRenderedFrame();

        var bar = Bar(window);
        Assert.NotNull(bar);
        Assert.True(bar!.IsEffectivelyVisible);
        Assert.Contains(
            window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.IsEffectivelyVisible && t.Text == "That session was already removed.");
    }

    /// <summary>
    /// The review notice is the calendar's persistent chrome. A transient failure must
    /// not dismiss it, hide it, or re-derive it — it is a sibling row above the whole
    /// section, not an overlay across the top of it.
    /// </summary>
    [AvaloniaFact]
    public void AFailure_DoesNotDisturbTheReviewNotice()
    {
        var (window, shell) = Show();

        static TextBlock? ReviewText(MainWindow w)
            => w.GetVisualDescendants().OfType<TextBlock>()
                .FirstOrDefault(t => t.IsEffectivelyVisible
                    && t.Text is not null
                    && t.Text.Contains("need an outcome", StringComparison.Ordinal));

        var before = ReviewText(window);
        Assert.NotNull(before);

        shell.Failures.Report("Something went wrong.");
        window.CaptureRenderedFrame();

        var during = ReviewText(window);
        Assert.NotNull(during);
        Assert.Equal(before!.Text, during!.Text);
    }
}
```

`TestShell.Create()` seeds a scene that already has an elapsed unresolved block, so the review notice renders. If the third test cannot find it, seed one the way `FeatureScreenshotCaptureTests` does — a one-off session three days before `TestShell.DesignDate` with no outcome — rather than deleting the assertion.

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~FailureBarTests"`
Expected: FAIL to build — `ShellViewModel.Failures` does not exist.

- [ ] **Step 3: Register the sink**

In `App.axaml.cs`, before the view models at `:54`:

```csharp
            services.AddSingleton<FailureNotice>();
            services.AddSingleton<INoticeSink>(sp => sp.GetRequiredService<FailureNotice>());
```

Both registrations point at one instance: the shell binds the concrete type, the guarded view models take the interface.

- [ ] **Step 4: Take and expose it on the shell**

Add `FailureNotice failures` to `ShellViewModel`'s constructor parameter list and assign:

```csharp
    public FailureNotice Failures { get; }
```

- [ ] **Step 5: Add the row**

In `MainWindow.axaml`, change the main column's `RowDefinitions="*,Auto"` to `RowDefinitions="Auto,*,Auto"`, move the `ContentControl`, `InboxScrim` and `InboxDrawer` from `Grid.Row="0"` to `Grid.Row="1"`, move whatever currently sits at `Grid.Row="1"` to `Grid.Row="2"`, and add:

```xml
      <!-- Failure notice: its own row above the section host, not an overlay, so it
           cannot cover the calendar's own review notice. The section shifts down as a
           unit while this is showing. -->
      <Border Grid.Row="0" Name="FailureBar"
              IsVisible="{Binding Failures.HasMessage}"
              Background="{StaticResource BrushWorkbenchCream}"
              BorderBrush="{StaticResource BrushRuleMedium}" BorderThickness="0,0,0,1"
              Padding="18,7">
        <TextBlock Text="{Binding Failures.Message}" VerticalAlignment="Center"
                   TextWrapping="Wrap"
                   FontSize="{StaticResource TextSizeSmall}" />
      </Border>
```

- [ ] **Step 6: Run to verify it passes**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~FailureBarTests"`
Expected: PASS, 3 tests.

Then run the full Desktop suite — moving grid rows is the kind of change that breaks rendered tests elsewhere. Read any failure rather than adjusting the test to match.

- [ ] **Step 7: Confirm the tests discriminate**

Pin `IsVisible="False"` on the bar → tests 1 passes, 2 fails. Move the bar into `Grid.Row="1"` as an overlay → test 3 should fail on the review notice no longer being findable; if it does not, the third test is not witnessing its subject and needs tightening before you continue.

- [ ] **Step 8: Commit**

```bash
git add src/BeBoosted.Desktop tests/BeBoosted.Desktop.Tests/Ui/FailureBarTests.cs
git commit -m "feat: render the failure notice above the section host"
```

---

### Task 6: The backstop

**Files:**
- Create: `src/BeBoosted.Desktop/FailureBackstop.cs`
- Modify: `src/BeBoosted.Desktop/Program.cs`
- Test: `tests/BeBoosted.Desktop.Tests/FailureBackstopTests.cs`

**Interfaces:**
- Consumes: Task 2's finding about what the dispatcher hook covers.
- Produces: `FailureBackstop.Install()`, and `internal static bool MustStop(Exception error, DateTimeOffset now)` for tests.

- [ ] **Step 1: Write the failing tests**

```csharp
using System.Runtime.InteropServices;
using BeBoosted.Desktop;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests;

/// <summary>
/// Continuing from the dispatcher hook is best effort — Handled keeps the process
/// alive, it does not make the interrupted operation's state coherent. These pin the
/// conditions under which continuing is not even that.
/// </summary>
public sealed class FailureBackstopTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 9, 17, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnOrdinaryException_MayContinue()
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.False(breaker.MustStop(new InvalidOperationException("ordinary"), Start));
    }

    [Theory]
    [MemberData(nameof(CorruptedState))]
    public void ACorruptedStateException_MustStop(Exception error)
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.True(breaker.MustStop(error, Start));
    }

    public static TheoryData<Exception> CorruptedState() =>
    [
        new OutOfMemoryException(),
        new AccessViolationException(),
        new SEHException(),
    ];

    [Theory]
    [InlineData(11)] // SQLITE_CORRUPT
    [InlineData(26)] // SQLITE_NOTADB
    public void SqliteCorruption_MustStop(int code)
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.True(breaker.MustStop(new SqliteException("corrupt", code), Start));
    }

    [Theory]
    [InlineData(13)] // SQLITE_FULL
    [InlineData(10)] // SQLITE_IOERR
    public void DiskFullAndIoErrors_MayContinue(int code)
    {
        var breaker = new FailureBackstop.Breaker();

        Assert.False(
            breaker.MustStop(new SqliteException("disk", code), Start),
            "the user can sometimes act on these, so reporting beats stopping");
    }

    [Fact]
    public void TheSameFailureRepeating_TripsTheBreaker()
    {
        var breaker = new FailureBackstop.Breaker();

        for (var i = 0; i < 3; i++)
        {
            Assert.False(breaker.MustStop(new InvalidOperationException("spinning"), Start.AddSeconds(i)));
        }

        Assert.True(
            breaker.MustStop(new InvalidOperationException("spinning"), Start.AddSeconds(4)),
            "continuing has become a loop");
    }

    [Fact]
    public void TheSameFailureSpacedOut_DoesNotTripIt()
    {
        var breaker = new FailureBackstop.Breaker();

        for (var i = 0; i < 6; i++)
        {
            Assert.False(breaker.MustStop(
                new InvalidOperationException("occasional"),
                Start.AddSeconds(i * 20)));
        }
    }
}
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~FailureBackstopTests"`
Expected: FAIL to build — `FailureBackstop` does not exist.

- [ ] **Step 3: Write the implementation**

```csharp
using System.Runtime.InteropServices;
using Avalonia.Threading;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop;

/// <summary>
/// The net under everything. Without it an unguarded call site kills the process with
/// no dialog and no line in the log — the failure that leaves a user nothing to report
/// and a developer nothing to read.
/// </summary>
public static class FailureBackstop
{
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADb = 26;

    private static readonly Breaker Repeats = new();
    private static INoticeSinkBridge? _bridge;

    /// <summary>Set once the shell exists, so the backstop can reach the notice bar.</summary>
    public static void AttachUi(INoticeSinkBridge bridge) => _bridge = bridge;

    public static void Install()
    {
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            Log.Error(e.Exception, "Unhandled exception on the UI thread");

            if (Repeats.MustStop(e.Exception, DateTimeOffset.Now))
            {
                Fatal(e.Exception);
                return;
            }

            // Best effort: Handled keeps the process running, it does not make the
            // interrupted operation's state coherent.
            _bridge?.Report(
                "Something went wrong and the last action may not have been saved. "
                + "Settings → About shows where the log file is.");
            e.Handled = true;
        };

        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            // Log and mark observed. SetObserved prevents escalation; it does not
            // resume the abandoned task, and by now there is no user action to attribute
            // this to and nothing to refresh — so no notice.
            Log.Error(e.Exception, "Unobserved task exception");
            e.SetObserved();
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // Cannot be marked handled. Log and terminate; the window is a courtesy.
            Fatal(e.ExceptionObject as Exception);
        };
    }

    /// <summary>
    /// Logging and termination are the reliable path. This handler can run before
    /// Log.Logger is assigned — where the call is silently dropped into Serilog's
    /// no-op default — and on a thread that cannot show a window at all. So both are
    /// attempted and neither is allowed to prevent the exit.
    /// </summary>
    private static void Fatal(Exception? error)
    {
        try
        {
            Log.Fatal(error, "Fatal: the app cannot safely continue");
            Log.CloseAndFlush();
        }
        catch
        {
            // Nothing useful to do if logging itself is what is broken.
        }

        try
        {
            _bridge?.ShowFatal(
                "BeBoosted has to close.",
                $"{error?.Message ?? "An unexpected error occurred."}\n\n"
                + "Your saved work is unaffected. Details are in the log file.");
        }
        catch
        {
            // The window is best effort; the exit is not.
        }

        Environment.Exit(1);
    }

    /// <summary>Lets the backstop reach the UI without depending on a view model.</summary>
    public interface INoticeSinkBridge
    {
        void Report(string message);

        void ShowFatal(string title, string detail);
    }

    /// <summary>
    /// The rule that turns "keep running" from optimistic into safe: the dangerous case
    /// is not one bad exception, it is the same one forever.
    /// </summary>
    internal sealed class Breaker
    {
        private const int Limit = 3;
        private static readonly TimeSpan Window = TimeSpan.FromSeconds(30);

        private readonly List<(Type Kind, DateTimeOffset At)> _seen = [];

        public bool MustStop(Exception error, DateTimeOffset now)
        {
            if (error is OutOfMemoryException or AccessViolationException or SEHException)
            {
                return true;
            }

            if (error is SqliteException { SqliteErrorCode: SqliteCorrupt or SqliteNotADb })
            {
                return true;
            }

            _seen.RemoveAll(entry => now - entry.At > Window);
            var kind = error.GetType();
            var repeats = _seen.Count(entry => entry.Kind == kind);
            _seen.Add((kind, now));

            return repeats >= Limit;
        }
    }
}
```

- [ ] **Step 4: Install it**

In `Program.cs`, before `StartWithClassicDesktopLifetime`:

```csharp
    [STAThread]
    public static void Main(string[] args)
    {
        FailureBackstop.Install();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }
```

Then, in `App.axaml.cs` after the main window is assigned, call `FailureBackstop.AttachUi(...)` with a small adapter that forwards `Report` to the resolved `FailureNotice` and `ShowFatal` to a new `StartupErrorWindow` shown via `Show()`.

**`StartupErrorWindow` is reusable as a type, not as a mechanism.** Today it is assigned to `desktop.MainWindow` before the lifetime starts and never shown; its Close button calls `Close()`, which ends the app only because it *is* the main window. At runtime, show it and then shut the application down — do not let it dismiss back to a shell whose state is unknown.

- [ ] **Step 5: Run to verify they pass**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~FailureBackstopTests"`
Expected: PASS, 11 facts across the theories.

- [ ] **Step 6: Confirm the tests discriminate**

Remove the corrupted-state branch → those theories fail. Change `repeats >= Limit` to `repeats > Limit` → the breaker test fails on the fourth call. Drop the `RemoveAll` window prune → the spaced-out test fails.

- [ ] **Step 7: Commit**

```bash
git add src/BeBoosted.Desktop/FailureBackstop.cs src/BeBoosted.Desktop/Program.cs src/BeBoosted.Desktop/App.axaml.cs tests/BeBoosted.Desktop.Tests/FailureBackstopTests.cs
git commit -m "feat: log and report what escapes instead of dying silently"
```

---

### Task 7: Route the completion toggles

**Files:**
- Modify: the files holding cluster 1 of Task 1's inventory — expected to include `ViewModels/DailyListViewModel.cs`, `ViewModels/TaskRowViewModel.cs`, `ViewModels/ProjectDetailViewModel.cs`, `ViewModels/CalendarViewModel.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/GuardedCallSiteTests.cs` (create)

**Interfaces:**
- Consumes: `GuardedViewModelBase` from Task 4, `INoticeSink` from Task 3.
- Produces: nothing new. This is routing.

**Work from `docs/qa/failure-reporting-inventory-2026-09-17.md`, cluster 1.** That document is the authority on which sites exist, not this plan — it was verified against the code and this was not.

This is the largest cluster and the one that sets the pattern for Tasks 8 and 9. It is also the one the user meets most: the Today checkbox, the Week occurrence circle, the project row circle, Inbox row completion.

- [ ] **Step 1: Write the failing test**

One test per view model in the cluster, all the same shape. For `DailyListViewModel`:

```csharp
[Fact]
public void TickingARowWhoseTaskIsGone_ReportsInsteadOfThrowing()
{
    var tasks = new InMemoryTaskRepository();
    var blocks = new InMemoryCalendarBlockRepository();
    var shell = TestShell.Create(tasks: tasks, blocks: blocks);
    var task = TaskItem.Create("Vanishes", DateTimeOffset.Now);
    tasks.Add(task);
    shell.Calendar.Reload();

    var row = shell.Calendar.Daily.UnscheduledRows.Single(r => r.Title == "Vanishes");
    tasks.Remove(task.Id);   // another pane deleted it

    var exception = Record.Exception(() => row.ToggleDoneCommand.Execute(null));

    Assert.Null(exception);
    Assert.True(shell.Failures.HasMessage);
}
```

Use whatever removal the in-memory double offers; if it has none, add one to the double rather than reaching into the repository, and say so in the report.

- [ ] **Step 2: Run to verify it fails**

Expected: FAIL — the `DomainException` escapes `Record.Exception` is designed to catch, so the assertion on `exception` is what fails, or the test fails on `HasMessage`.

- [ ] **Step 3: Change the base class and route the call**

For each view model in the cluster: change `: ViewModelBase` to `: GuardedViewModelBase`, take `INoticeSink notices` in the constructor and pass it to the base, then wrap each cluster-1 call:

```csharp
// before
private void CompleteRow(TaskId id)
{
    if (_calendar.CompleteTask(id))
    {
        _owner.NotifyTasksMutated();
    }
}

// after
private void CompleteRow(TaskId id)
    => TryMutate(
        () =>
        {
            if (_calendar.CompleteTask(id))
            {
                _owner.NotifyTasksMutated();
            }
        },
        refresh: Refresh);
```

Pass the view model's own rebuild as `refresh` — the stale row is the whole reason the write was refused.

Every constructor you change has call sites: DI registration in `App.axaml.cs`, and `TestDoubles.cs` in the test project. Update both.

- [ ] **Step 4: Run to verify it passes**

Run the new tests, then the full Desktop suite.

- [ ] **Step 5: Confirm each test discriminates**

Unwrap one `TryMutate` back to a bare call → that view model's test fails with the escaped exception. Revert.

- [ ] **Step 6: Commit**

```bash
git add src/BeBoosted.Desktop tests/BeBoosted.Desktop.Tests
git commit -m "fix: report instead of crashing when a completion target is gone"
```

---

### Task 8: Route calendar manipulation, plan drafts, and project or file CRUD

**Files:**
- Modify: the files holding clusters 2, 3 and 4 of Task 1's inventory
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/GuardedCallSiteTests.cs` (extend)

**Interfaces:**
- Consumes: `GuardedViewModelBase`, `INoticeSink`.
- Produces: nothing new.

Three clusters in one task because they are the same mechanical change against the same helper, and a reviewer judging one would judge all three identically. Follow Task 7's pattern exactly.

Two things in these clusters are worth attention rather than autopilot:

**The plan-draft sites are inconsistent with their own siblings.** `ResizeBlock` is already guarded while `MoveBlock` beside it is not. Match the guarded sibling's behaviour rather than inventing a third pattern — and if the sibling reports somewhere sensible already, route the new one to the same place instead of the shell bar.

**Two File-surface calls bypass `TryListMutation`**, the guard that file already defines and uses at nine other sites. Those two route through `TryListMutation` — the local guard with the better-placed notice — not through the new shell-level one. The spec is explicit that editor and file surfaces keep reporting where they do.

- [ ] **Step 1: Write the failing tests**

One per cluster, same shape as Task 7: make the target vanish, invoke the command, assert no exception escapes and a message was reported. For the File-surface pair, assert `GroupNotice` is set rather than the shell bar.

- [ ] **Step 2: Run to verify they fail**

- [ ] **Step 3: Route the calls**

- [ ] **Step 4: Run to verify they pass, then the full Desktop suite**

- [ ] **Step 5: Confirm each test discriminates**

- [ ] **Step 6: Commit**

```bash
git add src/BeBoosted.Desktop tests/BeBoosted.Desktop.Tests
git commit -m "fix: guard calendar, plan-draft and project mutations"
```

---

### Task 9: The async commands and the constructor

**Files:**
- Modify: `src/BeBoosted.Desktop/ViewModels/ChatViewModel.cs`, `src/BeBoosted.Desktop/ViewModels/ShellViewModel.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/GuardedCallSiteTests.cs` (extend)

**Interfaces:**
- Consumes: `TryMutateAsync` from Task 4.
- Produces: nothing new.

**The async hazard is the command, not `async void`.** No `async void` handler in this app calls an Application method. `[RelayCommand]` on an `async Task` method generates an `AsyncRelayCommand` with default options, which awaits the task and rethrows on the captured synchronization context — so the exception surfaces from a continuation and the button that invoked it cannot catch it. That is `async void` behaviour by another name.

On `ChatViewModel`, scope this to what actually throws. Task 1 disproved the spec's claim that `SubmitAsync` is the likeliest crash: `RoutedAiProvider` already degrades every backend HTTP, timeout and parse failure, so those never reach the command. What remains real is `AcceptDrafts`, which reaches `TaskItem.Create` with an empty title — user-reachable by clearing a draft's title and pressing "Add all".

**Priority Sort has three paths, not one.** Task 1's inventory disproved the spec's claim that this is only a constructor case: `PrioritySortService.Complete` is also reached from `BuildPlanNow` and from `Answer`. Guarding only the construction sites would leave both of those bare while looking finished. So `PrioritySortViewModel` becomes a `GuardedViewModelBase` for the `BuildPlanNow` and `Answer` paths, **and** the constructor stays guarded at its two construction sites in `ShellViewModel` — a helper that wraps a method body cannot wrap a throw from `new` — `TryMutate(() => { _sort = new PrioritySortViewModel(...); })` around the construction, with the shell's own refresh as the refresh.

- [ ] **Step 1: Write the failing tests**

For the chat command, make the AI provider throw — `TestShell` already allows substituting one — invoke `SubmitCommand`, and assert no exception escapes and a message was reported. For the constructor, make the priority-sort service throw and assert starting a sort session reports rather than crashing.

- [ ] **Step 2: Run to verify they fail**

- [ ] **Step 3: Route both**

`ChatViewModel` becomes a `GuardedViewModelBase` and wraps its awaited calls in `TryMutateAsync`. `ShellViewModel` wraps the two `new PrioritySortViewModel(...)` sites.

Note that `ShellViewModel` becoming guarded means it takes `INoticeSink` as well as `FailureNotice` — both resolve to the one instance registered in Task 5.

- [ ] **Step 4: Run to verify they pass, then the full Desktop suite**

- [ ] **Step 5: Confirm each test discriminates**

- [ ] **Step 6: Commit**

```bash
git add src/BeBoosted.Desktop tests/BeBoosted.Desktop.Tests
git commit -m "fix: guard the async capture command and the priority-sort constructor"
```

---

### Task 10: Give the nine partial catches their storage half

**Files:**
- Modify: the files holding bucket B of Task 1's inventory — expected to be `ViewModels/CalendarViewModel.cs`, `ViewModels/DailyListViewModel.cs`, `ViewModels/FileDetailViewModel.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/GuardedCallSiteTests.cs` (extend)

**Interfaces:**
- Consumes: nothing.
- Produces: nothing.

These nine already catch `DomainException` and report it somewhere sensible. They let `SqliteException` through. **They keep reporting exactly where they do** — this task adds a type to a `catch` clause and changes nothing about placement.

- [ ] **Step 1: Write the failing test**

Pick the two sites with the clearest surface — one routing to `editor.Error` and one to `ImportNotice` — and assert a `SqliteException` from the service reaches that surface rather than escaping. Use a repository double that throws `SqliteException`.

- [ ] **Step 2: Run to verify it fails**

- [ ] **Step 3: Add the type**

```csharp
// before
catch (DomainException exception)
{
    editor.Error = exception.Message;
}

// after
catch (DomainException exception)
{
    editor.Error = exception.Message;
}
catch (SqliteException error)
{
    Log.Error(error, "Storage failed during an editor operation");
    editor.Error = "That didn't save. Settings → About shows where the log file is.";
}
```

Never surface the `SqliteException`'s own message — it carries SQL and file paths.

The `FileDetailViewModel.ImportFile` site catches a filtered set (`IOException or UnauthorizedAccessException or DomainException`); add `SqliteException` to that filter rather than writing a second clause.

- [ ] **Step 4: Run to verify it passes, then the full Desktop suite**

- [ ] **Step 5: Confirm the test discriminates**

Remove the new `catch` → the test fails with the escaped `SqliteException`.

- [ ] **Step 6: Commit**

```bash
git add src/BeBoosted.Desktop tests/BeBoosted.Desktop.Tests
git commit -m "fix: catch storage failures where domain refusals are already caught"
```

---

### Task 11: Stop a preference write from killing the app

**Files:**
- Modify: the twelve settings-persistence sites in Task 1's inventory — `ViewModels/SettingsViewModel.cs`, `ViewModels/CalendarViewModel.cs` (the `SetLastCalendarView` call), `Platform/WindowStateService.cs`
- Test: `tests/BeBoosted.Desktop.Tests/ViewModels/PreferenceWriteTests.cs` (create)

**Interfaces:**
- Consumes: nothing. This task deliberately does **not** use `GuardedViewModelBase`.
- Produces: nothing.

**Why these are separate, and why they are quieter.** Task 1's verified inventory found twelve writes that persist a preference — the last calendar view, window position, a settings toggle. They can throw `SqliteException` and nothing catches them, so they meet the same bar as the rest of bucket A. But they fit none of the five behaviour clusters, and one of them lives in `WindowStateService`, which is not a view model and cannot inherit the guard.

They also want different handling. A preference write is not an action the user asked for and not one they can do anything about. A bar reading "that didn't save" about the window position is noise about something nobody requested. So these get a **log-only** guard: the app must not die, and that is all.

- [ ] **Step 1: Write the failing test**

```csharp
using BeBoosted.Desktop.ViewModels;
using Microsoft.Data.Sqlite;

namespace BeBoosted.Desktop.Tests.ViewModels;

/// <summary>
/// A preference write is incidental — the user did not ask for it and cannot act on
/// its failure. It must not crash the app, and it must not interrupt with a notice
/// about something nobody requested.
/// </summary>
public sealed class PreferenceWriteTests
{
    [Fact]
    public void AFailedPreferenceWrite_DoesNotThrowAndDoesNotNotify()
    {
        var settings = new ThrowingSettingsStore();
        var shell = TestShell.Create(settings: settings);

        var exception = Record.Exception(() => shell.Calendar.ViewKind = CalendarViewKind.Week);

        Assert.Null(exception);
        Assert.False(shell.Failures.HasMessage, "a preference the user never asked to save is not worth a bar");
    }

    private sealed class ThrowingSettingsStore : ISettingsStore
    {
        public void SetLastCalendarView(CalendarViewKind kind)
            => throw new SqliteException("database is locked", 5);

        // Remaining members delegate to an in-memory store or throw NotSupportedException
        // if this test does not reach them.
    }
}
```

Match `ISettingsStore`'s real member list — read the interface rather than trusting this sketch, and if `TestShell.Create` has no `settings` parameter, add one the way it takes `tasks` and `blocks`.

- [ ] **Step 2: Run to verify it fails**

Run: `dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~PreferenceWriteTests"`
Expected: FAIL — the `SqliteException` escapes and `Record.Exception` returns it.

- [ ] **Step 3: Guard the twelve sites**

At each, wrap the write and log without reporting:

```csharp
// before
_settings.SetLastCalendarView(value);

// after
try
{
    _settings.SetLastCalendarView(value);
}
catch (SqliteException error)
{
    // A preference the user did not ask to save. Losing it is a nuisance; crashing
    // over it is not acceptable, and a notice about it would be noise.
    Log.Error(error, "Could not persist a preference");
}
```

Use the site list in `docs/qa/failure-reporting-inventory-2026-09-17.md`. Catch `SqliteException` specifically — a `DomainException` from a preference write would be a real bug and should not be swallowed.

- [ ] **Step 4: Run to verify it passes, then the full Desktop suite**

- [ ] **Step 5: Confirm the test discriminates**

Remove one `catch` → the test fails with the escaped exception. Change the `catch` to also call `notices.Report(...)` → the `HasMessage` assertion fails. Revert both.

- [ ] **Step 6: Commit**

```bash
git add src/BeBoosted.Desktop tests/BeBoosted.Desktop.Tests/ViewModels/PreferenceWriteTests.cs
git commit -m "fix: a failed preference write no longer kills the app"
```

---

### Task 12: Gates, and a look at the result

**Files:**
- No source changes unless the look-through finds something.

This task ships nothing. It proves the pass against the rendered app, because a notice nobody can read is not a notice.

- [ ] **Step 1: Run the full gates**

```bash
dotnet test BeBoosted.slnx
dotnet build BeBoosted.slnx -warnaserror
dotnet format BeBoosted.slnx --verify-no-changes
```

Expected: both suites green, no warnings, no format diff. If a gate fails, stop and report rather than repairing — a failure here means something upstream is wrong.

- [ ] **Step 2: Capture the screenshot set**

```bash
BEBOOSTED_SCREENSHOT_DIR=$TEMP/bb-failures dotnet test tests/BeBoosted.Desktop.Tests --filter "FullyQualifiedName~ScreenshotCapture"
```

- [ ] **Step 3: Add a capture with the bar showing**

The existing captures have no failure to show. Add one to `FeatureScreenshotCaptureTests` that reports a message before capturing, at both 1280×800 and 1440×960, on the Calendar section where the review notice is also visible.

- [ ] **Step 4: Actually look at them**

Confirm by eye:

- the failure bar is legible and reads as a notice, not as chrome
- **the review notice is still there, below it, unmoved and unchanged**
- the section content below has shifted down as a unit rather than being clipped or overlapped
- a long message wraps rather than truncating
- the bar looks right on Projects and Settings too, where there is no review notice above it

A rendered check is not optional here. This project has shipped a control that was never once clickable and a placeholder overwritten before it rendered — both passed a fully green suite, and both were found by looking.

- [ ] **Step 5: Commit anything the look-through fixes**

If the screenshots reveal a problem, fix it with a test first, the way every other task in this plan works.

---

## Self-Review

**1. Spec coverage.** Transient bar and its placement → Task 5. One message, latest wins, dedup, expiry → Task 3. The guard with three outcomes → Task 4. Refresh on failure, guarded refresh, no retry after SQLite → Task 4. Sync and async → Task 4. Required sink → Tasks 3-5. Three hooks and their different powers → Task 6. Three mandatory stop conditions and the repeat breaker → Task 6. Best-effort fatal window → Task 6. Message policy → Task 4 and Task 10. The 26 sites → Tasks 7-9. The 9 partial catches → Task 10. The constructor case → Task 9. The async command case → Task 9. The dispatcher-scope question → Task 2. Verified inventory → Task 1. Every spec Testing bullet maps to a task.

**2. Placeholder scan.** No TBD or TODO. Tasks 7, 8 and 10 name their *pattern* with real before/after code and defer the *site list* to Task 1's verified inventory — deliberately, because that document is checked against the code and this plan is not. That is a dependency on a produced artifact, not an unwritten step.

**3. Type consistency.** `INoticeSink.Report(string)` (Task 3) is what `GuardedViewModelBase` calls (Task 4) and what `FailureBackstop.INoticeSinkBridge` mirrors (Task 6). `FailureNotice.HasMessage` and `.Message` (Task 3) are what `MainWindow.axaml` binds (Task 5). `ShellViewModel.Failures` (Task 5) is what `FailureBarTests` and Tasks 7-9's tests read. `TryMutate` / `TryMutateAsync` signatures are identical everywhere they appear.

**One thing the implementer should know up front:** Task 1 can invalidate Tasks 7-10's scope, and that is the point of running it first. If the verified inventory finds 19 sites rather than 26, or finds a cluster that does not exist, the later tasks shrink — take the verified number and say so, rather than hunting for sites to match a count in this document.
