using BeBoosted.Domain;
using Microsoft.Data.Sqlite;
using Serilog;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// A view model that can report a failure. The sink is a required constructor
/// parameter on purpose: a default would let a guard report into nothing, which is the
/// silent no-op this codebase keeps having to remove. Making it a compile error means
/// the plumbing cannot be forgotten, and validating it in the constructor means a null
/// or a DI misregistration fails there rather than silently at the first report — the
/// one moment the user needs the message.
/// </summary>
public abstract class GuardedViewModelBase : ViewModelBase
{
    /// <summary>
    /// Protected, not private: a view model that builds guarded children (a row, a
    /// child editor) needs this same sink to construct them, and a private field would
    /// force every such view model to keep its own duplicate copy just to forward it.
    /// </summary>
    protected readonly INoticeSink _notices;

    protected GuardedViewModelBase(INoticeSink notices)
    {
        ArgumentNullException.ThrowIfNull(notices);
        _notices = notices;
    }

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

    /// <summary>
    /// Runs a read and reports a failure in <paramref name="failureSentence"/>. A read saves
    /// nothing, so the mutation guard's "That didn't save" would be untrue here. A
    /// DomainException is already a sentence for a person and is reported as written. The
    /// error is logged, and nothing is read again.
    /// </summary>
    protected bool TryRead(Action read, string failureSentence)
    {
        try
        {
            read();
            return true;
        }
        catch (Exception error)
        {
            Log.Error(error, "A guarded read failed");
            _notices.Report(error is DomainException ? error.Message : failureSentence);
            return false;
        }
    }

    /// <summary>
    /// Binding an async lambda to <see cref="Action"/> compiles as `async void`:
    /// everything after the first `await` escapes <see cref="TryMutate(Action, Action?)"/>
    /// entirely, and the guard silently does nothing. This overload exists only so that
    /// mistake is a compile error — call <see cref="TryMutateAsync"/> instead.
    /// </summary>
    [Obsolete("Use TryMutateAsync.", true)]
    protected bool TryMutate(Func<Task> mutation, Action? refresh = null) =>
        throw new NotSupportedException("Use TryMutateAsync.");

    /// <inheritdoc cref="TryMutate(Action, Action?)"/>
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

    /// <summary>What the guard says when a write landed and the view could not be brought up to date.</summary>
    protected const string SavedButNotUpdatedText =
        "Your change was saved, but this view could not be updated. "
        + "Move away and back to see the current state.";

    /// <summary>
    /// Runs what follows a write that has already succeeded (the refresh and its announcement,
    /// and anything said after them), for a caller that cannot hand its refresh to
    /// <see cref="TryMutate(Action, Action?)"/> because it must not refresh after a refusal.
    /// A failure here is logged and reported as the guard reports a failed refresh, and never
    /// escapes: the write stands. Returns false when it failed.
    /// </summary>
    protected bool AfterSave(Action followUp)
    {
        try
        {
            followUp();
            return true;
        }
        catch (Exception refreshError)
        {
            Log.Error(refreshError, "A guarded refresh failed");
            _notices.Report(SavedButNotUpdatedText);
            return false;
        }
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
                    _notices.Report(SavedButNotUpdatedText);
                    return true;
                }

                // Otherwise the mutation's error is the one that explains what the user
                // was trying to do; the refresh failure is a second-order symptom.
            }
        }

        if (mutationError is not null)
        {
            _notices.Report(MessageFor(mutationError));
            return false;
        }

        return true;
    }

    /// <summary>
    /// A DomainException is already a sentence written for a person. A SqliteException
    /// gets its own arm: the refresh above was skipped for it, so the view on screen is
    /// unverified and the message must say so — a claim that would be wrong on the other
    /// arm, where the refresh did run. Everything else gets a written message pointing at
    /// where the detail actually lives, with the detail itself going to the log.
    /// </summary>
    private static string MessageFor(Exception error) => error switch
    {
        DomainException => error.Message,
        SqliteException => "That didn't save, and what's on screen may be out of date. "
            + "Settings → About shows your data folder; the log is in its logs subfolder.",
        _ => "That didn't save. Settings → About shows your data folder; the log is in its logs subfolder.",
    };
}
