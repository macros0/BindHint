using BindHint.Input;
using BindHint.Steam;

internal static class SteamProfileChecks
{
    internal static IEnumerable<(object? Actual, object? Expected, string Scenario)> Run()
    {
        var running = SteamGameLog.Read(
        [
            "[2026-01-01 12:00:00] AppID 55 adding PID 3 as a tracked process",
            "[2026-01-01 12:00:01] Client version: 42",
            "[2026-01-01 12:00:02] AppID 100 adding PID 7 as a tracked process",
            "[2026-01-01 12:00:03] AppID 100 adding PID 8 as a tracked process",
            "[2026-01-01 12:00:04] AppID 100 no longer tracking PID 7, exit code 0",
            "[2026-01-01 12:00:05] AppID 200 adding PID 9 as a tracked process"
        ]);
        yield return (SteamGameLog.ChooseGame(running, 8), 100L, "active window belongs to first game");
        yield return (SteamGameLog.ChooseGame(running, 9), 200L, "active window belongs to second game");
        yield return (SteamGameLog.ChooseGame(running, 3), null, "old client session ignored");
        yield return (SteamGameLog.ChooseGame(running, 7), null, "finished process ignored");
        SteamGameLog.Apply(running, ["[2026-01-01 12:00:06] Remove 200 from running list"]);
        yield return (SteamGameLog.ChooseGame(running, null), 100L, "sole running game is selected");
        SteamGameLog.Apply(running, ["[2026-01-01 12:00:07] AppID 100 no longer tracking PID 8, exit code 0"]);
        yield return (SteamGameLog.ChooseGame(running, null), null, "game disappears when last process exits");

        string config = Path.GetFullPath("cfg");
        string edited = Path.Combine(config, "edited layout.vdf");
        string other = Path.Combine(config, "other.vdf");
        var choices = SteamLayoutLog.Read(
        [
            $"[time] Loaded Config for Local Selection Path for App ID 100, Controller 3: {Path.Combine(config, "original_legacy.bin")}",
            $"[time] Loaded Config for Local Override Path for App ID 100, Controller 3: {edited}",
            $"[time] Loaded Config for Last Resort Path for App ID 769, Controller 3: {Path.Combine(config, "ui.vdf")}",
            $"[time] Loaded Config for Local Selection Path for App ID 100, Controller 4: {other}"
        ]);
        yield return (choices[(100, 3)], edited, "later controller profile replaces earlier one");
        yield return (choices[(100, 4)], other, "each controller has its own selection");

        var layout = SteamLayout.Parse(Profile);
        yield return (layout.Title, "Example \"profile\"", "escaped quotes in profile title");
        yield return (layout.ControllerType, "controller_triton", "physical controller layout type");
        yield return (layout.View(false)?.Name, "Default", "base action set name");
        yield return (Hint(layout.View(false), "button_b"), "Delete (X)", "base button action with label");
        yield return (Hint(layout.View(false), "button_a"), "LMB", "unlabelled mouse button");
        yield return (layout.View(false)?.Bindings.Single(binding =>
            binding.Source == "dpad" && binding.Input == "button_b").Text,
            "Other surface (J)", "same input name on the d-pad stays distinct");
        yield return (layout.View(true)?.Name, "Alt. Commands", "L4 layer display title comes from the file");
        yield return (Hint(layout.View(true), "button_b"), "Undo (Ctrl+Z)", "repeated binding keys form a chord");
        yield return (Entry(layout.View(true), "B").PressButton, ControllerButtons.B,
            "ordinary gameplay chords can highlight the configured output");
        yield return (Hint(layout.View(true), "button_a"), "LMB", "unchanged button is inherited");
        yield return (Hint(layout.View(true), "button_y"), null, "disabled input is removed");
        yield return (Entry(layout.View(false), "L4").Text, "Удерживать слой Alt. Commands",
            "the layer control is shown alongside other buttons");
        yield return (Entry(layout.View(true), "L4").Text, "Удерживать слой Alt. Commands",
            "the layer control remains visible while held");
        yield return (Entry(layout.View(false), "Крестовина →").Section, ControlSection.Sticks,
            "d-pad face-style bindings retain their physical direction");
        yield return (Entry(layout.View(false), "R2", "мягкое нажатие").Text, "RMB",
            "soft trigger pull is named");
        yield return (Entry(layout.View(true), "R2", "мягкое нажатие").Text, "RMB",
            "trigger binding is inherited by the held layer");
        yield return (Entry(layout.View(false), "Правый трекпад", "движение").Text,
            "Позиция указателя", "absolute mouse mode has its own hint");
        yield return (Entry(layout.View(false), "Правый трекпад", "движение").PressButton, ControllerButtons.None,
            "clicking a trackpad does not highlight its movement mapping");
        yield return (Entry(layout.View(false), "Правый трекпад", "нажатие").PressButton, ControllerButtons.RightPad,
            "the trackpad click mapping follows its physical click");
        yield return (Entry(layout.View(false), "Правый трекпад", "нажатие").Text,
            "LMB", "trackpad click is separate from pointer motion");
        yield return (Entry(layout.View(false), "Правый трекпад", "касание").Text,
            "T", "touch and click on a trackpad remain separate");
        yield return (Entry(layout.View(false), "Левый стик", "касание").Text,
            "G", "capacitive stick action is separate from L3");
        yield return (Entry(layout.View(false), "Левый Grip Sense", "касание").Text,
            "H", "grip sensor is separate from L4 and L5");
        yield return (Entry(layout.View(false), "Левый трекпад", "пункт 1").Text,
            "1", "radial menu slots are shown as slots");
        yield return (Entry(layout.View(true), "Левый трекпад", "по часовой").Text,
            "=", "held layer replaces radial menu with scroll wheel");
        yield return (Entry(layout.View(true), "Гироскоп", "движение").Text,
            "Движение указателя", "gyro mouse motion is shown");
        var gyroStick = SteamLayout.Parse(Profile.Replace("gyro_to_mouse", "gyro_to_joystick"));
        yield return (Entry(gyroStick.View(false), "Гироскоп", "движение").Text,
            "Виртуальный стик", "gyro-to-joystick mode has a matching hint");
        var otherPresses = ControllerHints.Describe(layout.View(false)!).Where(hint => hint.Name == "L1").ToArray();
        yield return (otherPresses.Single(hint => hint.Detail == "долгое нажатие").Text,
            "Wheel up", "long press uses its own output");
        yield return (otherPresses.Single(hint => hint.Detail == "долгое нажатие").PressButton, ControllerButtons.None,
            "a physical down edge does not prove that a long press fired");
        yield return (otherPresses.Single(hint => hint.Detail == "двойное нажатие").Text,
            "Wheel down", "double press uses its own output");
        yield return (ControllerHints.Describe(layout.View(true)!).Any(hint => hint.Detail == "пункт 1"),
            false, "inactive radial menu slots disappear from held layer");
        yield return (SteamLayout.Parse(Profile.Replace("hold_layer 2", "hold_layer 3")).View(true),
            null, "unknown layer target does not produce hints");
        yield return (SteamLayout.Parse(Profile.Replace("button_back_left_upper", "button_back_right_upper")).View(false),
            null, "unobserved layer trigger leaves active layer unknown");

        var highlight = new BindingPressHighlight();
        var baseView = layout.View(false);
        var altView = layout.View(true);
        highlight.Observe(baseView, ControllerButtons.None, 0);
        yield return (highlight.Observe(altView, ControllerButtons.L4 | ControllerButtons.B, 10),
            ControllerButtons.L4 | ControllerButtons.B, "pressing L4 and B is highlighted in the alternate layer");
        yield return (highlight.Observe(baseView, ControllerButtons.B, 30), ControllerButtons.None,
            "a button held through a layer change does not trigger the base action");
        highlight.Observe(baseView, ControllerButtons.None, 50);
        yield return (highlight.Observe(baseView, ControllerButtons.B, 60), ControllerButtons.B,
            "a new press in the base layer is highlighted");
        yield return (highlight.Observe(baseView, ControllerButtons.None, 80), ControllerButtons.B,
            "quick taps remain visible after release");
        yield return (highlight.Observe(baseView, ControllerButtons.None, 500), ControllerButtons.None,
            "a released press's highlight expires");
        highlight.Observe(baseView, ControllerButtons.B, 600);
        yield return (highlight.Observe(baseView, null, 610), ControllerButtons.None,
            "losing the controller clears the action highlight");

        var analogLayout = SteamLayout.Parse(AnalogProfile).View(false);
        var device = new ControllerDevice(1, 0x28de, 0x1304, "Test controller", "", "");
        var neutral = new ControllerState(device, ControllerButtons.None, ControllerChord.Assignable,
            default, default, 0, 0, null, null, MotionStatus.Off, null, null);
        var soft = Entry(analogLayout, "L2", "мягкое нажатие").Analog!.Value;
        var full = Entry(analogLayout, "L2", "полное нажатие").Analog!.Value;
        var rightFull = Entry(analogLayout, "R2", "полное нажатие").Analog!.Value;
        var north = Entry(analogLayout, "Левый стик", "↑").Analog!.Value;
        var east = Entry(analogLayout, "Левый стик", "→").Analog!.Value;
        var pointer = Entry(analogLayout, "Правый стик", "движение").Analog!.Value;
        yield return (soft.IsActive(neutral with { LeftTrigger = 0.45f }), true, "partial pull highlights the soft binding");
        yield return (full.IsActive(neutral with { LeftTrigger = 0.45f }), false, "partial pull does not highlight full pull");
        yield return (full.IsActive(neutral with { LeftTrigger = 0.98f }), true, "near end of travel highlights the full pull");
        yield return (rightFull.IsActive(neutral with { LeftTrigger = 0.98f }), false, "left pull does not highlight the right trigger");
        yield return (rightFull.IsActive(neutral with { RightTrigger = 0.98f }), true, "right trigger highlights its own full pull");
        yield return (full.IsActive(null), false, "trigger highlighting clears on disconnect");
        yield return (north.IsActive(neutral with { LeftStick = new(0, -0.3f) }), false, "configured deadzone suppresses stick drift");
        var diagonal = neutral with { LeftStick = new(0.65f, -0.65f) };
        yield return (north.IsActive(diagonal) && east.IsActive(diagonal), true, "diagonal stick activates both assigned directions");
        yield return (east.IsActive(neutral with { LeftStick = new(0.2f, -0.85f) }), false, "mostly north does not highlight east");
        yield return (pointer.IsActive(neutral with { RightStick = new(0.6f, 0) }), true, "right stick motion highlights mouse movement");
        yield return (pointer.IsActive(diagonal), false, "left stick motion does not highlight the right stick mouse binding");
        var requiresClick = Entry(SteamLayout.Parse(AnalogProfile.Replace("\"requires_click\" \"0\"", "\"requires_click\" \"1\""))
            .View(false), "Левый стик", "↑").Analog!.Value;
        yield return (requiresClick.IsActive(diagonal), false, "click-gated stick direction requires a stick click");
        yield return (requiresClick.IsActive(diagonal with { Buttons = ControllerButtons.L3 }), true, "click enables a click-gated direction");

        var undoFromKeyboard = Entry(layout.View(true), "B").DesktopInput!;
        var deleteFromKeyboard = Entry(layout.View(false), "B").DesktopInput!;
        yield return (undoFromKeyboard.MatchesPress('Z', new HashSet<int> { 'Z' }), false, "Z alone does not match Ctrl+Z");
        yield return (undoFromKeyboard.MatchesPress('Z', new HashSet<int> { 0x11, 'Z' }), true, "Ctrl+Z identifies the matching gamepad command");
        yield return (deleteFromKeyboard.MatchesPress('X', new HashSet<int> { 0x11, 'X' }), false, "Ctrl+X does not match a bare X");
        yield return (Entry(analogLayout, "Левый стик", "↑").DesktopInput!.MatchesPress('W', new HashSet<int> { 'W' }),
            true, "physical W matches the corresponding stick direction");
        yield return (Entry(analogLayout, "R2", "полное нажатие").DesktopInput!.MatchesPress(0x01, new HashSet<int> { 0x01 }),
            true, "physical left mouse button matches a right trigger assignment");
        yield return (Entry(analogLayout, "Правый стик", "движение").DesktopInput!.MatchesPress(DesktopBinding.MouseMove, new HashSet<int>()),
            true, "pointer motion matches a stick configured as a mouse");
        yield return (Entry(layout.View(true), "Левый трекпад", "по часовой").DesktopInput != null,
            true, "the reverse lookup uses structured outputs even when a command is shown as a symbol");
        var reverse = new DesktopBindingHighlights();
        reverse.Observe(layout, false, 0x11, true, 0);
        reverse.Observe(layout, false, 'Z', true, 20);
        var alternateMatch = reverse.Get(layout, false, 20);
        yield return (alternateMatch?.View.Name, "Alt. Commands", "reverse lookup searches the alternate layer");
        yield return (alternateMatch?.LayerChange, DesktopLayerChange.HoldL4, "the alternate match indicates which button changes the layer");
        yield return (alternateMatch?.Hints.Single().Text, "Undo (Ctrl+Z)", "the alternate layer supplies the observed keyboard action");
        yield return (reverse.Get(layout, true, 30)?.LayerChange, DesktopLayerChange.None, "once L4 is held there is no layer change to explain");
        reverse.Observe(layout, true, 'Z', false, 40);
        reverse.Observe(layout, true, 0x11, false, 41);
        reverse.Observe(layout, true, 'X', true, 50);
        var baseMatch = reverse.Get(layout, true, 50);
        yield return (baseMatch?.LayerChange, DesktopLayerChange.ReleaseL4, "base actions indicate releasing an active layer modifier");
        yield return (baseMatch?.Hints.Single().Text, "Delete (X)", "the base layer supplies the observed keyboard action");
        reverse.Observe(layout, true, 'X', false, 60);
        yield return (reverse.Get(layout, true, 900), null, "stale keyboard guidance clears after the input has been released");

        foreach (var check in CheckProfileReloads())
            yield return check;
    }

