using BindHint.Probe;
using BindHint.Input;
using BindHint.Steam;

if (args is ["--help"] or ["-h"])
{
    Console.WriteLine("BindHint.Probe sdl-devices | sdl-watch <seconds> [--sensors] | devices | profile [AppID] | watch [seconds]");
    return 0;
}

if (args is ["sdl-devices"])
    return SdlDiagnostics.Run(null, false);
if (args.Length is 2 or 3 && args[0] == "sdl-watch" && int.TryParse(args[1], out int sdlSeconds) &&
    sdlSeconds is > 0 and <= 600 && (args.Length == 2 || args[2] == "--sensors"))
    return SdlDiagnostics.Run(TimeSpan.FromSeconds(sdlSeconds), args.Length == 3);

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This diagnostic uses Windows Raw Input.");
    return 1;
}

try
{
    if (args is ["devices"])
    {
        return RawControllerWatch.ListDevices();
    }

    if (args is ["profile"])
    {
        return ShowProfile(null);
    }

    if (args is ["profile", var appId] && long.TryParse(appId, out long requestedAppId) && requestedAppId > 0)
    {
        return ShowProfile(requestedAppId);
    }

    int duration = 45;
    if (args is ["watch"] ||
        (args is ["watch", var seconds] && int.TryParse(seconds, out duration) && duration is > 0 and <= 600))
    {
        return new RawControllerWatch(OpenSteam()).Run(TimeSpan.FromSeconds(duration));
    }

    Console.Error.WriteLine("Use BindHint.Probe --help for diagnostic commands.");
    return 1;
}
catch (System.ComponentModel.Win32Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static SteamProfileSource? OpenSteam() =>
    SteamInstallation.Find() is string path ? new SteamProfileSource(path) : null;

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static int ShowProfile(long? requestedAppId)
{
    SteamProfile profile = OpenSteam()?.Read(SteamInstallation.ForegroundPid(), requestedAppId)
        ?? new(null, "Steam installation not found.");
    Console.WriteLine(ProfilePreview.DescribeProfile(profile));
    if (profile.Layout is not SteamLayout layout)
        return 2;

    Console.WriteLine($"L4 released: {ProfilePreview.DescribeBindings(layout.View(false))}");
    Console.WriteLine($"L4 held:     {ProfilePreview.DescribeBindings(layout.View(true))}");
    return 0;
}
