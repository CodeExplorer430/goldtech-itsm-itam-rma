using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Goldtech.Desktop.Core.Rma;

namespace Goldtech.Desktop.Views.Rma;

public partial class RmaAssessmentView : UserControl
{
    private RmaWorkbenchViewModel? _watched;

    public RmaAssessmentView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Watch();
            LoadWhenNeeded();
        };
        Unloaded += (_, _) => Unwatch();
        IsVisibleChanged += (_, _) => LoadWhenNeeded();
        DataContextChanged += (_, _) =>
        {
            if (IsLoaded)
            {
                Watch();
                LoadWhenNeeded();
            }
        };
    }

    private void Watch()
    {
        Unwatch();
        if (DataContext is RmaWorkbenchViewModel workbench)
        {
            _watched = workbench;
            workbench.PropertyChanged += OnWorkbenchChanged;
        }
    }

    private void Unwatch()
    {
        if (_watched is not null)
        {
            _watched.PropertyChanged -= OnWorkbenchChanged;
            _watched = null;
        }
    }

    /// <summary>
    /// The module is emptied when a different person signs in (after a session expiry the view stays loaded and visible), so the
    /// view loads again whenever the view model says a load is needed. The call is deferred until the reset has finished.
    /// </summary>
    private void OnWorkbenchChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RmaWorkbenchViewModel.NeedsInitialLoad))
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(LoadWhenNeeded));
        }
    }

    /// <summary>Loads the case list when the module is shown and the view model has none (first use or after a reset); later refreshes are explicit.</summary>
    private void LoadWhenNeeded()
    {
        if (IsLoaded && IsVisible && DataContext is RmaWorkbenchViewModel { NeedsInitialLoad: true } workbench)
        {
            workbench.RefreshCommand.Execute(null);
        }
    }
}
