using System.Net.Http.Json;
using System.Security.Cryptography.X509Certificates;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;

[assembly: AssemblyFixture(typeof(Goldtech.Desktop.Core.Tests.BackendFixture))]

namespace Goldtech.Desktop.Core.Tests;

public sealed record Account(string Username, SessionState Session, HttpClient Http, HttpTicketApi Tickets, HttpAuthApi Auth, CurrentUser User);

/// <summary>
/// Opt-in access to a REAL running backend with synthetic accounts it-requester / it-supervisor / it-technician.
/// Enabled only when GOLDTECH_API_URL, GOLDTECH_IT_PASSWORD and GOLDTECH_IT_TLS_CERT are set. The server certificate is
/// pinned by hash (no blanket TLS bypass). Credentials come from the environment and are never written anywhere.
/// Registered as an ASSEMBLY fixture so every integration class shares one set of sessions (the login limit is 10 per minute).
/// </summary>
public sealed class BackendFixture : IAsyncLifetime
{
    private Uri? _base;
    private string? _password;
    private byte[]? _pinnedHash;

    public bool Enabled { get; private set; }

    public Account Technician { get; private set; } = null!;

    public Account Supervisor { get; private set; } = null!;

    public Account Requester { get; private set; } = null!;

    /// <summary>
    /// True when GOLDTECH_IT_COMPOSED=1: the API is the composed candidate (assets, product service, AI drafts) and the
    /// extra synthetic accounts below exist. Plain ticket-only backends leave these null.
    /// </summary>
    public bool Composed { get; private set; }

    public Account? AssetAdmin { get; private set; }

    public Account? ServiceStaff { get; private set; }

    public Account? OtherTechnician { get; private set; }

    public async ValueTask InitializeAsync()
    {
        var url = Environment.GetEnvironmentVariable("GOLDTECH_API_URL");
        _password = Environment.GetEnvironmentVariable("GOLDTECH_IT_PASSWORD");
        var certPath = Environment.GetEnvironmentVariable("GOLDTECH_IT_TLS_CERT");
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrEmpty(_password) || string.IsNullOrWhiteSpace(certPath))
        {
            return;
        }

        _base = ApiOptions.TryCreate(url, out _)?.BaseAddress ?? throw new InvalidOperationException("GOLDTECH_API_URL is not a valid API address.");
        _pinnedHash = X509CertificateLoader.LoadCertificateFromFile(certPath).GetCertHash();
        Enabled = true;
        Technician = await SignInAsync("it-technician", _password);
        Supervisor = await SignInAsync("it-supervisor", _password);
        Requester = await SignInAsync("it-requester", _password);
        if (Environment.GetEnvironmentVariable("GOLDTECH_IT_COMPOSED") == "1")
        {
            Composed = true;
            AssetAdmin = await SignInAsync("it-assetadmin", _password);
            ServiceStaff = await SignInAsync("it-servicestaff", _password);
            OtherTechnician = await SignInAsync("it-technician2", _password);
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Enabled)
        {
            Technician.Http.Dispose();
            Supervisor.Http.Dispose();
            Requester.Http.Dispose();
            AssetAdmin?.Http.Dispose();
            ServiceStaff?.Http.Dispose();
            OtherTechnician?.Http.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    public string Password => _password!;

    public HttpClient NewClient(SessionState session, Uri? baseAddress = null) => new(
        new BearerHandler(session, baseAddress ?? _base!)
        {
            InnerHandler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                SslOptions = { RemoteCertificateValidationCallback = (_, cert, _, _) => cert is not null && cert.GetCertHash().AsSpan().SequenceEqual(_pinnedHash) },
            },
        })
    {
        BaseAddress = baseAddress ?? _base,
        Timeout = TimeSpan.FromSeconds(30),
    };

    public async Task<Account> SignInAsync(string username, string password)
    {
        var session = new SessionState();
        var http = NewClient(session);
        var auth = new HttpAuthApi(http);
        var login = await auth.LoginAsync(username, password, TestContext.Current.CancellationToken);
        // The backend limits logins to 10 per minute per address. Wait the window out (bounded) instead of failing the suite.
        for (var attempt = 0; attempt < 6 && login.Error?.Kind == ApiErrorKind.RateLimited; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
            login = await auth.LoginAsync(username, password, TestContext.Current.CancellationToken);
        }

        Assert.True(login.IsSuccess, $"login failed: {login.Error?.Kind} {login.Error?.Code}");
        session.SetPendingToken(login.Value!.AccessToken);
        var me = await auth.MeAsync(TestContext.Current.CancellationToken);
        Assert.True(me.IsSuccess);
        session.SignIn(login.Value, me.Value!);
        return new Account(username, session, http, new HttpTicketApi(http), auth, me.Value!);
    }

    /// <summary>Requester files a synthetic ticket; supervisor assigns it to the technician. Returns its id.</summary>
    public async Task<Guid> CreateAssignedTicketAsync(string title = "IT synthetic: laptop will not boot")
    {
        var ct = TestContext.Current.CancellationToken;
        using var create = new HttpRequestMessage(HttpMethod.Post, "api/v1/tickets")
        {
            Content = JsonContent.Create(new { title, description = "Synthetic integration ticket: black screen after logo.", sourceChannel = "Web" }),
        };
        create.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var created = await Requester.Http.SendAsync(create, ct);
        Assert.Equal(System.Net.HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<IdOnly>(ct))!.Id;
        var etag = created.Headers.ETag?.ToString() ?? (await Supervisor.Tickets.GetDetailAsync(id, ct)).Value!.Ticket.ETag;

        using var assign = new HttpRequestMessage(HttpMethod.Post, $"api/v1/tickets/{id}/assign")
        {
            Content = JsonContent.Create(new { technicianId = Technician.User.Id }),
        };
        assign.Headers.TryAddWithoutValidation("If-Match", etag);
        assign.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var assigned = await Supervisor.Http.SendAsync(assign, ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, assigned.StatusCode);
        return id;
    }

    private sealed record IdOnly(Guid Id);
}
