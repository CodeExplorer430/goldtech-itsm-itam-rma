using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// A change that got no usable answer. While the form holds that same content, a retry is the exact first request (same
/// If-Match, Idempotency-Key and body), even after a refresh: the server looks the key up before it checks the version, so it
/// replays a change that landed and answers 412 for one that never did. A newer ETag would make it a new change, and a newer
/// ETag with the old key would be refused as a mismatch. The warning stays until the input is changed or discarded, the server
/// answers, or the change records show the change.
/// </summary>
public sealed partial class ComponentChangeViewModel
{
    private sealed record Unanswered(ComponentChange Change, string ETag, string Warning, HashSet<long> KnownRecords);

    private Unanswered? _unanswered;
    private IReadOnlyList<ComponentChangeRecord> _records;

    private bool IsUnansweredInput => _unanswered is { } sent && BuildChange().Signature == sent.Change.Signature;

    private string? RetryETag(ComponentChange change)
    {
        if (_unanswered?.Change.Signature != change.Signature)
        {
            _unanswered = null; // different content is a different change
        }

        return _unanswered?.ETag;
    }

    private void Remember(ApiError error, ComponentChange change, string etag)
    {
        if (error.ForWrite().Code == ApiError.OutcomeUnknownCode)
        {
            _unanswered = new(change, etag, ErrorMessage!, _unanswered?.KnownRecords ?? [.. _records.Select(r => r.Id)]);
        }
        else if (error.Kind is ApiErrorKind.StaleVersion or ApiErrorKind.Rejected or ApiErrorKind.Validation || error.Code == "installation_not_found")
        {
            _unanswered = null; // answered from behind the server's replay check: the first request was never recorded
        }
    }

    /// <summary>A record that did not exist at submit time, by this user, with exactly the note and removal that were sent.</summary>
    private bool Landed() => _unanswered is { } sent && _records.Any(r =>
        !sent.KnownRecords.Contains(r.Id)
        && r.Notes == sent.Change.Notes
        && r.RemovedInstallationId == sent.Change.RemovedInstallationId
        && (_session?.User is not { } me || r.ActorId == me.Id));

    // Whatever clears another message (a reload, a new sign-in) brings the warning back.
    partial void OnErrorMessageChanged(string? value)
    {
        if (value is null)
        {
            ShowUnanswered();
        }
    }

    private void ShowUnanswered()
    {
        if (_unanswered is not { } sent)
        {
            return;
        }

        if (IsUnansweredInput)
        {
            ErrorMessage ??= sent.Warning;
            HasConflict = true;
        }
        else if (ErrorMessage == sent.Warning)
        {
            ErrorMessage = null;
            HasConflict = false;
        }
    }

    /// <summary>After a conflict: read the latest asset version but keep everything the user typed.</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ReloadLatestAsync()
    {
        var sessionGen = _session?.Generation ?? 0;
        if (IsBusy || !IsCurrentSession(sessionGen))
        {
            return;
        }

        var ct = _sessionScope.Token;
        IsBusy = true;
        try
        {
            var result = await _api.GetAssetAsync(Asset.Id, ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || !IsCurrentSession(sessionGen))
            {
                return; // the session ended while reading: publish nothing
            }

            if (!result.IsSuccess)
            {
                Fail(result.Error!, sessionGen, write: false);
                return;
            }

            if (result.Value!.Version >= Asset.Version)
            {
                Asset = result.Value;
            }

            HasConflict = false;
            ErrorMessage = null;
        }
        catch (OperationCanceledException)
        {
            // cancelled when the session ended or the form was replaced
        }
        finally
        {
            if (_session is null || _session.Generation == sessionGen)
            {
                IsBusy = false;
            }
        }

        if (!ct.IsCancellationRequested && IsCurrentSession(sessionGen))
        {
            await _refreshAsset().ConfigureAwait(true);
        }
    }
}
