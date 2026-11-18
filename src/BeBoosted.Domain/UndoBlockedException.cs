namespace BeBoosted.Domain;

/// <summary>A refusal that can clear, whose undo entry stays.</summary>
public sealed class UndoBlockedException(string message) : DomainException(message)
{
}
