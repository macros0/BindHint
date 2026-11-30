using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace BindHint.Desktop;

[SupportedOSPlatform("windows")]
internal sealed class WindowsOverlayMode
{
    private const int ExtendedStyle = -20;
    private const int Transparent = 0x20;
    private const int Layered = 0x80000;
    private const int NoActivate = 0x08000000;
    private const int GameFlags = Transparent | NoActivate | Layered;
    private const uint StyleChanging = 0x007c;
    private const uint HotkeyMessage = 0x0312;
    private const int HotkeyId = 1;
    private const uint Modifiers = 0x4000 | 0x0001 | 0x0002; // No repeat, Alt, Ctrl.
    private const uint F10 = 0x79;
    private const uint RefreshStyle = 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020;

    private readonly Window window;
    private nint Handle => window.TryGetPlatformHandle()?.Handle ?? 0;
    private bool gameMode;
    private int originalFlags;

    public WindowsOverlayMode(Window window)
    {
        this.window = window;
        Win32Properties.AddWndProcHookCallback(window, PreservePassiveStyles);
        window.Closed += (_, _) => Win32Properties.RemoveWndProcHookCallback(window, PreservePassiveStyles);
    }

    public bool SetGameMode(bool enabled)
    {
        nint handle = Handle;
        if (handle == 0)
            return false;
        if (gameMode == enabled)
            return true;

        int oldStyle = GetWindowLong(handle, ExtendedStyle);
        bool wasPassive = gameMode;
        if (enabled)
            originalFlags = oldStyle & GameFlags;
        gameMode = enabled;
        int newStyle = enabled ? oldStyle | GameFlags : (oldStyle & ~GameFlags) | originalFlags;
        if (!TrySetStyle(handle, newStyle))
        {
            gameMode = wasPassive;
            return false;
        }

        // Layered + Transparent makes Windows pass the pointer to windows in other processes.
        if (enabled && !SetLayeredWindowAttributes(handle, 0, 255, 2))
        {
            gameMode = wasPassive;
            TrySetStyle(handle, oldStyle);
            return false;
        }

        SetWindowPos(handle, 0, 0, 0, 0, 0, RefreshStyle);
        return true;
    }

    private nint PreservePassiveStyles(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
    {
        // Avalonia updates the extended style as it shows the HWND. Keep the input flags in that update.
        if (gameMode && message == StyleChanging && unchecked((int)wParam) == ExtendedStyle && lParam != 0)
        {
            int nextStyle = Marshal.ReadInt32(lParam, sizeof(int));
            Marshal.WriteInt32(lParam, sizeof(int), nextStyle | GameFlags);
        }
        return 0;
    }

    public static nint Foreground => GetForegroundWindow();

    public static bool IsForeground(Window? target) => target?.TryGetPlatformHandle()?.Handle is nint handle &&
        handle != 0 && handle == Foreground;

    public static bool Activate(nint handle, bool attachInput = false)
    {
        if (handle == 0 || !IsWindow(handle))
            return false;
        if (Foreground == handle || (SetForegroundWindow(handle) && Foreground == handle))
            return true;

        nint foreground = Foreground;
        if (!attachInput || foreground == 0 || IsHungAppWindow(foreground))
            return false;
        uint thread = GetCurrentThreadId();
        uint owner = GetWindowThreadProcessId(foreground, out _);
        if (owner == 0 || owner == thread || !AttachThreadInput(thread, owner, true))
            return false;
        try
        {
            BringWindowToTop(handle);
            SetForegroundWindow(handle);
        }
        finally
        {
            AttachThreadInput(thread, owner, false);
        }
        return Foreground == handle;
    }

    public static int? OwnerPid(nint handle) => GetWindowThreadProcessId(handle, out int pid) != 0 ? pid : null;

    public static void FilterControllerDuplicates(Window window, Func<bool> usingSdl, Func<bool, bool> recentInput)
    {
        Win32Properties.AddWndProcHookCallback(window, Filter);
        window.Closed += (_, _) => Win32Properties.RemoveWndProcHookCallback(window, Filter);

        nint Filter(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
        {
            bool keyboard = message is >= 0x0100 and <= 0x0109;
            bool mouse = message is >= 0x0200 and <= 0x020e;
            if ((!keyboard && !mouse) || hwnd != Foreground || !usingSdl())
                return 0;

            const int Injected = 2;
            if ((keyboard && (long)wParam is >= 0xc3 and <= 0xda) ||
                (recentInput(mouse) && GetCurrentInputMessageSource(out var source) && source.Origin == Injected))
                handled = true;
            return 0;
        }
    }

    private static bool TrySetStyle(nint handle, int style)
    {
        Marshal.SetLastPInvokeError(0);
        return SetWindowLong(handle, ExtendedStyle, style) != 0 || Marshal.GetLastPInvokeError() == 0;
    }

    public sealed class Hotkey : IDisposable
    {
        private readonly Window receiver = new() { Title = "BindHint hotkey", ShowInTaskbar = false, ShowActivated = false };
        private readonly nint handle;
        private readonly Action invoke;

        public Hotkey(Action invoke)
        {
            this.invoke = invoke;
            handle = receiver.TryGetPlatformHandle()?.Handle ?? 0;
            Registered = handle != 0 && RegisterHotKey(handle, HotkeyId, Modifiers, F10);
            if (Registered)
                Win32Properties.AddWndProcHookCallback(receiver, OnNativeMessage);
        }

        public bool Registered { get; }

        public void Dispose()
        {
            if (Registered)
            {
                Win32Properties.RemoveWndProcHookCallback(receiver, OnNativeMessage);
                UnregisterHotKey(handle, HotkeyId);
            }
            receiver.Close();
        }

        private nint OnNativeMessage(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
        {
            if (message == HotkeyMessage && wParam == HotkeyId)
            {
                handled = true;
                invoke();
            }
            return 0;
        }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint window, uint colorKey, byte opacity, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint thread, uint otherThread, bool attach);

    [StructLayout(LayoutKind.Sequential)]
    private struct InputMessageSource { public int Device; public int Origin; }

    [DllImport("user32.dll")]
    private static extern bool GetCurrentInputMessageSource(out InputMessageSource source);
}
