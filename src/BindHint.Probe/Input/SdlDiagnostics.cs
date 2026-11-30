using System.Diagnostics;

namespace BindHint.Input;

internal static class SdlDiagnostics
{
    public static int Run(TimeSpan? duration, bool sensors)
    {
        try
        {
            using var input = new SdlControllerInput();
            Console.WriteLine($"SDL {input.Version}");
            PrintDevices(input);
            if (duration == null)
                return 0;

            input.MonitorMotion(sensors);
            var elapsed = Stopwatch.StartNew();
            TimeSpan nextReport = TimeSpan.FromSeconds(1);
            bool sawState = false;
            ControllerButtons previous = ControllerButtons.None;
            while (elapsed.Elapsed < duration)
            {
                input.Poll(state =>
                {
                    if (state?.Buttons is not ControllerButtons buttons)
                    {
                        previous = ControllerButtons.None;
                        Console.WriteLine($"[{elapsed.Elapsed.TotalSeconds:F3}] {state?.Device.Description ?? "Disconnected"}");
                        return;
                    }

                    if (!sawState)
                        Console.WriteLine($"Supported: {state.AvailableButtons}");
                    sawState = true;
                    foreach (var button in ControllerChord.Members(buttons ^ previous))
                        Console.WriteLine($"[{elapsed.Elapsed.TotalSeconds:F3}] {button} {((buttons & button) != 0 ? "down" : "up")}");
                    previous = buttons;
                });
                if (input.DevicesChanged)
                    PrintDevices(input);
                if (elapsed.Elapsed >= nextReport)
                {
                    nextReport += TimeSpan.FromSeconds(1);
                    if (input.Current is { Buttons: not null } state)
                        Console.WriteLine($"Sticks {state.LeftStick} / {state.RightStick} · triggers {state.LeftTrigger:F2}/{state.RightTrigger:F2} · pads {state.LeftPad} / {state.RightPad} · IMU {state.Motion} {state.Gyro} / {state.Accelerometer}");
                }
                Thread.Sleep(8);
            }
            return sawState ? 0 : 2;
        }
        catch (Exception error) when (error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException)
        {
            Console.Error.WriteLine($"SDL3: {error.Message}");
            return 1;
        }
    }

    private static void PrintDevices(SdlControllerInput input)
    {
        if (input.Devices.Count == 0)
            Console.WriteLine("SDL did not enumerate any gamepads.");
        foreach (var pad in input.Devices)
            Console.WriteLine($"{pad.Description} · {(pad.IsTriton ? "Triton" : "ignored")} · {pad.Guid} · {pad.Path}");
    }
}
