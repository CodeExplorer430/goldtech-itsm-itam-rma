using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.Models;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

[Trait("Kind", "Mock")]
public class ApiBasicsTests
{
    [Fact]
    public void Error_message_includes_correlation_id_and_never_content()
    {
        var message = new ApiError(ApiErrorKind.Server, "abc-123", "http_500").UserMessage;

        Assert.Contains("abc-123", message);
        Assert.DoesNotContain("http_500", message);
    }

    [Fact]
    public void Every_kind_has_a_distinct_user_message()
    {
        var messages = Enum.GetValues<ApiErrorKind>().Select(k => new ApiError(k).UserMessage).ToList();

        Assert.Equal(messages.Count, messages.Distinct().Count());
    }

    [Fact]
    public void Diagnosis_required_has_specific_message()
    {
        Assert.Contains("verified diagnosis", new ApiError(ApiErrorKind.Rejected, Code: "diagnosis_required").UserMessage);
    }

    [Fact]
    public void Verification_status_required_has_specific_validation_message()
    {
        var specific = new ApiError(ApiErrorKind.Validation, Code: "verification_status_required").UserMessage;
        var generic = new ApiError(ApiErrorKind.Validation, Code: "invalid_diagnosis").UserMessage;

        Assert.Equal("Select a cause status and verification outcome, then submit again.", specific);
        Assert.Equal("The server rejected the input. Check the fields and try again.", generic);
    }

    [Theory]
    [InlineData("https://localhost:7443", true)]
    [InlineData("https://api.example.test/base", false)]
    [InlineData("https://api.example.test/#top", false)]
    [InlineData("http://localhost:5000/", true)]
    [InlineData("http://127.0.0.1:5000/", true)]
    [InlineData("http://api.example.test/", false)]
    [InlineData("ftp://api.example.test/", false)]
    [InlineData("https://user:pw@api.example.test/", false)]
    [InlineData("https://api.example.test/?token=x", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Api_address_requires_https_except_loopback(string? value, bool valid)
    {
        var options = ApiOptions.TryCreate(value, out var problem);

        Assert.Equal(valid, options is not null);
        Assert.Equal(valid, problem is null);
        if (options is not null)
        {
            Assert.EndsWith("/", options.BaseAddress.AbsoluteUri);
        }
    }

    [Theory]
    [InlineData("Open", TicketStatus.Open)]
    [InlineData("InProgress", TicketStatus.InProgress)]
    [InlineData("Closed", TicketStatus.Closed)]
    [InlineData("New", TicketStatus.Unknown)]
    [InlineData("Submitted", TicketStatus.Unknown)]
    [InlineData("42", TicketStatus.Unknown)]
    [InlineData(null, TicketStatus.Unknown)]
    public void Status_parsing_accepts_only_frozen_vocabulary(string? value, TicketStatus expected) =>
        Assert.Equal(expected, TicketPresentation.ParseStatus(value));

    [Fact]
    public void History_summary_never_exposes_raw_json_for_non_text_actions()
    {
        var entry = new HistoryEntry(1, Guid.NewGuid(), "diagnosis", "{\"secret\":1}", DateTimeOffset.UtcNow);

        Assert.DoesNotContain("secret", entry.Summary);
    }

    [Fact]
    public void Session_sign_out_discards_token_and_user()
    {
        var session = TestSupport.SignedInTechnician();
        Assert.Equal("test-token", session.AccessToken);

        session.SignOut();

        Assert.Null(session.AccessToken);
        Assert.False(session.IsSignedIn);
    }

    [Fact]
    public void Idempotency_key_is_reused_only_for_identical_submission()
    {
        var keys = new IdempotencyKeys();
        var first = keys.KeyFor("worklogs", "\"3\"", "a");

        Assert.Equal(first, keys.KeyFor("worklogs", "\"3\"", "a"));
        Assert.NotEqual(first, keys.KeyFor("worklogs", "\"4\"", "a")); // new version
        var second = keys.KeyFor("worklogs", "\"4\"", "a");
        Assert.NotEqual(second, keys.KeyFor("worklogs", "\"4\"", "b")); // changed payload
        keys.Reset();
        Assert.NotEqual(second, keys.KeyFor("worklogs", "\"4\"", "a"));
    }
}
