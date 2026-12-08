using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Views.Rma;

/// <summary>
/// Renders a <see cref="ServiceReport"/> (built by the pure Core builder) as a printable FlowDocument. Pure layout: it adds
/// no content of its own, keeps the signature lines blank and repeats the draft watermark. Print via the viewer's Print command.
/// </summary>
public sealed class ServiceReportDocumentConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not ServiceReport report)
        {
            return null;
        }

        var doc = new FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = 12, PagePadding = new Thickness(48), ColumnWidth = double.PositiveInfinity };
        doc.Blocks.Add(new Paragraph(new Run(report.Title)) { FontSize = 18, FontWeight = FontWeights.SemiBold });
        if (report.Watermark is { } watermark)
        {
            var mark = new Paragraph(new Run(watermark))
            {
                FontWeight = FontWeights.Bold,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
            };
            // References, not a looked-up brush, so the watermark follows a theme change while the report is on screen.
            mark.SetResourceReference(TextElement.ForegroundProperty, "Brush.Danger");
            mark.SetResourceReference(Block.BorderBrushProperty, "Brush.Danger");
            doc.Blocks.Add(mark);
        }

        foreach (var section in report.Sections)
        {
            doc.Blocks.Add(new Paragraph(new Run(section.Heading)) { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) });
            foreach (var line in section.Lines)
            {
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
                p.Inlines.Add(new Bold(new Run(line.Label + ": ")));
                var first = true;
                foreach (var part in line.Value.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                {
                    if (!first)
                    {
                        p.Inlines.Add(new LineBreak()); // stored text keeps its line structure on paper
                    }

                    p.Inlines.Add(new Run(part));
                    first = false;
                }

                doc.Blocks.Add(p);
            }
        }

        doc.Blocks.Add(new Paragraph(new Run(ServiceReportBuilder.SignatureHeading)) { FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4) });
        foreach (var field in report.Signatures)
        {
            doc.Blocks.Add(new Paragraph(new Run(field.Role)) { FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
            doc.Blocks.Add(new Paragraph(new Run("Name: ______________________   Signature: ______________________   Date: ____________")));
        }

        return doc;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
