using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BindHint.Input;
using BindHint.Probe;
using BindHint.Steam;

namespace BindHint.Desktop;

internal sealed class OverlayWindow : Window
{
    private static readonly IBrush Bright = new SolidColorBrush(Color.Parse("#F4F7FC"));
    private static readonly IBrush Muted = new SolidColorBrush(Color.Parse("#B4C1D5"));
    private static readonly IBrush Accent = new SolidColorBrush(Color.Parse("#8EE1CE"));
    private static readonly IBrush Line = new SolidColorBrush(Color.Parse("#435066"));

    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private readonly Border panel;
    private readonly Slider shade;
    private readonly TextBlock profile = Label("Поиск раскладки Steam…", 15, Bright, wrap: true);
    private readonly TextBlock layer = Label("", 12, Accent, wrap: true);
    private readonly TextBlock modeNote = Label("", 12, Muted, wrap: true);
    private readonly ControllerSpread spread = new();
    private readonly Button close;
    private readonly Button gameButton;
    private readonly Grid settingsBar;
    private readonly WrapPanel controllerBar;
    private readonly List<Button> controllerTargets = [];
    private readonly Action? returnToGame;
    private readonly Border grip;
    private readonly WindowSettings settings;
    private WindowsOverlayMode? platformMode;
    private PixelPoint? dragOffset;
    private bool open;
    private bool gameMode;
    private bool showingDesktopFeedback;
    private PlacementEdit? editing;
    private int controllerTarget = -1;

