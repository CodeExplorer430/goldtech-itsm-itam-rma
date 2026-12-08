using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Goldtech.Desktop.Core.Rma;

/// <summary>Findings text split into bench rows and a diagnosis, or kept as the original text when it is not in the codec format.</summary>
public sealed record DecodedFindings(IReadOnlyList<InspectionFinding> Rows, string Diagnosis, bool IsRaw, string Raw);

/// <summary>Disposition text split into a recommendation choice and notes, or kept as the original text.</summary>
public sealed record DecodedDisposition(RecommendedDisposition? Choice, string Notes, bool IsRaw, string Raw);

/// <summary>Evidence text split into repair/diagnostic action lines, or kept as the original text.</summary>
public sealed record DecodedEvidence(IReadOnlyList<string> Actions, bool IsRaw, string Raw);

/// <summary>
/// Presents the three free-text server fields (<c>findings</c>, <c>disposition</c>, <c>evidence</c>) as structured editing
/// (bench rows, diagnosis, recommendation, repair actions) and back. The server stores plain text; the format below is only
/// readable text, so Web and reports show it as written.
/// <para>
/// <b>findings</b>: optional <c>BENCH FINDINGS</c> block of lines <c>N. [PASS|FAIL|NOT TESTED] area | observation</c> (backslash
/// and pipe escaped with a backslash, newlines flattened to a space), then optional blank line and <c>DIAGNOSIS</c> block whose
/// lines are indented by two spaces. <b>disposition</b>: the recommendation label, optionally followed by <c>" - "</c> and
/// notes. <b>evidence</b>: <c>REPAIR AND DIAGNOSTIC ACTIONS</c> followed by numbered one-line actions.
/// </para>
/// <para>
/// Safety rule: a text is treated as structured only when encoding what was decoded reproduces it character for character.
/// Anything else (text written by Web, an older format, hand edits, hostile input) is returned unchanged as raw and is never
/// rewritten, reordered or dropped. Decoding never throws.
/// </para>
/// </summary>
public static partial class AssessmentTextCodec
{
    public const int MaxLongText = 10000;
    public const int MaxDisposition = 200;
    public const string FindingsHeader = "BENCH FINDINGS";
    public const string DiagnosisHeader = "DIAGNOSIS";
    public const string ActionsHeader = "REPAIR AND DIAGNOSTIC ACTIONS";

    private const string NotesSeparator = " - ";
    private const string Indent = "  ";
    private const string RowSeparator = " | ";

    /// <summary>
    /// Longest notes text that fits the 200 character disposition limit for ANY recommendation label, so the limit does not
    /// change when the technician switches the choice.
    /// </summary>
    public static int MaxNotesLength { get; } =
        MaxDisposition - Enum.GetValues<RecommendedDisposition>().Max(d => d.Label().Length) - NotesSeparator.Length;

    public static string NormalizeNewlines(string? value) => (value ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

    /// <summary>Single-line form of a value: every line break (with surrounding blanks) becomes one space; ends trimmed.</summary>
    public static string Flatten(string? value) => LineBreaks().Replace(NormalizeNewlines(value), " ").Trim();

    // ---- findings ---------------------------------------------------------------------------------------------------

    public static string EncodeFindings(IReadOnlyList<InspectionFinding> rows, string? diagnosis)
    {
        var text = new StringBuilder();
        if (rows.Count > 0)
        {
            text.Append(FindingsHeader);
            for (var i = 0; i < rows.Count; i++)
            {
                text.Append('\n').Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(". [").Append(Tag(rows[i].Result)).Append("] ")
                    .Append(Escape(Flatten(rows[i].Area))).Append(RowSeparator).Append(Escape(Flatten(rows[i].Observation)));
            }
        }

        var diagnosisText = NormalizeNewlines(diagnosis).Trim();
        if (diagnosisText.Length > 0)
        {
            text.Append(text.Length > 0 ? "\n\n" : string.Empty).Append(DiagnosisHeader);
            foreach (var line in diagnosisText.Split('\n'))
            {
                text.Append('\n').Append(line.Length == 0 ? string.Empty : Indent + line);
            }
        }

        return text.ToString();
    }

    public static DecodedFindings DecodeFindings(string? text)
    {
        var original = text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(original))
        {
            return new DecodedFindings([], string.Empty, false, string.Empty);
        }

        var parsed = ParseFindings(original);
        return parsed is not null && EncodeFindings(parsed.Value.Rows, parsed.Value.Diagnosis) == original
            ? new DecodedFindings(parsed.Value.Rows, parsed.Value.Diagnosis, false, string.Empty)
            : new DecodedFindings([], string.Empty, true, original);
    }

    private static (List<InspectionFinding> Rows, string Diagnosis)? ParseFindings(string text)
    {
        var lines = text.Split('\n');
        var rows = new List<InspectionFinding>();
        var at = 0;
        if (lines[0] == FindingsHeader)
        {
            for (at = 1; at < lines.Length && ParseRow(lines[at], rows.Count + 1) is { } row; at++)
            {
                rows.Add(row);
            }

            if (rows.Count == 0)
            {
                return null;
            }

            if (at < lines.Length && lines[at].Length == 0)
            {
                at++; // the blank line between the two blocks
                if (at >= lines.Length)
                {
                    return null;
                }
            }
        }

        if (at >= lines.Length)
        {
            return (rows, string.Empty);
        }

        if (lines[at] != DiagnosisHeader || at + 1 >= lines.Length)
        {
            return null;
        }

        var body = new List<string>();
        for (var i = at + 1; i < lines.Length; i++)
        {
            if (lines[i].Length == 0)
            {
                body.Add(string.Empty);
            }
            else if (lines[i].StartsWith(Indent, StringComparison.Ordinal))
            {
                body.Add(lines[i][Indent.Length..]);
            }
            else
            {
                return null;
            }
        }

        return (rows, string.Join('\n', body));
    }

