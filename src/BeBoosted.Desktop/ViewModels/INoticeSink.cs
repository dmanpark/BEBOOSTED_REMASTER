namespace BeBoosted.Desktop.ViewModels;

/// <summary>
/// Somewhere to say an action failed. One method, because a guard that has to decide
/// how to present a failure is a guard nobody uses.
/// </summary>
public interface INoticeSink
{
    void Report(string message);
}