    public OverlayWindow(bool activate = true, Action? openSettings = null, Action? returnToGame = null)
    {
        this.returnToGame = returnToGame;
        settings = WindowSettings.Read();
        Title = "BindHint";
        ShowActivated = activate;
        MinWidth = 520;
        MinHeight = 375;
        Width = Math.Clamp(settings.ControllerSpread ? settings.Width : Math.Max(720, settings.Width), MinWidth, 1100);
        Height = Math.Clamp(settings.ControllerSpread ? settings.Height : Math.Max(600, settings.Height), MinHeight, 1000);
        WindowDecorations = WindowDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        CanResize = true;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        FontFamily = new FontFamily("Inter, Segoe UI, sans-serif");

        var brand = Label("BindHint", 13, Bright);
        brand.FontWeight = FontWeight.SemiBold;
        close = new Button { Content = "×", MinWidth = 32, Padding = new Thickness(8, 2), FontSize = 18 };
        AutomationProperties.SetName(close, "Скрыть окно");
        close.Click += (_, _) => Close();
        var titleBar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var dragArea = new Border { Background = Brushes.Transparent, Child = brand };
        titleBar.Children.Add(dragArea);
        Grid.SetColumn(close, 1);
        titleBar.Children.Add(close);
        dragArea.PointerPressed += (_, e) =>
        {
            if (gameMode || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            if (OperatingSystem.IsWindows())
            {
                PixelPoint pointer = this.PointToScreen(e.GetPosition(this));
                dragOffset = new PixelPoint(pointer.X - Position.X, pointer.Y - Position.Y);
                e.Pointer.Capture(dragArea);
                e.Handled = true;
            }
            else
            {
                BeginMoveDrag(e);
            }
        };
        dragArea.PointerMoved += (_, e) =>
        {
            if (dragOffset is not PixelPoint offset || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            PixelPoint pointer = this.PointToScreen(e.GetPosition(this));
            Position = new PixelPoint(pointer.X - offset.X, pointer.Y - offset.Y);
        };
        dragArea.PointerReleased += (_, e) =>
        {
            if (dragOffset.HasValue)
                e.Pointer.Capture(null);
        };
        dragArea.PointerCaptureLost += (_, _) => dragOffset = null;
        ToolTip.SetTip(brand, "Перетащите окно за заголовок, чтобы переместить его");

        shade = new Slider
        {
            Minimum = 35, Maximum = 100, Value = Math.Clamp(settings.BackgroundPercent, 35, 100),
            MinWidth = 50, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(shade, "Плотность фона");
        shade.ValueChanged += (_, _) =>
        {
            UpdateShade();
            QueueSave();
        };
        gameButton = new Button { Content = "В игру", Padding = new Thickness(10, 4), FontSize = 12 };
        gameButton.Click += (_, _) => ReturnToGame();
        settingsBar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        settingsBar.Children.Add(Label("Фон", 12, Muted));
        Grid.SetColumn(shade, 1);
        settingsBar.Children.Add(shade);
        if (openSettings != null)
        {
            var preferences = new Button { Content = "Настройки", Padding = new Thickness(10, 4), FontSize = 12 };
            preferences.Click += (_, _) => openSettings();
            controllerTargets.Add(preferences);
            Grid.SetColumn(preferences, 2);
            settingsBar.Children.Add(preferences);
        }
        Grid.SetColumn(gameButton, 3);
        settingsBar.Children.Add(gameButton);
        controllerBar = new WrapPanel();
        AddEditButton("Переместить", PlacementField.Position);
        AddEditButton("Размер", PlacementField.Size);
        AddEditButton("Прозрачность", PlacementField.Background);
        controllerTargets.Add(gameButton);
        Deactivated += (_, _) => { if (editing != null) FinishEdit(commit: false); };
        grip = new Border
        {
            Width = 18, Height = 18, Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Child = Label("◢", 12, Muted)
        };
        grip.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginResizeDrag(WindowEdge.SouthEast, e);
        };
        ToolTip.SetTip(grip, "Потяните, чтобы изменить размер");

        var section = new StackPanel { Spacing = 5, Children = { profile, layer } };
        var footer = new StackPanel { Spacing = 5, Children = { settingsBar, controllerBar, modeNote } };
        modeNote.IsVisible = false;
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(14, 9, 14, 13) };
        grid.Children.Add(titleBar);
        Grid.SetRow(section, 1);
        grid.Children.Add(section);
        Grid.SetRow(spread, 2);
        grid.Children.Add(spread);
        Grid.SetRow(footer, 3);
        grid.Children.Add(footer);
        panel = new Border
        {
            BorderThickness = new Thickness(1), BorderBrush = Line, CornerRadius = new CornerRadius(9),
            Child = new Panel { Children = { grid, grip } }
        };
        Content = panel;
        UpdateShade();
        PositionChanged += (_, _) => QueueSave();
        Resized += (_, _) => QueueSave();
        Screens.Changed += OnScreensChanged;
        saveTimer.Tick += (_, _) =>
        {
            saveTimer.Stop();
            SavePlacement();
        };
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        PlaceWindow(settings.X is int x && settings.Y is int y ? new PixelPoint(x, y) : null);
        open = true;

        if (OperatingSystem.IsWindows())
        {
            platformMode ??= new WindowsOverlayMode(this);
        }
        else
        {
            gameButton.IsEnabled = false;
            profile.Text = "Источник Steam Input для этой системы ещё не подключён.";
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        if (editing != null)
            FinishEdit(commit: false);
        SavePlacement();
        open = false;
        saveTimer.Stop();
        Screens.Changed -= OnScreensChanged;
    }

    public void Display(ControllerSnapshot snapshot, DesktopBindingFeedback? feedback = null)
    {
        if (!open)
            return;

        SteamLayout? current = snapshot.Profile.Layout;
        profile.Text = current?.Title ?? snapshot.Profile.Status;
        LayoutView? view = current != null && !snapshot.MultipleControllers && snapshot.L4Held is bool held
            ? current.View(held) : null;
        string physicalLayer = view?.Name ?? (current == null ? "" : snapshot.MultipleControllers
            ? "Найдено несколько контроллеров"
            : snapshot.L4Held == null ? "Ожидание Steam Controller" : "Активный слой неизвестен");
        showingDesktopFeedback = feedback != null;
        layer.Text = feedback?.LayerChange switch
        {
            DesktopLayerChange.HoldL4 => $"{feedback.View.Name} · удерживайте L4",
            DesktopLayerChange.ReleaseL4 => $"{feedback.View.Name} · отпустите L4",
            DesktopLayerChange.None => $"{feedback.View.Name} · клавиатура или мышь",
            _ => physicalLayer
        };
        spread.ShowBindings(feedback?.View ?? view);
        spread.ShowDesktopFeedback(feedback);
    }

    public void DisplayController(ControllerState? state, string? status, ControllerButtons activeShortcut)
    {
        spread.ShowLive(state, activeShortcut);
        if (!showingDesktopFeedback && state?.Buttons == null && status != null)
            layer.Text = status;
    }

    public bool IsPassive => gameMode;

    public bool SetPassive(bool enabled, string? note = null)
    {
        if (!OperatingSystem.IsWindows())
            return false;
        platformMode ??= new WindowsOverlayMode(this);
        if (!platformMode.SetGameMode(enabled))
            return false;

        gameMode = enabled;
        close.IsVisible = settingsBar.IsVisible = controllerBar.IsVisible = grip.IsVisible = !enabled;
        SetModeNote(note ?? "");
        return true;
    }

    public void HandleControllerCommand(ControllerCommand command)
    {
        if (command == ControllerCommand.None || gameMode)
            return;
        if (editing != null)
        {
            if (command is ControllerCommand.Accept or ControllerCommand.Back)
                FinishEdit(command == ControllerCommand.Accept);
            else
                AdjustPlacement(command, editing.Field);
            return;
        }
        if (command == ControllerCommand.Back)
        {
            ReturnToGame();
            return;
        }

        int focused = controllerTargets.FindIndex(button => button.IsFocused);
        if (focused >= 0)
            controllerTarget = focused;
        if (command == ControllerCommand.Accept && controllerTarget >= 0)
        {
            controllerTargets[controllerTarget].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            return;
        }
        int step = command is ControllerCommand.Left or ControllerCommand.Up ? -1 : 1;
        controllerTarget = controllerTarget < 0 ? 0 : (controllerTarget + step + controllerTargets.Count) % controllerTargets.Count;
        controllerTargets[controllerTarget].Focus();
    }

    private static TextBlock Label(string text, double size, IBrush brush, bool wrap = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap
    };

    private void ReturnToGame()
    {
        if (returnToGame != null)
            returnToGame();
        else
            Close();
    }

    private void AddEditButton(string label, PlacementField field)
    {
        var button = new Button { Content = label, Padding = new Thickness(10, 4), FontSize = 12, Margin = new Thickness(0, 0, 6, 0) };
        button.Click += (_, _) =>
        {
            editing = new(field, Position, Width, Height, shade.Value);
            saveTimer.Stop();
            SetModeNote($"{label} · крестовина или стик, A сохранить, B отменить");
        };
        controllerBar.Children.Add(button);
        controllerTargets.Add(button);
    }

    private void AdjustPlacement(ControllerCommand command, PlacementField field)
    {
        int horizontal = command == ControllerCommand.Right ? 1 : command == ControllerCommand.Left ? -1 : 0;
        int vertical = command == ControllerCommand.Down ? 1 : command == ControllerCommand.Up ? -1 : 0;
        switch (field)
        {
            case PlacementField.Position:
                PlaceWindow(new PixelPoint(Position.X + 24 * horizontal, Position.Y + 24 * vertical));
                break;
            case PlacementField.Size:
                Width = Math.Clamp(Width + 24 * horizontal, MinWidth, 1100);
                Height = Math.Clamp(Height + 24 * vertical, MinHeight, 1000);
                PlaceWindow(Position);
                break;
            case PlacementField.Background:
                shade.Value = Math.Clamp(shade.Value + 5 * (horizontal - vertical), shade.Minimum, shade.Maximum);
                break;
        }
    }

    private void FinishEdit(bool commit)
    {
        var previous = editing!;
        editing = null;
        if (!commit)
        {
            Width = previous.Width;
            Height = previous.Height;
            shade.Value = previous.Shade;
            PlaceWindow(previous.Position);
        }
        SetModeNote("");
        QueueSave();
    }

    private void SetModeNote(string text)
    {
        modeNote.Text = text;
        modeNote.IsVisible = text.Length > 0;
    }

    private void UpdateShade()
    {
        byte alpha = (byte)Math.Round(255 * shade.Value / 100);
        panel.Background = new SolidColorBrush(Color.FromArgb(alpha, 18, 25, 38));
    }

    private void OnScreensChanged(object? sender, EventArgs e) => PlaceWindow(Position);

    private void PlaceWindow(PixelPoint? requested)
    {
        var screen = (requested.HasValue ? Screens.ScreenFromPoint(requested.Value) : null) ?? Screens.Primary;
        if (screen == null)
            return;

        PixelRect area = screen.WorkingArea;
        double scale = Math.Max(0.5, screen.Scaling);
        Width = Math.Min(Width, Math.Max(MinWidth, area.Width / scale));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height / scale));
        int widthPixels = (int)Math.Ceiling(Width * scale);
        int heightPixels = (int)Math.Ceiling(Height * scale);
        PixelPoint point = requested ?? new PixelPoint(area.Right - widthPixels - 20, area.Y + 20);
        Position = new PixelPoint(
            Math.Clamp(point.X, area.X, Math.Max(area.X, area.Right - widthPixels)),
            Math.Clamp(point.Y, area.Y, Math.Max(area.Y, area.Bottom - heightPixels)));
    }

    private void QueueSave()
    {
        if (!open || editing != null)
            return;
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void SavePlacement()
    {
        if (!open)
            return;
        var placement = new WindowSettings(Position.X, Position.Y, Width, Height, (int)shade.Value, ControllerSpread: true);
        if (!placement.TrySave() && !gameMode)
            SetModeNote("Не удалось сохранить положение окна.");
    }

    private enum PlacementField { Position, Size, Background }
    private sealed record PlacementEdit(PlacementField Field, PixelPoint Position, double Width, double Height, double Shade);
}
