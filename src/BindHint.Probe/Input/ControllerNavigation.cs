using System.Numerics;

namespace BindHint.Input;

public enum ControllerCommand { None, Up, Down, Left, Right, Accept, Back }

public sealed class ControllerNavigation
{
    private const ControllerButtons NavigationButtons = ControllerButtons.A | ControllerButtons.B |
        ControllerButtons.Up | ControllerButtons.Down | ControllerButtons.Left | ControllerButtons.Right;
    private uint? device;
    private bool armed;
    private ControllerButtons previous;
    private ControllerCommand direction;
    private long nextRepeat;

    public ControllerCommand Observe(uint? id, ControllerButtons? buttons, Vector2 stick, bool focused, long now)
    {
        if (id != device || !focused || !buttons.HasValue)
        {
            device = id;
            armed = false;
            previous = ControllerButtons.None;
            direction = ControllerCommand.None;
        }
        if (id == null || !focused || buttons is not ControllerButtons pressed)
            return ControllerCommand.None;

        pressed &= NavigationButtons;
        if (!armed)
        {
            armed = pressed == 0 && Math.Max(Math.Abs(stick.X), Math.Abs(stick.Y)) < 0.35f;
            return ControllerCommand.None;
        }

        ControllerButtons rising = pressed & ~previous;
        previous = pressed;
        if ((rising & ControllerButtons.B) != 0)
            return ControllerCommand.Back;
        if ((rising & ControllerButtons.A) != 0)
            return ControllerCommand.Accept;

        var next = GetDirection(pressed, stick, direction == ControllerCommand.None ? 0.55f : 0.35f);
        if (next != direction)
        {
            direction = next;
            nextRepeat = now + 350;
            return next;
        }
        if (next == ControllerCommand.None || now < nextRepeat)
            return ControllerCommand.None;
        nextRepeat = now + 95;
        return next;
    }

    private static ControllerCommand GetDirection(ControllerButtons buttons, Vector2 stick, float threshold)
    {
        if ((buttons & ControllerButtons.Up) != 0) return ControllerCommand.Up;
        if ((buttons & ControllerButtons.Down) != 0) return ControllerCommand.Down;
        if ((buttons & ControllerButtons.Left) != 0) return ControllerCommand.Left;
        if ((buttons & ControllerButtons.Right) != 0) return ControllerCommand.Right;
        float x = Math.Abs(stick.X), y = Math.Abs(stick.Y);
        if (Math.Max(x, y) < threshold)
            return ControllerCommand.None;
        if (x > y)
            return stick.X < 0 ? ControllerCommand.Left : ControllerCommand.Right;
        return stick.Y < 0 ? ControllerCommand.Up : ControllerCommand.Down;
    }
}
