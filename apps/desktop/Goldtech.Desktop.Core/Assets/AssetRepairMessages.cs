using Goldtech.Desktop.Core.Api;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// Safe user text for asset errors, chosen by status kind and the server's stable problem code only. It reuses
/// <see cref="ApiError.UserMessage"/> where the shared wording already fits and never includes record content, a tag, a QR token
/// or user input; only the correlation id.
/// </summary>
public static class AssetRepairMessages
{
    /// <summary>Why another asset was not opened while the component-change form holds input.</summary>
    public const string SaveOrDiscardFirst = "Save or discard the open component change first. Your input is kept until you commit it or choose Discard change.";

    public static string For(ApiError error, bool write = false)
    {
        var text = (error.Kind, error.Code) switch
        {
            (ApiErrorKind.StaleVersion, _) => "The asset was changed by someone else. Reload the latest version; your input is kept.",
            (ApiErrorKind.Forbidden, "technician_required") => "Only the technician assigned to this asset can record component changes. Nothing was recorded.",
            (ApiErrorKind.Forbidden, _) => "The server refused this action for your account.",
            (ApiErrorKind.NotFound, "installation_not_found") => "The part you chose to remove is no longer installed on this asset. Reload the latest version and choose again. Nothing was recorded.",
            (ApiErrorKind.NotFound, AssetLookup.NotFoundCode) => "No asset with that service tag is available to you. Assets outside your access are not listed.",
            (ApiErrorKind.NotFound, AssetLookup.IncompleteCode) => $"That tag was not found in the first {AssetLookup.MaxPages * AssetLookup.PageSize} assets you can access. Open it from the list or scan its QR code.",
            (ApiErrorKind.NotFound, _) => "The asset was not found, or you do not have access to it.",
            (ApiErrorKind.Rejected, "occupied_slot") => "That slot already holds an installed part. Remove it in the same change or choose another slot. Nothing was recorded.",
            (ApiErrorKind.Rejected, "component_already_installed") => "That component is already installed. Nothing was recorded.",
            (ApiErrorKind.Rejected, "unique_conflict") => "A concurrent change took the same slot or component. Reload the latest version and review. Nothing was recorded.",
            (ApiErrorKind.Rejected, "idempotency_mismatch") => "The server saw a repeated request with different content. Review the input and submit again.",
            (ApiErrorKind.Rejected, _) => "The server rejected this action. Nothing was recorded.",
            (ApiErrorKind.Validation, "invalid_component_change") => "The server rejected the change input. Check the part, slot and note lengths (category and slot up to 100, serial up to 200, note up to 2000).",
            (ApiErrorKind.Server, "precondition_required") => "The client sent no version precondition. This is a defect; nothing was recorded.",
            _ when write && error.ForWrite().Code == ApiError.OutcomeUnknownCode =>
                "No usable answer came from the server, so the change may or may not be recorded. Submitting the same content again repeats the "
                + "first request, so it is not recorded twice, even after a reload. Check the change history before you change or discard it.",
            _ => null,
        };

        if (text is null)
        {
            return error.UserMessage;
        }

        return error.CorrelationId is null ? text : $"{text} (ref {error.CorrelationId})";
    }
}
