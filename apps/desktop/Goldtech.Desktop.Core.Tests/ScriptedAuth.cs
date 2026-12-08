using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>Auth port with scripted answers; counts what was asked of the server.</summary>
internal sealed class ScriptedAuth : IAuthApi
{
    public Func<CancellationToken, Task<ApiResult<CurrentUser>>> Me { get; set; } =
        _ => Task.FromResult(ApiResult<CurrentUser>.Ok(new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"])));

    public Func<CancellationToken, Task<ApiResult<bool>>> Logout { get; set; } = _ => Task.FromResult(ApiResult<bool>.Ok(true));

    public int Logouts { get; private set; }

    public Func<CancellationToken, Task<ApiResult<LoginResult>>> Login { get; set; } =
        _ => Task.FromResult(ApiResult<LoginResult>.Ok(new LoginResult("scripted-token", DateTimeOffset.UtcNow.AddHours(1))));

    public Task<ApiResult<LoginResult>> LoginAsync(string username, string password, CancellationToken ct) => Login(ct);

    public Task<ApiResult<CurrentUser>> MeAsync(CancellationToken ct) => Me(ct);

    public Task<ApiResult<bool>> LogoutAsync(CancellationToken ct)
    {
        Logouts++;
        return Logout(ct);
    }
}
