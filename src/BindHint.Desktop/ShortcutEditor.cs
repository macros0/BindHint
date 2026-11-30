using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using BindHint.Input;
using BindHint.Steam;

namespace BindHint.Desktop;

internal sealed class ShortcutEditor : StackPanel
{
    private readonly Func<ControllerShortcutSettings, bool> save;
    private readonly ComboBox device = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly ComboBox profile = new() { HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
    private readonly CheckBox alwaysShow = new() { Content = "Показывать окно при запуске игры" };
    private readonly CheckBox motion = new() { Content = "Читать гироскоп и акселерометр в этом сеансе" };
    private readonly CheckBox raw = new() { Content = "Режим совместимости Raw Input" };
    private readonly Button preview = new() { Content = "Записать показ по удержанию" };
    private readonly Button tryInGame = new() { Content = "Проверить сочетание" };
    private readonly Button confirm = new() { Content = "Побочных действий нет. Сохранить" };
    private readonly Button cancel = new() { Content = "Отменить" };
    private readonly Button alternative = new();
    private readonly TextBlock hotkey = new() { Text = "Открыть окно · Ctrl+Alt+F10" };
    private readonly TextBlock assignments = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private ControllerShortcutSettings preferences;
    private ControllerDevice[] devices = [];
    private ShortcutContext? gameContext, desktopContext;
    private ControllerState? current;
    private ShortcutScope? capturedScope;
    private ControllerButtons candidate, suggestion;
    private ControllerButtons peak;
    private readonly ChordLatch probe = new();
    private bool recording, captureArmed, testing, tried, refreshing;
    private uint? captureDevice;

    public ShortcutEditor(ControllerShortcutSettings settings, Func<ControllerShortcutSettings, bool> save,
        bool motionRequested, Action<bool> setMotion)
    {
        this.save = save;
        preferences = settings;
        Spacing = 8;
        Children.Add(new TextBlock { Text = "Геймпад", FontWeight = FontWeight.SemiBold });
        Children.Add(device);
        Children.Add(profile);
        Children.Add(assignments);
        Children.Add(preview);
        Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { alternative, tryInGame, confirm, cancel } });
        Children.Add(status);
        Children.Add(hotkey);
        Children.Add(alwaysShow);
        Children.Add(motion);
        Children.Add(raw);

