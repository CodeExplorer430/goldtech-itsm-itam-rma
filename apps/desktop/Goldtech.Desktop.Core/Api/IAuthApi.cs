using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

public interface IAuthApi
{
    Task<ApiResult<LoginResult>> LoginAsync(string username, string password, CancellationToken ct);

    Task<ApiResult<CurrentUser>> MeAsync(CancellationToken ct);

    Task<ApiResult<bool>> LogoutAsync(CancellationToken ct);
}

public static class AuthApiExtensions
{
    public static readonly TimeSpan LogoutLimit = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Best-effort logout for a session that is being abandoned: never throws and never waits longer than the limit. The request
    /// is started before this returns, so it carries the token the caller holds now.
    /// </summary>
    public static async Task TryLogoutAsync(this IAuthApi auth, TimeSpan? limit = null)
    {
        using var cts = new CancellationTokenSource(limit ?? LogoutLimit);
        try
        {
            await auth.LogoutAsync(cts.Token).WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Nothing can be done for the user: the server session expires on its own.
        }
    }
}
