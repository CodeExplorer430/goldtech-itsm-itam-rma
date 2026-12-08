using System.Windows;
using System.Windows.Controls;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Views;

public partial class LoginView : UserControl
{
    public LoginView() => InitializeComponent();

    // PasswordBox.Password is not bindable: the value goes straight to the command and the box is cleared at once.
    private async void OnSignInClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell)
        {
            return;
        }

        var password = PasswordBox.Password;
        PasswordBox.Clear();
        await shell.Login.SignInCommand.ExecuteAsync(password);
    }
}
