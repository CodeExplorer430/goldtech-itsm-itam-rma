using System.Net.Http.Json;
using System.Text.Json;
using Goldtech.Desktop.Core.Models;

namespace Goldtech.Desktop.Core.Api;

/// <summary>Native login (opaque eight-hour bearer, no refresh), identity lookup and logout.</summary>
public sealed class HttpAuthApi(HttpClient http) : IAuthApi
{
    private sealed record LoginDto(string AccessToken, DateTimeOffset ExpiresAt);

    private sealed record MeDto(Guid Id, List<string> Roles);

    public Task<ApiResult<LoginResult>> LoginAsync(string username, string password, CancellationToken ct) =>
        ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/login")
            {
                Content = JsonContent.Create(new { username, password, useCookies = false }, options: ApiCall.Json),
            },
            async (response, token) =>
            {
                var dto = await ApiCall.ReadStrictAsync<LoginDto>(response, token).ConfigureAwait(false);
                return string.IsNullOrEmpty(dto.AccessToken) ? throw new JsonException("no token") : new LoginResult(dto.AccessToken, dto.ExpiresAt);
            },
            ct);

    public Task<ApiResult<CurrentUser>> MeAsync(CancellationToken ct) =>
        ApiCall.SendAsync(
            http,
            new HttpRequestMessage(HttpMethod.Get, "api/v1/auth/me"),
            async (response, token) =>
            {
                var dto = await ApiCall.ReadStrictAsync<MeDto>(response, token).ConfigureAwait(false);
                return dto.Id == Guid.Empty ? throw new JsonException("empty user id") : new CurrentUser(dto.Id, ApiCall.NoNulls(dto.Roles));
            },
            ct);

    public Task<ApiResult<bool>> LogoutAsync(CancellationToken ct) =>
        ApiCall.SendAsync(http, new HttpRequestMessage(HttpMethod.Post, "api/v1/auth/logout"), (_, _) => Task.FromResult(true), ct);
}
