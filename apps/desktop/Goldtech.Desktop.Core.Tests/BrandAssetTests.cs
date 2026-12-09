using System.Buffers.Binary;
using System.Xml.Linq;

namespace Goldtech.Desktop.Core.Tests;

/// <summary>The executable icon must carry every size Windows asks for, so none is stretched from another frame.</summary>
[Trait("Kind", "Mock")]
public class BrandAssetTests
{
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

    [Fact]
    public void Application_icon_has_every_required_frame()
    {
        var root = DesktopRoot();
        var configured = XDocument.Load(Path.Combine(root, "Goldtech.Desktop.csproj")).Descendants("ApplicationIcon").Single().Value;
        Assert.Equal(@"Assets\goldtech.ico", configured);

        // ICONDIR: reserved, type 1, count; then 16-byte entries starting with width and height, where 0 means 256.
        var ico = File.ReadAllBytes(Path.Combine(root, "Assets", "goldtech.ico"));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(2)));
        var sizes = Enumerable.Range(0, BinaryPrimitives.ReadUInt16LittleEndian(ico.AsSpan(4)))
            .Select(i => 6 + (16 * i))
            .Select(at => (Width: ico[at] == 0 ? 256 : ico[at], Height: ico[at + 1] == 0 ? 256 : ico[at + 1]))
            .ToList();

        Assert.All(sizes, s => Assert.Equal(s.Width, s.Height));
        Assert.Equal([16, 20, 24, 32, 40, 48, 64, 128, 256], sizes.Select(s => s.Width).Order());
    }
}
