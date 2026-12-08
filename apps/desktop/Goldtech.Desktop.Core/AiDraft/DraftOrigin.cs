namespace Goldtech.Desktop.Core.AiDraft;

/// <summary>
/// Provenance sent with an accepted AI draft on the ordinary work-log save (<c>draftOrigin</c>). <see cref="SourceText"/> is the
/// server's echo of the original note it drafted from; <see cref="ReviewAccepted"/> is true only because the technician ticked
/// the facts-confirmed box. The server stores it as the caller's assertion, not as proof of model provenance or UI review.
/// A manual save carries no origin at all (the field is omitted from the request body).
/// </summary>
public sealed record DraftOrigin(string SourceText, bool ReviewAccepted);
