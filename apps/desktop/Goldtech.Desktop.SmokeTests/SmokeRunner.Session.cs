using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Goldtech.Desktop.Core.Demo;
using Goldtech.Desktop.Views;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>
/// Close, sign-out and log-off with unsaved input, answered on the product's REAL message box. Runs last: it ends by closing
/// the main window. The log-off check sends the window message itself; it is not a Windows log-off.
/// </summary>
internal sealed partial class SmokeRunner
{
    private const string UnsavedText = "Synthetic unsaved note that must survive a No";
    private const string Question = "Discard it?";

    private async Task CheckSessionEndAsync(Func<bool> realConfirm)
    {
        try
        {
            await RunSessionEndChecksAsync(realConfirm);
        }
        finally
        {
            _window.ConfirmDiscard = () => true; // a window a failed check left open must not ask again at shutdown
        }
    }

    private async Task RunSessionEndChecksAsync(Func<bool> realConfirm)
    {
        var shell = _window.Shell;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing the main window must not end the harness
        _window.ConfirmDiscard = realConfirm;
        if (!await TypeUnsavedAsync("S0.unsaved"))
        {
            return;
        }

        var closed = false;
        _window.Closed += (_, _) => closed = true;
        bool Intact() => !closed && _window.IsVisible && !shell.ShowLogin && shell.Detail.NewWorkLog == UnsavedText;
        string State() => $"closed={closed} visible={_window.IsVisible} signedOut={shell.ShowLogin} inputIntact={shell.Detail.NewWorkLog == UnsavedText}";

        var answer = await AnswerAsync(NativeDialog.No, () => RunNow(_window.Close));
        await FlushAsync();
        Check("S1.close-no", "Close with unsaved input, No on the real message box: window stays open, input intact", Asked(answer) && Intact(), $"{Describe(answer)} {State()}");

        SessionEndingCancelEventArgs? ending = null;
        void OnEnding(object sender, SessionEndingCancelEventArgs e) => ending = e; // subscribed after App, so it sees App's answer
        nint reply = -1;
        app.SessionEnding += OnEnding;
        answer = await AnswerAsync(NativeDialog.No, () => RunNow(() =>
        {
            // The Application's hidden window is not public: offer the message to each window of this process, as Windows does.
            foreach (var hwnd in NativeDialog.TopLevelWindows())
            {
                var result = NativeDialog.SendMessageW(hwnd, 0x0011, 0, unchecked((int)0x80000000)); // WM_QUERYENDSESSION, ENDSESSION_LOGOFF
                if (ending is not null)
                {
                    reply = result;
                    break;
                }
            }
        }));
        app.SessionEnding -= OnEnding;
        await FlushAsync();
        Check("S2.logoff-simulated-no", "SIMULATED log-off (harness-sent WM_QUERYENDSESSION, not a real Windows log-off), No: reply 0, session end cancelled",
            Asked(answer) && ending is { Cancel: true } && reply == 0 && Intact(), $"{Describe(answer)} fired={ending is not null} cancel={ending?.Cancel} reply={reply} {State()}");

        var signOut = Descendants<Button>(_window).FirstOrDefault(b => AutomationProperties.GetName(b) == "Sign out");
        if (signOut is null)
        {
            report.Fail("S3.signout-no", "Sign out button found", "none");
            return;
        }

        Task ClickSignOut() => RunNow(() => signOut.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)));
        answer = await AnswerAsync(NativeDialog.No, ClickSignOut);
        await FlushAsync();
        Check("S3.signout-no", "Sign out with unsaved input, No: still signed in, input intact", Asked(answer) && Intact() && shell.HasServerSession, $"{Describe(answer)} {State()}");

        answer = await AnswerAsync(NativeDialog.Yes, ClickSignOut);
        var signedOut = await WaitUntilAsync(() => shell.ShowLogin);
        Check("S4.signout-yes", "Sign out with unsaved input, Yes: signed out and the input is discarded",
            Asked(answer) && signedOut && !shell.HasServerSession && !shell.HasUnsavedInput, $"{Describe(answer)} signedOut={signedOut} unsaved={shell.HasUnsavedInput}");

        await SignInAgainAsync();
        await CheckCleanCloseAsync();
        if (!await TypeUnsavedAsync("S6.unsaved"))
        {
            return;
        }

        answer = await AnswerAsync(NativeDialog.Yes, async () =>
        {
            _window.Close();
            await WaitUntilAsync(() => closed); // the product closes a second time after ending the server session
        });
        Check("S6.close-yes", "Close with unsaved input, Yes: the window closes without asking twice", Asked(answer) && closed, $"{Describe(answer)} closed={closed}");
    }

    /// <summary>A second window over the same signed-in shell, so the main window is still there for the last check.</summary>
    private async Task CheckCleanCloseAsync()
    {
        var shell = _window.Shell;
        var window = new Goldtech.Desktop.MainWindow(shell); // keeps the real ConfirmDiscard
        var closed = false;
        window.Closed += (_, _) => closed = true;
        window.Show();
        await FlushAsync();
        var clean = !shell.HasUnsavedInput && shell.HasServerSession;
        var answer = await AnswerAsync(NativeDialog.No, async () =>
        {
            window.Close();
            await WaitUntilAsync(() => closed);
        });
        Check("S5.close-clean", "Close with no unsaved input: no message box, the window closes", clean && answer.Text is null && !answer.LeftOpen && closed,
            $"precondition={clean} {Describe(answer)} closed={closed}");
        window.ConfirmDiscard = () => true; // as above, if it did not close
    }

    private async Task<bool> TypeUnsavedAsync(string id)
    {
        var shell = _window.Shell;
        await WaitUntilAsync(() => shell.Queue.Tickets.Count > 0);
        shell.Queue.SelectedTicket = shell.Queue.Tickets.FirstOrDefault(t => t.Id == DemoTicketApi.InProgressTicketId);
        await WaitUntilAsync(() => shell.Detail.HasTicket && shell.Detail.CanDocument);
        shell.Detail.NewWorkLog = UnsavedText;
        var ready = shell.HasUnsavedInput && shell.HasServerSession;
        if (!ready)
        {
            report.Fail(id, "Precondition: signed in with unsaved input", $"unsaved={shell.HasUnsavedInput} serverSession={shell.HasServerSession}");
        }

        return ready;
    }

    private async Task SignInAgainAsync()
    {
        await FlushAsync();
        var login = Descendants<LoginView>(_window).First();
        _window.Shell.Login.Username = "technician.demo";
        Descendants<PasswordBox>(login).First().Password = "synthetic-demo-password";
        Descendants<Button>(login).First(b => AutomationProperties.GetName(b) == "Sign in").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitUntilAsync(() => !_window.Shell.ShowLogin);
    }

    private static Task RunNow(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    /// <summary>Runs the action on the UI thread while a background thread answers the box it opens.</summary>
    private async Task<(string? Text, string How, bool LeftOpen)> AnswerAsync(int button, Func<Task> action)
    {
        using var returned = new CancellationTokenSource();
        var answering = Task.Run(() => NativeDialog.Answer(button, Wait, returned.Token));
        try
        {
            await action();
        }
        finally
        {
            await returned.CancelAsync();
        }

        var (text, how) = await answering;
        return (text, how, await Task.Run(NativeDialog.Dismiss));
    }

    private static bool Asked((string? Text, string How, bool LeftOpen) a) =>
        a.Text?.Contains(Question, StringComparison.Ordinal) == true && a.How is "BM_CLICK" or "WM_COMMAND" && !a.LeftOpen;

    private static string Describe((string? Text, string How, bool LeftOpen) a) =>
        $"dialog={(a.Text is null ? "none" : $"'{a.Text.ReplaceLineEndings(" ")}'")} answeredBy={a.How} leftOpen={a.LeftOpen}";
}
