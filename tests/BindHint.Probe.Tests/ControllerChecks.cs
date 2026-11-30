using BindHint.Input;
using BindHint.Steam;

internal static class ControllerChecks
{
    public static IEnumerable<(object? Actual, object? Expected, string Scenario)> Run()
    {
        yield return (new ControllerDevice(1, 0x28de, 0x1304, "Steam Controller", "HID", "guid").IsTriton,
            true, "SDL sees the physical puck");
        yield return (new ControllerDevice(2, 0x28de, 0x11ff, "Steam Gamepad", "virtual", "guid").IsTriton,
            false, "Steam's virtual gamepad does not drive BindHint");

        var target = ControllerButtons.L4 | ControllerButtons.R4;
        var latch = new ChordLatch();
        yield return (latch.Observe(1, target, target), ChordChange.None, "attaching during a hold does not open an overlay");
        yield return (latch.Observe(1, ControllerButtons.None, target), ChordChange.None, "a neutral report arms the shortcut");
        yield return (latch.Observe(1, ControllerButtons.R4, target), ChordChange.None, "a partial chord does not trigger");
        yield return (latch.Observe(1, target | ControllerButtons.A, target), ChordChange.Pressed, "the chord triggers with unrelated buttons held");
        yield return (latch.Observe(1, target, target), ChordChange.None, "the hold does not repeat");
        yield return (latch.Observe(1, ControllerButtons.L4, target), ChordChange.Released, "releasing either member ends the preview");
        yield return (latch.Observe(1, target, target), ChordChange.Pressed, "pressing the released member starts a new hold");
        yield return (latch.Observe(2, target, target), ChordChange.Released, "another controller ends the old hold and waits for neutral");
        yield return (latch.Observe(2, target, target), ChordChange.None, "the second controller cannot complete the first controller's chord");
        latch.Observe(2, ControllerButtons.None, target);
        latch.Observe(2, ControllerButtons.L4, target);
        yield return (latch.Observe(2, target, target), ChordChange.Pressed, "either press order works");
        yield return (latch.Observe(null, null, target), ChordChange.Released, "disconnect releases the overlay");

        yield return (ControllerChord.IsAssignable(target | ControllerButtons.Guide), false, "system buttons are reserved");
        yield return (ControllerChord.IsAssignable(target), true, "paddles can be assigned");

        var layout = SteamLayout.Parse(Profile);
        var conflict = ChordConflicts.Check(layout, ControllerButtons.L4 | ControllerButtons.R4);
        yield return (conflict.Availability, ChordAvailability.Occupied, "an occupied first button makes the whole chord unsafe");
        yield return (conflict.Button, ControllerButtons.L4, "layer activator identifies the conflicting paddle");
        yield return (ChordConflicts.Check(layout, ControllerButtons.A).Availability, ChordAvailability.Occupied,
            "an action only reachable in a layer still conflicts");
        yield return (ChordConflicts.Check(layout, ControllerButtons.R4).Availability, ChordAvailability.FreeInLayout,
            "a disabled activator with no inherited binding is free");
        yield return (ChordConflicts.Check(null, ControllerButtons.R4).Availability, ChordAvailability.Unknown,
            "without a profile there is no automatic verification");
        yield return (ChordConflicts.Check(SteamLayout.Parse(Profile.Replace("Long_Press", "Unrecognized_Mode")), ControllerButtons.R4).Availability,
            ChordAvailability.Unknown, "an unrecognized activator can have unmapped dependencies");
        yield return (ChordConflicts.Check(SteamLayout.Parse(Profile.Replace("\"activators\"", "\"new_input_container\"")), ControllerButtons.R4).Availability,
            ChordAvailability.Unknown, "an unrecognized input container is not an empty binding");
        yield return (layout.Revision == SteamLayout.Parse(Profile.Replace("key_press X", "key_press Y")).Revision,
            false, "an edited profile invalidates prior verification");

        var scope = new ShortcutScope(100, layout.Revision, "puck");
        ShortcutBinding[] bindings =
        [
            new(scope, ShortcutAction.Preview, ControllerButtons.L4),
            new(scope, ShortcutAction.Preview, ControllerButtons.R4),
            new(scope, ShortcutAction.Focus, ControllerButtons.R4 | ControllerButtons.L5)
        ];
        yield return (ShortcutSelection.ResolvePreview(bindings, scope, layout, ControllerChord.Assignable),
            ControllerButtons.R4, "a verified alternative replaces a conflicting shortcut regardless of legacy focus assignments");
        yield return (ShortcutSelection.ResolvePreview(bindings, scope with { Revision = "new" }, layout, ControllerChord.Assignable),
            ControllerButtons.None, "a confirmation does not carry over to a new VDF revision");
        yield return (ShortcutSelection.ResolvePreview(bindings, scope with { DevicePath = "another" }, layout, ControllerChord.Assignable),
            ControllerButtons.None, "a confirmation does not carry over to a second device");
        yield return (ShortcutSelection.ResolvePreview([bindings[2]], scope, layout, ControllerChord.Assignable),
            ControllerButtons.None, "a legacy focus chord is not interpreted as a hold shortcut");
        yield return (ShortcutSelection.SuggestPreview(layout, ControllerButtons.Y | ControllerButtons.R4 | ControllerButtons.L4),
            ControllerButtons.R4, "suggest a free paddle ahead of other available buttons");
        yield return (ShortcutSelection.SuggestPreview(layout, ControllerButtons.L4 | ControllerButtons.A),
            ControllerButtons.None, "there is no suggestion when all supported buttons are assigned");
        yield return (ShortcutSelection.SuggestPreview(null, ControllerButtons.R4),
            ControllerButtons.None, "an unknown layout cannot supply a verified suggestion");

        var navigation = new ControllerNavigation();
        yield return (navigation.Observe(1, ControllerButtons.A, default, true, 0), ControllerCommand.None,
            "button already held on focus does not select a control");
        navigation.Observe(1, ControllerButtons.None, default, true, 10);
        yield return (navigation.Observe(1, ControllerButtons.A, default, true, 20), ControllerCommand.Accept, "A selects once");
        yield return (navigation.Observe(1, ControllerButtons.A, default, true, 600), ControllerCommand.None, "A has no repeat");
        yield return (navigation.Observe(1, ControllerButtons.None, new(0, 0.9f), true, 610), ControllerCommand.Down,
            "the left stick navigates down");
        yield return (navigation.Observe(1, ControllerButtons.None, new(0, 0.9f), true, 800), ControllerCommand.None,
            "direction repeat waits for initial delay");
        yield return (navigation.Observe(1, ControllerButtons.None, new(0, 0.9f), true, 980), ControllerCommand.Down,
            "direction repeats once after its delay");
        yield return (navigation.Observe(1, ControllerButtons.None, new(0, 0.9f), false, 1200), ControllerCommand.None,
            "losing focus stops repeats");
        yield return (navigation.Observe(1, ControllerButtons.B, default, true, 1210), ControllerCommand.None,
            "focus reentry is gated on release");
    }

    private const string Profile = """
        "controller_mappings" {
          "controller_type" "controller_triton"
          "action_layers" { "Commands" { "parent_set_name" "Default" } }
          "group" { "id" "10" "mode" "switches" "inputs" {
            "button_back_left_upper" { "activators" { "Full_Press" { "bindings" { "binding" "controller_action hold_layer 2" } } } }
          } }
          "group" { "id" "20" "mode" "four_buttons" "inputs" {
            "button_a" { "activators" { "Long_Press" { "bindings" { "binding" "key_press X, Action" } } } }
          } }
          "group" { "id" "30" "mode" "switches" "inputs" {
            "button_back_right_upper" { "disabled_activators" { "Full_Press" {} } }
          } }
          "preset" { "id" "0" "name" "Default" "group_source_bindings" { "10" "switch active" } }
          "preset" { "id" "1" "name" "Commands" "group_source_bindings" { "20" "button_diamond active" "30" "switch active" } }
        }
        """;
}
