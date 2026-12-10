using System.Security.Claims;
using System.Text.RegularExpressions;
using Goldtech.Api.Ai;
using Goldtech.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.ProductService;

public sealed class RmaNarrativeContextReader(Database db) : IRmaNarrativeContextReader
{
    private static readonly HashSet<string> CommonWords = new(
        BoundedLexicon.English
            .Concat(BoundedLexicon.Filipino)
            .Concat(BoundedLexicon.Filler)
            .Concat(["none", "test", "tests", "unit", "units", "part", "parts", "case", "good", "bad", "pass", "fail", "work", "open", "closed", "done", "pending"]),
        StringComparer.OrdinalIgnoreCase);

    private static bool ShouldRedact(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var trimmed = value.Trim();
        if (string.Equals(trimmed, "redacted", StringComparison.OrdinalIgnoreCase)) return false;
        if (trimmed.Length < 4 && !trimmed.Any(char.IsDigit)) return false;
        return trimmed.Any(char.IsDigit) || !CommonWords.Contains(trimmed);
    }

    public async Task<RmaContextRead> ReadAsync(ClaimsPrincipal principal, Guid caseId, long? expectedVersion, CancellationToken cancellationToken)
    {
        static RmaContextRead Denied(RmaContextStatus status) => new(status, null);
        if (principal.Identity?.IsAuthenticated != true || !principal.IsInRole("Technician") || !Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Denied(RmaContextStatus.NotFound);
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        if (!await db.Users.AnyAsync(u => u.Id == actor && u.Enabled && db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == "Technician")), cancellationToken)) return Denied(RmaContextStatus.NotFound);
        var record = await db.Set<ProductServiceCase>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == caseId && c.TechnicianId == actor, cancellationToken);
        if (record is null) return Denied(RmaContextStatus.NotFound);
        if (!expectedVersion.HasValue) return Denied(RmaContextStatus.VersionRequired);
        if (expectedVersion != record.Version) return Denied(RmaContextStatus.StaleVersion);
        var product = await db.Set<CustomerProduct>().AsNoTracking().SingleAsync(p => p.Id == record.ProductId, cancellationToken);
        var rma = await db.Set<RmaRecord>().AsNoTracking().SingleAsync(r => r.CaseId == caseId, cancellationToken);
        var source = string.Join("\n", new[] { record.ReportedIssue, record.Findings, record.Evidence, record.Disposition }.Where(s => !string.IsNullOrWhiteSpace(s)));
        // Fail on oversized persisted context rather than silently truncating evidence or negation.
        if (source.Length > 4000) return Denied(RmaContextStatus.ContextTooLarge);
        foreach (var locked in new[] { product.CustomerReference, product.Model, product.SerialNumber, rma.Reference, rma.RecipientReference, rma.ExternalApprovalReference, record.Id.ToString() }.Where(ShouldRedact).Select(s => s!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(s => s.Length))
        {
            source = Regex.Replace(source, @"(?<![\p{L}\p{N}])" + Regex.Escape(locked) + @"(?![\p{L}\p{N}])", "[redacted]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            if (source.Length > 4000) return Denied(RmaContextStatus.ContextTooLarge);
        }
        return new RmaContextRead(RmaContextStatus.Ready, new AuthorizedRmaNarrative(record.Version, source,
            new RmaReportFacts(record.Id, rma.Reference, product.Model, product.SerialNumber, record.ReceivedAt, record.Status)));
    }
}
