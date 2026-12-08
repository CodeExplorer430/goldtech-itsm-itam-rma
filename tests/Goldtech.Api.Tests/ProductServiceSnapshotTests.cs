using System.Data.Common;
using System.Net;
using Goldtech.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Goldtech.Api.Tests;

public sealed partial class ProductServiceTests
{
    private sealed class PauseCaseRead : DbCommandInterceptor
    {
        public TaskCompletionSource Seen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _paused;
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM \"ProductServiceCases\"", StringComparison.Ordinal) && Interlocked.Exchange(ref _paused, 1) == 0)
            {
                Seen.TrySetResult();
                await Continue.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            }
            return result;
        }
    }
    [Fact]
    public async Task ReportCannotMixPreReleaseCaseWithPostReleaseRmaFacet()
    {
        using var staff = await Staff(); using var supervisor = f.Client(f.SupervisorId); using var tech = f.Client(f.TechnicianId);
        var (path, version, _) = await Create(staff);
        foreach (var step in new (System.Net.Http.HttpClient Client, string Op, object Input)[] {
            (supervisor,"assign",new {technicianId=f.TechnicianId}), (tech,"start",new {}),
            (tech,"assessment",new {findings="Synthetic observation",disposition="Synthetic recommendation",evidence="Synthetic test"}), (tech,"complete",new {}) })
        {
            var response = await Post(step.Client, path + "/" + step.Op, step.Input, version);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); version = response.Headers.ETag!.ToString();
        }
        var pause = new PauseCaseRead();
        using var readerFactory = f.WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddDbContext<Database>(options =>
            options.UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Database")).AddInterceptors(pause))));
        using var reader = readerFactory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        reader.DefaultRequestHeaders.Authorization = staff.DefaultRequestHeaders.Authorization;
        var read = reader.GetAsync(path + "/report");
        try
        {
            await pause.Seen.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var release = await Post(staff, path + "/release", new { recipientReference = "synthetic-recipient", externalApprovalReference = "synthetic-paper" }, version);
            Assert.Equal(HttpStatusCode.OK, release.StatusCode);
        }
        finally { pause.Continue.TrySetResult(); }
        var result = await read; Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var report = (await Body(result)).GetProperty("record");
        Assert.Equal("Assessed", report.GetProperty("case").GetProperty("status").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, report.GetProperty("rma").GetProperty("releasedAt").ValueKind);
        var fresh = await Body(await staff.GetAsync(path));
        Assert.Equal("Released", fresh.GetProperty("case").GetProperty("status").GetString());
        Assert.NotEqual(System.Text.Json.JsonValueKind.Null, fresh.GetProperty("rma").GetProperty("releasedAt").ValueKind);
    }
}
