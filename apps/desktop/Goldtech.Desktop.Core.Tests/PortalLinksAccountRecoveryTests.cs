using System.Net;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Composition;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// Issue #163 / ACC-13: generalized Web Portal link validation, shell wiring, additive /auth/me tolerance,
// and revoked-session 401 return-to-login verification.
[Trait("Kind", "Unit")]
public sealed class PortalLinksAccountRecoveryTests
{
    private static readonly Uri ApiOrigin = new("https://api.goldtech.example/");
    private const string ApprovedOrigins = "https://portal.goldtech.example;https://alt-portal.goldtech.example:8443";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(PortalLinks.ManualIntakePath)]
    [InlineData(PortalLinks.ForgotPasswordPath)]
    [InlineData(PortalLinks.AccountSecurityPath)]
    [InlineData(PortalLinks.ResetPasswordPath)]
    [InlineData(PortalLinks.ActivateAccountPath)]
    public void ResolvePortalUri_builds_all_allowlisted_paths_for_api_origin_and_approved_portal(string path)
    {
        var fromApi = PortalLinks.ResolvePortalUri(ApiOrigin, path, approvedOrigins: ApprovedOrigins);
        Assert.NotNull(fromApi);
        Assert.Equal($"https://api.goldtech.example{path}", fromApi!.AbsoluteUri);

        var fromApprovedEnv = PortalLinks.ResolvePortalUri(
            ApiOrigin,
            path,
            portalEnvironment: "https://portal.goldtech.example/",
            approvedOrigins: ApprovedOrigins);
        Assert.NotNull(fromApprovedEnv);
        Assert.Equal($"https://portal.goldtech.example{path}", fromApprovedEnv!.AbsoluteUri);

        var validated = PortalLinks.TryValidatePortalUri(fromApprovedEnv, path, ApprovedOrigins, ApiOrigin);
        Assert.Equal(fromApprovedEnv, validated);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/accounts")]
    [InlineData("/admin")]
    [InlineData("/account/settings")]
    [InlineData("/forgot-password/")]
    [InlineData("/reset-password?code=secret")]
    [InlineData("/activate#token=secret")]
    [InlineData("")]
    [InlineData(null)]
    public void PortalLinks_rejects_non_allowlisted_paths(string? path)
    {
        Assert.False(PortalLinks.IsAllowedPath(path));
        if (path is not null)
        {
            Assert.Null(PortalLinks.ResolvePortalUri(ApiOrigin, path, approvedOrigins: ApprovedOrigins));
            Assert.Null(PortalLinks.TryBuildApprovedPortalUri("https://portal.goldtech.example", path, ApprovedOrigins, ApiOrigin));
            Assert.Null(PortalLinks.TryValidatePortalUri(new Uri("https://portal.goldtech.example/account"), path, ApprovedOrigins, ApiOrigin));
        }
    }

    [Theory]
    [InlineData("https://evil.example/forgot-password")]
    [InlineData("http://portal.goldtech.example/forgot-password")]
    [InlineData("https://user:pass@portal.goldtech.example/forgot-password")]
    [InlineData("https://portal.goldtech.example/forgot-password?token=abc")]
    [InlineData("https://portal.goldtech.example/forgot-password?")]
    [InlineData("https://portal.goldtech.example/forgot-password#code=123")]
    [InlineData("https://portal.goldtech.example/forgot-password#")]
    [InlineData("https://portal.goldtech.example/account")]
    [InlineData("file:///forgot-password")]
    [InlineData("javascript:alert(1)")]
    public void TryValidatePortalUri_rejects_unsafe_origin_scheme_userinfo_query_fragment_or_path_mismatch(string raw)
    {
        Assert.True(Uri.TryCreate(raw, UriKind.Absolute, out var uri));
        Assert.Null(PortalLinks.TryValidatePortalUri(uri, PortalLinks.ForgotPasswordPath, ApprovedOrigins, ApiOrigin));
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("http://portal.goldtech.example")]
    [InlineData("https://user:pass@portal.goldtech.example")]
    [InlineData("https://portal.goldtech.example?x=1")]
    [InlineData("https://portal.goldtech.example#frag")]
    [InlineData("https://portal.goldtech.example/nested")]
    [InlineData("javascript:alert(1)")]
    public void TryBuildApprovedPortalUri_rejects_unapproved_or_malformed_origins(string configured)
    {
        Assert.Null(PortalLinks.TryBuildApprovedPortalUri(configured, PortalLinks.AccountSecurityPath, ApprovedOrigins, ApiOrigin));
        Assert.Null(PortalLinks.ResolvePortalUri(ApiOrigin, PortalLinks.AccountSecurityPath, portalEnvironment: configured, approvedOrigins: ApprovedOrigins));
    }

    [Fact]
    public void PortalLinks_allows_loopback_http_for_local_dev_and_reads_settings_json()
    {
        var loopback = PortalLinks.TryBuildApprovedPortalUri("http://localhost:5173/", PortalLinks.ForgotPasswordPath);
        Assert.Equal("http://localhost:5173/forgot-password", loopback?.AbsoluteUri);

        var tempDir = Path.Combine(Path.GetTempPath(), $"gt-portal-links-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, ApiOptions.SettingsFile),
                """{"portalBaseUrl":"https://portal.goldtech.example"}""");

            var fromSettings = PortalLinks.ResolvePortalUri(
                ApiOrigin,
                PortalLinks.AccountSecurityPath,
                settingsFolder: tempDir,
                approvedOrigins: ApprovedOrigins);
            Assert.Equal("https://portal.goldtech.example/account", fromSettings?.AbsoluteUri);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ShellViewModel_exposes_ForgotPasswordUri_while_signed_out_and_AccountSecurityUri_only_when_signed_in()
    {
        using var build = WorkbenchServices.Build(
            [],
            name => name switch
            {
                ApiOptions.EnvironmentVariable => "https://api.goldtech.example/",
                PortalLinks.EnvironmentVariable => "https://portal.goldtech.example/",
                _ => null,
            },
            approvedOrigins: "https://api.goldtech.example;https://portal.goldtech.example");

        Assert.Null(build.Problem);
        var shell = build.Shell;
        var changed = new List<string?>();
        shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        // Signed out: ForgotPassword available, AccountSecurity disabled.
        Assert.True(shell.ShowLogin);
        Assert.Equal("https://portal.goldtech.example/forgot-password", shell.ForgotPasswordUri?.AbsoluteUri);
        Assert.True(shell.CanOpenForgotPassword);
        Assert.Equal("https://portal.goldtech.example/account", shell.AccountSecurityUri?.AbsoluteUri);
        Assert.False(shell.CanOpenAccountSecurity);
        Assert.Equal(["https://api.goldtech.example", "https://portal.goldtech.example"], shell.ApprovedPortalOrigins);
        Assert.Equal(ApiOrigin, shell.PortalApiBaseAddress);
        Assert.True(shell.TryValidatePortalLink(shell.ForgotPasswordUri, PortalLinks.ForgotPasswordPath, out var validForgot));
        Assert.Equal(shell.ForgotPasswordUri, validForgot);
        Assert.False(shell.TryValidatePortalLink(new Uri("https://evil.example/forgot-password"), PortalLinks.ForgotPasswordPath, out var evilForgot));
        Assert.Null(evilForgot);

        // Sign in: AccountSecurity becomes enabled.
        var session = build.Services!.GetService(typeof(SessionState)) as SessionState;
        Assert.NotNull(session);
        session!.SignIn(
            new LoginResult("tok-1", DateTimeOffset.UtcNow.AddHours(1)),
            new CurrentUser(DemoTicketApi.TechnicianId, ["Technician"]));

        Assert.False(shell.ShowLogin);
        Assert.True(shell.CanOpenAccountSecurity);
        Assert.True(shell.CanOpenForgotPassword);
        Assert.Contains(nameof(ShellViewModel.CanOpenAccountSecurity), changed);

        // Sign out: AccountSecurity becomes disabled again.
        changed.Clear();
        session.SignOut();

        Assert.True(shell.ShowLogin);
        Assert.False(shell.CanOpenAccountSecurity);
        Assert.True(shell.CanOpenForgotPassword);
        Assert.Contains(nameof(ShellViewModel.CanOpenAccountSecurity), changed);
    }

    [Fact]
    public void ShellViewModel_drops_unsafe_or_wrong_path_portal_uris()
    {
        var demo = new DemoTicketApi();
        var auth = new DemoAuthApi();
        var session = TestSupport.SignedInTechnician();
        var shell = new ShellViewModel(
            new WorkQueueViewModel(demo, session),
            new TicketDetailViewModel(demo, session),
            new LoginViewModel(auth, session),
            session,
            auth,
            string.Empty,
            "api.goldtech.example",
            forgotPasswordUri: new Uri("https://portal.goldtech.example/forgot-password?token=leak"),
            accountSecurityUri: new Uri("https://portal.goldtech.example/wrong-path"));

        Assert.Null(shell.ForgotPasswordUri);
        Assert.False(shell.CanOpenForgotPassword);
        Assert.Null(shell.AccountSecurityUri);
        Assert.False(shell.CanOpenAccountSecurity);
    }

    [Fact]
    public void ShellViewModel_TryValidatePortalLink_rejects_unapproved_origins_even_with_valid_https_scheme_and_path()
    {
        var demo = new DemoTicketApi();
        var auth = new DemoAuthApi();
        var session = TestSupport.SignedInTechnician();
        var shell = new ShellViewModel(
            new WorkQueueViewModel(demo, session),
            new TicketDetailViewModel(demo, session),
            new LoginViewModel(auth, session),
            session,
            auth,
            string.Empty,
            ApiOrigin.Authority,
            manualIntakeUri: new Uri("https://evil.example/manual-intake"),
            forgotPasswordUri: new Uri("https://evil.example/forgot-password"),
            accountSecurityUri: new Uri("https://evil.example/account"),
            approvedPortalOrigins: ["https://portal.goldtech.example"],
            portalApiBaseAddress: ApiOrigin);

        // Constructor enforces approved origins and drops unapproved HTTPS links.
        Assert.Null(shell.ManualIntakeUri);
        Assert.Null(shell.ForgotPasswordUri);
        Assert.Null(shell.AccountSecurityUri);
        Assert.False(shell.CanOpenManualIntake);
        Assert.False(shell.CanOpenForgotPassword);
        Assert.False(shell.CanOpenAccountSecurity);

        // Click-time TryValidatePortalLink rejects unapproved HTTPS origins with valid allowlisted paths.
        Assert.False(shell.TryValidatePortalLink(new Uri("https://evil.example/manual-intake"), PortalLinks.ManualIntakePath, out var badManual));
        Assert.Null(badManual);
        Assert.False(shell.TryValidatePortalLink(new Uri("https://evil.example/forgot-password"), PortalLinks.ForgotPasswordPath, out var badForgot));
        Assert.Null(badForgot);
        Assert.False(shell.TryValidatePortalLink(new Uri("https://evil.example/account"), PortalLinks.AccountSecurityPath, out var badAccount));
        Assert.Null(badAccount);

        // Approved portal origin, API origin, and local loopback remain accepted.
        Assert.True(shell.TryValidatePortalLink(new Uri("https://portal.goldtech.example/forgot-password"), PortalLinks.ForgotPasswordPath, out var okPortal));
        Assert.Equal("https://portal.goldtech.example/forgot-password", okPortal?.AbsoluteUri);
        Assert.True(shell.TryValidatePortalLink(new Uri("https://api.goldtech.example/account"), PortalLinks.AccountSecurityPath, out var okApi));
        Assert.Equal("https://api.goldtech.example/account", okApi?.AbsoluteUri);
        Assert.True(shell.TryValidatePortalLink(new Uri("http://localhost:5173/manual-intake"), PortalLinks.ManualIntakePath, out var okLoopback));
        Assert.Equal("http://localhost:5173/manual-intake", okLoopback?.AbsoluteUri);

        // When no approved origins or API origin are supplied (e.g. demo mode), non-loopback HTTPS fails closed.
        var loopbackOnlyShell = new ShellViewModel(
            new WorkQueueViewModel(demo, session),
            new TicketDetailViewModel(demo, session),
            new LoginViewModel(auth, session),
            session,
            auth,
            "DEMO",
            "demo");
        Assert.False(loopbackOnlyShell.TryValidatePortalLink(new Uri("https://evil.example/forgot-password"), PortalLinks.ForgotPasswordPath, out var blocked));
        Assert.Null(blocked);
        Assert.True(loopbackOnlyShell.TryValidatePortalLink(new Uri("http://127.0.0.1:5173/forgot-password"), PortalLinks.ForgotPasswordPath, out var allowedLoopback));
        Assert.Equal("http://127.0.0.1:5173/forgot-password", allowedLoopback?.AbsoluteUri);
    }

    [Fact]
    public async Task HttpAuthApi_MeAsync_tolerates_additive_account_administration_fields()
    {
        var userId = Guid.NewGuid();
        var fullPayload = $$"""
            {
              "id": "{{userId}}",
              "roles": ["Technician", "AccountAdmin"],
              "username": "tech.sample@goldtech.example",
              "displayName": "Sample Technician",
              "department": "Technical Support",
              "accessCategory": "Employee",
              "accessExpiresAt": "2027-06-30T23:59:59+00:00",
              "reauthenticatedAt": "2026-12-14T14:30:00+00:00"
            }
            """;
        var nullablePayload = $$"""
            {
              "id": "{{userId}}",
              "roles": ["Supervisor"],
              "username": "sup.sample@goldtech.example",
              "displayName": null,
              "department": null,
              "accessCategory": "Intern",
              "accessExpiresAt": null,
              "reauthenticatedAt": null
            }
            """;

        var call = 0;
        var api = new HttpAuthApi(StubHandler.Client(new StubHandler(_ =>
            StubHandler.Json(++call == 1 ? fullPayload : nullablePayload))));

        var first = await api.MeAsync(Ct);
        Assert.True(first.IsSuccess);
        Assert.Equal(userId, first.Value!.Id);
        Assert.Equal(["Technician", "AccountAdmin"], first.Value.Roles);

        var second = await api.MeAsync(Ct);
        Assert.True(second.IsSuccess);
        Assert.Equal(userId, second.Value!.Id);
        Assert.Equal(["Supervisor"], second.Value.Roles);
    }

    [Theory]
    [InlineData("session_revoked")]
    [InlineData("account_expired")]
    public async Task Revoked_or_expired_session_401_returns_shell_to_login_and_disables_account_link(string problemCode)
    {
        var session = TestSupport.SignedInTechnician();
        var auth = new DemoAuthApi();
        var handler = new StubHandler(_ => StubHandler.Json(
            $$"""{"title":"Unauthorized","status":401,"code":"{{problemCode}}"}""",
            HttpStatusCode.Unauthorized));
        var http = new HttpClient(new BearerHandler(session, ApiOrigin) { InnerHandler = handler })
        {
            BaseAddress = ApiOrigin,
        };
        var tickets = new HttpTicketApi(http);
        var queue = new WorkQueueViewModel(tickets, session);
        var detail = new TicketDetailViewModel(tickets, session);
        var shell = new ShellViewModel(
            queue,
            detail,
            new LoginViewModel(auth, session),
            session,
            auth,
            string.Empty,
            ApiOrigin.Authority,
            forgotPasswordUri: new Uri("https://api.goldtech.example/forgot-password"),
            accountSecurityUri: new Uri("https://api.goldtech.example/account"),
            portalApiBaseAddress: ApiOrigin);

        Assert.False(shell.ShowLogin);
        Assert.True(shell.CanOpenAccountSecurity);

        await queue.RefreshCommand.ExecuteAsync(null);

        Assert.True(session.IsExpired);
        Assert.True(shell.ShowLogin);
        Assert.False(shell.CanOpenAccountSecurity);
        Assert.True(shell.CanOpenForgotPassword);
        Assert.Contains("expired", shell.LoginNotice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoginView_and_MainWindow_wire_validated_web_portal_account_and_recovery_buttons()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(dir.FullName, "Goldtech.Desktop", "Views")))
        {
            dir = dir.Parent!;
        }

        var desktop = Path.Combine(dir.FullName, "Goldtech.Desktop");
        var loginXaml = File.ReadAllText(Path.Combine(desktop, "Views", "LoginView.xaml"));
        var loginCode = File.ReadAllText(Path.Combine(desktop, "Views", "LoginView.xaml.cs"));
        var mainXaml = File.ReadAllText(Path.Combine(desktop, "MainWindow.xaml"));
        var mainCode = File.ReadAllText(Path.Combine(desktop, "MainWindow.xaml.cs"));

        Assert.Contains("Content=\"Forgot password? (Web)\"", loginXaml);
        Assert.Contains("IsEnabled=\"{Binding CanOpenForgotPassword}\"", loginXaml);
        Assert.Contains("shell.TryValidatePortalLink(shell.ForgotPasswordUri, PortalLinks.ForgotPasswordPath, out var safeUri)", loginCode);
        Assert.DoesNotContain("PortalLinks.TryValidatePortalUri(shell.ForgotPasswordUri, PortalLinks.ForgotPasswordPath)", loginCode);
        Assert.Contains("UseShellExecute = true", loginCode);

        Assert.Contains("Content=\"My Account (Web)\"", mainXaml);
        Assert.Contains("IsEnabled=\"{Binding CanOpenAccountSecurity}\"", mainXaml);
        Assert.Contains("PortalLinks.AccountSecurityPath", mainCode);
        Assert.Contains("Shell.TryValidatePortalLink(candidate, expectedPath, out var safeUri)", mainCode);
        Assert.DoesNotContain("PortalLinks.TryValidatePortalUri(candidate, expectedPath)", mainCode);
        Assert.Contains("UseShellExecute = true", mainCode);
    }
}
