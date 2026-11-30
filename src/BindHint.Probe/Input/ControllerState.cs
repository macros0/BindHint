using System.Numerics;

namespace BindHint.Input;

// Positions in SDL_GamepadButton from SDL 3.4.18, using the Triton mapping.
[Flags]
public enum ControllerButtons : uint
{
    None = 0,
    A = 1u << 0, B = 1u << 1, X = 1u << 2, Y = 1u << 3,
    View = 1u << 4, Guide = 1u << 5, Menu = 1u << 6,
    L3 = 1u << 7, R3 = 1u << 8, L1 = 1u << 9, R1 = 1u << 10,
    Up = 1u << 11, Down = 1u << 12, Left = 1u << 13, Right = 1u << 14,
    QuickAccess = 1u << 15, R4 = 1u << 16, L4 = 1u << 17, R5 = 1u << 18, L5 = 1u << 19,
    LeftPad = 1u << 20, RightPad = 1u << 21,
    RightStickTouch = 1u << 22, LeftStickTouch = 1u << 23,
    RightGripTouch = 1u << 24, LeftGripTouch = 1u << 25
}

public sealed record ControllerDevice(uint Id, ushort Vendor, ushort Product, string Name, string Path, string Guid)
{
    public bool IsTriton => Vendor == 0x28de && Product is 0x1302 or 0x1303 or 0x1304;
    public string Description => $"{Name} ({Vendor:X4}:{Product:X4}, #{Id})";
}

public readonly record struct TouchReading(bool Touched, Vector2 Position, float Pressure);

public enum MotionStatus { Unsupported, Off, Waiting, Available, Error, Blocked }

public sealed record ControllerState(ControllerDevice Device, ControllerButtons? Buttons,
    ControllerButtons AvailableButtons, Vector2 LeftStick, Vector2 RightStick, float LeftTrigger, float RightTrigger,
    TouchReading? LeftPad, TouchReading? RightPad, MotionStatus Motion, Vector3? Gyro, Vector3? Accelerometer);
