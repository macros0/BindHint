using BindHint.Input;

namespace BindHint.Steam;

public sealed class BindingPressHighlight
{
    private LayoutView? layout;
    private ControllerButtons? previous;
    private ControllerButtons held;
    private ControllerButtons recent;
    private long recentUntil;

    public ControllerButtons Observe(LayoutView? view, ControllerButtons? buttons, long now)
    {
        if (!ReferenceEquals(view, layout) || !buttons.HasValue)
        {
            layout = view;
            held = recent = ControllerButtons.None;
        }

        if (buttons is ControllerButtons down && previous is ControllerButtons before && view != null)
        {
            var pressed = down & ~before;
            held = (held & down) | pressed;
            if (pressed != 0)
            {
                recent = pressed;
                recentUntil = now + 350;
            }
        }

        previous = buttons;
        return held | (now < recentUntil ? recent : ControllerButtons.None);
    }
}
