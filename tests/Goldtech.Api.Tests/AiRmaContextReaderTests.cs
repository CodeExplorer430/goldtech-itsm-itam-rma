using System.Security.Claims;
using Goldtech.Api.Data;
using Goldtech.Api.ProductService;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class AiRmaContextReaderTests(PilotFixture f)
{
    private ClaimsPrincipal TechnicianPrincipal() =>
        new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, f.TechnicianId.ToString()),
            new Claim(ClaimTypes.Role, "Technician")
        ], "test"));

    private async Task<Guid> SeedCustom(string customerRef, string model, string serial, string issue, string findings = "Hindi pa nasubukan.")
    {
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        var product = new CustomerProduct
        {
            Id = Guid.NewGuid(),
            CustomerReference = customerRef,
            Model = model,
            SerialNumber = serial
        };
        var number = await db.Database.SqlQuery<long>($"SELECT nextval('product_service_number') AS \"Value\"").SingleAsync();
        var record = new ProductServiceCase
        {
            Id = Guid.NewGuid(),
            Number = number,
            ProductId = product.Id,
            IntakeBy = f.SupervisorId,
            TechnicianId = f.TechnicianId,
            ReceivedAt = DateTimeOffset.UtcNow,
            Status = "Assessing",
            ReportedIssue = issue,
            IntakeCondition = "Synthetic",
            Findings = findings,
            Evidence = "No completed repair confirmed.",
            Disposition = "Further evaluation recommended."
        };
        db.AddRange(product, record, new RmaRecord
        {
            Id = Guid.NewGuid(),
            CaseId = record.Id,
            Reference = $"GT-RMA-{number:D6}",
            RecipientReference = "it",
            ExternalApprovalReference = "no"
        });
        await db.SaveChangesAsync();
        return record.Id;
    }

    [Fact]
    public async Task DoesNotRedactShortCommonWordsOrDoubleBracketExistingRedactedToken()
    {
        var id = await SeedCustom("redacted", "not", "SYNTH-SERIAL-701", "SYNTH-SERIAL-701 not tested; [redacted] it no good.");
        using var scope = f.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IRmaNarrativeContextReader>();
        var result = await reader.ReadAsync(TechnicianPrincipal(), id, 1, default);

        Assert.Equal(RmaContextStatus.Ready, result.Status);
        var source = result.Context!.SourceText;
        Assert.DoesNotContain("SYNTH-SERIAL-701", source);
        Assert.Contains("[redacted] not tested; [redacted] it no good.", source);
        Assert.DoesNotContain("[[redacted]]", source);
    }

    [Fact]
    public async Task RedactsShortAlphanumericIdsAndBracketedTokensWhilePreservingCommonWords()
    {
        var id = await SeedCustom("CUST-123", "M10", "S24", "Unit S24 (model M10) for [CUST-123] and [S24] not tested.");
        using var scope = f.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IRmaNarrativeContextReader>();
        var result = await reader.ReadAsync(TechnicianPrincipal(), id, 1, default);

        Assert.Equal(RmaContextStatus.Ready, result.Status);
        var source = result.Context!.SourceText;
        Assert.DoesNotContain("S24", source);
        Assert.DoesNotContain("M10", source);
        Assert.DoesNotContain("CUST-123", source);
        Assert.Contains("not tested", source);
        Assert.Contains("[redacted]", source);
    }

    [Fact]
    public async Task RejectsWhenRedactionExpansionExceedsFourThousandCharacters()
    {
        var repeated = string.Join(" ", Enumerable.Repeat("ABCD", 600)); // 2999 chars before redaction, > 4000 after expanding "ABCD" -> "[redacted]"
        Assert.True(repeated.Length <= 4000);
        var id = await SeedCustom("PRIVATE-CUST-01", "ABCD", "SYNTH-SERIAL-702", repeated, "Pending.");
        using var scope = f.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<IRmaNarrativeContextReader>();
        var result = await reader.ReadAsync(TechnicianPrincipal(), id, 1, default);

        Assert.Equal(RmaContextStatus.ContextTooLarge, result.Status);
    }
}
