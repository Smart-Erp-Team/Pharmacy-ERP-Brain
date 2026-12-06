namespace PharmacyERP.Domain.Exceptions;

/// <summary>
/// Base domain exception for invariant violations within the Cloud-to-Branch and Branch-to-Cloud Sync module.
/// </summary>
public class SyncDomainException : DomainException
{
    public SyncDomainException(string message) : base(message) { }

    public SyncDomainException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Thrown when code attempts to overwrite a terminal sync result code that has already been recorded.
/// </summary>
public sealed class ImmutableSyncResultCodeException : SyncDomainException
{
    public ImmutableSyncResultCodeException(
        string message = "The terminal sync result code is immutable once set.")
        : base(message)
    {
    }
}

/// <summary>
/// Thrown when a branch sync operation sequence number is invalid, non-positive, or non-contiguous.
/// </summary>
public sealed class InvalidSyncSequenceException : SyncDomainException
{
    public InvalidSyncSequenceException(
        string message = "The sync branch sequence is invalid or non-contiguous.")
        : base(message)
    {
    }
}
