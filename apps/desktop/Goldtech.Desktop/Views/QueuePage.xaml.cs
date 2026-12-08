using System.Windows.Controls;
using System.Windows.Input;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Views;

public partial class QueuePage : UserControl
{
    public QueuePage() => InitializeComponent();

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    /// <summary>Focus on the selected row, so arrow keys continue where the user left; the search box when nothing is selected.</summary>
    public void FocusQueue()
    {
        if (TicketGrid.SelectedItem is { } item)
        {
            TicketGrid.ScrollIntoView(item);
            TicketGrid.UpdateLayout();
            if (TicketGrid.ItemContainerGenerator.ContainerFromItem(item) is DataGridRow row
                && row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)))
            {
                return;
            }
        }

        FocusSearch();
    }

    // The DataGrid uses Enter to move down a row, so this has to be the preview event. Cells only: Enter on a header still sorts.
    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && e.OriginalSource is DataGridCell
            && DataContext is ShellViewModel shell && shell.OpenWorkspaceCommand.CanExecute(null))
        {
            shell.OpenWorkspaceCommand.Execute(null);
            e.Handled = true;
        }
    }
}
