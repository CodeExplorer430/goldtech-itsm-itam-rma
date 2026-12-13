using System.Net;
using System.Text.Json;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Assets;

namespace Goldtech.Desktop.Core.Tests;

// HttpAssetRepairApi against stub handlers shaped like the PINNED contract (openapi-b439281.json). ContractStubHandler validates every
// request the adapter sends and every canned response the test replays, so route, query names, headers and body shape drift fails here.
// MOCK: this is not evidence of backend behavior; the Integration tests exercise the composed API.
[Trait("Kind", "Mock")]
public class HttpAssetRepairApiTests
{
    private static readonly Guid Asset = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Tech = new("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Custodian = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Install1 = new("44444444-4444-4444-8444-444444444441");
    private static readonly Guid Install2 = new("44444444-4444-4444-8444-444444444442");
    private static readonly Guid Component1 = new("55555555-5555-4555-8555-555555555551");
    private static readonly string Token = new string('a', 63) + "F";
    private static readonly InternalAssetId Id = new(Asset);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AssetJson(string version = "3", string tag = "GT-AST-000001", string extra = "") =>
        $$"""
        {"id":"{{Asset}}","serviceTag":"{{tag}}","description":"Synthetic laptop","specifications":"RAM 16GB","condition":"Observed functional","location":"Pilot lab",
         "custodianId":"{{Custodian}}","technicianId":"{{Tech}}","version":{{version}},"createdAt":"2026-11-01T10:00:00+00:00"{{extra}}}
        """;

    private static string ComponentJson(Guid installation, string slot = "DIMM1", string? serial = "SYN-1") =>
        $$"""{"installationId":"{{installation}}","componentId":"{{Component1}}","category":"Memory","serialNumber":{{(serial is null ? "null" : $"\"{serial}\"")}},"slot":"{{slot}}","installedBy":"{{Tech}}","installedAt":"2026-11-02T09:00:00+00:00"}""";

    private static string ChangeJson(long id, string notes = "note") =>
        $$"""{"id":{{id}},"assetId":"{{Asset}}","actorId":"{{Tech}}","removedInstallationId":"{{Install1}}","installedInstallationId":null,"notes":"{{notes}}","at":"2026-11-02T09:05:00+00:00"}""";

    private static string HistoryJson(long id) =>
        $$"""{"id":{{id}},"assetId":"{{Asset}}","actorId":"{{Tech}}","action":"custody","previousUserId":null,"newUserId":"{{Custodian}}","note":"n","version":2,"at":"2026-11-02T09:06:00+00:00"}""";

    private static string InspectionJson(long id) =>
        $$"""{"id":{{id}},"assetId":"{{Asset}}","actorId":"{{Tech}}","observation":"Not tested under load","conditionObserved":"Needs further examination","at":"2026-11-02T09:07:00+00:00"}""";

    private static string Page(string items, string? cursor) => $$"""{"items":[{{items}}],"nextCursor":{{(cursor is null ? "null" : $"\"{cursor}\"")}}}""";

    private static string Problem(int status, string code) => $$"""{"title":"{{code}}","status":{{status}},"code":"{{code}}","correlationId":"body-corr"}""";

    private static void AssertClean(ContractStubHandler handler)
    {
        Assert.Empty(handler.Violations);
        Assert.Empty(handler.UndeclaredStatuses);
        Assert.All(handler.Requests, r => Assert.False(r.Headers.ContainsKey("Authorization"), "the adapter must never set credentials"));
    }

    private static (HttpAssetRepairApi Api, ContractStubHandler Handler) Make(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new ContractStubHandler(respond);
        return (new HttpAssetRepairApi(ContractStubHandler.Client(handler)), handler);
    }

    [Fact]
    public async Task List_sends_limit_and_cursor_and_maps_every_asset_field_without_the_qr_token()
    {
        var cursor = Guid.NewGuid();
        var (api, handler) = Make(_ => StubHandler.Json(Page(AssetJson("\"7\"", extra: ",\"qrToken\":\"" + Token + "\""), cursor.ToString())));

        var first = await api.ListAssetsAsync(null, 50, Ct);
        var next = await api.ListAssetsAsync(cursor, 25, Ct);

        Assert.True(first.IsSuccess);
        Assert.Equal(["/api/v1/assets?limit=50", $"/api/v1/assets?limit=25&after={cursor}"], handler.Requests.Select(r => r.PathAndQuery));
        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        var item = Assert.Single(first.Value!.Items);
        Assert.Equal(cursor, first.Value.NextCursor);
        Assert.Equal(new InternalAsset(Id, "GT-AST-000001", "Synthetic laptop", "RAM 16GB", "Observed functional", "Pilot lab", Custodian, Tech, 7,
            DateTimeOffset.Parse("2026-11-01T10:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture), "\"7\""), item);
        Assert.True(next.IsSuccess);
        AssertClean(handler);
    }

    [Fact]
    public async Task List_last_page_has_no_cursor()
    {
        var (api, handler) = Make(_ => StubHandler.Json(Page(AssetJson(), null)));

        var result = await api.ListAssetsAsync(null, 100, Ct);

        Assert.Null(result.Value!.NextCursor);
        AssertClean(handler);
    }

    [Fact]
    public async Task Get_uses_the_response_etag_header_and_falls_back_to_the_quoted_version()
    {
        var withHeader = Make(_ => StubHandler.Json(AssetJson("5"), etag: "\"9\""));
        var withoutHeader = Make(_ => StubHandler.Json(AssetJson("5")));

        var a = await withHeader.Api.GetAssetAsync(Id, Ct);
        var b = await withoutHeader.Api.GetAssetAsync(Id, Ct);

        Assert.Equal($"/api/v1/assets/{Asset}", withHeader.Handler.Requests.Single().PathAndQuery);
        Assert.Equal("\"9\"", a.Value!.ETag);
        Assert.Equal(5, a.Value.Version);
        Assert.Equal("\"5\"", b.Value!.ETag);
        AssertClean(withHeader.Handler);
        AssertClean(withoutHeader.Handler);
    }

    [Fact]
    public async Task Version_may_arrive_as_a_string_and_null_custodian_and_technician_map_to_null()
    {
        var json = AssetJson("\"12\"").Replace($"\"custodianId\":\"{Custodian}\"", "\"custodianId\":null", StringComparison.Ordinal)
            .Replace($"\"technicianId\":\"{Tech}\"", "\"technicianId\":null", StringComparison.Ordinal);
        var (api, handler) = Make(_ => StubHandler.Json(json));

        var result = await api.GetAssetAsync(Id, Ct);

        Assert.Equal(12, result.Value!.Version);
        Assert.Null(result.Value.CustodianId);
        Assert.Null(result.Value.TechnicianId);
        Assert.Equal("none", result.Value.Custodian);
        AssertClean(handler);
    }

    [Fact]
    public async Task Qr_lookup_uses_the_qr_route_and_a_malformed_token_never_reaches_the_network()
    {
        var (api, handler) = Make(_ => StubHandler.Json(AssetJson(), etag: "\"3\""));

        var ok = await api.FindByQrTokenAsync(Token, Ct);
        var tooShort = await api.FindByQrTokenAsync("abc", Ct);
        var notHex = await api.FindByQrTokenAsync(new string('z', 64), Ct);

        Assert.Equal($"/api/v1/assets/qr/{Token}", handler.Requests.Single().PathAndQuery);
        Assert.Equal(Asset, ok.Value!.Id.Value);
        Assert.Equal(ApiErrorKind.NotFound, tooShort.Error!.Kind);
        Assert.Equal(ApiErrorKind.NotFound, notHex.Error!.Kind);
        AssertClean(handler);
        Assert.True(HttpAssetRepairApi.IsQrToken(Token));
        Assert.False(HttpAssetRepairApi.IsQrToken(Token + "0"));
        Assert.False(HttpAssetRepairApi.IsQrToken(null));
    }

    [Fact]
    public async Task Records_read_the_four_lists_with_their_cursors_and_map_every_field()
    {
        var uuidCursor = Install1.ToString();
        var (api, handler) = Make(r =>
        {
            var path = r.RequestUri!.AbsolutePath;
            var query = r.RequestUri.Query;
            return path switch
            {
                var p when p.EndsWith("/components") && query.Contains("after=") => StubHandler.Json(Page(ComponentJson(Install2, "DIMM2", null), null)),
                var p when p.EndsWith("/components") => StubHandler.Json(Page(ComponentJson(Install1), uuidCursor)),
                var p when p.EndsWith("/component-changes") && query.Contains("after=5") => StubHandler.Json(Page(ChangeJson(6), null)),
                var p when p.EndsWith("/component-changes") => StubHandler.Json(Page(ChangeJson(5), "5")),
                var p when p.EndsWith("/history") => StubHandler.Json(Page(HistoryJson(8), null)),
                var p when p.EndsWith("/inspections") => StubHandler.Json(Page(InspectionJson(9), null)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        });

        var result = await api.GetRecordsAsync(Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(
            [
                $"/api/v1/assets/{Asset}/components?limit=100",
                $"/api/v1/assets/{Asset}/components?limit=100&after={uuidCursor}",
                $"/api/v1/assets/{Asset}/component-changes?limit=100",
                $"/api/v1/assets/{Asset}/component-changes?limit=100&after=5",
                $"/api/v1/assets/{Asset}/history?limit=100",
                $"/api/v1/assets/{Asset}/inspections?limit=100",
            ],
            handler.Requests.Select(r => r.PathAndQuery));
        var records = result.Value!;
        Assert.False(records.Truncated);
        Assert.Equal(2, records.Components.Count);
        Assert.Equal(new InstalledComponent(Install1, Component1, "Memory", "SYN-1", "DIMM1", Tech, DateTimeOffset.Parse("2026-11-02T09:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture)), records.Components[0]);
        Assert.Null(records.Components[1].SerialNumber);
        Assert.Equal([5L, 6L], records.Changes.Select(c => c.Id));
        var change = records.Changes[0];
        Assert.Equal(new ComponentChangeRecord(5, DateTimeOffset.Parse("2026-11-02T09:05:00+00:00", System.Globalization.CultureInfo.InvariantCulture), Tech, Install1, null, "note"), change);
        Assert.Equal(ComponentChangeKind.Removal, change.Kind);
        var history = Assert.Single(records.History);
        Assert.Equal(new AssetHistoryEntry(8, DateTimeOffset.Parse("2026-11-02T09:06:00+00:00", System.Globalization.CultureInfo.InvariantCulture), Tech, "custody", null, Custodian, "n", 2), history);
        var inspection = Assert.Single(records.Inspections);
        Assert.Equal(new InspectionEntry(9, DateTimeOffset.Parse("2026-11-02T09:07:00+00:00", System.Globalization.CultureInfo.InvariantCulture), Tech, "Not tested under load", "Needs further examination"), inspection);
        AssertClean(handler);
    }

    [Fact]
    public async Task Records_stop_at_the_page_bound_and_say_the_list_is_truncated()
    {
        var (api, handler) = Make(r => r.RequestUri!.AbsolutePath.EndsWith("/components", StringComparison.Ordinal)
            ? StubHandler.Json(Page(ComponentJson(Install1), Guid.NewGuid().ToString())) // advancing cursors beyond page bound
            : StubHandler.Json(Page(string.Empty, null)));

        var result = await api.GetRecordsAsync(Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.Truncated);
        Assert.Equal(HttpAssetRepairApi.MaxRecordPages, handler.Requests.Count(r => r.PathAndQuery.Contains("/components?", StringComparison.Ordinal)));
        Assert.Equal(HttpAssetRepairApi.MaxRecordPages, result.Value.Components.Count);
        AssertClean(handler);
    }

    [Fact]
    public async Task Records_fail_as_a_whole_when_any_list_fails()
    {
        var (api, handler) = Make(r => r.RequestUri!.AbsolutePath.EndsWith("/history", StringComparison.Ordinal)
            ? StubHandler.Json(Problem(403, "forbidden"), HttpStatusCode.Forbidden)
            : StubHandler.Json(Page(string.Empty, null)));

        var result = await api.GetRecordsAsync(Id, Ct);

        Assert.Equal(ApiErrorKind.Forbidden, result.Error!.Kind);
        Assert.Null(result.Value);
        AssertClean(handler);
    }

    [Fact]
    public async Task Replacement_posts_the_exact_body_with_if_match_and_idempotency_key_and_maps_the_new_etag()
    {
        var (api, handler) = Make(_ => StubHandler.Json(AssetJson("4"), etag: "\"4\""));
        var change = new ComponentChange(Install1, new NewComponentPart("Memory", "SYN-2"), "DIMM1", "Replaced module");

        var result = await api.RecordComponentChangeAsync(Id, change, "\"3\"", "key-1", Ct);

        var seen = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal($"/api/v1/assets/{Asset}/component-changes", seen.PathAndQuery);
        Assert.Equal("\"3\"", seen.Headers["If-Match"]);
        Assert.Equal("key-1", seen.Headers["Idempotency-Key"]);
        AssertBody(seen.Body, ("notes", "Replaced module"), ("removedInstallationId", Install1.ToString()), ("slot", "DIMM1"));
        using var body = JsonDocument.Parse(seen.Body);
        var part = body.RootElement.GetProperty("newComponent");
        Assert.Equal(["category", "serialNumber"], part.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("Memory", part.GetProperty("category").GetString());
        Assert.Equal("SYN-2", part.GetProperty("serialNumber").GetString());
        Assert.Equal("\"4\"", result.Value!.ETag);
        Assert.Equal(4, result.Value.Version);
        AssertClean(handler);
    }

    [Fact]
    public async Task Install_only_omits_the_removal_and_a_missing_serial()
    {
        var (api, handler) = Make(_ => StubHandler.Json(AssetJson("4")));

        var result = await api.RecordComponentChangeAsync(Id, new ComponentChange(null, new NewComponentPart("Memory", null), "DIMM2", "Installed"), "\"3\"", "key-2", Ct);

        var seen = handler.Requests.Single();
        AssertBody(seen.Body, ("notes", "Installed"), ("slot", "DIMM2"));
        using var body = JsonDocument.Parse(seen.Body);
        Assert.Equal(["category"], body.RootElement.GetProperty("newComponent").EnumerateObject().Select(p => p.Name));
        Assert.Equal("\"4\"", result.Value!.ETag); // no header: quoted version
        AssertClean(handler);
    }

    [Fact]
    public async Task Removal_only_sends_only_the_installation_and_the_note()
    {
        var (api, handler) = Make(_ => StubHandler.Json(AssetJson("4"), etag: "\"4\""));

        await api.RecordComponentChangeAsync(Id, new ComponentChange(Install1, null, null, "Removed"), "\"3\"", "key-3", Ct);

        AssertBody(handler.Requests.Single().Body, ("notes", "Removed"), ("removedInstallationId", Install1.ToString()));
        AssertClean(handler);
    }

    [Theory]
    [InlineData(400, ApiErrorKind.Validation, "invalid_component_change")]
    [InlineData(401, ApiErrorKind.Unauthorized, "unauthorized")]
    [InlineData(403, ApiErrorKind.Forbidden, "technician_required")]
    [InlineData(404, ApiErrorKind.NotFound, "installation_not_found")]
    [InlineData(409, ApiErrorKind.Rejected, "occupied_slot")]
    [InlineData(409, ApiErrorKind.Rejected, "component_already_installed")]
    [InlineData(409, ApiErrorKind.Rejected, "unique_conflict")]
    [InlineData(409, ApiErrorKind.Rejected, "idempotency_mismatch")]
    [InlineData(412, ApiErrorKind.StaleVersion, "stale_version")]
    [InlineData(428, ApiErrorKind.Server, "precondition_required")]
    public async Task Every_documented_write_error_maps_to_a_kind_and_the_stable_problem_code(int status, ApiErrorKind kind, string code)
    {
        var (api, handler) = Make(_ => StubHandler.Json(Problem(status, code), (HttpStatusCode)status));

        var result = await api.RecordComponentChangeAsync(Id, new ComponentChange(Install1, null, null, "n"), "\"3\"", "key", Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(kind, result.Error!.Kind);
        Assert.Equal(code, result.Error.Code);
        AssertClean(handler);
    }

    [Theory]
    [InlineData(400, ApiErrorKind.Validation)]
    [InlineData(401, ApiErrorKind.Unauthorized)]
    [InlineData(403, ApiErrorKind.Forbidden)]
    [InlineData(404, ApiErrorKind.NotFound)]
    public async Task Every_documented_read_error_maps_for_each_read_route(int status, ApiErrorKind kind)
    {
        var (api, handler) = Make(_ => StubHandler.Json(Problem(status, "problem"), (HttpStatusCode)status));

        var results = new List<ApiError?>
        {
            (await api.GetAssetAsync(Id, Ct)).Error,
            (await api.FindByQrTokenAsync(Token, Ct)).Error,
            (await api.GetRecordsAsync(Id, Ct)).Error,
        };
        if (status != 404)
        {
            results.Add((await api.ListAssetsAsync(null, 10, Ct)).Error); // the list route declares no 404: it is scoped, never "not found"
        }

        Assert.All(results, e => Assert.Equal(kind, e!.Kind));
        Assert.All(results, e => Assert.Equal("problem", e!.Code));
        AssertClean(handler);
    }

    [Fact]
    public async Task Correlation_id_header_is_carried_without_any_body_content()
    {
        var (api, _) = Make(_ =>
        {
            var response = StubHandler.Json(Problem(409, "occupied_slot"), HttpStatusCode.Conflict);
            response.Headers.TryAddWithoutValidation("X-Correlation-ID", "corr-42");
            return response;
        });

        var result = await api.RecordComponentChangeAsync(Id, new ComponentChange(null, new NewComponentPart("Memory", "SECRET-SERIAL"), "S", "SECRET-NOTE"), "\"3\"", "k", Ct);

        Assert.Equal("corr-42", result.Error!.CorrelationId);
        var text = AssetRepairMessages.For(result.Error, write: true);
        Assert.DoesNotContain("SECRET", text);
        Assert.Contains("(ref corr-42)", text);
    }

    [Theory]
    [InlineData("""{"items":"nope","nextCursor":null}""")]
    [InlineData("""{"nextCursor":null}""")]
    [InlineData("""{"items":[{"id":"not-a-guid"}],"nextCursor":null}""")]
    [InlineData("""{"items":[],"nextCursor":"not-a-guid"}""")]
    [InlineData("""{"items":[""")]
    [InlineData("")]
    [InlineData("null")]
    public async Task Malformed_list_body_becomes_invalid_response(string body)
    {
        var api = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(_ => StubHandler.Json(body))));

        var result = await api.ListAssetsAsync(null, 10, Ct);

        Assert.Equal(ApiErrorKind.Server, result.Error!.Kind);
        Assert.Equal("invalid_response", result.Error.Code);
    }

    [Fact]
    public async Task Asset_missing_a_required_member_or_with_an_empty_id_becomes_invalid_response()
    {
        var missingTag = AssetJson().Replace("\"serviceTag\":\"GT-AST-000001\",", string.Empty, StringComparison.Ordinal);
        var emptyId = AssetJson().Replace(Asset.ToString(), Guid.Empty.ToString(), StringComparison.Ordinal);
        var nullDescription = AssetJson().Replace("\"Synthetic laptop\"", "null", StringComparison.Ordinal);

        foreach (var body in new[] { missingTag, emptyId, nullDescription, "[]", "{}" })
        {
            var api = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(_ => StubHandler.Json(body))));
            var get = await api.GetAssetAsync(Id, Ct);
            var write = await api.RecordComponentChangeAsync(Id, new ComponentChange(Install1, null, null, "n"), "\"1\"", "k", Ct);

            Assert.Equal("invalid_response", get.Error!.Code);
            Assert.Equal("invalid_response", write.Error!.Code);
        }
    }

    [Fact]
    public async Task Malformed_record_page_becomes_invalid_response()
    {
        var api = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(_ => StubHandler.Json("""{"items":[{"id":"x"}],"nextCursor":null}"""))));

        var result = await api.GetRecordsAsync(Id, Ct);

        Assert.Equal("invalid_response", result.Error!.Code);
    }

    [Fact]
    public async Task Transport_faults_and_server_errors_are_reported_without_content()
    {
        var down = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(_ => throw new HttpRequestException("connection refused"))));
        var (broken, handler) = Make(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));

        var network = await down.GetAssetAsync(Id, Ct);
        var server = await broken.GetAssetAsync(Id, Ct);

        Assert.Equal(ApiErrorKind.Network, network.Error!.Kind);
        Assert.Equal(ApiErrorKind.Server, server.Error!.Kind);
        Assert.Equal("http_500", server.Error.Code);
        Assert.Empty(handler.Violations);
        Assert.Contains("GET /api/v1/assets/" + Asset + " -> 500", handler.UndeclaredStatuses);
    }

    [Fact]
    public async Task Cancellation_by_the_caller_is_not_reported_as_a_timeout()
    {
        using var cts = new CancellationTokenSource();
        var api = new HttpAssetRepairApi(StubHandler.Client(new StubHandler(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        })));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => api.GetAssetAsync(Id, cts.Token));
    }

    private static void AssertBody(string json, params (string Name, string Value)[] expected)
    {
        using var doc = JsonDocument.Parse(json);
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).Where(n => n != "newComponent").Order().ToArray();
        Assert.Equal(expected.Select(e => e.Name).Order().ToArray(), names);
        foreach (var (name, value) in expected)
        {
            Assert.Equal(value, doc.RootElement.GetProperty(name).GetString());
        }
    }
}
