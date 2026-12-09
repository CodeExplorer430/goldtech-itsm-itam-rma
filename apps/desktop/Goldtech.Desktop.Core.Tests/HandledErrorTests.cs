using System.Xml.Linq;
using Goldtech.Desktop.Core.Composition;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Core.Tests;

// The app survives an unexpected error to keep what was typed; after the third it says to copy that text and restart.
[Trait("Kind", "Mock")]
public class HandledErrorTests
{
    [Fact]
    public void The_third_handled_error_advises_a_restart_once_and_the_advice_never_goes_away()
    {
        var errors = new HandledErrors();
        var changes = new List<string?>();
        errors.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        errors.Record();
        errors.Record();
        Assert.Null(errors.RestartAdvice);
        Assert.Empty(changes);

        errors.Record();
        errors.Record();

        Assert.Equal(HandledErrors.Advice, errors.RestartAdvice);
        Assert.Equal([nameof(HandledErrors.RestartAdvice)], changes);
    }

    [Fact]
    public async Task Signing_out_does_not_withdraw_the_advice()
    {
        using var build = WorkbenchServices.Build(["--demo"], _ => null);
        for (var i = 0; i < 3; i++)
        {
            build.Shell.Errors.Record();
        }

        await build.Shell.SignOutCommand.ExecuteAsync(null);

        Assert.NotNull(build.Shell.Errors.RestartAdvice);
    }

    [Fact]
    public void The_banner_is_announced_cannot_be_dismissed_and_is_not_under_the_sign_in_cover()
    {
        var window = XDocument.Load(Path.Combine(DesktopSource(), "MainWindow.xaml")).Root!;
        var text = Assert.Single(window.Descendants(), e => (string?)e.Attribute("Text") == "{Binding Errors.RestartAdvice}");
        var banner = text.Parent!;

        Assert.Equal("{StaticResource ErrorText}", (string?)text.Attribute("Style"));
        Assert.DoesNotContain(banner.Descendants(), e => e.Name.LocalName.EndsWith("Button", StringComparison.Ordinal));
        Assert.Equal("0", (string?)banner.Parent!.Attribute("Grid.Row")); // the sign-in view covers rows 1 and below
    }

    private static string DesktopSource()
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
}
