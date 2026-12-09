using System.Runtime.InteropServices;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>Finds and answers a message box of THIS process through Win32, from a thread other than the one the box blocks.</summary>
internal static class NativeDialog
{
    public const int Yes = 6; // IDYES, also the button's control id
    public const int No = 7;
    private const uint Close = 0x0010;
    private const uint Command = 0x0111;
    private const uint ButtonClick = 0x00F5;

    private delegate bool WindowProc(nint hwnd, nint state);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowProc callback, nint state);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint parent, WindowProc callback, nint state);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hwnd, [Out] char[] text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint hwnd, [Out] char[] text, int max);

    [DllImport("user32.dll")]
    private static extern nint GetDlgItem(nint dialog, int id);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    public static extern nint SendMessageW(nint hwnd, uint message, nint wParam, nint lParam);

    public static List<nint> TopLevelWindows()
    {
        var found = new List<nint>();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == Environment.ProcessId)
            {
                found.Add(hwnd);
            }

            return true;
        }, 0);
        return found;
    }

    /// <summary>
    /// Waits for a message box and presses the button. Gives up at the limit, or when <paramref name="actionReturned"/> shows
    /// that no box is coming. Text is null when no box was seen. A box that does not take the answer is closed and reported.
    /// </summary>
    public static (string? Text, string How) Answer(int button, TimeSpan limit, CancellationToken actionReturned)
    {
        var end = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < end && !actionReturned.IsCancellationRequested)
        {
            if (Find() is var dialog && dialog != 0)
            {
                var text = new List<string>();
                EnumChildWindows(dialog, (child, _) =>
                {
                    text.Add(Read(child, GetWindowTextW));
                    return true;
                }, 0);
                var control = GetDlgItem(dialog, button);
                var how = "not answered";
                if (control != 0 && PostMessageW(control, ButtonClick, 0, 0) && Gone(dialog))
                {
                    how = "BM_CLICK";
                }
                else if (control != 0 && PostMessageW(dialog, Command, button, control) && Gone(dialog))
                {
                    how = "WM_COMMAND"; // Windows can ignore BM_CLICK on a dialog that is not active
                }
                else
                {
                    Dismiss();
                }

                return (string.Join(" ", text.Where(t => t.Length > 0)), how);
            }

            Thread.Sleep(50);
        }

        return (null, "no dialog");
    }

    /// <summary>Closes any message box left open so a failed check cannot hang the run. True when there was one.</summary>
    public static bool Dismiss()
    {
        var dialog = Find();
        if (dialog == 0)
        {
            return false;
        }

        PostMessageW(dialog, Command, No, 0);
        PostMessageW(dialog, Command, 1, 0); // IDOK
        PostMessageW(dialog, Close, 0, 0);
        Gone(dialog);
        return true;
    }

    private static nint Find() => TopLevelWindows().FirstOrDefault(w => IsWindowVisible(w) && Read(w, GetClassNameW) == "#32770");

    private static bool Gone(nint dialog)
    {
        for (var i = 0; i < 40 && IsWindowVisible(dialog); i++)
        {
            Thread.Sleep(50);
        }

        return !IsWindowVisible(dialog);
    }

    private static string Read(nint hwnd, Func<nint, char[], int, int> api)
    {
        var buffer = new char[512];
        return new string(buffer, 0, api(hwnd, buffer, buffer.Length));
    }
}
