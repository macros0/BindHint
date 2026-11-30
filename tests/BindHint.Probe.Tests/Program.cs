using BindHint.Probe;

int checks = 0;
foreach (byte reportId in new byte[] { 0x42, 0x45, 0x47 })
{
    var report = new byte[64];
    report[0] = reportId;
    report[1] = 0xFF; // The sequence number is outside the button field.
    Expect(TritonReport.Decode(report), PaddleSample.Released, "initial released state");
    report[4] = 0x02;
    Expect(TritonReport.Decode(report), PaddleSample.Held, "upper left paddle held");
    report[4] = 0x04;
    Expect(TritonReport.Decode(report), PaddleSample.Released, "lower left paddle held alone");
    Expect(TritonReport.Decode(report.AsSpan(0, 45)), PaddleSample.Ignore, "truncated report");
}

Expect(TritonReport.Decode([]), PaddleSample.Ignore, "empty report");
Expect(TritonReport.Decode([0x43, 0x01]), PaddleSample.Ignore, "battery report");
Expect(TritonReport.Decode([0x46, 0x01]), PaddleSample.Disconnected, "wireless disconnect");
Expect(TritonReport.Decode([0x79, 0x01]), PaddleSample.Disconnected, "alternate wireless disconnect");
Expect(TritonReport.Decode([0x79, 0x02]), PaddleSample.Ignore, "connection awaits a state report");

var state = new PaddleTracker();
Expect(state.Observe(PaddleSample.Held), true, "start during a hold");
Expect(state.Observe(PaddleSample.Held), false, "duplicate snapshot suppressed");
Expect(state.Observe(PaddleSample.Ignore), false, "unrelated reports do not change state");
Expect(state.Observe(PaddleSample.Released), true, "release refreshes the display");
Expect(state.Observe(PaddleSample.Disconnected), true, "disconnect clears the state");
Expect(state.State, PaddleSample.Ignore, "unknown until a new snapshot");
Expect(state.Observe(PaddleSample.Released), true, "reconnect with a released snapshot");

foreach (var check in SteamProfileChecks.Run())
    Expect(check.Actual, check.Expected, check.Scenario);

foreach (var check in ControllerChecks.Run())
    Expect(check.Actual, check.Expected, check.Scenario);

var window = new BindHint.Steam.GameWindowSession();
Expect(window.Observe(new(null, "Waiting")), BindHint.Steam.GameWindowChange.None, "startup waits in the tray");
Expect(window.Observe(new(100, "Game")), BindHint.Steam.GameWindowChange.Open, "starting a game opens its overlay");
Expect(window.Observe(new(100, "Layout changed")), BindHint.Steam.GameWindowChange.None, "changing layout does not reopen a hidden overlay");
Expect(window.Observe(new(null, "Ambiguous")), BindHint.Steam.GameWindowChange.None, "transient loss of game selection keeps the session");
Expect(window.Observe(new(100, "Game again")), BindHint.Steam.GameWindowChange.None, "returning to the same game keeps the overlay state");
Expect(window.Observe(new(null, "Another game closed", ExitedAppId: 200)), BindHint.Steam.GameWindowChange.None,
    "another game closing does not close this overlay");
Expect(window.Observe(new(null, "Closed", ExitedAppId: 100)), BindHint.Steam.GameWindowChange.Close, "game exit closes only its overlay");
Expect(window.Observe(new(100, "Relaunched")), BindHint.Steam.GameWindowChange.Open, "relaunch opens the overlay again");

Console.WriteLine($"{checks} checks passed.");

void Expect<T>(T actual, T expected, string scenario)
{
    if (!EqualityComparer<T>.Default.Equals(actual, expected))
        throw new InvalidOperationException($"{scenario}: expected {expected}, got {actual}");
    checks++;
}
