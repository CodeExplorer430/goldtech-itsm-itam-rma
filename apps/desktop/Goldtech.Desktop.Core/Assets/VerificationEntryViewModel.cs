using CommunityToolkit.Mvvm.ComponentModel;

namespace Goldtech.Desktop.Core.Assets;

/// <summary>
/// One post-installation check typed by the technician. It starts as <see cref="VerificationResult.NotRecorded"/> and is
/// never ticked by the client; the result and evidence are the technician's own facts.
/// </summary>
public sealed partial class VerificationEntryViewModel : ObservableObject
{
    public static IReadOnlyList<VerificationResult> ResultOptions { get; } =
        [VerificationResult.NotRecorded, VerificationResult.Passed, VerificationResult.Failed];

    /// <summary>
    /// 1-based position in the form, kept current by the form. It makes each row's accessible names unique ("Verification check 2")
    /// so a screen reader user can tell the rows apart; it is never part of the recorded note.
    /// </summary>
    [ObservableProperty]
    private int number = 1;

    [ObservableProperty]
    private string check = string.Empty;

    [ObservableProperty]
    private VerificationResult result = VerificationResult.NotRecorded;

    [ObservableProperty]
    private string evidence = string.Empty;

    public bool IsBlank => string.IsNullOrWhiteSpace(Check) && Result == VerificationResult.NotRecorded && string.IsNullOrWhiteSpace(Evidence);

    public bool IsComplete => !string.IsNullOrWhiteSpace(Check) && Result != VerificationResult.NotRecorded && !string.IsNullOrWhiteSpace(Evidence);

    public VerificationFact ToFact() => new(Check.Trim(), Result, Evidence.Trim());
}
