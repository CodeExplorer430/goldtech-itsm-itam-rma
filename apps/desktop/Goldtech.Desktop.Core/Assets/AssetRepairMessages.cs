using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Safe user text for asset/repair errors. Reuses <see cref="ApiError.UserMessage"/> and only rewords the codes whose shared
/// text is ticket-specific. Never includes record content; only the correlation id.
/// The rejection codes are PROPOSED (issue #8), not published.
/// </summary>
public static class AssetRepairMessages
{
    public static string For(ApiError error)
    {
        var text = (error.Kind, error.Code) switch
        {
            (ApiErrorKind.StaleVersion, _) => "The repair record was changed by someone else. Reload the latest version; your input is kept.",
            (ApiErrorKind.Rejected, "part_already_installed") => "The server rejected the change: the installed part is already recorded in another asset. Nothing was recorded.",
            (ApiErrorKind.Rejected, "removed_part_not_installed") => "The server rejected the change: the removed part is not recorded in that slot of this asset. Nothing was recorded.",
            (ApiErrorKind.Rejected, "not_internal_asset") => "That identifier is not a Goldtech internal asset. Customer products are handled as RMA, not here.",
            (ApiErrorKind.Rejected, "asset_not_linked_to_ticket") => "The server reports that this asset is not linked to the ticket.",
            (ApiErrorKind.Rejected, "invalid_transition") => "The repair record no longer accepts component changes in its current state.",
            (ApiErrorKind.Rejected, "idempotency_conflict") => "The server saw a repeated request with different content. Review the input and submit again.",
            (ApiErrorKind.Rejected, _) => "The server rejected this action. Nothing was recorded.",
            _ => null,
        };

        if (text is null)
        {
            return error.UserMessage;
        }

        return error.CorrelationId is null ? text : $"{text} (ref {error.CorrelationId})";
    }
}
