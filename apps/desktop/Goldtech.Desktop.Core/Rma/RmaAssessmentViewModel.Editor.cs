using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Goldtech.Desktop.Core.Rma;

// Editing surface of the assessment: bench rows, diagnosis, recommendation and repair actions are presentation of the three
// server text fields (see AssessmentTextCodec). Text the codec does not recognise stays in a "raw" box and is saved as typed.
public sealed partial class RmaAssessmentViewModel
{
    private const string FindingsName = "findings";
    private const string DispositionName = "disposition";
    private static readonly string[] Fields = [FindingsName, DispositionName];

    private readonly HashSet<string> _serverChanged = [];
    private readonly HashSet<string> _adoptedFromServer = [];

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

    /// <summary>Anything that would be lost: the unsaved draft, or a repair action typed but not added to it yet.</summary>
    public bool HasUnsavedInput => IsDraftDirty
        || (Current is not null && !string.IsNullOrWhiteSpace(RepairDescription + RepairParts + RepairMinutesText))
        || (Current is not null && !DispositionIsRaw && SelectedDisposition is null && !string.IsNullOrWhiteSpace(RecommendationNotes));

    /// <summary>True when input is left on a case that can no longer take it: only discarding it releases the case list.</summary>
    public bool CanDiscardInput => IsSignedIn && !IsBusy && !CanEdit && HasUnsavedInput;

    [RelayCommand(CanExecute = nameof(CanDiscardInput))]
    private void DiscardInput()
    {
        RepairDescription = RepairParts = RepairMinutesText = string.Empty;
        Apply(Current!, keepEdits: false);
    }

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

            if (!IsAssessing || !IsAssignedTechnician)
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

            if (HasUnsavedInput)
            {
                return "Add or clear the typed repair action or notes first; completion would leave them out.";
            }

            if (Current.AssessmentReconfirmationRequired)
            {
                return "This case was reassigned while in progress. Review and save your assessment before completing.";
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
        var previous = Current;
        Current = c;
        if (keepEdits)
        {
            if (previous is not null)
            {
                DropLandedActions(previous.Evidence, c.Evidence);
            }

            // Saved action lines are server state; typed findings, disposition and pending actions stay. A server text that
            // changed under the user's typing is never replaced silently: see ServerChangeNotice.
            if (previous is not null)
            {
                RebaseServerText(previous, c);
            }

            RebaseEvidence(c);
        }
        else
        {
            ClearServerChange();
            ApplyFindings(c.Findings);
            ApplyDisposition(c.Disposition);
            PendingActions.Clear();
            RebaseEvidence(c);
        }

        Refresh();
    }

    /// <summary>
    /// A save whose answer was lost may have landed: each pending line the server gained since the last read is server state now
    /// and must not be added again. Matched one for one, so an action performed twice is still added the second time.
    /// </summary>
    private void DropLandedActions(string before, string after)
    {
        var gained = ActionLines(after);
        foreach (var line in ActionLines(before))
        {
            gained.Remove(line);
        }

        foreach (var line in PendingActions.ToList())
        {
            if (gained.Remove(line))
            {
                PendingActions.Remove(line);
            }
        }
    }

    private static List<string> ActionLines(string evidence)
    {
        var decoded = AssessmentTextCodec.DecodeEvidence(evidence);
        return decoded.IsRaw
            ? [.. evidence.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Select(l => l[2..])]
            : [.. decoded.Actions];
    }

    private void ApplyFindings(string text)
    {
        var findings = AssessmentTextCodec.DecodeFindings(text);
        FindingsIsRaw = findings.IsRaw;
        RawFindings = findings.IsRaw ? findings.Raw : string.Empty;
        ReplaceRows(findings.Rows.Select(FindingRowViewModel.From));
        DiagnosisText = findings.Diagnosis;
    }

    private void ApplyDisposition(string text)
    {
        var disposition = AssessmentTextCodec.DecodeDisposition(text);
        DispositionIsRaw = disposition.IsRaw;
        RawDisposition = disposition.IsRaw ? disposition.Raw : string.Empty;
        SelectedDisposition = disposition.Choice;
        RecommendationNotes = disposition.Notes;
    }

    /// <summary>
    /// After "Reload latest": for findings and disposition the server text can be newer than the version the technician started
    /// from. A field the technician did not touch simply adopts the server copy. A field the technician edited keeps the typed text
    /// (the input is never discarded) and is remembered, so the screen says plainly that saving replaces the server's newer text.
    /// </summary>
    private void RebaseServerText(RmaCase previous, RmaCase latest)
    {
        if (latest.Findings != previous.Findings)
        {
            if (BuildFindings() == previous.Findings)
            {
                ApplyFindings(latest.Findings);
                _adoptedFromServer.Add(FindingsName);
            }
            else
            {
                _serverChanged.Add(FindingsName);
            }
        }

        if (latest.Disposition != previous.Disposition)
        {
            if (BuildDisposition() == previous.Disposition)
            {
                ApplyDisposition(latest.Disposition);
                _adoptedFromServer.Add(DispositionName);
            }
            else
            {
                _serverChanged.Add(DispositionName);
            }
        }
    }

    private void ClearServerChange()
    {
        _serverChanged.Clear();
        _adoptedFromServer.Clear();
    }

    /// <summary>
    /// Plain-text notice shown after "Reload latest" when the server's findings or disposition changed while the technician was
    /// typing. It lists the fields whose typed text would replace the server copy on the next save, and the fields that were
    /// refreshed from the server because they were untouched. Null when nothing needs attention.
    /// </summary>
    public string? ServerChangeNotice
    {
        get
        {
            if (Current is null)
            {
                return null;
            }

            var draft = BuildDraft();
            var overwriting = Fields.Where(f => _serverChanged.Contains(f) && (f == FindingsName ? draft.Findings != Current.Findings : draft.Disposition != Current.Disposition)).ToList();
            var refreshed = Fields.Where(_adoptedFromServer.Contains).ToList();
            var parts = new List<string>();
            if (overwriting.Count > 0)
            {
                parts.Add($"The server copy of {string.Join(" and ", overwriting)} changed while you were editing; your text will replace it when you save.");
            }

            if (refreshed.Count > 0)
            {
                parts.Add($"The latest server text for {string.Join(" and ", refreshed)} was loaded because you had not changed it.");
            }

            return parts.Count == 0 ? null : string.Join(" ", parts);
        }
    }

    private void RebaseEvidence(RmaCase c)
    {
        var evidence = AssessmentTextCodec.DecodeEvidence(c.Evidence);
        EvidenceIsRaw = evidence.IsRaw;
        SavedActions = evidence.Actions;
    }

    private void ClearEditor()
    {
        ClearServerChange();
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
