using System.Net;
using Goldtech.Api.Data;
using Goldtech.Api.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed partial class ProductServiceTests
{
    [Fact]
    public async Task RevokedServiceStaffCannotReplayReleaseThroughRetainedReadRole()
    {
        using var staff = await Staff(); using var supervisor = f.Client(f.SupervisorId); using var tech = f.Client(f.TechnicianId);
        using var scope = f.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<Database>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var hash = SessionAuth.Hash(staff.DefaultRequestHeaders.Authorization!.Parameter!);
        var actor = await db.Sessions.Where(s => s.TokenHash == hash).Select(s => s.UserId).SingleAsync();
        var user = (await users.FindByIdAsync(actor.ToString()))!;
        Assert.True((await users.AddToRoleAsync(user, "Supervisor")).Succeeded);
        var (path, version, _) = await Create(staff);
        foreach (var step in new (HttpClient Client, string Op, object Input)[] {
            (supervisor,"assign",new {technicianId=f.TechnicianId}), (tech,"start",new {}),
            (tech,"assessment",new {findings="Synthetic observation",disposition="Further evaluation",evidence="Not tested under load"}), (tech,"complete",new {}) })
        {
            var result = await Post(step.Client, path + "/" + step.Op, step.Input, version);
            Assert.Equal(HttpStatusCode.OK, result.StatusCode); version = result.Headers.ETag!.ToString();
        }
        var key = Guid.NewGuid().ToString(); var body = new { recipientReference = "synthetic-recipient", externalApprovalReference = "synthetic-paper" };
        Assert.Equal(HttpStatusCode.OK, (await Post(staff, path + "/release", body, version, key)).StatusCode);
        var before = await db.Set<Goldtech.Api.ProductService.ProductServiceEvent>().CountAsync();
        Assert.True((await users.RemoveFromRoleAsync(user, "ServiceStaff")).Succeeded);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(staff, path + "/release", body, version, key)).StatusCode);
        Assert.Equal(before, await db.Set<Goldtech.Api.ProductService.ProductServiceEvent>().CountAsync());
    }
    [Theory]
    [InlineData("assign")]
    [InlineData("start")]
    [InlineData("assessment")]
    [InlineData("complete")]
    public async Task RevokedCommandRoleCannotReplayThroughAnotherReadRole(string operation)
    {
        using var staff = await Staff(); using var supervisor = f.Client(f.SupervisorId); using var tech = f.Client(f.TechnicianId);
        using var scope = f.Services.CreateScope(); var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var actor = operation == "assign" ? f.SupervisorId : f.TechnicianId;
        var required = operation == "assign" ? "Supervisor" : "Technician";
        var retained = operation == "assign" ? "ServiceStaff" : "Supervisor";
        var user = (await users.FindByIdAsync(actor.ToString()))!;
        Assert.True((await users.AddToRoleAsync(user, retained)).Succeeded);
        var removed = false;
        try
        {
            var (path, version, _) = await Create(staff);
            foreach (var step in new (HttpClient Client, string Op, object Input)[] {
                (supervisor,"assign",new {technicianId=f.TechnicianId}), (tech,"start",new {}),
                (tech,"assessment",new {findings="Synthetic observation",disposition="Further evaluation",evidence="Not tested"}), (tech,"complete",new {}) })
            {
                var key = Guid.NewGuid().ToString();
                var result = await Post(step.Client, path + "/" + step.Op, step.Input, version, key);
                Assert.Equal(HttpStatusCode.OK, result.StatusCode);
                if (step.Op == operation)
                {
                    Assert.True((await users.RemoveFromRoleAsync(user, required)).Succeeded); removed = true;
                    Assert.Equal(HttpStatusCode.OK, (await step.Client.GetAsync(path)).StatusCode);
                    Assert.Equal(HttpStatusCode.Forbidden, (await Post(step.Client, path + "/" + step.Op, step.Input, version, key)).StatusCode);
                    break;
                }
                version = result.Headers.ETag!.ToString();
            }
        }
        finally
        {
            if (removed) Assert.True((await users.AddToRoleAsync(user, required)).Succeeded);
            Assert.True((await users.RemoveFromRoleAsync(user, retained)).Succeeded);
        }
    }

}
