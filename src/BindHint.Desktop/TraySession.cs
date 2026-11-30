using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using BindHint.Input;
using BindHint.Probe;
using BindHint.Steam;

namespace BindHint.Desktop;

[SupportedOSPlatform("windows")]
internal sealed class TraySession(Application app, IClassicDesktopStyleApplicationLifetime desktop) : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly GameWindowSession game = new();
    private readonly NativeMenuItem toggleOverlay = new("Показать окно");
    private readonly DispatcherTimer controllerTimer = new() { Interval = TimeSpan.FromMilliseconds(8) };
    private readonly ChordLatch previewChord = new();
    private readonly ControllerNavigation navigation = new();
    private readonly DesktopBindingHighlights desktopHighlights = new();
    private ControllerShortcutSettings preferences = ControllerShortcutSettings.Read();
    private SteamProfile gameProfile = new(null, "Поиск игры Steam…");
    private SteamProfile desktopProfile = new(SteamProfileSource.DesktopAppId, "Поиск раскладки рабочего стола…");
    private int? observedForeground;
    private bool steamRunning = true;
    private bool motionRequested;
    private bool motionBlocked;
    private SdlControllerInput? sdl;
    private ControllerSnapshot? raw;
    private CancellationTokenSource? rawStop;
    private string? sdlError;
    private TrayIcon? tray;
    private WindowsOverlayMode.Hotkey? hotkey;
    private WindowIcon? icon;
    private OverlayWindow? overlay;
    private SettingsWindow? settings;
    private OverlayOrigin origin;
    private (nint Handle, int Pid)? returnWindow;
    private ShortcutScope? evaluatedScope;
    private ControllerButtons evaluatedButtons;
    private ControllerButtons previewButtons;
    private long nextFrame;
    private long controllerKeysUntil, controllerPointerUntil;
    private ControllerButtons previousDigital;
    private bool disposed;

    public void Start()
    {
        using var asset = AssetLoader.Open(new Uri("avares://BindHint/Assets/BindHint.png"));
        icon = new WindowIcon(asset);
        var menu = new NativeMenu();
        var settingsItem = new NativeMenuItem("Настройки…");
        var exitItem = new NativeMenuItem("Выход");
        menu.Items.Add(toggleOverlay);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exitItem);
        toggleOverlay.Click += (_, _) => ToggleOverlay();
        settingsItem.Click += (_, _) => OpenSettings();
        exitItem.Click += (_, _) => desktop.Shutdown();

        tray = new TrayIcon { Icon = icon, ToolTipText = "BindHint", Menu = menu, IsVisible = true };
        tray.Clicked += (_, _) => ToggleOverlay();
        TrayIcon.SetIcons(app, new TrayIcons { tray });
        hotkey = new WindowsOverlayMode.Hotkey(() => Dispatcher.UIThread.Post(KeyboardShortcut));

        StartInput();
        controllerTimer.Tick += (_, _) => PollController();
        controllerTimer.Start();
        _ = WatchProfilesAsync(stop.Token);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        controllerTimer.Stop();
        stop.Cancel();
        StopInput();
        hotkey?.Dispose();
        tray?.Dispose();
        stop.Dispose();
    }

    private void StartInput()
    {
        StopInput();
        sdlError = null;
        if (!preferences.UseRawInput)
        {
            try
            {
                sdl = new SdlControllerInput { PreferredPath = preferences.DevicePath };
                settings?.Shortcuts.UpdateDevices(sdl.Devices);
                return;
            }
            catch (Exception error) when (IsSdlFailure(error))
            {
                sdlError = $"SDL3 недоступна. {error.Message}";
            }
        }
        StartRawInput();
    }

    private void StartRawInput()
    {
        settings?.Shortcuts.UpdateDevices([]);
        rawStop = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var cancellation = rawStop.Token;
        _ = Task.Run(() =>
        {
            try
            {
                WindowsControllerMonitor.Run(state => Dispatcher.UIThread.Post(() =>
                {
                    if (!cancellation.IsCancellationRequested)
                        raw = state;
                }), cancellation);
            }
            catch (Exception error) when (error is Win32Exception or IOException or UnauthorizedAccessException)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!cancellation.IsCancellationRequested)
                        sdlError = $"Контроллер недоступен. {error.Message}";
                });
            }
        }, cancellation);
    }

    private void StopInput()
    {
        sdl?.Dispose();
        sdl = null;
        rawStop?.Cancel();
        rawStop?.Dispose();
        rawStop = null;
        raw = null;
        ResetShortcuts();
        settings?.Shortcuts.Observe(null, null);
    }

    private static bool IsSdlFailure(Exception error) =>
        error is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException;

    private async Task WatchProfilesAsync(CancellationToken cancellation)
    {
        try
        {
            await Task.Run(async () =>
            {
                SteamProfileSource? steam = null;
                using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(250));
                do
                {
                    steam ??= SteamInstallation.Find() is string root ? new SteamProfileSource(root) : null;
                    int? foregroundPid = SteamInstallation.ForegroundPid();
                    var steamProcesses = Process.GetProcessesByName("steam");
                    bool running = steamProcesses.Length != 0;
                    foreach (var process in steamProcesses)
                        process.Dispose();
                    SteamProfile current = steam?.Read(foregroundPid, retainPreviousGame: true)
                        ?? new(null, "Установка Steam не найдена.");
                    SteamProfile desktopLayout = steam?.ReadDesktop()
                        ?? new(SteamProfileSource.DesktopAppId, "Раскладка рабочего стола недоступна.");
                    Dispatcher.UIThread.Post(() => UpdateProfiles(current, desktopLayout, foregroundPid, running));
                } while (await timer.WaitForNextTickAsync(cancellation));
            }, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    private void UpdateProfiles(SteamProfile current, SteamProfile desktopLayout, int? foreground, bool running)
    {
        if (disposed)
            return;
        if (gameProfile.AppId != current.AppId && origin is OverlayOrigin.Held or OverlayOrigin.Automatic)
            overlay?.Close();
        gameProfile = current;
        desktopProfile = desktopLayout;
        observedForeground = foreground;
        steamRunning = running;
        switch (game.Observe(current))
        {
            case GameWindowChange.Open when preferences.ShowOnGameStart && overlay == null:
                ShowOverlay(OverlayOrigin.Automatic, passive: true);
                break;
            case GameWindowChange.Close:
                overlay?.Close();
                returnWindow = null;
                break;
        }
        RefreshEditor();
    }

    private ShortcutContext DesktopContext() => new(desktopProfile, !steamRunning);

    private ShortcutContext? ForegroundContext()
    {
        int? owner = WindowsOverlayMode.OwnerPid(WindowsOverlayMode.Foreground);
        if (owner == null || owner != observedForeground || owner == Environment.ProcessId)
            return null;
        return gameProfile.ForegroundGamePid == owner ? new(gameProfile) : DesktopContext();
    }

    private void PollController()
    {
        if (disposed)
            return;
        if (sdl != null)
        {
            try
            {
                var foreground = ForegroundContext();
                bool motionSafe = foreground != null ? CanReadMotion(foreground.Profile.Layout) :
                    CanReadMotion(desktopProfile.Layout) && (gameProfile.AppId == null || CanReadMotion(gameProfile.Layout));
                motionBlocked = motionRequested && steamRunning && !motionSafe;
                sdl.MonitorMotion(motionRequested && !motionBlocked, preserveDeviceSettings: steamRunning);
                sdl.Poll(OnDigitalInput);
                if (sdl.DevicesChanged)
                    settings?.Shortcuts.UpdateDevices(sdl.Devices);
                foreground = ForegroundContext();
                if (settings?.Shortcuts.Testing == true)
                    settings.Shortcuts.Observe(sdl.Current, foreground);
                ReviewShortcuts(sdl.Current, foreground);
                ObserveControllerActivity(sdl.Current);
                Navigate(sdl.Current);
            }
            catch (Exception error) when (IsSdlFailure(error))
            {
                sdlError = $"SDL3 недоступна. {error.Message}";
                StopInput();
                StartRawInput();
            }
        }

        long now = Environment.TickCount64;
        if (overlay != null && now >= nextFrame)
        {
            nextFrame = now + 16;
            DrawOverlay();
        }
    }

    private void OnDigitalInput(ControllerState? state)
    {
        var foreground = ForegroundContext();
        ObserveControllerActivity(state);
        settings?.Shortcuts.Observe(state, foreground);
        ReviewShortcuts(state, foreground);
        DrawOverlay();
        Navigate(state);
    }

    private static bool CanReadMotion(SteamLayout? layout) => layout is { UsesGyro: false };

    private void ObserveControllerActivity(ControllerState? state)
    {
        if (state?.Buttons is not ControllerButtons pressed)
        {
            previousDigital = ControllerButtons.None;
            controllerKeysUntil = controllerPointerUntil = 0;
            return;
        }
        var digital = pressed & ControllerChord.Assignable;
        long now = Environment.TickCount64;
        if (digital != 0 || digital != previousDigital || state.LeftStick.LengthSquared() >= 0.12f)
            controllerKeysUntil = now + 150;
        if (digital != 0 || digital != previousDigital || state.RightStick.LengthSquared() >= 0.12f)
            controllerPointerUntil = Math.Max(controllerPointerUntil, now + 150);
        if (state.LeftPad?.Touched == true || state.RightPad?.Touched == true)
            controllerPointerUntil = now + 1000;
        previousDigital = digital;
    }

    private bool RecentControllerInput(bool mouse) => Environment.TickCount64 < (mouse ? controllerPointerUntil : controllerKeysUntil);

    private void ReviewShortcuts(ControllerState? state, ShortcutContext? foreground)
    {
        var scope = settings?.Shortcuts.SuppressShortcuts == true ? null : foreground?.Scope(state);
        var available = state?.AvailableButtons ?? ControllerButtons.None;
        if (scope != evaluatedScope || evaluatedButtons != available)
        {
            ResetShortcuts();
            evaluatedScope = scope;
            evaluatedButtons = available;
            previewButtons = ShortcutSelection.ResolvePreview(preferences.Bindings, scope, foreground?.Profile.Layout, available);
        }

        var preview = previewChord.Observe(state?.Device.Id, state?.Buttons, previewButtons);
        if (preview == ChordChange.Released && origin == OverlayOrigin.Held)
            overlay?.Close();
        else if (preview == ChordChange.Pressed && overlay == null)
            ShowOverlay(OverlayOrigin.Held, passive: true);
    }

    private void ResetShortcuts()
    {
        evaluatedScope = null;
        evaluatedButtons = ControllerButtons.None;
        previewButtons = ControllerButtons.None;
        previewChord.Observe(null, null, ControllerButtons.None);
        if (origin == OverlayOrigin.Held)
            overlay?.Close();
    }

    private void Navigate(ControllerState? state)
    {
        bool usingSettings = WindowsOverlayMode.IsForeground(settings);
        bool usingOverlay = overlay is { IsPassive: false } && WindowsOverlayMode.IsForeground(overlay);
        bool canNavigate = usingOverlay || (usingSettings && settings?.Shortcuts.Recording != true);
        var command = navigation.Observe(state?.Device.Id, state?.Buttons, state?.LeftStick ?? default,
            canNavigate, Environment.TickCount64);
        if (command == ControllerCommand.None)
            return;
        if (usingSettings)
            settings?.HandleControllerCommand(command);
        else if (usingOverlay)
            overlay?.HandleControllerCommand(command);
    }

    private void ToggleOverlay()
    {
        if (overlay == null)
            OpenInteractive();
        else if (overlay.IsPassive)
            OpenInteractive();
        else
            overlay.Close();
    }

    private void KeyboardShortcut()
    {
        if (overlay is { IsPassive: false } && WindowsOverlayMode.IsForeground(overlay))
            ReturnToGame();
        else
            OpenInteractive();
    }

    private void OpenInteractive()
    {
        nint previous = WindowsOverlayMode.Foreground;
        if (WindowsOverlayMode.OwnerPid(previous) != Environment.ProcessId)
            returnWindow = ForegroundContext() is { IsDesktop: false, Profile.ForegroundGamePid: int gamePid }
                ? (previous, gamePid) : null;
        if (overlay == null && !ShowOverlay(OverlayOrigin.Interactive, passive: false))
            return;

        var window = overlay!;
        origin = OverlayOrigin.Interactive;
        if (window.SetPassive(false))
        {
            window.Activate();
            if (WindowsOverlayMode.Activate(window.TryGetPlatformHandle()?.Handle ?? 0))
                return;
        }
        window.SetPassive(true, hotkey?.Registered == true ? "Фокус окна · Ctrl+Alt+F10 или меню трея" : "Фокус окна · меню трея");
    }

    private bool ShowOverlay(OverlayOrigin source, bool passive)
    {
        var window = new OverlayWindow(activate: false, OpenSettings, ReturnToGame) { Icon = icon };
        WindowsOverlayMode.FilterControllerDuplicates(window, () => !window.IsPassive && sdl?.Current?.Buttons != null,
            RecentControllerInput);
        if (passive && !window.SetPassive(true))
        {
            window.Close();
            return false;
        }
        overlay = window;
        origin = source;
        window.Closed += (_, _) =>
        {
            desktopHighlights.Reset();
            overlay = null;
            origin = OverlayOrigin.Hidden;
            returnWindow = null;
            toggleOverlay.Header = "Показать окно";
        };
        toggleOverlay.Header = "Скрыть окно";
        window.Show();
        WatchDesktopInput(window);
        DrawOverlay();
        return true;
    }

    private void DrawOverlay()
    {
        if (overlay == null)
            return;
        ControllerState? state = sdl?.Current;
        bool? l4 = HeldLayer(state);
        var displayProfile = DisplayProfile;
        if (!CanObserveDesktop(overlay))
            desktopHighlights.Reset();
        var feedback = desktopHighlights.Get(displayProfile.Layout, l4 == true, Environment.TickCount64);
        overlay.Display(new(displayProfile, l4, raw?.MultipleControllers == true), feedback);
        if (motionBlocked && state != null)
            state = state with { Motion = MotionStatus.Blocked, Gyro = null, Accelerometer = null };
        var activeShortcut = origin == OverlayOrigin.Held ? previewButtons : ControllerButtons.None;
        overlay.DisplayController(state, l4 == null ? sdlError ?? sdl?.Status ?? "Ожидание Steam Controller" : null, activeShortcut);
    }

    private SteamProfile DisplayProfile => gameProfile.AppId == null && steamRunning && desktopProfile.Layout != null
        ? desktopProfile : gameProfile;

    private bool? HeldLayer(ControllerState? state) =>
        state is { Buttons: ControllerButtons pressed } && (state.AvailableButtons & ControllerButtons.L4) != 0
            ? (pressed & ControllerButtons.L4) != 0 : raw?.L4Held;

    private bool CanObserveDesktop(OverlayWindow window) => WindowsOverlayMode.IsForeground(window) ||
        (DisplayProfile.AppId is long appId && ForegroundContext()?.Profile.AppId == appId);

    private void WatchDesktopInput(OverlayWindow window)
    {
        var input = new WindowsDesktopInput(window.TryGetPlatformHandle()?.Handle ?? 0, (code, pressed) =>
            desktopHighlights.Observe(DisplayProfile.Layout, HeldLayer(sdl?.Current) == true, code, pressed, Environment.TickCount64));
        if (!input.Registered)
            return;
        Win32Properties.AddWndProcHookCallback(window, ReadInput);
        window.Closed += (_, _) =>
        {
            Win32Properties.RemoveWndProcHookCallback(window, ReadInput);
            input.Dispose();
        };

        nint ReadInput(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
        {
            const uint WmInput = 0x00ff;
            if (message == WmInput && CanObserveDesktop(window))
                input.Read(lParam);
            return 0;
        }
    }

    private void ReturnToGame()
    {
        var destination = returnWindow;
        returnWindow = null;
        overlay?.Close();
        if (destination is { } target && WindowsOverlayMode.OwnerPid(target.Handle) == target.Pid)
            WindowsOverlayMode.Activate(target.Handle);
    }

    private void OpenSettings()
    {
        if (settings != null)
        {
            settings.Activate();
            return;
        }
        var editor = new ShortcutEditor(preferences, SavePreferences, motionRequested, enabled => motionRequested = enabled);
        editor.SetHotkeyStatus(hotkey?.Registered == true);
        settings = new SettingsWindow(icon!, editor);
        WindowsOverlayMode.FilterControllerDuplicates(settings, () => sdl?.Current?.Buttons != null, RecentControllerInput);
        settings.Closed += (_, _) => settings = null;
        editor.UpdateDevices(sdl?.Devices ?? []);
        RefreshEditor();
        editor.Observe(sdl?.Current, ForegroundContext());
        settings.Show();
    }

    private void RefreshEditor() => settings?.Shortcuts.UpdateContexts(gameProfile.AppId == null ? null : new(gameProfile), DesktopContext());

    private bool SavePreferences(ControllerShortcutSettings next)
    {
        if (!next.TrySave())
            return false;
        bool restart = next.UseRawInput != preferences.UseRawInput;
        preferences = next;
        if (restart)
            StartInput();
        if (sdl != null)
            sdl.PreferredPath = next.DevicePath;
        ResetShortcuts();
        return true;
    }

    private enum OverlayOrigin { Hidden, Held, Automatic, Interactive }
}
