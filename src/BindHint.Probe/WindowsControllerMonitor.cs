using System.Runtime.Versioning;
using BindHint.Steam;

namespace BindHint.Probe;

public sealed record ControllerSnapshot(SteamProfile Profile, bool? L4Held, bool MultipleControllers);

[SupportedOSPlatform("windows")]
public static class WindowsControllerMonitor
{
    public static void Run(Action<ControllerSnapshot> receive, CancellationToken stop)
    {
        SteamProfileSource? steam = SteamInstallation.Find() is string path ? new(path) : null;
        new RawControllerWatch(steam, receive).Run(null, stop);
    }
}
