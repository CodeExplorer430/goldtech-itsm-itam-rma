using System.Windows;
using System.Windows.Controls;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Views.Rma;

public partial class RmaAssessmentView : UserControl
{
    public RmaAssessmentView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    /// <summary>Loads the case list once when the module is first shown; later refreshes are explicit.</summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is RmaWorkbenchViewModel { NeedsInitialLoad: true } workbench)
        {
            workbench.RefreshCommand.Execute(null);
        }
    }
}
