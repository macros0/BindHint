using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace BindHint.Steam;

public sealed record InputHint(string Source, string Input, string Activator, string Text)
{
    public AnalogBinding? Analog { get; init; }
    public DesktopBinding? DesktopInput { get; init; }
}
public sealed record LayoutView(string Name, IReadOnlyList<InputHint> Bindings);

public sealed class SteamLayout
{
    private readonly LayoutView? baseView;
    private readonly LayoutView? heldView;

    private SteamLayout(Vdf root, string revision)
    {
        Revision = revision;
        ConflictIndex = new ChordConflicts(root);
        ControllerType = root.Get("controller_type") ?? "";
        Title = root.Get("title") ?? "Unnamed Steam layout";
        if (Title.StartsWith('#'))
            Title = root.Child("localization")?.Child("english")?.Get(Title[1..]) ?? Title;

        var groups = new Dictionary<string, Vdf>();
        foreach (Vdf group in root.Blocks("group"))
        {
            if (group.Get("id") is string id)
                groups[id] = group;
        }

        Vdf[] presets = root.Blocks("preset").ToArray();
        Vdf[] basePresets = presets
            .Where(preset => root.Child("action_layers")?.Child(preset.Get("name") ?? "") == null)
            .ToArray();
        if (basePresets.Length != 1)
            return;

        Vdf basePreset = basePresets[0];
        string baseName = basePreset.Get("name") ?? "Default";
        var baseGroups = ResolveGroups(basePreset, groups);
        var actions = baseGroups.SelectMany(group => ReadBindings(group, null).Values)
            .SelectMany(binding => binding.Commands.Select(command => (Binding: binding, Command: command)))
            .Where(item => IsControllerAction(item.Command))
            .ToArray();

        if (actions.Length == 0 && presets.Length == 1 && (root.Child("action_layers")?.Entries.Count ?? 0) == 0)
        {
            baseView = MakeView(root.Child("actions")?.Child(baseName)?.Get("title") ?? baseName, baseGroups, []);
            heldView = baseView;
            return;
        }

        if (actions.Length != 1 || actions[0].Binding.Input != "button_back_left_upper" ||
            actions[0].Binding.Activator != "Full_Press" ||
            !TryHoldTarget(actions[0].Command, out int layerId))
            return;

        Vdf? held = presets.FirstOrDefault(p => p.Get("id") == layerId.ToString(CultureInfo.InvariantCulture));
        if (held?.Get("name") is not string layerName ||
            root.Child("action_layers")?.Child(layerName) is not Vdf layerInfo ||
            layerInfo.Get("parent_set_name") != baseName)
            return;

        var heldGroups = ResolveGroups(held, groups);
        if (heldGroups.SelectMany(group => ReadBindings(group, null).Values)
            .SelectMany(binding => binding.Commands).Any(IsControllerAction))
            return;

        string heldTitle = layerInfo.Get("title") ?? layerName;
        baseView = MakeView(root.Child("actions")?.Child(baseName)?.Get("title") ?? baseName, baseGroups, [], heldTitle);
        heldView = MakeView(heldTitle, baseGroups, heldGroups, heldTitle);
    }

    public string Title { get; }
    public string ControllerType { get; }
    public string Revision { get; }
    public bool UsesGyro => ConflictIndex.UsesGyro;
    internal ChordConflicts ConflictIndex { get; }
    public LayoutView? View(bool l4Held) => l4Held ? heldView : baseView;

