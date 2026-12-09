using System.Windows;

namespace Goldtech.Desktop;

public partial class MainWindow
{
    private void OnAboutClick(object sender, RoutedEventArgs e) => ShowAbout();

    /// <summary>Also opened from the sign-in screen, which covers the status bar.</summary>
    internal void ShowAbout() => new AboutWindow(Shell) { Owner = this }.ShowDialog();
}
