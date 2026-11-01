using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Goldtech.Desktop.ViewModels;

public partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    private string statusMessage = "Bootstrap only: no API session or ticket database is configured.";

    [RelayCommand]
    private void ShowStatus()
    {
        StatusMessage = "Engineering foundation ready for review; business workflows are not yet implemented.";
    }
}
