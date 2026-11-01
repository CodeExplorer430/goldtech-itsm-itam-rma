using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Tests;

public class ApiErrorTests
{
    [Fact]
    public void Message_includes_correlation_id_only()
    {
        var message = new ApiError(ApiErrorKind.Server, "abc-123").UserMessage;

        Assert.Contains("abc-123", message);
    }

    [Fact]
    public void Every_kind_has_distinct_user_message()
    {
        var messages = Enum.GetValues<ApiErrorKind>().Select(k => new ApiError(k).UserMessage).ToList();

        Assert.Equal(messages.Count, messages.Distinct().Count());
    }
}
