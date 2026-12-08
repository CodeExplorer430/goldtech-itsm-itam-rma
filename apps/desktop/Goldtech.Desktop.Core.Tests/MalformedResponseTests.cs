using System.Net;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;

namespace Goldtech.Desktop.Core.Tests;

// A 2xx body that does not match the contract is a server error, never a crash or a half-filled record.
[Trait("Kind", "Mock")]
public class MalformedResponseTests
{
    private static readonly Guid Id = new("11111111-1111-1111-1111-111111111111");

    private static HttpClient Answer(string json) => StubHandler.Client(new StubHandler(_ => StubHandler.Json(json)));

    private static void AssertInvalid<T>(ApiResult<T> result)
    {
        Assert.Equal(ApiErrorKind.Server, result.Error?.Kind);
        Assert.Equal("invalid_response", result.Error!.Code);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"items":null,"nextCursor":null}""")]
    [InlineData("""{"items":[null],"nextCursor":null}""")]
    [InlineData("""{"items":[{}],"nextCursor":null}""")]
    public async Task Ticket_list(string body) =>
        AssertInvalid(await new HttpTicketApi(Answer(body)).ListAsync(null, 10, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    public async Task Ticket_detail(string body) =>
        AssertInvalid(await new HttpTicketApi(Answer(body)).GetDetailAsync(Id, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("/history", "{}")]
    [InlineData("/history", """{"items":[null],"nextCursor":null}""")]
    [InlineData("/diagnosis", "{}")]
    public async Task Ticket_detail_parts(string part, string body)
    {
        var ticket = $$"""
            {"id":"{{Id}}","requesterId":"{{Id}}","reportedBy":"{{Id}}","technicianId":null,"title":"t","description":"d","sourceChannel":"Web",
             "status":"Open","version":1,"findings":"","workCycle":1,"verifiedDiagnosisId":null,"createdAt":"2026-11-01T10:00:00+00:00"}
            """;
        var client = StubHandler.Client(new StubHandler(r => StubHandler.Json(
            r.RequestUri!.AbsolutePath.EndsWith(part, StringComparison.Ordinal) ? body
            : r.RequestUri.AbsolutePath.EndsWith("/history", StringComparison.Ordinal) ? """{"items":[],"nextCursor":null}"""
            : ticket)));

        AssertInvalid(await new HttpTicketApi(client).GetDetailAsync(Id, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"id":"11111111-1111-1111-1111-111111111111","roles":null}""")]
    [InlineData("""{"id":"11111111-1111-1111-1111-111111111111","roles":[null]}""")]
    [InlineData("""{"id":"00000000-0000-0000-0000-000000000000","roles":["Technician"]}""")]
    public async Task Current_user(string body) =>
        AssertInvalid(await new HttpAuthApi(Answer(body)).MeAsync(TestContext.Current.CancellationToken));

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"accessToken":"tok"}""")]
    public async Task Login(string body) =>
        AssertInvalid(await new HttpAuthApi(Answer(body)).LoginAsync("u", "p", TestContext.Current.CancellationToken));

    [Fact]
    public async Task Unusable_charset_is_not_a_crash()
    {
        var client = StubHandler.Client(new StubHandler(_ =>
        {
            var response = StubHandler.Json("{}", HttpStatusCode.OK);
            response.Content.Headers.ContentType!.CharSet = "no-such-charset";
            return response;
        }));

        AssertInvalid(await new HttpTicketApi(client).ListAsync(null, 10, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Asset_list_with_a_null_entry() =>
        AssertInvalid(await new HttpAssetRepairApi(Answer("""{"items":[null],"nextCursor":null}""")).ListAssetsAsync(null, 10, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Asset_records_with_a_null_entry() =>
        AssertInvalid(await new HttpAssetRepairApi(Answer("""{"items":[null],"nextCursor":null}""")).GetRecordsAsync(new InternalAssetId(Id), TestContext.Current.CancellationToken));
}
