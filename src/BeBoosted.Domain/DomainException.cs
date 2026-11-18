namespace BeBoosted.Domain;

/// <summary>A domain rule was violated.</summary>
public class DomainException(string message) : Exception(message)
{
}
