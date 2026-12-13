using System.Security.Claims;
using Goldtech.Api.Data;
using Goldtech.Api.ProductService;
using Goldtech.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace Goldtech.Api.Ai;

public static class DraftEndpoints
{
    public static void AddDrafting(this IServiceCollection services)
    {
        services.AddHttpClient<IAiDocumentDraftService, OllamaDraftService>(h => h.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false });
        services.AddSingleton(new DraftCapacity());
        services.AddSingleton<DraftProviderCircuit>();
        services.AddScoped<IRmaNarrativeContextReader, RmaNarrativeContextReader>();
    }
    public static void MapDrafts(this WebApplication app)
    {
        // Tells a client where text would go before it sends any. No provider name, model, address or credential.
        app.MapGet("/api/v1/ai/capabilities", (IConfiguration config, IHostEnvironment env) =>
        {
            try
            {
                var provider = DraftProvider.Resolve(config, env);
                return new DraftCapability(true, provider.External, Qualified: QualificationBinding.IsQualified(provider, config, env.EnvironmentName), ConsentRequired: provider.External);
            }
            catch (AiDraftFailure)
            {
                // A refused setup is still not described as local when its text would have left the server.
                var external = DraftProvider.IsExternal(DraftProvider.NameFrom(config)) || DraftProvider.ForwardsToCloud(config["Ai:Model"]);
                return new DraftCapability(false, external, Qualified: false, ConsentRequired: external);
            }
        }).RequireAuthorization().WithTags("AI documentation").Produces<DraftCapability>();
        app.MapPost("/api/v1/ai/document-drafts", async (DraftRequest input, HttpContext ctx, Database db, IAiDocumentDraftService service, DraftCapacity capacity, IRmaNarrativeContextReader rmaReader, ILoggerFactory loggers) =>
        {
            IResult Error(int status, string code) => Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?> { ["code"] = code });
            if (input.Task is not ("refine_ticket" or "refine_worklog" or "draft_report_narrative") || input.Language is not ("en" or "fil" or "taglish") || input.RecordKind is not ("ticket" or "product_service_case") || InputText.HasNul(input.SourceText) || (input.Task != "draft_report_narrative" && (string.IsNullOrWhiteSpace(input.SourceText) || input.SourceText.Length > 4000)))
                return Error(400, "ai_invalid_input");
            var source = input.SourceText ?? "";
            var actor = Guid.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
            if (input.RecordKind == "product_service_case")
            {
                if (input.Task != "draft_report_narrative") return Error(400, "ai_invalid_input");
                if (!input.RecordId.HasValue) return Error(403, "ai_context_required");
                var result = await rmaReader.ReadAsync(ctx.User, input.RecordId.Value, input.SourceVersion, ctx.RequestAborted);
                if (result.Status != RmaContextStatus.Ready)
                    return result.Status switch
                    {
                        RmaContextStatus.VersionRequired => Error(428, "source_version_required"),
                        RmaContextStatus.StaleVersion => Error(412, "stale_source_version"),
                        RmaContextStatus.ContextTooLarge => Error(413, "ai_context_too_large"),
                        _ => Error(404, "not_found")
                    };
                source = result.Context!.SourceText; // LockedFacts deliberately never enter DraftInput or model output.
                if (string.IsNullOrWhiteSpace(source)) return Error(400, "ai_invalid_input");
            }
            else if (input.RecordId.HasValue)
            {
                await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ctx.RequestAborted);
                var ticket = await db.Tickets.AsNoTracking().SingleOrDefaultAsync(t => t.Id == input.RecordId, ctx.RequestAborted);
                if (ticket is null) return Error(404, "not_found");
                var permitted = input.Task == "refine_ticket" ? ticket.RequesterId == actor : ctx.User.IsInRole("Technician") && ticket.TechnicianId == actor;
                if (!permitted) return Error(404, "not_found");
                if (!input.SourceVersion.HasValue) return Error(428, "source_version_required");
                if (input.SourceVersion != ticket.Version) return Error(412, "stale_source_version");
                if (input.Task == "draft_report_narrative")
                {
                    var builder = new System.Text.StringBuilder(4096);
                    static bool TryAppendPart(System.Text.StringBuilder sb, string? part)
                    {
                        if (string.IsNullOrWhiteSpace(part)) return true;
                        var extra = (sb.Length > 0 ? 1 : 0) + part.Length;
                        if (sb.Length + extra > 4000) return false;
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append(part);
                        return true;
                    }
                    if (!TryAppendPart(builder, ticket.Title) || !TryAppendPart(builder, ticket.Description) || !TryAppendPart(builder, ticket.Findings))
                        return Error(413, "ai_context_too_large");
                    await foreach (var note in db.Events.AsNoTracking()
                        .Where(e => e.TicketId == ticket.Id && (e.Action == "worklogs" || e.Action == "resolve"))
                        .OrderBy(e => e.Id)
                        .Select(e => e.Text)
                        .AsAsyncEnumerable()
                        .WithCancellation(ctx.RequestAborted))
                    {
                        if (!TryAppendPart(builder, note)) return Error(413, "ai_context_too_large");
                    }
                    source = builder.ToString();
                }
                // No identities, customer records, credentials or unrelated history sent to the model.
            }
            else if (input.Task != "refine_ticket" || !(ctx.User.IsInRole("Requester") || ctx.User.IsInRole("Technician") || ctx.User.IsInRole("Supervisor"))) return Error(403, "ai_context_required");
            if (Fidelity.HasCredentials(source)) return Results.Ok(new DraftResponse("needs_clarification", null, ["remove_sensitive_input"], true, source, input.SourceVersion));
            if (Fidelity.Suspicious(source)) return Results.Ok(new DraftResponse("needs_clarification", null, ["instruction_like_source"], true, source, input.SourceVersion));
            if (!await capacity.Gate.WaitAsync(0, ctx.RequestAborted)) return Error(429, "ai_busy");
            try
            {
                var draft = await service.DraftAsync(new DraftInput(input.Task, source, input.Language, input.ExternalProcessingConsent, input.RecordKind), ctx.RequestAborted);
                // The check follows the policy the adapter reported for this very request. Configuration is not read again, so a reload
                // between the send and the check can neither loosen the check nor turn a sent request into a 503. Unknown or missing: strict.
                var suggestion = draft.Suggestion ?? "";
                var bounded = EditPolicy.IsBounded(draft.Provenance?.EditPolicy);
                var normalizedSuggestion = bounded && draft.Suggestion is not null ? BoundedFacts.NormalizeTypography(draft.Suggestion) : null;
                string? refusal = null; // A fixed token only, for the operator log: never the source or the suggestion.
                if (OutputScreen.Introduces(source, suggestion) || (normalizedSuggestion is not null && OutputScreen.Introduces(source, normalizedSuggestion))) refusal = "output_screen";
                else if (bounded ? !BoundedFidelity.Check(source, suggestion, out refusal, input.Task, input.RecordKind) : !Fidelity.Preserves(source, suggestion)) refusal ??= "punctuation_guard";
                else if (draft.Status == "needs_clarification") refusal = "model_needs_clarification";
                if (refusal is not null)
                {
                    loggers.CreateLogger("Goldtech.Api.Ai").LogInformation("AI draft refused by the output check policy={Policy} reason={Reason}", draft.Provenance?.EditPolicy ?? "unknown", refusal);
                    return Results.Ok(new DraftResponse("needs_clarification", null, ["fidelity_review_required"], true, source, input.SourceVersion, draft.Provenance));
                }
                return Results.Ok(new DraftResponse("suggested", normalizedSuggestion ?? draft.Suggestion, [], true, source, input.SourceVersion, draft.Provenance));
            }
            catch (AiDraftFailure failure) { return Error(failure.Status, failure.Code); }
            finally { capacity.Gate.Release(); }
        }).RequireAuthorization().WithTags("AI documentation").Produces<DraftResponse>().ProducesProblem(400).ProducesProblem(403).ProducesProblem(404).ProducesProblem(412).ProducesProblem(413).ProducesProblem(428).ProducesProblem(429).ProducesProblem(502).ProducesProblem(503).ProducesProblem(504);
    }
}
public sealed class DraftCapacity : IDisposable
{
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public void Dispose() => Gate.Dispose();
}
