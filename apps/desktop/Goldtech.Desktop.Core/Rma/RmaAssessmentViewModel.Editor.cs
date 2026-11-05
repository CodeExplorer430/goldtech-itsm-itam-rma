using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Goldtech.Desktop.Core.Rma;

// Editing surface of the assessment: bench rows, diagnosis, recommendation and repair actions are presentation of the three
// server text fields (see AssessmentTextCodec). Text the codec does not recognise stays in a "raw" box and is saved as typed.
public sealed partial class RmaAssessmentViewModel
{
    [ObservableProperty]
    private string diagnosisText = string.Empty;

    [ObservableProperty]
    private RecommendedDisposition? selectedDisposition;

    [ObservableProperty]
    private string recommendationNotes = string.Empty;

    [ObservableProperty]
    private bool findingsIsRaw;

    [ObservableProperty]
    private string rawFindings = string.Empty;

    [ObservableProperty]
    private bool dispositionIsRaw;

    [ObservableProperty]
    private string rawDisposition = string.Empty;

    [ObservableProperty]
    private bool evidenceIsRaw;

    [ObservableProperty]
    private IReadOnlyList<string> savedActions = [];

    [ObservableProperty]
    private string repairDescription = string.Empty;

    [ObservableProperty]
    private string repairParts = string.Empty;

    [ObservableProperty]
    private string repairMinutesText = string.Empty;

    public bool ShowStructuredFindings => !FindingsIsRaw;

    public bool ShowStructuredDisposition => !DispositionIsRaw;

    public bool HasPendingActions => PendingActions.Count > 0;

    public string? RawNotice => FindingsIsRaw || DispositionIsRaw || EvidenceIsRaw
        ? "Some saved text is not in this app's structured format (for example it was written in Web). It is shown exactly as saved and is never rewritten unless you edit it."
        : null;

    public string NotesCounter => $"{RecommendationNotes.Length} / {AssessmentTextCodec.MaxNotesLength}";

    public string FindingsCounter => $"{BuildDraft().Findings.Length} / {AssessmentTextCodec.MaxLongText}";

    public string EvidenceCounter => $"{BuildDraft().Evidence.Length} / {AssessmentTextCodec.MaxLongText}";

    public ChoiceOption<RecommendedDisposition>? SelectedDispositionOption
    {
        get => DispositionOptions.FirstOrDefault(o => o.Value == SelectedDisposition);
        set => SelectedDisposition = value?.Value;
    }

    /// <summary>The three texts exactly as they would be sent by "Save".</summary>
    public AssessmentText BuildDraft() => new(BuildFindings(), BuildDisposition(), BuildEvidence());

    public bool IsDraftDirty => Current is not null && BuildDraft() != Current.SavedText;

    /// <summary>Why the draft cannot be saved as typed, or null. Checked before any request is sent.</summary>
    public string? DraftProblem
    {
        get
        {
            if (!IsAssessing)
            {
                return null;
            }

            if (!FindingsIsRaw && FindingRows.Any(r => !r.IsComplete))
            {
                return "Each finding row needs an area and an observation (or remove the row).";
            }

            var draft = BuildDraft();
            if (string.IsNullOrWhiteSpace(draft.Findings))
            {
                return "Add at least one finding row or a diagnosis: the server requires findings.";
            }

            if (!DispositionIsRaw && SelectedDisposition is null)
            {
                return "Choose a recommended disposition: the server requires one.";
            }

            if (!DispositionIsRaw && AssessmentTextCodec.NormalizeNewlines(RecommendationNotes).Trim().Length > AssessmentTextCodec.MaxNotesLength)
            {
                return $"Recommendation notes are limited to {AssessmentTextCodec.MaxNotesLength} characters so the disposition fits the server limit of {AssessmentTextCodec.MaxDisposition}.";
            }

            if (string.IsNullOrWhiteSpace(draft.Disposition) || draft.Disposition.Length > AssessmentTextCodec.MaxDisposition)
            {
                return $"The disposition must not be blank and is limited to {AssessmentTextCodec.MaxDisposition} characters.";
            }

            if (string.IsNullOrWhiteSpace(draft.Evidence))
            {
                return "Add at least one repair or diagnostic action: the server requires evidence.";
            }

            return draft.Findings.Length > AssessmentTextCodec.MaxLongText || draft.Evidence.Length > AssessmentTextCodec.MaxLongText
                ? $"Findings and evidence are each limited to {AssessmentTextCodec.MaxLongText} characters."
                : null;
        }
    }

    /// <summary>Why "Complete technical evaluation" is unavailable, or null. Completion uses the SAVED record only.</summary>
    public string? CompleteBlockedReason
    {
        get
        {
            if (Current is null)
            {
                return null;
            }

            if (!IsAssessing)
            {
                return ReadOnlyReason;
            }

            if (IsReadOnly)
            {
                return "The server refused changes for your account on this case.";
            }

            if (IsDraftDirty)
            {
                return "Save the assessment first; completion uses the saved record.";
            }

            return Current.HasSavedAssessment ? null : "Save findings, a recommended disposition and repair or diagnostic evidence before completing.";
        }
    }

