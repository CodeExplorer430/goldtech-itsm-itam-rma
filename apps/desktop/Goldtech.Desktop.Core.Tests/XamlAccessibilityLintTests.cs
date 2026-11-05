using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>
/// Static accessibility and theming rules over the WPF XAML sources. They run on any host (the XAML is parsed as XML), so the
/// regressions the review found are caught in the Linux CI job. This is a lint, not a screen-reader test: the real behaviour
/// still needs a Windows walkthrough.
/// </summary>
[Trait("Kind", "Mock")]
public partial class XamlAccessibilityLintTests
{
    private static readonly string[] ButtonLike = ["Button", "ToggleButton", "CheckBox", "RadioButton", "MenuItem", "ToggleSwitch"];
    private static readonly string[] ColorAttributes = ["Foreground", "Background", "BorderBrush", "Fill", "Stroke"];

    public static TheoryData<string> Folders => new() { "", "Assets", "Rma", "AiDraft" };

    private static string DesktopRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Goldtech.Desktop", "Views")))
            {
                return Path.Combine(dir.FullName, "Goldtech.Desktop");
            }
        }

        throw new InvalidOperationException("Goldtech.Desktop sources not found next to the test assembly.");
    }

    private static IEnumerable<(string File, XElement Root)> Load(string folder)
    {
        var root = DesktopRoot();
        var files = folder.Length == 0
            ? Directory.GetFiles(Path.Combine(root, "Views"), "*.xaml").Append(Path.Combine(root, "MainWindow.xaml"))
            : Directory.Exists(Path.Combine(root, "Views", folder)) ? Directory.GetFiles(Path.Combine(root, "Views", folder), "*.xaml") : [];
        return files.Select(f => (Path.GetRelativePath(root, f), XDocument.Load(f).Root!));
    }

    private static string? Attr(XElement e, string name) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == name && a.Name.NamespaceName.Length == 0)?.Value;

    private static string VisibleText(XElement e)
    {
        var content = Attr(e, "Content");
        if (content is not null)
        {
            return content;
        }

        return e.HasElements ? string.Empty : e.Value;
    }

    private static string Normalize(string text) =>
        Whitespace().Replace(Parenthetical().Replace(text, " ").Replace("...", " ").Replace("…", " "), " ").Trim().ToLowerInvariant();

    [Theory]
    [MemberData(nameof(Folders))]
    public void Visible_button_text_is_contained_in_the_accessible_name(string folder)
    {
        var problems = new List<string>();
        foreach (var (file, root) in Load(folder))
        {
            foreach (var e in root.Descendants().Where(d => ButtonLike.Contains(d.Name.LocalName)))
            {
                var visible = VisibleText(e);
                var name = Attr(e, "AutomationProperties.Name");
                if (name is null || visible.Contains('{') || name.Contains('{') || Normalize(visible).Length == 0)
                {
                    continue;
                }

                if (!Normalize(name).Contains(Normalize(visible), StringComparison.Ordinal))
                {
                    problems.Add($"{file}: visible '{visible}' is not contained in accessible name '{name}' (WCAG 2.5.3)");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void Theme_brushes_are_dynamic_and_no_colour_is_hard_coded(string folder)
    {
        var problems = new List<string>();
        foreach (var (file, root) in Load(folder))
        {
            foreach (var attribute in root.DescendantsAndSelf().SelectMany(e => e.Attributes()))
            {
                if (StaticToken().IsMatch(attribute.Value))
                {
                    problems.Add($"{file}: {attribute.Name.LocalName}={attribute.Value} must be DynamicResource so high contrast can swap it");
                }

                if (ColorAttributes.Contains(attribute.Name.LocalName) && Literal().IsMatch(attribute.Value))
                {
                    problems.Add($"{file}: hard-coded colour {attribute.Name.LocalName}={attribute.Value}; use a Brush.* token");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void Error_text_is_a_live_region_and_columns_do_not_force_horizontal_clipping(string folder)
    {
        var problems = new List<string>();
        foreach (var (file, root) in Load(folder))
        {
            foreach (var e in root.Descendants().Where(d => d.Name.LocalName == "TextBlock" && (Attr(d, "Style") ?? string.Empty).Contains("ErrorText")))
            {
                if (Attr(e, "AutomationProperties.LiveSetting") is null && !ErrorStyleIsLive())
                {
                    problems.Add($"{file}: error text '{Attr(e, "Text")}' is not a live region (set AutomationProperties.LiveSetting or fix the ErrorText style)");
                }

                if (Attr(e, "AutomationProperties.Name") is not null)
                {
                    problems.Add($"{file}: error text '{Attr(e, "Text")}' has a fixed AutomationProperties.Name, which hides the message from screen readers");
                }
            }

            foreach (var c in root.Descendants().Where(d => d.Name.LocalName == "ColumnDefinition"))
            {
                if (double.TryParse(Attr(c, "Width"), System.Globalization.CultureInfo.InvariantCulture, out var width) && width > 300)
                {
                    problems.Add($"{file}: fixed column {width} px exceeds 300; the content area is about 790 px wide at the 1000 px minimum window width");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void Text_that_shows_data_has_no_fixed_accessible_name(string folder)
    {
        // A fixed AutomationProperties.Name replaces the text a screen reader reads, so a bound value (count, status, user) would never be spoken.
        var problems = new List<string>();
        foreach (var (file, root) in Load(folder))
        {
            foreach (var e in root.Descendants().Where(d => d.Name.LocalName == "TextBlock" && (Attr(d, "Text") ?? string.Empty).Contains("{Binding") && Attr(d, "AutomationProperties.Name") is not null))
            {
                problems.Add($"{file}: TextBlock Text={Attr(e, "Text")} has fixed AutomationProperties.Name '{Attr(e, "AutomationProperties.Name")}'");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void Input_controls_carry_an_explicit_accessible_name(string folder)
    {
        // A Label with Target is not enough: the smoke run on Wine found form fields without a UI Automation name.
        var problems = new List<string>();
        foreach (var (file, root) in Load(folder))
        {
            foreach (var e in root.Descendants().Where(d => d.Name.LocalName is "TextBox" or "ComboBox" or "PasswordBox" or "DataGrid" or "ListBox" or "ListView"))
            {
                if (Attr(e, "AutomationProperties.Name") is null && Attr(e, "AutomationProperties.LabeledBy") is null)
                {
                    problems.Add($"{file}: {e.Name.LocalName} '{Attr(e, "x:Name") ?? e.Attributes().FirstOrDefault(a => a.Name.LocalName == "Name")?.Value}' has no AutomationProperties.Name");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void Live_regions_use_a_style_that_raises_the_announcement_event(string folder)
    {
        // AutomationProperties.LiveSetting alone announces nothing in WPF; the ErrorText and LiveStatus styles also set LiveRegions.Announce.
        var problems = new List<string>();
        foreach (var (file, root) in Load(folder))
        {
            foreach (var e in root.Descendants().Where(d => d.Name.LocalName == "TextBlock" && Attr(d, "AutomationProperties.LiveSetting") is not null))
            {
                var style = Attr(e, "Style") ?? string.Empty;
                if (!style.Contains("ErrorText") && !style.Contains("LiveStatus"))
                {
                    problems.Add($"{file}: TextBlock Text={Attr(e, "Text")} sets LiveSetting directly; use Style=LiveStatus or ErrorText so the event is raised");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Live_status_style_announces_politely()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var style = XDocument.Load(Path.Combine(DesktopRoot(), "Themes", "Styles.xaml")).Root!.Elements().First(e => (string?)e.Attribute(x + "Key") == "LiveStatus");

        Assert.Contains(style.Elements(), s => Attr(s, "Property") == "AutomationProperties.LiveSetting" && Attr(s, "Value") == "Polite");
        Assert.Contains(style.Elements(), s => Attr(s, "Property") == "app:LiveRegions.Announce");
    }

    private static bool ErrorStyleIsLive()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var style = XDocument.Load(Path.Combine(DesktopRoot(), "Themes", "Styles.xaml")).Root!.Elements()
            .FirstOrDefault(e => (string?)e.Attribute(x + "Key") == "ErrorText");
        return style?.Elements().Any(s => Attr(s, "Property") == "AutomationProperties.LiveSetting") == true
               && style.Elements().Any(s => Attr(s, "Property") == "app:LiveRegions.Announce");
    }

    [Fact]
    public void High_contrast_tokens_define_exactly_the_same_keys_as_the_light_tokens()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        HashSet<string> Keys(string file) =>
            XDocument.Load(Path.Combine(DesktopRoot(), "Themes", file)).Root!.Elements().Select(e => (string?)e.Attribute(x + "Key")).OfType<string>().ToHashSet();

        var light = Keys("Tokens.xaml");
        var high = Keys("Tokens.HighContrast.xaml");

        Assert.NotEmpty(light);
        Assert.Equal([.. light.Order()], [.. high.Order()]);
        Assert.DoesNotContain(light, k => k.StartsWith("Style.", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"\s*\([^)]*\)")]
    private static partial Regex Parenthetical();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\{StaticResource\s+(Brush|Color)\.")]
    private static partial Regex StaticToken();

    [GeneratedRegex(@"^(#[0-9A-Fa-f]{3,8}|White|Black|Red|Green|Blue|Gray|Grey|Yellow|Orange)$")]
    private static partial Regex Literal();
}
