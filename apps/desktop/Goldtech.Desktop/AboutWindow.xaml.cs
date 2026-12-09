using System.Reflection;
using System.Windows;
using Goldtech.Desktop.Core.ViewModels;
using Wpf.Ui.Controls;

namespace Goldtech.Desktop;

public partial class AboutWindow : FluentWindow
{
    public AboutWindow(ShellViewModel shell)
    {
        InitializeComponent();
        // The SDK writes <version>+<commit>; tools/package-windows.py reads the same suffix.
        var build = typeof(AboutWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+', 2);
        VersionText.Text = $"Version {build?[0] ?? "unknown"}";
        CommitText.Text = $"Source commit {(build is { Length: 2 } ? build[1] : "not recorded")}";
        // ServerLabel is host:port only, the same text the sign-in screen shows.
        ServerText.Text = $"Server: {shell.ServerLabel}";
        // Only the --demo composition sets a data source notice.
        DemoText.Visibility = shell.DataSourceNotice.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
