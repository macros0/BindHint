using System.Globalization;
using BindHint.Input;

namespace BindHint.Steam;

public enum AnalogBindingKind { Movement, Up, Down, Left, Right, TriggerTravel, SoftPull, FullPull }

public readonly record struct AnalogBinding(bool IsLeft, AnalogBindingKind Kind, float Threshold, bool RequiresClick = false)
{
    public const float TriggerTravelThreshold = 0.05f;
    public const float FullPullThreshold = 0.95f;
    private const float SoftPullThreshold = 0.25f;
    private const float DefaultStickDeadzone = 0.22f;
    private const float DiagonalBoundary = 0.41421356f; // tan(22.5°), for the overlapping eight-way sectors.

    public bool IsActive(ControllerState? state)
    {
        if (state?.Buttons is not ControllerButtons buttons)
            return false;
        if (Kind is AnalogBindingKind.TriggerTravel or AnalogBindingKind.SoftPull or AnalogBindingKind.FullPull)
            return (IsLeft ? state.LeftTrigger : state.RightTrigger) >= Threshold;
        if (RequiresClick && (buttons & (IsLeft ? ControllerButtons.L3 : ControllerButtons.R3)) == 0)
            return false;

        var stick = IsLeft ? state.LeftStick : state.RightStick;
        if (stick.LengthSquared() <= Threshold * Threshold)
            return false;
        return Kind switch
        {
            AnalogBindingKind.Movement => true,
            AnalogBindingKind.Up => InSector(-stick.Y, stick.X),
            AnalogBindingKind.Down => InSector(stick.Y, stick.X),
            AnalogBindingKind.Left => InSector(-stick.X, stick.Y),
            AnalogBindingKind.Right => InSector(stick.X, stick.Y),
            _ => false
        };
    }

    private static bool InSector(float along, float across) => along > 0 && along >= Math.Abs(across) * DiagonalBoundary;

    internal static AnalogBinding? From(string source, string input, string activator, Vdf? settings)
    {
        bool direct = activator is "Full_Press" or "Regular_Press" or "Start_Press";
        if (source is "left_trigger" or "right_trigger")
        {
            bool left = source == "left_trigger";
            return (input, activator) switch
            {
                ("analog_pull", "") => new(left, AnalogBindingKind.TriggerTravel, TriggerTravelThreshold),
                ("edge", "Soft_Press") => new(left, AnalogBindingKind.SoftPull, SoftPullThreshold),
                ("edge", _) when direct => new(left, AnalogBindingKind.FullPull, FullPullThreshold),
                _ => null
            };
        }

        if (source is not ("joystick" or "left_joystick" or "right_joystick"))
            return null;
        var kind = input switch
        {
            "movement" when activator.Length == 0 => AnalogBindingKind.Movement,
            "dpad_north" or "button_y" when direct => AnalogBindingKind.Up,
            "dpad_south" or "button_a" when direct => AnalogBindingKind.Down,
            "dpad_west" or "button_x" when direct => AnalogBindingKind.Left,
            "dpad_east" or "button_b" when direct => AnalogBindingKind.Right,
            _ => (AnalogBindingKind?)null
        };
        if (kind == null)
            return null;

        float deadzone = int.TryParse(settings?.Get("deadzone_inner_radius"), NumberStyles.None, CultureInfo.InvariantCulture, out int raw)
            ? Math.Clamp(raw / 32767f, 0f, 1f) : DefaultStickDeadzone;
        return new(source != "right_joystick", kind.Value, deadzone, settings?.Get("requires_click") == "1");
    }
}
