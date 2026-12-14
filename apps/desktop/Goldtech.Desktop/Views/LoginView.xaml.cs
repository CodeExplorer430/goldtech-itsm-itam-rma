using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Goldtech.Desktop.Core.Api;
using Goldtech.Desktop.Core.ViewModels;

namespace Goldtech.Desktop.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
            SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
            UpdateBackdropForContrast();
            AnimateCardEntrance();
        };
        Unloaded += (_, _) => SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                UpdateBackdropForContrast();
                AnimateCardEntrance();
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => UsernameBox.Focus());
            }
        };
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
        {
            Dispatcher.BeginInvoke(UpdateBackdropForContrast);
        }
    }

    private void UpdateBackdropForContrast()
    {
        HeroBackdrop.Visibility = SystemParameters.HighContrast ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AnimateCardEntrance()
    {
        if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast)
        {
            LoginCard.BeginAnimation(OpacityProperty, null);
            LoginCardTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            LoginCard.Opacity = 1;
            LoginCardTransform.Y = 0;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(320);
        LoginCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        LoginCardTransform.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(14, 0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private void OnAboutClick(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.ShowAbout();

    private void OnForgotPasswordWebClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell
            || !shell.CanOpenForgotPassword
            || !shell.TryValidatePortalLink(shell.ForgotPasswordUri, PortalLinks.ForgotPasswordPath, out var safeUri)
            || safeUri is null)
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo { FileName = safeUri.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(
                "Could not open the browser for password recovery. Open the Web Portal directly instead.",
                "Goldtech Technical Service Workbench",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    // PasswordBox.Password is not bindable: the value goes straight to the command and the box is cleared at once.
    private async void OnSignInClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ShellViewModel shell || !shell.Login.CanSignIn)
        {
            return;
        }

        var password = PasswordBox.Password;
        PasswordBox.Clear();
        await shell.Login.SignInCommand.ExecuteAsync(password);
    }
}
