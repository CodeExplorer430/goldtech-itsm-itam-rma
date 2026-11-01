using System.Windows;
using Goldtech.Desktop.ViewModels;

namespace Goldtech.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
    }
}
