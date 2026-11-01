using System.Windows.Controls;

namespace Goldtech.Desktop.Views;

public partial class QueuePage : UserControl
{
    public QueuePage() => InitializeComponent();

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }
}
