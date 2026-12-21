namespace TedToolkit.DevAgents.Application.Projects;

public sealed class ProviderReadException : InvalidOperationException
{
    public ProviderReadException()
    {
    }

    public ProviderReadException(string message)
        : base(message)
    {
    }

    public ProviderReadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ProviderReadException(string message, bool authorityInvalid, bool transient, DateTimeOffset? retryAt = null)
        : base(message)
    {
        AuthorityInvalid = authorityInvalid;
        Transient = transient;
        RetryAt = retryAt;
    }

    public bool AuthorityInvalid { get; }

    public bool Transient { get; }

    public DateTimeOffset? RetryAt { get; }
}