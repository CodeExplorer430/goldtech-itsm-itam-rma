using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;
using Goldtech.Desktop.Core.Capabilities;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.Modules;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// No asset read may publish, or even be sent, without a valid session. Demo adapters, no network.
[Trait("Kind", "Mock")]
public class AssetSessionReadTests
{
    private readonly DemoAssetRepairApi _demo = new();
    private readonly SessionState _session = new();
    private readonly HeldReadsApi _api;
    private readonly AssetRepairViewModel _root;
    private readonly ShellViewModel _shell;
    private readonly TaskCompletionSource<ApiResult<bool>> _logout = new();

    public AssetSessionReadTests()
    {
        _api = new HeldReadsApi(_demo);
        _root = new AssetRepairViewModel(_api, _session);
        var tickets = new DemoTicketApi();
        var auth = new ScriptedAuth { Logout = _ => _logout.Task };
        _shell = new ShellViewModel(
            new WorkQueueViewModel(tickets, _session), new TicketDetailViewModel(tickets, _session), new LoginViewModel(auth, _session), _session, auth, string.Empty, "t",
            [new WorkbenchModule(ModuleKind.Assets, "Assets", ModuleCapability.Demo("test"), _root)]);
        SignIn(DemoTicketApi.TechnicianId);
    }

    private void SignIn(Guid user) =>
        _session.SignIn(new LoginResult(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.AddHours(1)), new CurrentUser(user, ["Technician"]));

    /// <summary>Puts the module where the given read is available and returns how to start it.</summary>
    private async Task<Func<Task>> PrepareAsync(string read)
    {
        await _root.LoadAssetsCommand.ExecuteAsync(null);
        var row = _root.Assets.Single();
        switch (read)
        {
            case "list":
                return () => _root.LoadAssetsCommand.ExecuteAsync(null);
            case "more":
                return () => _root.LoadMoreAssetsCommand.ExecuteAsync(null);
            case "open":
                return () => _root.OpenAssetCommand.ExecuteAsync(row);
            case "tag":
                _root.ServiceTagQuery = DemoAssetRepairApi.LaptopTag;
                return () => _root.LookUpCommand.ExecuteAsync(null);
            case "qr":
                _root.ServiceTagQuery = DemoAssetRepairApi.LaptopQrToken;
                return () => _root.LookUpCommand.ExecuteAsync(null);
            default:
                await _root.OpenAssetCommand.ExecuteAsync(row);
                _demo.BumpVersion(DemoAssetRepairApi.LaptopId); // so a late answer would visibly differ
                var form = _root.Change!;
                return read == "refresh" ? () => _root.RefreshAssetCommand.ExecuteAsync(null) : () => form.ReloadLatestCommand.ExecuteAsync(null);
        }
    }

    private string Screen() => string.Join(
        '|', string.Join(',', _root.Assets.Select(a => a.Asset.ServiceTag)), _root.Asset?.ETag, _root.Change?.Asset.ETag,
        _root.Components.Count, _root.ErrorMessage, _root.IsReadOnly, _root.HasMoreAssets);

    public static TheoryData<string, string> LateReplies()
    {
        var data = new TheoryData<string, string>();
        foreach (var read in new[] { "list", "more", "open", "refresh", "tag", "qr", "reload" })
        {
            foreach (var transition in new[] { "sign-out", "other-user", "expiry", "signing-out" })
            {
                data.Add(read, transition);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(LateReplies))]
    public async Task A_reply_arriving_after_the_session_changed_publishes_nothing(string read, string transition)
    {
        var start = await PrepareAsync(read);
        var release = _api.Hold();
        var pending = start();

        Task signOut = Task.CompletedTask;
        switch (transition)
        {
            case "sign-out":
                _logout.SetResult(ApiResult<bool>.Ok(true));
                await _shell.SignOutCommand.ExecuteAsync(null);
                break;
            case "other-user":
                _session.ReportExpired();
                SignIn(Guid.NewGuid());
                break;
            case "expiry":
                _session.ReportExpired();
                break;
            default:
                signOut = _shell.SignOutCommand.ExecuteAsync(null);
                break;
        }

        var before = Screen();
        var sent = _api.Reads;
        release.SetResult();
        await pending;

        Assert.Equal(before, Screen());
        Assert.Equal(sent, _api.Reads); // no follow-up read either
        Assert.False(_root.IsLoading);
        Assert.False(_root.IsListLoading);
        _logout.TrySetResult(ApiResult<bool>.Ok(true));
        await signOut;
    }

    public static TheoryData<string, string> ReadsWithoutASession()
    {
        var data = new TheoryData<string, string>();
        foreach (var read in new[] { "list", "more", "open", "refresh", "tag", "qr", "reload" })
        {
            data.Add(read, "expiry");
            data.Add(read, "signing-out");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(ReadsWithoutASession))]
    public async Task A_read_invoked_without_a_valid_session_sends_nothing(string read, string state)
    {
        var start = await PrepareAsync(read);
        if (state == "expiry")
        {
            _session.ReportExpired();
        }
        else
        {
            _session.IsSigningOut = true;
        }

        var before = Screen();
        var sent = _api.Reads;

        await start();

        Assert.Equal(sent, _api.Reads);
        Assert.Equal(before, Screen());
    }

    /// <summary>One-row pages (so there is a "load more"); the next read can be held like a reply already on the wire.</summary>
    private sealed class HeldReadsApi(DemoAssetRepairApi inner) : IAssetRepairApi
    {
        private TaskCompletionSource? _hold;

        public int Reads { get; private set; }

        public TaskCompletionSource Hold() => _hold = new TaskCompletionSource();

        private async Task<T> Read<T>(Func<Task<T>> call)
        {
            Reads++;
            var hold = _hold;
            _hold = null;
            if (hold is not null)
            {
                await hold.Task;
            }

            return await call();
        }

        // Cancellation is deliberately not forwarded: the reply is already on its way.
        public Task<ApiResult<AssetListPage>> ListAssetsAsync(Guid? after, int limit, CancellationToken ct) => Read(() => inner.ListAssetsAsync(after, 1, default));

        public Task<ApiResult<InternalAsset>> GetAssetAsync(InternalAssetId id, CancellationToken ct) => Read(() => inner.GetAssetAsync(id, default));

        public Task<ApiResult<InternalAsset>> FindByQrTokenAsync(string token, CancellationToken ct) => Read(() => inner.FindByQrTokenAsync(token, default));

        public Task<ApiResult<AssetRecords>> GetRecordsAsync(InternalAssetId id, CancellationToken ct) => Read(() => inner.GetRecordsAsync(id, default));

        public Task<ApiResult<InternalAsset>> RecordComponentChangeAsync(InternalAssetId id, ComponentChange change, string etag, string idempotencyKey, CancellationToken ct) =>
            inner.RecordComponentChangeAsync(id, change, etag, idempotencyKey, ct);
    }
}