    public static SteamLayout Parse(string profile)
    {
        Vdf root = Vdf.Parse(profile).Child("controller_mappings")
            ?? throw new InvalidDataException("Steam profile has no controller_mappings block.");
        return new SteamLayout(root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profile))));
    }

    private static bool TryHoldTarget(string command, out int id)
    {
        id = 0;
        var words = command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 3 || !words[1].Equals("hold_layer", StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(words[2], NumberStyles.None, CultureInfo.InvariantCulture, out int target) || target <= 0)
            return false;
        // Steam's controller_action target is one-based. The stored preset ID is zero-based.
        id = target - 1;
        return true;
    }

    private static bool IsControllerAction(string command) =>
        command.StartsWith("controller_action ", StringComparison.OrdinalIgnoreCase);

    private static List<Group> ResolveGroups(Vdf preset, Dictionary<string, Vdf> definitions)
    {
        var result = new List<Group>();
        foreach (var entry in preset.Child("group_source_bindings")?.Entries ?? [])
        {
            if (entry.Value?.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var source, var state] ||
                !definitions.TryGetValue(entry.Key, out Vdf? definition))
                continue;
            result.Add(new(source, state == "active", definition));
        }
        return result;
    }

    private static LayoutView MakeView(string name, List<Group> baseGroups, List<Group> layers, string? heldLayer = null)
    {
        var sources = new Dictionary<string, (Group Group, Dictionary<(string, string), Binding> Bindings, Vdf? Settings)>();
        foreach (Group group in baseGroups.Where(g => g.Active))
            sources[group.Source] = (group, ReadBindings(group, null), group.Definition.Child("settings"));

        foreach (Group group in layers)
        {
            if (!group.Active)
            {
                if (sources.TryGetValue(group.Source, out var existing) && existing.Group.Definition == group.Definition)
                    sources.Remove(group.Source);
                continue;
            }

            sources.TryGetValue(group.Source, out var inherited);
            bool sameMode = inherited.Group?.Definition.Get("mode") == group.Definition.Get("mode");
            var settings = group.Definition.Child("settings");
            if (sameMode && inherited.Settings != null)
            {
                var merged = new Vdf();
                merged.Entries.AddRange(settings?.Entries ?? []);
                merged.Entries.AddRange(inherited.Settings.Entries.Where(entry => settings?.Get(entry.Key) == null));
                settings = merged;
            }
            sources[group.Source] = (group, ReadBindings(group, sameMode ? inherited.Bindings : null), settings);
        }

        var hints = new List<InputHint>();
        foreach (var (source, entry) in sources)
        {
            string? mode = entry.Group.Definition.Get("mode");
            string? motion = mode switch
            {
                "absolute_mouse" or "mouse_region" => "Позиция указателя",
                "relative_mouse" or "joystick_mouse" or "gyro_to_mouse" => "Движение указателя",
                "mouse_joystick" or "joystick_move" or "gyro_to_joystick" => "Виртуальный стик",
                "joystick_camera" => "Виртуальный стик камеры",
                _ => null
            };
            if (motion != null)
                hints.Add(new(source, "movement", "", motion)
                {
                    Analog = AnalogBinding.From(source, "movement", "", entry.Settings),
                    DesktopInput = mode is "absolute_mouse" or "mouse_region" or "relative_mouse" or "joystick_mouse" or "gyro_to_mouse"
                        ? DesktopBinding.Pointer : null
                });
            if (mode == "trigger")
            {
                string? output = entry.Settings?.Get("output_trigger");
                if (output is "1" or "2")
                    hints.Add(new(source, "analog_pull", "", output == "1" ? "Левый курок XInput" : "Правый курок XInput")
                    {
                        Analog = AnalogBinding.From(source, "analog_pull", "", entry.Settings)
                    });
            }
            hints.AddRange(entry.Bindings.Values.SelectMany(binding => ToHints(source, binding, heldLayer, entry.Settings)));
        }
        return new LayoutView(name, hints);
    }

    private static Dictionary<(string, string), Binding> ReadBindings(Group group, Dictionary<(string, string), Binding>? inherited)
    {
        var bindings = inherited ?? new();
        if (!group.Active)
            return bindings;

        foreach (VdfEntry input in group.Definition.Child("inputs")?.Entries ?? [])
        {
            foreach (VdfEntry disabled in input.Block?.Child("disabled_activators")?.Entries ?? [])
                bindings.Remove((input.Key, disabled.Key));

            foreach (VdfEntry activator in input.Block?.Child("activators")?.Entries ?? [])
            {
                var commands = (activator.Block?.Child("bindings")?.Entries ?? [])
                    .Where(entry => entry.Key == "binding" && !string.IsNullOrWhiteSpace(entry.Value))
                    .Select(entry => entry.Value!.Split(',', 3, StringSplitOptions.TrimEntries))
                    .ToArray();
                if (commands.Length > 0)
                    bindings[(input.Key, activator.Key)] = new(input.Key, activator.Key, commands);
            }
        }
        return bindings;
    }

    private static IEnumerable<InputHint> ToHints(string source, Binding binding, string? heldLayer, Vdf? settings)
    {
        if (heldLayer != null && binding.Commands.Any(command => IsControllerAction(command) && TryHoldTarget(command, out _)))
            yield return new(source, binding.Input, binding.Activator, $"Удерживать слой {heldLayer}");

        var visibleCommands = binding.Parts.Where(parts => !IsControllerAction(parts[0]));
        foreach (var labelGroup in visibleCommands.GroupBy(parts => parts.Length > 1 ? parts[1] : ""))
        {
            var commands = labelGroup.Select(parts => parts[0]).ToArray();
            string command = string.Join("+", commands.Select(FormatCommand).Distinct());
            string text = labelGroup.Key.Length == 0 ? command : $"{labelGroup.Key} ({command})";
            yield return new(source, binding.Input, binding.Activator, text)
            {
                Analog = AnalogBinding.From(source, binding.Input, binding.Activator, settings),
                DesktopInput = DesktopBinding.From(commands)
            };
        }
    }

    private static string FormatCommand(string command)
    {
        if (command.StartsWith("key_press ", StringComparison.OrdinalIgnoreCase))
        {
            return command[10..] switch
            {
                "LEFT_CONTROL" or "RIGHT_CONTROL" => "Ctrl",
                "LEFT_SHIFT" or "RIGHT_SHIFT" => "Shift",
                "LEFT_ALT" or "RIGHT_ALT" => "Alt",
                "SPACE" => "Space",
                "EQUALS" => "=",
                "DASH" => "−",
                "UP_ARROW" => "↑",
                "DOWN_ARROW" => "↓",
                "LEFT_ARROW" => "←",
                "RIGHT_ARROW" => "→",
                var key => key
            };
        }
        if (command.StartsWith("mouse_button ", StringComparison.OrdinalIgnoreCase))
        {
            return command[13..] switch
            {
                "LEFT" => "LMB",
                "RIGHT" => "RMB",
                "MIDDLE" => "MMB",
                var button => $"Mouse {button}"
            };
        }
        if (command.StartsWith("mouse_wheel ", StringComparison.OrdinalIgnoreCase))
        {
            return command[12..] switch
            {
                "SCROLL_UP" => "Wheel up",
                "SCROLL_DOWN" => "Wheel down",
                var wheel => $"Wheel {wheel}"
            };
        }
        return command.StartsWith("xinput_button ", StringComparison.OrdinalIgnoreCase) ? command[14..] : command;
    }

    private sealed record Group(string Source, bool Active, Vdf Definition);

    private sealed record Binding(string Input, string Activator, string[][] Parts)
    {
        public IEnumerable<string> Commands => Parts.Select(parts => parts[0]);
    }
}
