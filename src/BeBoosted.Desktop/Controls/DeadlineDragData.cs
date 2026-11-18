using Avalonia.Input;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Controls;

/// <summary>
/// Drag-and-drop payload for moving a deadline on the Horizon: the task's id, in a format of its
/// own. It is deliberately not <see cref="TaskDragData"/>'s format, so the Week grid, which reads
/// only that one, never takes a deadline drag for a task to schedule.
/// </summary>
public static class DeadlineDragData
{
    public static readonly DataFormat<string> Format =
        DataFormat.CreateStringApplicationFormat("beboosted-deadline");

    public static string Serialize(TaskId taskId) => taskId.Value.ToString("D");

    public static bool TryParse(string? text, out TaskId taskId)
    {
        taskId = default;
        if (!Guid.TryParseExact(text, "D", out var guid))
        {
            return false;
        }

        taskId = new TaskId(guid);
        return true;
    }
}
