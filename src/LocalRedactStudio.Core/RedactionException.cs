namespace LocalRedactStudio.Core;

/// <summary>A problem to show to the user. The message is complete and contains no file content.</summary>
public sealed class RedactionException : Exception
{
    public RedactionException(string message)
        : base(message)
    {
    }

    public RedactionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
