using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

public interface IAuthApi
{
    Task<ApiResult<LoginResult>> LoginAsync(string username, string password, CancellationToken ct);

    Task<ApiResult<CurrentUser>> MeAsync(CancellationToken ct);

    Task<ApiResult<bool>> LogoutAsync(CancellationToken ct);
}
