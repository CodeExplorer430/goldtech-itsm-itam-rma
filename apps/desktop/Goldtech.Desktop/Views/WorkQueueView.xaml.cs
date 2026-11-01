using System.Windows.Controls;

namespace Goldtech.Desktop.Views;

public partial class WorkQueueView : UserControl
{
    public WorkQueueView() => InitializeComponent();

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