    private static string? Hint(LayoutView? view, string button) =>
        view?.Bindings.FirstOrDefault(binding => binding.Source == "button_diamond" && binding.Input == button)?.Text;

    private static ControllerHint Entry(LayoutView? view, string name, string detail = "") =>
        ControllerHints.Describe(view!).Single(hint => hint.Name == name && hint.Detail == detail);

    private const string AnalogProfile = """
        "controller_mappings" {
          "controller_type" "controller_triton"
          "group" { "id" "1" "mode" "trigger" "inputs" {
            "edge" { "activators" {
              "Soft_Press" { "bindings" { "binding" "key_press K" } }
              "Full_Press" { "bindings" { "binding" "mouse_button RIGHT" } }
            } }
          } }
          "group" { "id" "2" "mode" "trigger" "inputs" {
            "edge" { "activators" { "Full_Press" { "bindings" { "binding" "mouse_button LEFT" } } } }
          } }
          "group" { "id" "3" "mode" "dpad"
            "settings" { "requires_click" "0" "deadzone_inner_radius" "13107" }
            "inputs" {
              "dpad_north" { "activators" { "Full_Press" { "bindings" { "binding" "key_press W" } } } }
              "dpad_east" { "activators" { "Full_Press" { "bindings" { "binding" "key_press D" } } } }
            }
          }
          "group" { "id" "4" "mode" "joystick_mouse" }
          "preset" { "name" "Default" "group_source_bindings" {
            "1" "left_trigger active" "2" "right_trigger active" "3" "joystick active" "4" "right_joystick active"
          } }
        }
        """;

