using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Goldtech.Desktop.Core.ViewModels;
using Wpf.Ui.Controls;

namespace Goldtech.Desktop;

public partial class MainWindow : FluentWindow
{
    public MainWindow(ShellViewModel shell)
    {
        Shell = shell;
        DataContext = shell;
        InitializeComponent();
        // Ctrl+F focuses the queue filter; this is view focus behavior, not business logic.
        InputBindings.Add(new KeyBinding(new FocusSearchCommand(this), Key.F, ModifierKeys.Control));
        shell.PropertyChanged += OnShellChanged;
    }

    // After a section or module switch the previously focused control is hidden, so keyboard and screen-reader users would be left
    // outside the new page. Move focus to the first control of the page that just appeared.
    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellViewModel.ShowWorkspace) or nameof(ShellViewModel.ShowModule) or nameof(ShellViewModel.ActiveModule))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                FrameworkElement? page = Shell.ShowModule ? ModuleHost : Shell.ShowWorkspace ? WorkspaceHost : null;
                if (page is not null && !Shell.ShowLogin)
                {
                    // A page with nothing focusable (read-only ticket, empty list) still takes focus so it does not stay on a hidden control.
                    if (FirstFocusable(page) is { } first)
                    {
                        first.Focus();
                    }
                    else
                    {
                        page.Focusable = true;
                        page.Focus();
                    }
                }
            });
        }
    }

    private static Control? FirstFocusable(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Control { IsTabStop: true, Focusable: true, IsEnabled: true, IsVisible: true } control)
            {
                return control;
            }

            if (FirstFocusable(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    public ShellViewModel Shell { get; }

    private sealed class FocusSearchCommand(MainWindow window) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => window.Shell.ShowQueue && !window.Shell.ShowLogin;

        public void Execute(object? parameter) => window.QueuePage.FocusSearch();
    }
}
