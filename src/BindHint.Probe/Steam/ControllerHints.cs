using BindHint.Input;

namespace BindHint.Steam;

public enum ControlSection
{
    FaceButtons,
    OtherButtons,
    Sticks,
    Trackpads,
    Gyro,
    All
}

public sealed record ControllerHint(ControlSection Section, string Name, string Detail, string Text)
{
    public ControllerButtons PressButton { get; init; }
    public AnalogBinding? Analog { get; init; }
    public DesktopBinding? DesktopInput { get; init; }
}

public static class ControllerHints
{
    public static IReadOnlyList<ControllerHint> Describe(LayoutView view) => view.Bindings
        .Select(DescribeInput)
        .OrderBy(hint => hint.Section)
        .ThenBy(hint => hint.Section == ControlSection.FaceButtons ? "ABXY".IndexOf(hint.Name, StringComparison.Ordinal) : 0)
        .ToArray();

    private static ControllerHint DescribeInput(InputHint hint)
    {
        var (section, name) = hint.Source switch
        {
            "button_diamond" => (ControlSection.FaceButtons, FaceButton(hint.Input)),
            "switch" => (ControlSection.OtherButtons, SwitchName(hint.Input)),
            "left_trigger" => (ControlSection.OtherButtons, "L2"),
            "right_trigger" => (ControlSection.OtherButtons, "R2"),
            "dpad" => (ControlSection.Sticks, $"Крестовина {Direction(hint.Input) ?? hint.Input}"),
            "joystick" or "left_joystick" => (ControlSection.Sticks, "Левый стик"),
            "right_joystick" => (ControlSection.Sticks, "Правый стик"),
            "left_trackpad" => (ControlSection.Trackpads, "Левый трекпад"),
            "right_trackpad" => (ControlSection.Trackpads, "Правый трекпад"),
            "gyro" => (ControlSection.Gyro, "Гироскоп"),
            "left_grip" => (ControlSection.OtherButtons, "Левый Grip Sense"),
            "right_grip" => (ControlSection.OtherButtons, "Правый Grip Sense"),
            _ => (ControlSection.All, hint.Source)
        };

        string context = hint.Source switch
        {
            "switch" when hint.Input is "left_grip_touch" or "right_grip_touch" or
                "button_back_left_touch" or "button_back_right_touch" or "left_joystick_touch" or "right_joystick_touch" => "касание",
            "button_diamond" or "dpad" or "switch" => "",
            _ => InputDetail(hint.Input)
        };
        string press = PressDetail(hint.Activator);
        if (hint.Input == "edge" && press.Length == 0)
            press = "полное нажатие";
        if (hint.Input == "click" && press.Length > 0)
            context = "";

        string detail = context.Length == 0 ? press : press.Length == 0 ? context : $"{context} · {press}";
        return new ControllerHint(section, name, detail, hint.Text)
        {
            PressButton = PressButtonFor(hint), Analog = hint.Analog, DesktopInput = hint.DesktopInput
        };
    }

    private static ControllerButtons PressButtonFor(InputHint hint)
    {
        if (hint.Activator is not ("Full_Press" or "Regular_Press" or "Start_Press"))
            return ControllerButtons.None;

        return hint.Source switch
        {
            "button_diamond" or "dpad" or "switch" => ChordConflicts.ButtonFor(hint.Source, hint.Input),
            "left_trackpad" or "right_trackpad" when hint.Input == "click" => ChordConflicts.ButtonFor(hint.Source, hint.Input),
            "joystick" or "left_joystick" or "right_joystick" when hint.Input is "click" or "button_joystick" =>
                ChordConflicts.ButtonFor(hint.Source, hint.Input),
            _ => ControllerButtons.None
        };
    }

    private static string InputDetail(string input)
    {
        if (input.StartsWith("touch_menu_button_", StringComparison.Ordinal))
            return $"пункт {input[18..]}";
        return input switch
        {
            "movement" => "движение",
            "analog_pull" => "аналоговый ход",
            "click" => "нажатие",
            "edge" => "",
            "touch" => "касание",
            "pressure" => "давление",
            "scroll_clockwise" => "по часовой",
            "scroll_counterclockwise" => "против часовой",
            _ => Direction(input) ?? input
        };
    }

    private static string PressDetail(string activator) => activator switch
    {
        "" or "Full_Press" or "Regular_Press" => "",
        "Soft_Press" => "мягкое нажатие",
        "Long_Press" => "долгое нажатие",
        "Double_Press" => "двойное нажатие",
        "Start_Press" => "при нажатии",
        "Release_Press" => "при отпускании",
        _ => activator
    };

    private static string FaceButton(string input) => input switch
    {
        "button_a" or "dpad_south" => "A",
        "button_b" or "dpad_east" => "B",
        "button_x" or "dpad_west" => "X",
        "button_y" or "dpad_north" => "Y",
        _ => input
    };

    private static string? Direction(string input) => input switch
    {
        "button_a" or "dpad_south" => "↓",
        "button_b" or "dpad_east" => "→",
        "button_x" or "dpad_west" => "←",
        "button_y" or "dpad_north" => "↑",
        _ => null
    };

    private static string SwitchName(string input) => input switch
    {
        "button_escape" => "View",
        "button_menu" => "Menu",
        "left_bumper" => "L1",
        "right_bumper" => "R1",
        "button_back_left_upper" => "L4",
        "button_back_right_upper" => "R4",
        "button_back_left" => "L5",
        "button_back_right" => "R5",
        "button_steam" => "Steam",
        "button_qam" => "Быстрый доступ",
        "left_grip_touch" or "button_back_left_touch" => "Левый Grip Sense",
        "right_grip_touch" or "button_back_right_touch" => "Правый Grip Sense",
        "left_joystick_touch" => "Левый стик",
        "right_joystick_touch" => "Правый стик",
        _ => input
    };
}
