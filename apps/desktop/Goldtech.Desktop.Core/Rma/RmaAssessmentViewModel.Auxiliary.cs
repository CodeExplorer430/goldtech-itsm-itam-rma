using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>The server's read-only views of the open case, and what a new sign-in clears.</summary>
public sealed partial class RmaAssessmentViewModel
{
    /// <summary>History and report come from the server after every load or write; a failure here never blocks the assessment.</summary>
    private async Task RefreshAuxiliaryAsync(Guid caseId)
    {
        var sessionGen = _session?.Generation ?? 0;
        if (!IsCurrentSession(sessionGen))
        {
            return;
        }

        _auxCts?.Cancel();
        var cts = _auxCts = new CancellationTokenSource();
        try
        {
            var historyResult = await _api.GetHistoryAsync(caseId, cts.Token).ConfigureAwait(true);
            if (Superseded(cts, caseId, sessionGen))
            {
                return;
            }

            if (historyResult.IsSuccess)
            {
                History = historyResult.Value!.Entries;
                HistoryLoaded = true;
                HistoryMessage = historyResult.Value.IsTruncated ? "Only the first events are shown (history is read in bounded pages)." : null;
            }
            else
            {
                History = [];
                HistoryLoaded = false;
                HistoryMessage = "History could not be loaded. " + RmaErrorText.For(historyResult.Error!);
                ExpireIfUnauthorized(historyResult.Error!, sessionGen);
                if (!IsCurrentSession(sessionGen))
                {
                    return;
                }
            }

            var reportResult = await _api.GetReportAsync(caseId, cts.Token).ConfigureAwait(true);
            if (Superseded(cts, caseId, sessionGen))
            {
                return;
            }

            if (reportResult.IsSuccess && reportResult.Value!.Record.CaseId == caseId)
            {
                Report = ServiceReportBuilder.Build(reportResult.Value);
                ReportMessage = null;
            }
            else
            {
                Report = null;
                ReportMessage = reportResult.IsSuccess
                    ? "The server returned a report for another case."
                    : "The report could not be loaded. " + RmaErrorText.For(reportResult.Error!);
                if (!reportResult.IsSuccess)
                {
                    ExpireIfUnauthorized(reportResult.Error!, sessionGen);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // superseded by a newer load or a reset
        }
    }

    private void ForgetExpiredSession()
    {
        if (ApiError.SaysSessionExpired(ErrorMessage))
        {
            ErrorMessage = null;
        }

        // History and report that failed only for want of a session are read again; the draft is not touched.
        if (Current is { } open && (ApiError.SaysSessionExpired(HistoryMessage) || ApiError.SaysSessionExpired(ReportMessage)))
        {
            HistoryMessage = ReportMessage = null;
            _ = RefreshAuxiliaryAsync(open.CaseId);
        }
    }

    private bool Superseded(CancellationTokenSource cts, Guid caseId, long sessionGen) =>
        cts.IsCancellationRequested || Current?.CaseId != caseId || !IsCurrentSession(sessionGen);

    private void ExpireIfUnauthorized(ApiError error, long sessionGen)
    {
        if (error.Kind == ApiErrorKind.Unauthorized)
        {
            _session?.ReportExpiredIfCurrent(sessionGen);
        }
    }
}
