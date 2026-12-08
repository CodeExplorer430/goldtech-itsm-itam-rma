using System.Runtime.InteropServices;

namespace Goldtech.Desktop.SmokeTests;

/// <summary>
/// Sends one key through the operating system input queue (SendInput) to the foreground window of THIS process only.
/// It proves OS-level delivery, which in-process routed events do not. Delivery depends on the host (window manager, session
/// type, Wine), so callers must report the outcome as information, never as a gate.
/// </summary>
internal static class OsInput
{
    private const uint InputKeyboard = 1;
    private const uint KeyUp = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    // MOUSEINPUT is the largest union member; padding it keeps sizeof(INPUT) correct on x86 and x64.
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public KeyboardInput Keyboard;

        [FieldOffset(0)]
        public long Pad0;

        [FieldOffset(8)]
        public long Pad1;

        [FieldOffset(16)]
        public long Pad2;

        [FieldOffset(24)]
        public long Pad3;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    public static nint Foreground => GetForegroundWindow();

    public static bool TryFocus(nint hwnd) => SetForegroundWindow(hwnd);

    /// <summary>Returns the number of events the OS accepted (2 expected: down and up).</summary>
    public static uint SendKey(ushort virtualKey)
    {
        var down = new Input { Type = InputKeyboard, Union = new InputUnion { Keyboard = new KeyboardInput { Vk = virtualKey } } };
        var up = new Input { Type = InputKeyboard, Union = new InputUnion { Keyboard = new KeyboardInput { Vk = virtualKey, Flags = KeyUp } } };
        return SendInput(2, [down, up], Marshal.SizeOf<Input>());
    }
}
