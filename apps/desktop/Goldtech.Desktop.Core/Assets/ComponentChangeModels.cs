using System.Globalization;
using System.Text;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>A brand-new component to install. The server allocates its identity; the serial is descriptive only.</summary>
public sealed record NewComponentPart(string Category, string? SerialNumber);

/// <summary>
/// Body of <c>POST /assets/{id}/component-changes</c>: remove an active installation, install a new component or reinstall
/// a previously removed component by <paramref name="InstalledComponentId"/> into a slot, or combine remove + install atomically.
/// </summary>
public sealed record ComponentChange(
    Guid? RemovedInstallationId,
    NewComponentPart? NewComponent,
    string? Slot,
    string Notes,
    Guid? InstalledComponentId = null)
{
    /// <summary>Stable text that decides whether a retry is the same logical submission (idempotency key reuse).</summary>
    public string Signature => string.Join(
        "\n",
        RemovedInstallationId?.ToString("N") ?? "-",
        InstalledComponentId?.ToString("N") ?? "-",
        NewComponent?.Category ?? "-",
        NewComponent?.SerialNumber ?? "-",
        Slot ?? "-",
        Notes);
}

public enum VerificationResult { NotRecorded, Passed, Failed }

/// <summary>A post-installation check the technician performed: a fact they entered, never inferred by the client.</summary>
public sealed record VerificationFact(string Check, VerificationResult Result, string Evidence);

/// <summary>
/// Builds the plain-text note recorded with a component change. The contract has one free-text field (<c>notes</c>, 1..2000
/// characters), so the removed part, its condition and the technician's verification facts travel inside it as a fixed, labelled
/// block. The user sees this exact text as a preview before committing. Output is deterministic for the same inputs.
/// </summary>
public static class ComponentChangeNotes
{
    public const int MaxLength = 2000;

    public static string Compose(
        InstalledComponent? removed,
        string removedCondition,
        string installedCategory,
        string installedSerial,
        string slot,
        IReadOnlyList<VerificationFact> verification,
        string technicianNotes)
    {
        var text = new StringBuilder("Component change - technician record");
        if (removed is not null)
        {
            text.Append("\nRemoved part: ").Append(Line(removed.Category)).Append("; serial ").Append(Serial(removed.SerialNumber)).Append("; slot ").Append(Line(removed.Slot));
            text.Append("\nRemoved part condition or reason: ").Append(Line(removedCondition));
        }

        if (!string.IsNullOrWhiteSpace(installedCategory))
        {
            text.Append("\nInstalled part: ").Append(Line(installedCategory)).Append("; serial ").Append(Serial(installedSerial)).Append("; slot ").Append(Line(slot));
        }

        if (verification.Count > 0)
        {
            text.Append("\nVerification checks entered by the technician:");
            foreach (var fact in verification)
            {
                text.Append("\n- ").Append(Line(fact.Check)).Append(": ").Append(fact.Result.ToString()).Append("; evidence: ").Append(Line(fact.Evidence));
            }
        }

        var extra = technicianNotes.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        if (extra.Length > 0)
        {
            text.Append("\nTechnician notes:\n").Append(extra);
        }

        return text.ToString();
    }

    public static string Counter(int length) =>
        string.Create(CultureInfo.InvariantCulture, $"{length} / {MaxLength} characters");

    private static string Serial(string? serial) => string.IsNullOrWhiteSpace(serial) ? "not recorded" : Line(serial);

    /// <summary>Single-line fields cannot break the labelled structure: line breaks become spaces.</summary>
    private static string Line(string value) =>
        value.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ').Trim();
}