    public string? RepairProblem
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RepairDescription))
            {
                return "Describe the action performed.";
            }

            return RepairMinutesText.Length > 0 && ParseMinutes() is null ? "Minutes spent must be a whole number from 0 to 1440, or empty." : null;
        }
    }

    private bool CanAddFindingRow() => CanEdit && !FindingsIsRaw;

    [RelayCommand(CanExecute = nameof(CanAddFindingRow))]
    private void AddFindingRow() => FindingRows.Add(new FindingRowViewModel());

    private bool CanEditRow(FindingRowViewModel? row) => CanEdit && !FindingsIsRaw;

    [RelayCommand(CanExecute = nameof(CanEditRow))]
    private void RemoveFindingRow(FindingRowViewModel? row)
    {
        if (row is not null)
        {
            FindingRows.Remove(row);
        }
    }

    private bool CanAddRepairAction() => CanEdit && RepairProblem is null;

    /// <summary>Queues a new action line. It is persisted together with the rest of the assessment by "Save".</summary>
    [RelayCommand(CanExecute = nameof(CanAddRepairAction))]
    private void AddRepairAction()
    {
        PendingActions.Add(AssessmentTextCodec.FormatRepairAction(RepairDescription, RepairParts, ParseMinutes()));
        RepairDescription = RepairParts = RepairMinutesText = string.Empty;
    }

    private bool CanRemovePending(string? line) => CanEdit;

    /// <summary>Only a line that is not saved yet can be taken back; saved lines are append-only.</summary>
    [RelayCommand(CanExecute = nameof(CanRemovePending))]
    private void RemovePendingAction(string? line)
    {
        if (line is not null)
        {
            PendingActions.Remove(line);
        }
    }

    private string BuildFindings() =>
        FindingsIsRaw
            ? RawFindings
            : AssessmentTextCodec.EncodeFindings([.. FindingRows.Select(r => r.ToFinding())], DiagnosisText);

    private string BuildDisposition() =>
        DispositionIsRaw
            ? RawDisposition
            : SelectedDisposition is { } choice ? AssessmentTextCodec.EncodeDisposition(choice, RecommendationNotes) : string.Empty;

    private string BuildEvidence() =>
        EvidenceIsRaw
            ? AssessmentTextCodec.AppendToRawEvidence(Current?.Evidence ?? string.Empty, PendingActions)
            : AssessmentTextCodec.EncodeEvidence([.. SavedActions, .. PendingActions]);

    private int? ParseMinutes() =>
        int.TryParse(RepairMinutesText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m <= 1440 ? m : null;

    /// <summary>Rebuilds the whole editor from the saved server record (load, start, save, complete).</summary>
    private void Apply(RmaCase c, bool keepEdits)
    {
        Current = c;
        if (keepEdits)
        {
            RebaseEvidence(c); // saved action lines are server state; typed findings, disposition and pending actions stay
        }
        else
        {
            var findings = AssessmentTextCodec.DecodeFindings(c.Findings);
            FindingsIsRaw = findings.IsRaw;
            RawFindings = findings.IsRaw ? findings.Raw : string.Empty;
            ReplaceRows(findings.Rows.Select(FindingRowViewModel.From));
            DiagnosisText = findings.Diagnosis;

            var disposition = AssessmentTextCodec.DecodeDisposition(c.Disposition);
            DispositionIsRaw = disposition.IsRaw;
            RawDisposition = disposition.IsRaw ? disposition.Raw : string.Empty;
            SelectedDisposition = disposition.Choice;
            RecommendationNotes = disposition.Notes;

            PendingActions.Clear();
            RebaseEvidence(c);
        }

        Refresh();
    }

    private void RebaseEvidence(RmaCase c)
    {
        var evidence = AssessmentTextCodec.DecodeEvidence(c.Evidence);
        EvidenceIsRaw = evidence.IsRaw;
        SavedActions = evidence.Actions;
    }

    private void ClearEditor()
    {
        ReplaceRows([]);
        PendingActions.Clear();
        SavedActions = [];
        DiagnosisText = RecommendationNotes = RawFindings = RawDisposition = string.Empty;
        RepairDescription = RepairParts = RepairMinutesText = string.Empty;
        SelectedDisposition = null;
        FindingsIsRaw = DispositionIsRaw = EvidenceIsRaw = false;
    }

    private void ReplaceRows(IEnumerable<FindingRowViewModel> rows)
    {
        foreach (var old in FindingRows)
        {
            old.PropertyChanged -= OnRowChanged; // Clear() raises Reset without OldItems
        }

        FindingRows.Clear();
        foreach (var row in rows)
        {
            FindingRows.Add(row);
        }
    }
}
