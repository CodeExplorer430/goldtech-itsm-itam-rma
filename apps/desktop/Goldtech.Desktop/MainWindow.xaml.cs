using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Goldtech.Desktop.Core.ViewModels;
using Wpf.Ui.Controls;

namespace Goldtech.Desktop;

public partial class MainWindow : FluentWindow
{
    public MainWindow(ShellViewModel shell)
    {
        Shell = shell;
        DataContext = shell;
        FocusSearchCommand = new RelayCommand(() => QueueView.FocusSearch());
        InitializeComponent();
        InputBindings.Add(new KeyBinding(FocusSearchCommand, Key.F, ModifierKeys.Control));
    }

    public ShellViewModel Shell { get; }

    public ICommand FocusSearchCommand { get; }
}
