using CommunityToolkit.Mvvm.ComponentModel;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>A labelled choice for a combo box; equality is by value so selection survives reloads.</summary>
public sealed record ChoiceOption<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>One editable bench inspection row (area, observation, result). Measurements are typed by the technician.</summary>
public sealed partial class FindingRowViewModel : ObservableObject
{
    public static IReadOnlyList<ChoiceOption<FindingResult>> ResultOptions { get; } =
        [.. Enum.GetValues<FindingResult>().Select(r => new ChoiceOption<FindingResult>(r, r.Label()))];

    [ObservableProperty]
    private string area = string.Empty;

    [ObservableProperty]
    private string observation = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResultOption))]
    private FindingResult result = FindingResult.NotTested;

    public ChoiceOption<FindingResult> ResultOption
    {
        get => ResultOptions.First(o => o.Value == Result);
        set => Result = value?.Value ?? FindingResult.NotTested;
    }

    /// <summary>1-based position among the rows, kept current by the owning view model; makes each row's accessible names unique.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AreaName), nameof(ResultName), nameof(ObservationName), nameof(RemoveName))]
    private int number;

    public string AreaName => $"Inspected area, row {Number}";

    public string ResultName => $"Inspection result, row {Number}";

    public string ObservationName => $"Observation, row {Number}";

    public string RemoveName => $"Remove finding row {Number}";

    public bool IsComplete => !string.IsNullOrWhiteSpace(Area) && !string.IsNullOrWhiteSpace(Observation);

    public static FindingRowViewModel From(InspectionFinding finding) =>
        new() { Area = finding.Area, Observation = finding.Observation, Result = finding.Result };

    /// <summary>Single-line, trimmed values: the findings text stores one line per row.</summary>
    public InspectionFinding ToFinding() => new(AssessmentTextCodec.Flatten(Area), AssessmentTextCodec.Flatten(Observation), Result);
}