        alwaysShow.IsChecked = settings.ShowOnGameStart;
        motion.IsChecked = motionRequested;
        raw.IsChecked = settings.UseRawInput;
        alwaysShow.IsCheckedChanged += (_, _) => ChangePreference(preferences with { ShowOnGameStart = alwaysShow.IsChecked == true });
        raw.IsCheckedChanged += (_, _) => ChangePreference(preferences with { UseRawInput = raw.IsChecked == true });
        motion.IsCheckedChanged += (_, _) => setMotion(motion.IsChecked == true);
        device.SelectionChanged += (_, _) =>
        {
            if (refreshing || device.SelectedIndex < 0)
                return;
            Reset();
            string? path = device.SelectedIndex == 0 ? null : device.SelectedIndex <= devices.Length
                ? devices[device.SelectedIndex - 1].Path : preferences.DevicePath;
            ChangePreference(preferences with { DevicePath = path });
        };
        profile.SelectionChanged += (_, _) => { if (!refreshing) Reset(); };
        preview.Click += (_, _) => Record();
        cancel.Click += (_, _) => Reset();
        tryInGame.Click += (_, _) => TestCandidate();
        confirm.Click += (_, _) => ConfirmCandidate();
        alternative.Click += (_, _) =>
        {
            var suggested = suggestion;
            if (suggested != 0 && (SuppressShortcuts || BeginEditing()))
                ChooseCandidate(suggested);
        };
        UpdateDevices([]);
        UpdateControls();
    }

    public bool SuppressShortcuts => capturedScope != null;
    public bool Recording => recording;
    public bool Testing => testing;

    public void SetHotkeyStatus(bool registered) => hotkey.Text = registered
        ? "Открыть окно · Ctrl+Alt+F10"
        : "Ctrl+Alt+F10 недоступен. Откройте окно через значок BindHint.";

    public IEnumerable<Control> NavigationControls => new Control[]
        { device, profile, preview, alternative, tryInGame, confirm, cancel, alwaysShow, motion, raw };

    private ShortcutContext? Context => profile.SelectedIndex == 1 ? desktopContext : gameContext;

    public void UpdateContexts(ShortcutContext? game, ShortcutContext desktop)
    {
        ShortcutScope? before = Context?.Scope(current);
        bool first = desktopContext == null;
        gameContext = game;
        desktopContext = desktop;
        string[] labels = [game?.Label ?? "Текущая игра Steam", desktop.Label];
        if (profile.ItemsSource is not string[] previous || !previous.SequenceEqual(labels))
        {
            int selected = first ? game == null ? 1 : 0 : Math.Max(0, profile.SelectedIndex);
            refreshing = true;
            profile.ItemsSource = labels;
            profile.SelectedIndex = selected;
            refreshing = false;
        }
        if (capturedScope != null && before != Context?.Scope(current))
            Reset("Раскладка изменилась. Запишите сочетание заново.");
        UpdateControls();
    }

    public void UpdateDevices(IEnumerable<ControllerDevice> available)
    {
        devices = available.Where(pad => pad.IsTriton && pad.Path.Length > 0).ToArray();
        var choices = new List<string> { "Автоматически выбрать один Steam Controller" };
        choices.AddRange(devices.Select(pad => pad.Description));
        int preferredIndex = Array.FindIndex(devices, pad => pad.Path == preferences.DevicePath);
        bool disconnected = preferredIndex < 0 && !string.IsNullOrEmpty(preferences.DevicePath);
        if (disconnected)
            choices.Add("Выбранный контроллер отключён");
        refreshing = true;
        device.ItemsSource = choices;
        device.SelectedIndex = disconnected ? choices.Count - 1 : preferredIndex + 1;
        refreshing = false;
    }

    public void Observe(ControllerState? state, ShortcutContext? foreground)
    {
        bool deviceChanged = state?.Device.Id != current?.Device.Id;
        current = state;
        if (deviceChanged && SuppressShortcuts)
        {
            Reset("Контроллер изменился. Запишите сочетание заново.");
            return;
        }
        if (state?.Buttons is not ControllerButtons buttons)
        {
            UpdateControls();
            return;
        }

        if (recording)
        {
            ObserveRecording(state.Device.Id, buttons);
        }
        else if (testing)
        {
            bool correctContext = foreground?.Scope(state) == capturedScope;
            var change = probe.Observe(correctContext ? state.Device.Id : null, correctContext ? buttons : null, candidate);
            if (change == ChordChange.Pressed)
            {
                testing = false;
                tried = true;
                status.Text = "Сочетание распознано. Вернитесь в настройки и подтвердите, если игра или Steam не выполнили действие.";
            }
        }
        UpdateControls();
    }

    private bool BeginEditing()
    {
        if (Context?.Scope(current) is not ShortcutScope scope || current?.Buttons == null)
            return false;
        Reset();
        capturedScope = scope;
        return true;
    }

    private void Record()
    {
        if (!BeginEditing())
            return;
        captureDevice = current!.Device.Id;
        captureArmed = (current.Buttons!.Value & ControllerChord.Assignable) == 0;
        recording = true;
        status.Text = "Нажмите вместе от одной до трёх кнопок, затем отпустите их.";
        UpdateControls();
    }

    private void ObserveRecording(uint id, ControllerButtons buttons)
    {
        if (captureDevice != id)
            return;
        buttons &= ControllerChord.Assignable | ControllerButtons.Guide | ControllerButtons.QuickAccess;
        if (buttons == 0)
        {
            captureArmed = true;
            if (peak != 0)
                ChooseCandidate(peak);
        }
        else if (captureArmed && System.Numerics.BitOperations.PopCount((uint)buttons) >= System.Numerics.BitOperations.PopCount((uint)peak))
        {
            peak = buttons;
            status.Text = ControllerChord.Label(peak);
        }
    }

    private void ChooseCandidate(ControllerButtons buttons)
    {
        recording = testing = tried = false;
        candidate = buttons;
        if (!ControllerChord.IsAssignable(candidate))
            status.Text = "Выберите от одной до трёх кнопок, кроме Steam и быстрого доступа.";
        else
        {
            ChordConflict conflict = ChordConflicts.Check(Context?.Profile.Layout, candidate);
            status.Text = conflict.Availability switch
            {
                ChordAvailability.Occupied => $"Занято · {ControllerChord.Label(conflict.Button)} · {conflict.Layer} · {conflict.Action}",
                ChordAvailability.FreeInLayout => "Свободно в раскладке Steam. Проверьте, что игра не выполняет действие.",
                _ => "Не проверено по раскладке. Проверьте сочетание в целевом окне."
            };
        }
        UpdateControls();
    }

    private void TestCandidate()
    {
        if (!CandidateAllowed())
            return;
        probe.Observe(null, null, candidate);
        testing = true;
        tried = false;
        status.Text = $"Переключитесь в «{Context!.Label}». На безопасном экране нажмите {ControllerChord.Label(candidate)}.";
        UpdateControls();
    }

    private void ConfirmCandidate()
    {
        if (!tried || capturedScope == null || !CandidateAllowed())
            return;
        if (ChangePreference(preferences.WithBinding(new(capturedScope, ShortcutAction.Preview, candidate))))
            Reset("Сочетание сохранено.");
    }

    private bool CandidateAllowed() => capturedScope != null && Context is { } context && context.Scope(current) == capturedScope &&
        ControllerChord.IsAssignable(candidate) &&
        (current!.AvailableButtons & candidate) == candidate &&
        ChordConflicts.Check(context.Profile.Layout, candidate).Availability != ChordAvailability.Occupied;

    private bool ChangePreference(ControllerShortcutSettings next)
    {
        if (!save(next))
        {
            status.Text = "Не удалось сохранить настройки геймпада.";
            return false;
        }
        preferences = next;
        UpdateControls();
        return true;
    }

    private void Reset(string message = "")
    {
        capturedScope = null;
        candidate = suggestion = peak = ControllerButtons.None;
        recording = testing = tried = false;
        status.Text = message;
        UpdateControls();
    }

    private void UpdateControls()
    {
        ShortcutScope? scope = Context?.Scope(current);
        bool usable = scope != null && current?.Buttons != null && !preferences.UseRawInput;
        preview.IsEnabled = usable && !recording;
        motion.IsEnabled = !preferences.UseRawInput;
        var layout = Context?.Profile.Layout;
        var supported = current?.AvailableButtons ?? ControllerButtons.None;
        var active = ShortcutSelection.ResolvePreview(preferences.Bindings, scope, layout, supported);
        bool allowed = CandidateAllowed();
        bool needsSuggestion = SuppressShortcuts ? candidate != 0 && !allowed : active == 0;
        suggestion = usable && needsSuggestion ? ShortcutSelection.SuggestPreview(layout, supported) : ControllerButtons.None;
        string summary = $"Показ по удержанию · {(active == 0 ? "выключен" : ControllerChord.Label(active))}";
        if (!usable)
        {
            summary = preferences.UseRawInput ? "Для показа по удержанию включите SDL3." :
                current?.Buttons == null ? "Для записи подключите Steam Controller." :
                Context?.Profile.Status ?? "Запустите игру через Steam или выберите рабочий стол.";
        }
        else if (needsSuggestion && suggestion == 0 && layout != null)
        {
            summary += "\nПо раскладке Steam свободная кнопка не найдена.";
        }
        assignments.Text = summary;
        tryInGame.IsVisible = allowed && !testing && !tried;
        confirm.IsVisible = tried && allowed;
        cancel.IsVisible = SuppressShortcuts;
        alternative.IsVisible = suggestion != 0;
        alternative.Content = $"Попробовать {ControllerChord.Label(suggestion)}";
        status.IsVisible = !string.IsNullOrEmpty(status.Text);
    }

}
