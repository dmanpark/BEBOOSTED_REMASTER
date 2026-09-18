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
