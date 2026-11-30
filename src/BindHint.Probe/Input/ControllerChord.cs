using System.Numerics;

namespace BindHint.Input;

public static class ControllerChord
{
    public const ControllerButtons Assignable = (ControllerButtons)((1u << 22) - 1)
        & ~(ControllerButtons.Guide | ControllerButtons.QuickAccess);

    public static bool IsAssignable(ControllerButtons buttons) =>
        (buttons & ~Assignable) == 0 && BitOperations.PopCount((uint)buttons) is >= 1 and <= 3;

    public static IEnumerable<ControllerButtons> Members(ControllerButtons buttons) =>
        Enum.GetValues<ControllerButtons>().Where(button => button != 0 && (buttons & button) != 0);

    public static string Label(ControllerButtons buttons) => string.Join(" + ", Members(buttons).Select(button => button switch
    {
        ControllerButtons.Up => "↑", ControllerButtons.Down => "↓",
        ControllerButtons.Left => "←", ControllerButtons.Right => "→",
        ControllerButtons.LeftPad => "L Pad", ControllerButtons.RightPad => "R Pad",
        _ => button.ToString()
    }));
}

public enum ChordChange { None, Pressed, Released }

public sealed class ChordLatch
{
    private uint? device;
    private ControllerButtons chord;
    private bool armed;
    private bool held;

    public ChordChange Observe(uint? id, ControllerButtons? pressed, ControllerButtons target)
    {
        bool wasHeld = held;
        if (id != device || target != chord || !pressed.HasValue)
        {
            device = id;
            chord = target;
            armed = held = false;
        }

        if (id.HasValue && pressed is ControllerButtons buttons && target != 0)
        {
            armed |= (buttons & target) == 0;
            held = armed && (buttons & target) == target;
        }

        if (held == wasHeld)
            return ChordChange.None;
        return held ? ChordChange.Pressed : ChordChange.Released;
    }
}
