using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Demo;

/// <summary>DEMO / TEST ONLY. Accepts the synthetic account <c>technician.demo</c> with any non-empty password.</summary>
public sealed class DemoAuthApi : IAuthApi
{
    public ApiError? NextError { get; set; }

    public int LogoutCount { get; private set; }

    public Task<ApiResult<LoginResult>> LoginAsync(string username, string password, CancellationToken ct)
    {
        if (NextError is { } error)
        {
            NextError = null;
            return Task.FromResult(ApiResult<LoginResult>.Fail(error));
        }

        return Task.FromResult(username == "technician.demo" && password.Length > 0
            ? ApiResult<LoginResult>.Ok(new LoginResult("demo-token", DateTimeOffset.UtcNow.AddHours(8)))
            : ApiResult<LoginResult>.Fail(new ApiError(ApiErrorKind.Unauthorized, Code: "http_401")));
    }

    public Task<ApiResult<CurrentUser>> MeAsync(CancellationToken ct) =>
        Task.FromResult(ApiResult<CurrentUser>.Ok(new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"])));

    public Task<ApiResult<bool>> LogoutAsync(CancellationToken ct)
    {
        LogoutCount++;
        return Task.FromResult(ApiResult<bool>.Ok(true));
    }
}
