using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Core.Tests;

public partial class SessionRaceAndVerificationTests
{
    private sealed class ControlledTicketApi : ITicketApi
    {
        public List<Ticket> Assigned { get; set; } = [];
        public List<UnassignedTicketSummary> Unassigned { get; set; } = [];
        public TicketDetail? FixedDetail { get; set; }
        public Queue<TaskCompletionSource<ApiResult<Ticket>>> ClaimGates { get; } = new();
        public Queue<TaskCompletionSource<ApiResult<TicketDetail>>> DetailGates { get; } = new();
        public List<CancellationToken> ClaimTokens { get; } = [];

        public Task<ApiResult<TicketPage>> ListAsync(string? cursor, int limit, CancellationToken ct) =>
            Task.FromResult(ApiResult<TicketPage>.Ok(new TicketPage([.. Assigned], null)));

        public Task<ApiResult<UnassignedTicketPage>> GetUnassignedAsync(string? cursor, int limit, CancellationToken ct) =>
            Task.FromResult(ApiResult<UnassignedTicketPage>.Ok(new UnassignedTicketPage([.. Unassigned], null)));

        public Task<ApiResult<TicketDetail>> GetDetailAsync(Guid id, CancellationToken ct) =>
            DetailGates.TryDequeue(out var gate) ? gate.Task
            : FixedDetail is not null ? Task.FromResult(ApiResult<TicketDetail>.Ok(FixedDetail))
            : Task.FromResult(ApiResult<TicketDetail>.Ok(new TicketDetail(Assigned.FirstOrDefault(t => t.Id == id) ?? MakeTicket(id, UserBId, "Detail"), null, [])));

        public Task<ApiResult<Ticket>> ClaimAsync(Guid id, string etag, string idempotencyKey, string? note, CancellationToken ct)
        {
            ClaimTokens.Add(ct);
            return ClaimGates.TryDequeue(out var gate) ? gate.Task : Task.FromResult(ApiResult<Ticket>.Ok(MakeTicket(id, UserAId, "Claimed")));
        }

        public Task<ApiResult<Ticket>> StartAsync(Guid id, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> AddWorkLogAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct, DraftOrigin? origin = null) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> SaveFindingsAsync(Guid id, string text, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> SetPendingAsync(Guid id, string etag, string idempotencyKey, string? pendingReason, string? pendingNote, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> SaveDiagnosisAsync(Guid id, string diagnosis, string evidence, string etag, string idempotencyKey, CancellationToken ct, string causeStatus = TicketPresentation.ConfirmedCause, string outcomeStatus = TicketPresentation.VerifiedResolved) => throw new NotSupportedException();
        public Task<ApiResult<Ticket>> ResolveAsync(Guid id, string resolutionText, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class GatedAssetListApi(TaskCompletionSource<ApiResult<AssetListPage>> gate) : IAssetRepairApi
    {
        public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? cursor, int limit, CancellationToken ct) => gate.Task;
        public Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class GatedRmaListApi(TaskCompletionSource<ApiResult<RmaCaseList>> gate) : IRmaAssessmentApi
    {
        public Task<ApiResult<RmaCaseList>> ListCasesAsync(CancellationToken ct) => gate.Task;
        public Task<ApiResult<RmaCase>> GetCaseAsync(Guid caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<ServiceHistory>> GetHistoryAsync(Guid caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<RmaReportData>> GetReportAsync(Guid caseId, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<RmaCase>> StartAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<RmaCase>> SaveAssessmentAsync(Guid caseId, AssessmentText draft, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
        public Task<ApiResult<RmaCase>> CompleteAssessmentAsync(Guid caseId, string etag, string idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
    }
}
