using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]

namespace BindHint.Input;

internal static class Sdl3Native
{
    private const string Library = "SDL3";
    public const uint InitGamepad = 0x2000;
    public const uint AxisMotion = 0x650, ButtonDown = 0x651, ButtonUp = 0x652, Added = 0x653, Removed = 0x654,
        Remapped = 0x655, TouchDown = 0x656, TouchUp = 0x658, SensorUpdate = 0x659, UpdateComplete = 0x65a;
    public const int Accelerometer = 1, Gyro = 2;

    // SDL_Event is a 128-byte union. Offsets are from SDL_events.h in SDL 3.4.18.
    [StructLayout(LayoutKind.Explicit, Size = 128)]
    public struct Event
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(16)] public uint Id;
        [FieldOffset(20)] public byte Button;
        [FieldOffset(20)] public int Sensor;
        [FieldOffset(24)] public float X;
        [FieldOffset(28)] public float Y;
        [FieldOffset(32)] public float Z;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Guid16 { public ulong First, Second; }

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_GetVersion();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_SetHint([MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_Init(uint flags);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_Quit();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_GetError();

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_PollEvent(out Event input);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_GetGamepads(out int count);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_free(nint address);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern ushort SDL_GetGamepadVendorForID(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern ushort SDL_GetGamepadProductForID(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_GetGamepadNameForID(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_GetGamepadPathForID(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern Guid16 SDL_GetGamepadGUIDForID(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_GUIDToString(Guid16 guid, [Out] byte[] buffer, int length);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint SDL_OpenGamepad(uint id);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern void SDL_CloseGamepad(nint gamepad);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_GamepadConnected(nint gamepad);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_GamepadHasButton(nint gamepad, int button);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_GetGamepadButton(nint gamepad, int button);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern short SDL_GetGamepadAxis(nint gamepad, int axis);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern int SDL_GetNumGamepadTouchpads(nint gamepad);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_GetGamepadTouchpadFinger(nint gamepad, int pad, int finger, out byte down,
        out float x, out float y, out float pressure);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_GamepadHasSensor(nint gamepad, int sensor);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    public static extern byte SDL_SetGamepadSensorEnabled(nint gamepad, int sensor, byte enabled);
}
