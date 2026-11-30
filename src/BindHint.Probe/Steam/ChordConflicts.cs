using BindHint.Input;

namespace BindHint.Steam;

public enum ChordAvailability { Unknown, FreeInLayout, Occupied }

public sealed record ChordConflict(ChordAvailability Availability, ControllerButtons Button = ControllerButtons.None,
    string? Layer = null, string? Action = null);

public sealed class ChordConflicts
{
    private static readonly HashSet<string> Activators = new(StringComparer.OrdinalIgnoreCase)
    {
        "Full_Press", "Regular_Press", "Soft_Press", "Long_Press", "Double_Press", "Start_Press", "Release_Press", "Chorded_Press"
    };
    private static readonly HashSet<string> AnalogSources = new(StringComparer.OrdinalIgnoreCase)
    {
        "left_trigger", "right_trigger", "gyro", "left_grip", "right_grip"
    };

    private readonly Dictionary<ControllerButtons, ChordConflict> occupied = [];
    private bool incomplete;

    internal ChordConflicts(Vdf root)
    {
        var groups = new Dictionary<string, Vdf>();
        foreach (Vdf group in root.Blocks("group"))
            if (group.Get("id") is not string id || !groups.TryAdd(id, group))
                incomplete = true;

        var presets = root.Blocks("preset").ToArray();
        incomplete |= presets.Length == 0;
        foreach (Vdf preset in presets)
        {
            string name = preset.Get("name") ?? "Default";
            string layer = root.Child("action_layers")?.Child(name)?.Get("title") ?? name;
            if (preset.Child("group_source_bindings") is not Vdf sources)
            {
                incomplete = true;
                continue;
            }

            foreach (var entry in sources.Entries)
            {
                if (entry.Value?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var source, var active] ||
                    active is not ("active" or "inactive") || !groups.TryGetValue(entry.Key, out var group))
                {
                    incomplete = true;
                    continue;
                }
                if (active == "active")
                    ReadGroup(source, layer, group);
            }
        }
    }

    public bool UsesGyro { get; private set; }

    public static ChordConflict Check(SteamLayout? layout, ControllerButtons chord)
    {
        if (layout?.ControllerType != "controller_triton" || !ControllerChord.IsAssignable(chord))
            return new(ChordAvailability.Unknown);
        var index = layout.ConflictIndex;
        foreach (var button in ControllerChord.Members(chord))
            if (index.occupied.TryGetValue(button, out var conflict))
                return conflict;
        return new(index.incomplete ? ChordAvailability.Unknown : ChordAvailability.FreeInLayout);
    }

    private void ReadGroup(string source, string layer, Vdf group)
    {
        string? mode = group.Get("mode");
        UsesGyro |= source == "gyro" && mode is not (null or "none" or "disabled");
        var padClick = source switch
        {
            "left_trackpad" => ControllerButtons.LeftPad,
            "right_trackpad" => ControllerButtons.RightPad,
            _ => ControllerButtons.None
        };
        // Clicking a pad also touches it. These modes act on touch/motion, before a click.
        if (padClick != 0 && mode is not (null or "none" or "disabled"))
            Occupy(padClick, layer, mode);

        MarkDependencies(group.Child("settings"), layer, mode ?? source);
        foreach (var input in group.Child("inputs")?.Entries ?? [])
        {
            if (input.Block == null)
            {
                incomplete = true;
                continue;
            }
            incomplete |= input.Block.Entries.Any(entry => entry.Key is not ("activators" or "disabled_activators"));
            foreach (var activator in input.Block.Child("activators")?.Entries ?? [])
            {
                var bindings = activator.Block?.Child("bindings")?.Entries
                    .Where(item => item.Key == "binding" && !string.IsNullOrWhiteSpace(item.Value)).ToArray() ?? [];
                if (bindings.Length == 0)
                {
                    incomplete |= activator.Block == null || activator.Block.Child("bindings")?.Entries.Count > 0;
                    continue;
                }

                var button = ButtonFor(source, input.Key);
                string action = string.Join(" + ", bindings.Select(item => DescribeAction(item.Value!)).Distinct());
                incomplete |= !Activators.Contains(activator.Key) || (button == 0 && !IsAnalogInput(source, input.Key));
                if (button != 0)
                    Occupy(button, layer, action);
                bool foundChord = MarkDependencies(activator.Block!.Child("settings"), layer, action);
                incomplete |= activator.Key.Equals("Chorded_Press", StringComparison.OrdinalIgnoreCase) && !foundChord;
            }
        }
    }

    private bool MarkDependencies(Vdf? settings, string layer, string action)
    {
        bool found = false;
        foreach (var setting in settings?.Entries ?? [])
        {
            if (!setting.Key.Contains("chord", StringComparison.OrdinalIgnoreCase) &&
                !setting.Key.Contains("modshift", StringComparison.OrdinalIgnoreCase) &&
                !setting.Key.Contains("activation_button", StringComparison.OrdinalIgnoreCase) &&
                !setting.Key.Contains("mode_shift", StringComparison.OrdinalIgnoreCase))
                continue;
            var button = ButtonFor("switch", setting.Value ?? "");
            if (button == 0 && setting.Value is string value)
                button = ButtonFor("button_diamond", value);
            if (button == 0)
                incomplete = true;
            else
            {
                Occupy(button, layer, action);
                found = true;
            }
        }
        return found;
    }

    private void Occupy(ControllerButtons button, string layer, string action) =>
        occupied.TryAdd(button, new(ChordAvailability.Occupied, button, layer, action));

    private static string DescribeAction(string binding)
    {
        string[] parts = binding.Split(',', 3, StringSplitOptions.TrimEntries);
        return parts is [_, { Length: > 0 }, ..] ? parts[1] : parts[0];
    }

    private static bool IsAnalogInput(string source, string input) => AnalogSources.Contains(source) || source switch
    {
        "switch" => input is "left_joystick_touch" or "right_joystick_touch" or "left_grip_touch" or "right_grip_touch"
            or "button_back_left_touch" or "button_back_right_touch",
        "joystick" or "left_joystick" or "right_joystick" => input is "movement" or "dpad_north" or "dpad_south" or "dpad_east" or "dpad_west",
        _ => false
    };

    internal static ControllerButtons ButtonFor(string source, string input) => (source, input) switch
    {
        ("button_diamond", "button_a" or "dpad_south") => ControllerButtons.A,
        ("button_diamond", "button_b" or "dpad_east") => ControllerButtons.B,
        ("button_diamond", "button_x" or "dpad_west") => ControllerButtons.X,
        ("button_diamond", "button_y" or "dpad_north") => ControllerButtons.Y,
        ("dpad", "button_y" or "dpad_north" or "dpad_up") => ControllerButtons.Up,
        ("dpad", "button_a" or "dpad_south" or "dpad_down") => ControllerButtons.Down,
        ("dpad", "button_x" or "dpad_west" or "dpad_left") => ControllerButtons.Left,
        ("dpad", "button_b" or "dpad_east" or "dpad_right") => ControllerButtons.Right,
        ("switch", "button_escape" or "button_back") => ControllerButtons.View,
        ("switch", "button_menu" or "button_start") => ControllerButtons.Menu,
        ("switch", "button_steam") => ControllerButtons.Guide,
        ("switch", "button_qam") => ControllerButtons.QuickAccess,
        ("switch", "left_bumper" or "button_left_bumper") => ControllerButtons.L1,
        ("switch", "right_bumper" or "button_right_bumper") => ControllerButtons.R1,
        ("switch", "button_back_left_upper") => ControllerButtons.L4,
        ("switch", "button_back_right_upper") => ControllerButtons.R4,
        ("switch", "button_back_left") => ControllerButtons.L5,
        ("switch", "button_back_right") => ControllerButtons.R5,
        ("switch", "button_left_joystick" or "left_joystick_click") => ControllerButtons.L3,
        ("switch", "button_right_joystick" or "right_joystick_click") => ControllerButtons.R3,
        ("joystick" or "left_joystick", "click" or "touch" or "button_joystick") => ControllerButtons.L3,
        ("right_joystick", "click" or "touch" or "button_joystick") => ControllerButtons.R3,
        ("left_trackpad", _) => ControllerButtons.LeftPad,
        ("right_trackpad", _) => ControllerButtons.RightPad,
        _ => ControllerButtons.None
    };
}
