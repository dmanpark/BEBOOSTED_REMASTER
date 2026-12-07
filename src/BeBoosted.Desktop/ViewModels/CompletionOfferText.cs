using BeBoosted.Application.Projects;
using BeBoosted.Domain.Projects.Sections;

namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// The completion offer's words, from the spec's Copy table: the Calendar toast's notice and the
/// action it offers, which the project page's inline button shows too.
/// </summary>
public static class CompletionOfferText
{
    /// <summary><c>Completed "{task}".</c></summary>
    public static string Notice(CompletionOffer offer) => $"Completed \"{offer.TaskTitle}\".";

    /// <summary><c>Mark "{item}" done</c> for a Tracker item; <c>Check off "{step}"</c> for a Sequence step.</summary>
    public static string Action(CompletionOffer offer)
        => offer.Kind == SectionKind.Sequence
            ? $"Check off \"{offer.ItemTitle}\""
            : $"Mark \"{offer.ItemTitle}\" done";
}

/// <summary>
/// Where a task completed, which decides where its completion offer goes (the owner's ruling,
/// 2026-12-04): a Calendar surface (Today's list, Week, and the task editor opened from them)
/// shows it on the Calendar's toast; the project page (its rows, and the task editor opened from
/// them) under the completed row; anywhere else (the Inbox, the Desk) nowhere. The Horizon
/// drawer sits on the Calendar screen, so the editor opened from it is a Calendar surface too
/// (the owner's ruling, 2026-12-07).
/// </summary>
public enum CompletionOfferPlace
{
    Calendar,
    Project,
    None,
}
