using System.Windows.Input;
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
