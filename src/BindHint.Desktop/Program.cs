using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using System.Runtime.Versioning;

namespace BindHint.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
            return Run(args);

        using var instance = new Mutex(true, @"Local\BindHint", out bool first);
        if (!first)
            return 0;
        try
        {
            return Run(args);
        }
        finally
        {
            instance.ReleaseMutex();
        }
    }

    private static int Run(string[] args) => AppBuilder.Configure<App>().UsePlatformDetect()
            .With(new Win32PlatformOptions { CompositionMode = [Win32CompositionMode.RedirectionSurface] })
            .StartWithClassicDesktopLifetime(args);
}

internal sealed class App : Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (OperatingSystem.IsWindows())
                StartTray(desktop);
            else
            {
                desktop.MainWindow = new OverlayWindow();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    [SupportedOSPlatform("windows")]
    private void StartTray(IClassicDesktopStyleApplicationLifetime desktop)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var background = new TraySession(this, desktop);
        desktop.Startup += (_, _) => background.Start();
        desktop.Exit += (_, _) => background.Dispose();
    }
}