    private static IEnumerable<(object? Actual, object? Expected, string Scenario)> CheckProfileReloads()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("bindhint-tests-");
        string logs = Directory.CreateDirectory(Path.Combine(root.FullName, "logs")).FullName;
        string game = Path.Combine(logs, "gameprocess_log.txt");
        string controller = Path.Combine(logs, "controller_ui.txt");
        string previous = Path.Combine(logs, "controller_ui.previous.txt");
        string workshop = Path.Combine(root.FullName, "workshop_legacy.bin");
        string user = Path.Combine(root.FullName, "User edited layout.vdf");
        string profileSelection = "[time] Loaded Config for Local Selection Path for App ID 100, Controller 3:";

        try
        {
            var source = new SteamProfileSource(root.FullName);
            yield return (source.Read().AppId, null, "empty Steam logs");

            File.WriteAllText(game, "[time] AppID 100 adding PID 8 as a tracked process\n");
            File.WriteAllText(workshop, Profile);
            File.WriteAllText(controller, $"{profileSelection} {workshop}\n");
            var active = source.Read();
            yield return (active.AppId, 100L, "profile is discovered with no manual AppID");
            yield return (Hint(active.Layout?.View(true), "button_b"), "Undo (Ctrl+Z)", "workshop file supplies held binding");

            File.Move(controller, previous);
            yield return (source.Read().Layout?.Title, active.Layout?.Title, "last selection retained across log rotation");

            File.WriteAllText(user, Profile.Replace("Undo", "Step back"));
            File.WriteAllText(controller, $"{profileSelection} {user}\n");
            yield return (Hint(source.Read().Layout?.View(true), "button_b"), "Step back (Ctrl+Z)", "personal copy replaces workshop file");

            File.WriteAllText(user, Profile.Replace("Undo", "Try again").Replace("key_press Z,", "key_press Y,"));
            File.SetLastWriteTimeUtc(user, DateTime.UtcNow.AddSeconds(2));
            yield return (Hint(source.Read().Layout?.View(true), "button_b"), "Try again (Ctrl+Y)", "edits to the selected path are reread");
            File.WriteAllText(user, "{");
            yield return (source.Read().Layout, null, "a partially saved profile cannot display outdated bindings");
            yield return (source.Read().ExitedAppId, null, "missing profile does not request window closure");

            File.AppendAllText(game, "[time] AppID 100 no longer tracking PID 8, exit code 0\n");
            yield return (source.Read().ExitedAppId, null, "a child process exit alone does not close the window");
            File.AppendAllText(game, "[time] Remove 100 from running list\n");
            var exited = source.Read();
            yield return (exited.AppId, null, "closing a game removes its profile");
            yield return (exited.ExitedAppId, 100L, "Steam confirms that the tracked game exited");
            yield return (source.Read().ExitedAppId, null, "the previous game exit is emitted once");
            yield return (new SteamProfileSource(root.FullName).Read().ExitedAppId, null,
                "opening BindHint after a game exited waits for the next game");
        }
        finally
        {
            foreach (string file in new[] { game, controller, previous, workshop, user })
                File.Delete(file);
            Directory.Delete(logs);
            root.Delete();
        }
    }

    internal const string Profile = """
        // Minimal layout with the nesting used by Steam Input exports.
        "controller_mappings"
        {
            "title" "Example \"profile\""
            "controller_type" "controller_triton"
            "actions" { "Default" { "title" "Default" } }
            "action_layers"
            {
                "Preset_1000001" { "title" "Alt. Commands" "parent_set_name" "Default" }
            }
            "group"
            {
                "id" "10"
                "mode" "four_buttons"
                "inputs"
                {
                    "button_b" { "activators" { "Full_Press" { "bindings" { "binding" "key_press X, Delete" } } } }
                    "button_a" { "activators" { "Full_Press" { "bindings" { "binding" "mouse_button LEFT, ," } } } }
                    "button_y" { "activators" { "Full_Press" { "bindings" { "binding" "key_press V" } } } }
                }
            }
            "group"
            {
                "id" "20"
                "mode" "switches"
                "inputs"
                {
                    "left_bumper"
                    {
                        "activators"
                        {
                            "Long_Press" { "bindings" { "binding" "mouse_wheel SCROLL_UP" } }
                            "Double_Press" { "bindings" { "binding" "mouse_wheel SCROLL_DOWN" } }
                        }
                    }
                    "button_back_left_upper"
                    {
                        "activators" { "Full_Press" { "bindings" { "binding" "controller_action hold_layer 2 0 1, ," } } }
                    }
                    "left_grip_touch" { "activators" { "Full_Press" { "bindings" { "binding" "key_press H" } } } }
                }
            }
            "group"
            {
                "id" "30"
                "mode" "four_buttons"
                "inputs"
                {
                    "button_b"
                    {
                        "activators"
                        {
                            "Full_Press" { "bindings"
                                { "binding" "key_press LEFT_CONTROL, Undo" "binding" "key_press Z, Undo" }
                            }
                        }
                    }
                    "button_y" { "disabled_activators" { "Full_Press" {} } }
                }
            }
            "group"
            {
                "id" "40" "mode" "four_buttons"
                "inputs"
                {
                    "button_b" { "activators" { "Full_Press" { "bindings" { "binding" "key_press J, Other surface" } } } }
                }
            }
            "group"
            {
                "id" "50" "mode" "trigger"
                "inputs" { "edge" { "activators" { "Soft_Press" { "bindings" { "binding" "mouse_button RIGHT" } } } } }
            }
            "group"
            {
                "id" "51" "mode" "absolute_mouse"
                "inputs"
                {
                    "click" { "activators" { "Full_Press" { "bindings" { "binding" "mouse_button LEFT" } } } }
                    "touch" { "activators" { "Full_Press" { "bindings" { "binding" "key_press T" } } } }
                }
            }
            "group"
            {
                "id" "52" "mode" "radial_menu"
                "inputs" { "touch_menu_button_1" { "activators" { "Full_Press" { "bindings" { "binding" "key_press 1" } } } } }
            }
            "group"
            {
                "id" "53" "mode" "scrollwheel"
                "inputs" { "scroll_clockwise" { "activators" { "Full_Press" { "bindings" { "binding" "key_press EQUALS" } } } } }
            }
            "group" { "id" "54" "mode" "gyro_to_mouse" }
            "group"
            {
                "id" "55" "mode" "joystick_move"
                "inputs" { "touch" { "activators" { "Full_Press" { "bindings" { "binding" "key_press G" } } } } }
            }
            "preset"
            {
                "id" "0" "name" "Default"
                "group_source_bindings"
                {
                    "10" "button_diamond active" "20" "switch active" "40" "dpad active"
                    "50" "right_trigger active" "51" "right_trackpad active" "52" "left_trackpad active" "54" "gyro active"
                    "55" "joystick active"
                }
            }
            "preset"
            {
                "id" "1" "name" "Preset_1000001"
                "group_source_bindings" { "30" "button_diamond active" "52" "left_trackpad inactive" "53" "left_trackpad active" }
            }
        }
        """;
}
