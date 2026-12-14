using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

[Collection("PostgreSQL")]
public sealed class DirectoryAndIntakeTests(PilotFixture f)
{
    private static async Task<JsonElement> Body(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body, string? etag = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-Match", etag);
        return client.SendAsync(request);
    }

    private async Task<(Guid Id, string Username, HttpClient Client)> CreateAccount(
        string[] roles,
        string? displayName = null,
        bool enabled = true,
        string? usernamePrefix = null)
    {
        using var scope = f.Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
                Assert.True((await roleManager.CreateAsync(new IdentityRole<Guid>(role))).Succeeded);
        }
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var username = $"{usernamePrefix ?? "dir"}-{Guid.NewGuid():N}";
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = username,
            DisplayName = displayName,
            Email = $"{username}@synthetic.invalid",
            PhoneNumber = "000-000-0000",
            Enabled = enabled
        };
        Assert.True((await users.CreateAsync(user, PilotFixture.Password)).Succeeded);
        if (roles.Length > 0)
            Assert.True((await users.AddToRolesAsync(user, roles)).Succeeded);

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var db = scope.ServiceProvider.GetRequiredService<Database>();
        db.Sessions.Add(new Session
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            SecurityStamp = user.SecurityStamp!,
            TokenHash = SessionAuth.Hash(token),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        });
        await db.SaveChangesAsync();

        var client = f.Client();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (user.Id, username, client);
    }

    [Theory]
    [InlineData("Web")]
    [InlineData("Phone")]
    [InlineData("Viber")]
    [InlineData("WalkIn")]
    [InlineData("VoIP")]
    public async Task IntakeAcceptsOptionalContextAcrossAllCanonicalChannelsAndValidatesBounds(string sourceChannel)
    {
        using var supervisor = f.Client(f.SupervisorId);
        var created = await Post(supervisor, "/api/v1/tickets", new
        {
            title = $"Synthetic {sourceChannel} intake",
            description = "Printer stalls during invoice printing.",
            sourceChannel,
            requesterId = f.RequesterId,
            equipmentReference = "  PRN-FLOOR2-04  ",
            location = "  2F Accounting  ",
            department = "  Finance  "
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var ticket = await Body(created);
        Assert.Equal(sourceChannel, ticket.GetProperty("sourceChannel").GetString());
        Assert.Equal("PRN-FLOOR2-04", ticket.GetProperty("equipmentReference").GetString());
        Assert.Equal("2F Accounting", ticket.GetProperty("location").GetString());
        Assert.Equal("Finance", ticket.GetProperty("department").GetString());

        var blank = await Post(supervisor, "/api/v1/tickets", new
        {
            title = "Blank context check",
            description = "Checking whitespace normalization.",
            sourceChannel,
            requesterId = f.RequesterId,
            equipmentReference = "   ",
            location = "",
            department = "\t"
        });
        Assert.Equal(HttpStatusCode.Created, blank.StatusCode);
        var blankBody = await Body(blank);
        Assert.Equal(JsonValueKind.Null, blankBody.GetProperty("equipmentReference").ValueKind);
        Assert.Equal(JsonValueKind.Null, blankBody.GetProperty("location").ValueKind);
        Assert.Equal(JsonValueKind.Null, blankBody.GetProperty("department").ValueKind);

        var over = new string('x', 121);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, "/api/v1/tickets", new
        {
            title = "Too long equipment",
            description = "Synthetic",
            sourceChannel,
            requesterId = f.RequesterId,
            equipmentReference = over
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, "/api/v1/tickets", new
        {
            title = "Too long location",
            description = "Synthetic",
            sourceChannel,
            requesterId = f.RequesterId,
            location = over
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(supervisor, "/api/v1/tickets", new
        {
            title = "Too long department",
            description = "Synthetic",
            sourceChannel,
            requesterId = f.RequesterId,
            department = over
        })).StatusCode);
    }

    [Fact]
    public async Task DirectoryLookupsEnforceRbacExcludeDisabledAndLeakZeroPii()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var (reqId, reqUser, reqClient) = await CreateAccount(["Requester"], $"Sample Employee {tag}", enabled: true, $"dirreq-{tag}");
        var (techId, techUser, techClient) = await CreateAccount(["Technician"], $"Bench Tech {tag}", enabled: true, $"dirtech-{tag}");
        var (disabledId, _, disabledClient) = await CreateAccount(["Technician"], $"Disabled Tech {tag}", enabled: false, $"dirdis-{tag}");
        var (_, _, staffClient) = await CreateAccount(["ServiceStaff"], $"Service Staff {tag}", enabled: true, $"dirstaff-{tag}");
        using var _1 = reqClient;
        using var _2 = techClient;
        using var _3 = disabledClient;
        using var _4 = staffClient;
        using var supervisor = f.Client(f.SupervisorId);
        using var assetAdmin = f.Client(f.AssetAdminId);
        using var anonymous = f.Client();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/directory/requesters")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reqClient.GetAsync("/api/v1/directory/requesters")).StatusCode);
        // ACC-10: AssetAdmin is permitted on /directory/requesters for custody transfer pickers (still 403 on /technicians).
        Assert.Equal(HttpStatusCode.OK, (await assetAdmin.GetAsync("/api/v1/directory/requesters")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync("/api/v1/directory/requesters")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/v1/directory/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reqClient.GetAsync("/api/v1/directory/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await techClient.GetAsync("/api/v1/directory/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await assetAdmin.GetAsync("/api/v1/directory/technicians")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staffClient.GetAsync("/api/v1/directory/technicians")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await techClient.GetAsync("/api/v1/directory/requesters?limit=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await techClient.GetAsync("/api/v1/directory/requesters?limit=26")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await techClient.GetAsync($"/api/v1/directory/requesters?q={new string('a', 121)}")).StatusCode);

        var reqSearch = await techClient.GetAsync($"/api/v1/directory/requesters?q={tag.ToUpperInvariant()}&limit=25");
        Assert.Equal(HttpStatusCode.OK, reqSearch.StatusCode);
        var reqItems = (await Body(reqSearch)).GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(reqItems, u => u.GetProperty("id").GetGuid() == reqId && u.GetProperty("username").GetString() == reqUser && u.GetProperty("displayName").GetString() == $"Sample Employee {tag}");
        Assert.Contains(reqItems, u => u.GetProperty("id").GetGuid() == techId);
        Assert.DoesNotContain(reqItems, u => u.GetProperty("id").GetGuid() == disabledId);

        foreach (var item in reqItems)
        {
            var keys = item.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
            Assert.Equal(["displayName", "id", "username"], keys);
        }

        var techSearch = await supervisor.GetAsync($"/api/v1/directory/technicians?q={tag}&limit=25");
        Assert.Equal(HttpStatusCode.OK, techSearch.StatusCode);
        var techItems = (await Body(techSearch)).GetProperty("items").EnumerateArray().ToList();
        var onlyTech = Assert.Single(techItems);
        Assert.Equal(techId, onlyTech.GetProperty("id").GetGuid());
        Assert.Equal(techUser, onlyTech.GetProperty("username").GetString());
        Assert.Equal($"Bench Tech {tag}", onlyTech.GetProperty("displayName").GetString());
        Assert.Equal(["displayName", "id", "username"], onlyTech.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());

        Assert.Equal(HttpStatusCode.BadRequest, (await Post(techClient, "/api/v1/tickets", new
        {
            title = "Disabled requester intake",
            description = "Must fail",
            sourceChannel = "Phone",
            requesterId = disabledId
        })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(techClient, "/api/v1/tickets", new
        {
            title = "Unknown requester intake",
            description = "Must fail",
            sourceChannel = "WalkIn",
            requesterId = Guid.NewGuid()
        })).StatusCode);
    }
}
