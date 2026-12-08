using Goldtech.Desktop.Core.AiDraft;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// A ticket write that got no answer stays the same request across a reload, so nothing is recorded twice. Demo adapter.
[Trait("Kind", "Mock")]
public class TicketUnansweredWriteTests
{
    private readonly DemoTicketApi _demo = new();
    private readonly GatedTicketApi _api;
    private readonly TicketDetailViewModel _detail;

    public TicketUnansweredWriteTests()
    {
        _api = new GatedTicketApi(_demo);
        _detail = new TicketDetailViewModel(_api, TestSupport.SignedInTechnician(), AiDraftServices.Create(true, null));
    }

    /// <summary>Fills the input of one write and returns how to send it.</summary>
    private async Task<Func<Task>> PrepareAsync(string write)
    {
        await _detail.LoadCommand.ExecuteAsync(DemoTicketApi.InProgressTicketId);
        switch (write)
        {
            case "worklog":
                _detail.NewWorkLog = "replaced psu fan";
                return () => _detail.AddWorkLogCommand.ExecuteAsync(null);
            case "diagnosis":
                _detail.DiagnosisText = "Failed fan";
                _detail.EvidenceText = "No rotation under load";
                return () => _detail.SaveDiagnosisCommand.ExecuteAsync(null);
            case "resolve":
                _detail.DiagnosisText = "Failed fan";
                _detail.EvidenceText = "No rotation under load";
                await _detail.SaveDiagnosisCommand.ExecuteAsync(null);
                _detail.ResolutionText = "Replaced the fan";
                return () => _detail.ResolveCommand.ExecuteAsync(null);
            default:
                _detail.NewWorkLog = "replaced psu fan, not tested after boot";
                _detail.OpenAiEditorCommand.Execute(null);
                var editor = _detail.AiEditor!;
                await editor.RequestSuggestionCommand.ExecuteAsync(null);
                editor.FactsConfirmed = true;
                return () => editor.AcceptCommand.ExecuteAsync(null);
        }
    }

    [Theory]
    [InlineData("worklog")]
    [InlineData("diagnosis")]
    [InlineData("ai-draft")]
    public async Task Sending_again_after_a_reload_does_not_record_a_landed_write_twice(string write)
    {
        var send = await PrepareAsync(write);
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        var written = _demo.WriteCount;
        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        await send();

        Assert.Equal(written, _demo.WriteCount);
        Assert.Equal(_api.Keys[^2], _api.Keys[^1]);
        Assert.Null(_detail.ErrorMessage);
        Assert.False(_detail.HasUnsavedInput);
    }

    [Theory]
    [InlineData("worklog")]
    [InlineData("diagnosis")]
    [InlineData("resolve")]
    [InlineData("ai-draft")]
    public async Task A_write_that_never_landed_is_refused_as_stale_and_then_sent_afresh(string write)
    {
        var send = await PrepareAsync(write);
        var written = _demo.WriteCount;
        _demo.NextError = new ApiError(ApiErrorKind.Timeout);
        await send();
        _demo.BumpVersion(DemoTicketApi.InProgressTicketId);
        await _detail.ReloadLatestCommand.ExecuteAsync(null);

        await send(); // the first request again: the server knows nothing of it and its version is old
        Assert.Equal(_api.Keys[^2], _api.Keys[^1]);
        Assert.Equal(written, _demo.WriteCount);
        Assert.True(_detail.HasConflict);

        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        await send();

        Assert.NotEqual(_api.Keys[^2], _api.Keys[^1]);
        Assert.Equal(written + 1, _demo.WriteCount);
    }

    [Fact]
    public async Task Another_save_in_between_does_not_forget_the_unanswered_one()
    {
        var send = await PrepareAsync("worklog");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Network);
        await send();
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        _detail.DiagnosisText = "Failed fan";
        _detail.EvidenceText = "No rotation under load";
        await _detail.SaveDiagnosisCommand.ExecuteAsync(null);
        var written = _demo.WriteCount;

        await send();

        Assert.Equal(written, _demo.WriteCount);
        Assert.Equal(_api.Keys[0], _api.Keys[^1]);
    }

    [Fact]
    public async Task Changed_text_is_a_new_request_against_the_latest_version()
    {
        var send = await PrepareAsync("worklog");
        _api.LoseNextAnswer = new ApiError(ApiErrorKind.Timeout);
        await send();
        await _detail.ReloadLatestCommand.ExecuteAsync(null);
        var written = _demo.WriteCount;
        _detail.NewWorkLog = "a different note";

        await send();

        Assert.Equal(written + 1, _demo.WriteCount);
        Assert.NotEqual(_api.Keys[^2], _api.Keys[^1]);
    }
}
