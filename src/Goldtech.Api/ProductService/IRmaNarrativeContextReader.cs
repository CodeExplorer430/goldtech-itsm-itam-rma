using System.Security.Claims;

namespace Goldtech.Api.ProductService;

/// <summary>Backend-only composition boundary. No implementation or model invocation is registered by this module.</summary>
public interface IRmaNarrativeContextReader
{
    /// <summary>
    /// Read one consistent persisted snapshot after authenticating an enabled assigned Technician.
    /// Hide inaccessible/missing cases before validating the source version; never accept caller-supplied narrative facts.
    /// </summary>
    Task<RmaContextRead> ReadAsync(ClaimsPrincipal principal, Guid caseId, long? expectedVersion, CancellationToken cancellationToken);
}

public enum RmaContextStatus { Ready, NotFound, VersionRequired, StaleVersion, ContextTooLarge }

/// <summary>Locked output fields are application data and must not be sent to or rewritten by the model.</summary>
public sealed record RmaReportFacts(Guid CaseId, string Reference, string ProductModel, string SerialNumber, DateTimeOffset ReceivedAt, string Status);

/// <summary>SourceText contains authorized persisted issue/findings/evidence/recommendation only; never customer or approval references.</summary>
public sealed record AuthorizedRmaNarrative(long SourceVersion, string SourceText, RmaReportFacts LockedFacts);

public sealed record RmaContextRead(RmaContextStatus Status, AuthorizedRmaNarrative? Context);
