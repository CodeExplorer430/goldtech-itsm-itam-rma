using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// Production adapter for <c>POST /api/v1/ai/document-drafts</c>. It sends only <c>refine_worklog</c> for a ticket; RMA narrative
/// drafting has no defined accept target in the contract and is refused here without a request. The bearer token travels only
/// through the shared HttpClient. Nothing from the note, the suggestion or the response body is ever put into an error.
/// </summary>
public sealed class HttpAiDraftApi(HttpClient http) : IAiDraftApi
{
    public const string Route = "api/v1/ai/document-drafts";

    private sealed record DraftResponseDto(string? Status, string? Suggestion, List<string>? Warnings, bool RequiresUserReview, string? SourceText, long? SourceVersion, ProvenanceDto? Provenance);

    private sealed record ProvenanceDto(bool? External, string? Qualification, string? EditPolicy);

    public async Task<ApiResult<AiDraftResult>> DraftAsync(AiDraftRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Refuse(request) is { } refusal)
        {
            return ApiResult<AiDraftResult>.Fail(refusal);
        }

        var body = new Dictionary<string, object?>
        {
            ["task"] = request.Task.WireName(),
            ["sourceText"] = request.SourceText,
            ["recordId"] = request.RecordId,
            ["sourceVersion"] = request.SourceVersion,
            ["language"] = request.Language ?? AiDraftLanguages.Default,
            ["recordKind"] = "ticket",
        };
        if (request.ExternalProcessingConsent)
        {
            body["externalProcessingConsent"] = true;
        }

        return await ApiCall.SendAsync(http, ApiCall.Post(Route, body, etag: null, idempotencyKey: null), ReadDraftAsync, ct).ConfigureAwait(false);
    }

    public const string CapabilityRoute = "api/v1/ai/capabilities";

    // Every member is required: a partial answer is an unknown one, never "local".
    private sealed record CapabilityDto(bool Enabled, bool External, bool Qualified, bool ConsentRequired);

    public Task<ApiResult<AiProcessing>> GetCapabilityAsync(CancellationToken ct) =>
        ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Get, CapabilityRoute), ReadCapabilityAsync, ct);

    private static async Task<AiProcessing> ReadCapabilityAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var dto = await ApiCall.ReadStrictAsync<CapabilityDto>(response, ct).ConfigureAwait(false);
        return new AiProcessing(dto.Enabled, dto.External, dto.ConsentRequired);
    }

    /// <summary>Requests the server would reject anyway, or that the contract gives no safe path for, never leave the machine.</summary>
    private static ApiError? Refuse(AiDraftRequest request)
    {
        if (request.Task != AiDraftTask.RefineWorklog)
        {
            return new ApiError(ApiErrorKind.Validation, Code: "task_not_supported");
        }

        var language = request.Language ?? AiDraftLanguages.Default;
        if (string.IsNullOrWhiteSpace(request.SourceText) || request.SourceText.Length > AiDraftLimits.MaxSourceLength || !AiDraftLanguages.IsKnown(language))
        {
            return new ApiError(ApiErrorKind.Validation, Code: "ai_invalid_input");
        }

        return null;
    }

    private static async Task<AiDraftResult> ReadDraftAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var dto = await ApiCall.ReadJsonAsync<DraftResponseDto>(response, ct).ConfigureAwait(false);
        var status = dto.Status switch
        {
            "suggested" => AiDraftStatus.Suggested,
            "needs_clarification" => AiDraftStatus.NeedsClarification,
            _ => throw new System.Text.Json.JsonException("unknown draft status"),
        };
        if (dto.SourceText is null || (status == AiDraftStatus.Suggested && dto.Suggestion is null))
        {
            throw new System.Text.Json.JsonException("incomplete draft response");
        }

        return new AiDraftResult(status, dto.Suggestion, dto.Warnings ?? [], dto.RequiresUserReview, dto.SourceText, dto.SourceVersion, dto.Provenance?.External, dto.Provenance?.Qualification, dto.Provenance?.EditPolicy);
    }
}
