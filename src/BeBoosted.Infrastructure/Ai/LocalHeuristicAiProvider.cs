using System.Globalization;
using System.Text.RegularExpressions;
using BeBoosted.Application.Ai;
using BeBoosted.Application.Projects;
using BeBoosted.Domain;
using BeBoosted.Domain.Projects;

namespace BeBoosted.Infrastructure.Ai;

/// <summary>
/// The deterministic local AI provider: rule-based sentence splitting, duration/deadline
/// parsing, project-name matching, and keyword retrieval over the project-scoped index.
/// Exercises every AI workflow without any network or API key; a real provider can be
/// registered behind the same <see cref="IAiProvider"/> port later.
/// </summary>
public sealed partial class LocalHeuristicAiProvider(
    IResourceRepository resources,
    IProjectRepository projects) : IAiProvider
{
    private static readonly string[] Stopwords =
    [
        "the", "and", "for", "that", "this", "with", "from", "what", "when", "where",
        "which", "should", "would", "could", "about", "have", "does", "will", "them",
        "your", "mine", "into", "than", "then", "week", "today",
    ];

    public Task<CaptureExtractionResult> ExtractTasksAsync(
        string message, AiContext context, CancellationToken cancellationToken = default)
    {
        var drafts = new List<ExtractedTaskDraft>();
        var knownProjects = projects.GetAll().Select(project => (project.Id, project.Name)).ToList();
        foreach (var sentence in SplitSentences(message))
        {
            var deadline = CapturePhraseParser.ParseDeadline(sentence, context.Today);
            var duration = CapturePhraseParser.ParseDuration(sentence);
            var title = CleanTitle(sentence);
            if (title.Length < 3)
            {
                continue;
            }

            var projectId = CapturePhraseParser.MatchProject(sentence, knownProjects)?.Id ?? context.ActiveProjectId;

            duration ??= DefaultDurationFor(title);
            drafts.Add(new ExtractedTaskDraft(title, duration, deadline, projectId, "from your message"));
        }

        return Task.FromResult(new CaptureExtractionResult(drafts));
    }

    public Task<TaskMetadataSuggestion> SuggestMetadataAsync(
        string title, AiContext context, CancellationToken cancellationToken = default)
        => Task.FromResult(new TaskMetadataSuggestion(
            CapturePhraseParser.ParseDuration(title) ?? DefaultDurationFor(title),
            CapturePhraseParser.ParseDeadline(title, context.Today)));

    public Task<ProjectAnswerResult> AnswerQuestionAsync(
        ProjectId projectId, string question, CancellationToken cancellationToken = default)
    {
        var cited = Score(projectId, question).Values
            .OrderByDescending(entry => entry.Score)
            .ThenBy(entry => entry.Resource.AddedAt)
            .Take(3)
            .Select(entry => entry.Resource)
            .ToList();

        return Task.FromResult(ComposeAnswer(cited));
    }

    /// <summary>
    /// Only resources the question's terms find are candidates, ranked by the question's
    /// score. The passage's terms break ties between equal question scores and nothing more:
    /// a passage of up to 1,000 characters would otherwise outweigh a short question and
    /// match nearly everything. The note the passage comes from is never cited to itself.
    /// </summary>
    public Task<ProjectAnswerResult> AnswerPassageAsync(
        Resource resource,
        string passage,
        string question,
        AiContext context,
        CancellationToken cancellationToken = default)
    {
        if (context.ActiveProjectId is not { } projectId)
        {
            throw new ArgumentException("A passage question needs an active project.", nameof(context));
        }

        var candidates = Score(projectId, question);
        candidates.Remove(resource.Id);
        var passageScores = candidates.Count == 0
            ? []
            : Score(projectId, passage);
        var cited = candidates.Values
            .OrderByDescending(entry => entry.Score)
            .ThenByDescending(entry => passageScores.TryGetValue(entry.Resource.Id, out var match) ? match.Score : 0)
            .ThenBy(entry => entry.Resource.AddedAt)
            .Take(3)
            .Select(entry => entry.Resource)
            .ToList();

        return Task.FromResult(ComposeAnswer(cited));
    }

    /// <summary>One point per distinct search term a resource in the project matches.</summary>
    private Dictionary<ResourceId, (Resource Resource, int Score)> Score(ProjectId projectId, string text)
    {
        var terms = Regex.Matches(text.ToLowerInvariant(), "[a-z]{4,}")
            .Select(match => match.Value)
            .Where(word => !Stopwords.Contains(word))
            .Distinct()
            .ToList();

        var scores = new Dictionary<ResourceId, (Resource Resource, int Score)>();
        foreach (var term in terms)
        {
            foreach (var resource in resources.SearchInProject(projectId, term))
            {
                scores[resource.Id] = scores.TryGetValue(resource.Id, out var existing)
                    ? (existing.Resource, existing.Score + 1)
                    : (resource, 1);
            }
        }

        return scores;
    }

    private static ProjectAnswerResult ComposeAnswer(IReadOnlyList<Resource> cited)
    {
        if (cited.Count == 0)
        {
            return new ProjectAnswerResult(
                "I couldn't find anything about that in this project's Files. "
                + "Add a document, link, or note and ask again.",
                []);
        }

        var lines = cited.Select(resource => $"• {Describe(resource)}");
        var answer = "Here's what this project's Files say:\n" + string.Join("\n", lines);
        return new ProjectAnswerResult(answer, cited);
    }

    private static string Describe(Resource resource) => resource.Kind switch
    {
        ResourceKind.Note => $"{resource.Title} — {Snippet(resource.Content)}",
        ResourceKind.Link => $"{resource.Title} ({resource.Url})",
        _ => $"{resource.Title} ({resource.OriginalFileName})",
    };

    private static string Snippet(string? content)
    {
        var text = (content ?? string.Empty).ReplaceLineEndings(" ").Trim();
        return text.Length <= 140 ? text : text[..140] + "…";
    }

    internal static IEnumerable<string> SplitSentences(string message)
        => Regex.Split(
                message,
                @"(?<!\b(?:mr|ms|mrs|dr|st|vs)[.!?])(?<=[.!?])\s+|;\s*|\balso,?\s+",
                RegexOptions.IgnoreCase)
            .Select(part => part.Trim())
            .Where(part => part.Length > 0);

    internal static string CleanTitle(string sentence)
    {
        var title = sentence.Trim().TrimEnd('.', '!', '?');
        title = Regex.Replace(
            title,
            @"^(i\s+(need|have|want|still\s+(need|have|owe))\s+to\s+|i\s+still\s+owe\s+|please\s+|remember\s+to\s+|don't\s+forget\s+to\s+)",
            string.Empty,
            RegexOptions.IgnoreCase);

        // Trailing qualifiers the metadata already captures.
        title = Regex.Replace(
            title,
            @"\s+(before|by|until)\s+(today|tomorrow|monday|tuesday|wednesday|thursday|friday|saturday|sunday)\b.*$",
            string.Empty,
            RegexOptions.IgnoreCase);
        title = Regex.Replace(title, @"\s+it probably needs.*$", string.Empty, RegexOptions.IgnoreCase);
        title = title.Trim();
        return title.Length == 0
            ? title
            : char.ToUpperInvariant(title[0]) + title[1..];
    }

    internal static TimeSpan DefaultDurationFor(string title)
    {
        var lowered = title.ToLowerInvariant();
        if (lowered.Contains("email") || lowered.Contains("call") || lowered.Contains("text "))
        {
            return TimeSpan.FromMinutes(10);
        }

        if (lowered.Contains("review") || lowered.Contains("read"))
        {
            return TimeSpan.FromMinutes(45);
        }

        if (lowered.Contains("draft") || lowered.Contains("write") || lowered.Contains("update"))
        {
            return TimeSpan.FromMinutes(60);
        }

        if (lowered.Contains("practice") || lowered.Contains("finish") || lowered.Contains("prepare"))
        {
            return TimeSpan.FromMinutes(90);
        }

        return TimeSpan.FromMinutes(30);
    }
}