    private static InspectionFinding? ParseRow(string line, int expectedNumber)
    {
        var match = RowLine().Match(line);
        if (!match.Success || match.Groups[1].Value != expectedNumber.ToString(CultureInfo.InvariantCulture))
        {
            return null;
        }

        var result = match.Groups[2].Value switch
        {
            "PASS" => FindingResult.Pass,
            "FAIL" => FindingResult.Fail,
            _ => FindingResult.NotTested,
        };
        return SplitRow(match.Groups[3].Value) is { } parts ? new InspectionFinding(parts.Area, parts.Observation, result) : null;
    }

    private static (string Area, string Observation)? SplitRow(string rest)
    {
        var area = new StringBuilder();
        var observation = new StringBuilder();
        var current = area;
        var split = false;
        for (var i = 0; i < rest.Length; i++)
        {
            var c = rest[i];
            if (c == '\\')
            {
                if (i + 1 >= rest.Length || rest[i + 1] is not ('\\' or '|'))
                {
                    return null;
                }

                current.Append(rest[++i]);
            }
            else if (c == '|')
            {
                if (split)
                {
                    return null;
                }

                split = true;
                current = observation;
            }
            else
            {
                current.Append(c);
            }
        }

        if (!split || area.Length == 0 || area[^1] != ' ' || observation.Length == 0 || observation[0] != ' ')
        {
            return null;
        }

        return (area.ToString(0, area.Length - 1), observation.ToString(1, observation.Length - 1));
    }

    // ---- disposition ------------------------------------------------------------------------------------------------

    public static string EncodeDisposition(RecommendedDisposition choice, string? notes)
    {
        var text = NormalizeNewlines(notes).Trim();
        return text.Length == 0 ? choice.Label() : choice.Label() + NotesSeparator + text;
    }

    public static DecodedDisposition DecodeDisposition(string? text)
    {
        var original = text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(original))
        {
            return new DecodedDisposition(null, string.Empty, false, string.Empty);
        }

        foreach (var choice in Enum.GetValues<RecommendedDisposition>())
        {
            var label = choice.Label();
            if (original == label)
            {
                return new DecodedDisposition(choice, string.Empty, false, string.Empty);
            }

            if (original.StartsWith(label + NotesSeparator, StringComparison.Ordinal))
            {
                var notes = original[(label.Length + NotesSeparator.Length)..];
                if (EncodeDisposition(choice, notes) == original)
                {
                    return new DecodedDisposition(choice, notes, false, string.Empty);
                }
            }
        }

        return new DecodedDisposition(null, string.Empty, true, original);
    }

    // ---- evidence (repair and diagnostic actions) -------------------------------------------------------------------

    public static string EncodeEvidence(IReadOnlyList<string> actions) =>
        actions.Count == 0
            ? string.Empty
            : ActionsHeader + string.Concat(actions.Select((a, i) => "\n" + (i + 1).ToString(CultureInfo.InvariantCulture) + ". " + Flatten(a)));

    public static DecodedEvidence DecodeEvidence(string? text)
    {
        var original = text ?? string.Empty;
        if (string.IsNullOrWhiteSpace(original))
        {
            return new DecodedEvidence([], false, string.Empty);
        }

        var lines = original.Split('\n');
        var actions = new List<string>();
        for (var i = 1; i < lines.Length; i++)
        {
            var match = ActionLine().Match(lines[i]);
            if (!match.Success || match.Groups[1].Value != i.ToString(CultureInfo.InvariantCulture))
            {
                break;
            }

            actions.Add(match.Groups[2].Value);
        }

        return lines[0] == ActionsHeader && actions.Count > 0 && EncodeEvidence(actions) == original
            ? new DecodedEvidence(actions, false, string.Empty)
            : new DecodedEvidence([], true, original);
    }

    /// <summary>One repair/diagnostic action line. Parts and minutes exist only inside the line text (the server has no field).</summary>
    public static string FormatRepairAction(string? description, string? parts, int? minutes)
    {
        var line = new StringBuilder(Flatten(description));
        if (Flatten(parts) is { Length: > 0 } partsText)
        {
            line.Append("; parts: ").Append(partsText);
        }

        if (minutes is { } m)
        {
            line.Append("; minutes: ").Append(m.ToString(CultureInfo.InvariantCulture));
        }

        return line.ToString();
    }

    /// <summary>Appends new action lines to evidence text that is not in the codec format, keeping the original untouched.</summary>
    public static string AppendToRawEvidence(string raw, IReadOnlyList<string> newActions) =>
        raw + string.Concat(newActions.Select(a => "\n- " + Flatten(a)));

    // ---- helpers ----------------------------------------------------------------------------------------------------

    private static string Tag(FindingResult result) => result switch
    {
        FindingResult.Pass => "PASS",
        FindingResult.Fail => "FAIL",
        _ => "NOT TESTED",
    };

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal);

    [GeneratedRegex(@"[ \t]*\n[ \t\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineBreaks();

    [GeneratedRegex(@"^(\d+)\. \[(PASS|FAIL|NOT TESTED)\] (.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex RowLine();

    [GeneratedRegex(@"^(\d+)\. (.*)$", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ActionLine();
}
