using System.Windows;

namespace Goldtech.Desktop;

public partial class MainWindow
{
    private void OnAboutClick(object sender, RoutedEventArgs e) => new AboutWindow(Shell) { Owner = this }.ShowDialog();
}
