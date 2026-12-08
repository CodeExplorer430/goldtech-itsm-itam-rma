using CommunityToolkit.Mvvm.ComponentModel;

namespace Goldtech.Desktop.Core.Api;

/// <summary>What the window may truthfully say about requests in flight. It never retries or cancels anything.</summary>
public sealed class ServerActivity : ObservableObject
{
    public const string SlowMessage = "The server is taking longer than usual. It may be starting up; this can take a minute.";

    private int _writes;
    private int _slow;

    /// <summary>True while a request that changes something (not a read) is unanswered.</summary>
    public bool IsWriting => Volatile.Read(ref _writes) > 0;

    public bool IsSlow => Volatile.Read(ref _slow) > 0;

    public string? Notice => IsSlow ? SlowMessage : null;

    internal void CountWrite(int delta)
    {
        Interlocked.Add(ref _writes, delta);
        OnPropertyChanged(nameof(IsWriting));
    }

    internal void CountSlow(int delta)
    {
        Interlocked.Add(ref _slow, delta);
        OnPropertyChanged(nameof(IsSlow));
        OnPropertyChanged(nameof(Notice));
    }
}

/// <summary>Feeds <see cref="ServerActivity"/>; passes every request and answer through unchanged.</summary>
public sealed class ActivityHandler(ServerActivity activity, TimeSpan? slowAfter = null) : DelegatingHandler
{
    private readonly TimeSpan _slowAfter = slowAfter ?? TimeSpan.FromSeconds(8);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var write = request.Method != HttpMethod.Get;
        if (write)
        {
            activity.CountWrite(1);
        }

        var slow = false;
        try
        {
            var pending = base.SendAsync(request, cancellationToken);
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var first = await Task.WhenAny(pending, Task.Delay(_slowAfter, timer.Token)).ConfigureAwait(false);
            await timer.CancelAsync().ConfigureAwait(false);
            if (first != pending && !cancellationToken.IsCancellationRequested)
            {
                slow = true;
                activity.CountSlow(1);
            }

            return await pending.ConfigureAwait(false);
        }
        finally
        {
            if (slow)
            {
                activity.CountSlow(-1);
            }

            if (write)
            {
                activity.CountWrite(-1);
            }
        }
    }
}
