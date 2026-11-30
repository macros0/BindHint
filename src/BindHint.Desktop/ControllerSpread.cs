using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using BindHint.Input;
using BindHint.Steam;

namespace BindHint.Desktop;

internal sealed class ControllerSpread : Grid
{
    private static readonly IBrush Bright = Brush("#EDF3FC");
    private static readonly IBrush Quiet = Brush("#ABBAD0");
    private static readonly IBrush Mint = Brush("#ACEDDC");
    private static readonly IBrush Shell = Brush("#253145");
    private static readonly IBrush ShellEdge = Brush("#536980");
    private static readonly IBrush Recess = Brush("#172232");
    private static readonly IBrush Assigned = Brush("#244A48");
    private static readonly IBrush AssignedEdge = Brush("#63B7A6");
    private static readonly IBrush Pressed = Brush("#73D9BC");
    private static readonly IBrush PressedText = Brush("#102D28");
    private static readonly IBrush ShortcutAccent = Brush("#FFE098");
    private static readonly IBrush ShortcutText = Brush("#392806");
    private static readonly IBrush ShortcutSurface = Brush("#3D3220");
    private static readonly IBrush DesktopAccent = Brush("#9BCBFF");
    private readonly List<Marker> front = [];
    private readonly List<Marker> back = [];
    private readonly StackPanel frontBindings = new() { Spacing = 3 };
    private readonly StackPanel backBindings = new() { Spacing = 3 };
    private readonly TextBlock frontReadings = Label("", 11, Quiet, wrap: true);
    private readonly TextBlock backReadings = Label("", 11, Quiet, wrap: true);
    private readonly TextBlock motionReadings = Label("", 11, Quiet, wrap: true);
    private readonly TextBlock shortcutLabel = Label("", 12, ShortcutAccent, wrap: true);
    private readonly Border shortcutBanner;
    private readonly BindingPressHighlight bindingPresses = new();
    private readonly List<(ControllerHint Hint, Run Text)> bindingOutputs = [];
    private LayoutView? shownLayout;
    private DesktopBindingFeedback? desktopFeedback;
    private ControllerButtons shownShortcut;
    private bool drewBindings;

    public ControllerSpread()
    {
        RowDefinitions = new RowDefinitions("Auto,*");
        RowSpacing = 8;
        var diagrams = Columns(
            Diagram("Спереди", DrawFront(), frontReadings),
            Diagram("Сзади", DrawBack(), backReadings, motionReadings));
        shortcutLabel.FontWeight = FontWeight.SemiBold;
        shortcutBanner = new Border
        {
            IsVisible = false, Background = ShortcutSurface, BorderBrush = ShortcutAccent,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 4), Child = shortcutLabel
        };
        Children.Add(new StackPanel { Spacing = 8, Children = { shortcutBanner, diagrams } });

        var bindings = Columns(frontBindings, backBindings);
        var scroll = new ScrollViewer
        {
            Content = bindings,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        SetRow(scroll, 1);
        Children.Add(scroll);
        ShowBindings(null);
    }

    public void ShowBindings(LayoutView? view)
    {
        if (drewBindings && ReferenceEquals(view, shownLayout))
            return;
        shownLayout = view;
        drewBindings = true;
        bindingOutputs.Clear();
        var inputs = view == null ? Array.Empty<ControllerHint>() : ControllerHints.Describe(view);
        var hints = inputs.ToLookup(hint => hint.Name);
        RefreshPanel(front, frontBindings, hints, view != null);
        RefreshPanel(back, backBindings, hints, view != null);

        if (view != null)
        {
            var pictured = front.Concat(back).Select(marker => marker.Name).ToHashSet();
            foreach (var extra in hints.Where(group => !pictured.Contains(group.Key)))
                backBindings.Children.Add(BindingRow(extra.Key, extra, appendDetails: true));
        }
    }

    public void ShowDesktopFeedback(DesktopBindingFeedback? feedback) => desktopFeedback = feedback;

    public void ShowLive(ControllerState? state, ControllerButtons activeShortcut = ControllerButtons.None)
    {
        if (shownShortcut != activeShortcut)
        {
            shownShortcut = activeShortcut;
            shortcutBanner.IsVisible = activeShortcut != 0;
            shortcutLabel.Text = activeShortcut == 0 ? "" : $"Сочетание BindHint · {ControllerChord.Label(activeShortcut)}";
        }

        bool otherLayer = desktopFeedback is { LayerChange: not DesktopLayerChange.None };
        var highlighted = bindingPresses.Observe(otherLayer ? null : shownLayout, state?.Buttons, Environment.TickCount64);
        foreach (var (hint, value) in bindingOutputs)
        {
            bool suggested = desktopFeedback?.Hints.Contains(hint) == true;
            bool pressed = !otherLayer && ((highlighted & hint.PressButton) != 0 || hint.Analog?.IsActive(state) == true);
            SetOutputHighlight(value, suggested ? DesktopAccent : pressed ? Pressed : Bright);
        }

        var buttons = state?.Buttons ?? ControllerButtons.None;
        foreach (var marker in front.Concat(back))
        {
            float travel = state?.Buttons.HasValue == true ? marker.Name switch
            {
                "L2" => state.LeftTrigger,
                "R2" => state.RightTrigger,
                _ => 0f
            } : 0f;
            bool down = (buttons & marker.Button) != 0 || travel >= AnalogBinding.FullPullThreshold;
            bool partial = travel >= AnalogBinding.TriggerTravelThreshold && !down;
            bool partOfShortcut = (activeShortcut & marker.Button) != 0;
            bool suggested = (otherLayer && marker.Button == ControllerButtons.L4) ||
                desktopFeedback?.Hints.Any(hint => hint.Name == marker.Name) == true;
            if (marker.Pressed != down || marker.PartiallyPulled != partial || marker.PartOfShortcut != partOfShortcut ||
                marker.DesktopSuggested != suggested)
            {
                marker.Pressed = down;
                marker.PartiallyPulled = partial;
                marker.PartOfShortcut = partOfShortcut;
                marker.DesktopSuggested = suggested;
                SetMarkerColor(marker);
            }
            if (marker.Point != null)
                UpdatePoint(marker, state?.Buttons != null ? state : null, buttons);
        }

        if (state?.Buttons == null)
        {
            frontReadings.Text = backReadings.Text = motionReadings.Text = "";
            return;
        }

        frontReadings.Text = $"Стики L {state.LeftStick:F2} · R {state.RightStick:F2}\n" +
            $"Трекпады L {PadText(state.LeftPad)} · R {PadText(state.RightPad)}";
        backReadings.Text = $"L2 {TriggerText(state.LeftTrigger)} · R2 {TriggerText(state.RightTrigger)}";
        motionReadings.Text = state.Motion switch
        {
            MotionStatus.Available => $"Гироскоп {state.Gyro?.ToString("F2") ?? "—"} рад/с\nАкселерометр {state.Accelerometer?.ToString("F2") ?? "—"} м/с²",
            MotionStatus.Error => "IMU · ошибка включения датчиков",
            MotionStatus.Blocked => "IMU · проверьте использование гироскопа в раскладке Steam",
            MotionStatus.Waiting => "IMU · ожидание измерений",
            MotionStatus.Off => "IMU · включается в настройках",
            _ => "IMU · недоступна"
        };
    }

    private static string TriggerText(float travel) => travel >= AnalogBinding.FullPullThreshold ? $"{travel:P0} (полн.)" :
        travel >= AnalogBinding.TriggerTravelThreshold ? $"{travel:P0} (част.)" : $"{travel:P0}";

    private static void SetOutputHighlight(Run value, IBrush color)
    {
        if (ReferenceEquals(value.Foreground, color))
            return;
        value.Foreground = color;
        value.FontWeight = ReferenceEquals(color, Bright) ? FontWeight.Normal : FontWeight.Bold;
    }

    private static string PadText(TouchReading? reading) => reading switch
    {
        { Touched: true } value => $"{value.Position:F2} {value.Pressure:P0}",
        { } => "—",
        _ => "недоступен"
    };

    private static void UpdatePoint(Marker marker, ControllerState? state, ControllerButtons buttons)
    {
        if (state == null)
        {
            marker.Point!.IsVisible = false;
            return;
        }

        TouchReading? pad = marker.Button == ControllerButtons.LeftPad ? state.LeftPad : state.RightPad;
        bool isPad = marker.Button is ControllerButtons.LeftPad or ControllerButtons.RightPad;
        var position = marker.Button switch
        {
            ControllerButtons.L3 => (state.LeftStick + System.Numerics.Vector2.One) * 0.5f,
            ControllerButtons.R3 => (state.RightStick + System.Numerics.Vector2.One) * 0.5f,
            _ => pad?.Position ?? default
        };
        bool touched = marker.Button switch
        {
            ControllerButtons.L3 => (buttons & ControllerButtons.LeftStickTouch) != 0,
            ControllerButtons.R3 => (buttons & ControllerButtons.RightStickTouch) != 0,
            _ => pad?.Touched == true
        };
        var point = marker.Point!;
        point.IsVisible = !isPad || touched;
        point.Fill = touched ? Pressed : Quiet;
        point.Width = point.Height = isPad ? 5 + (pad?.Pressure ?? 0) * 5 : 6;
        Canvas.SetLeft(point, Canvas.GetLeft(marker.Visual) + 4 + position.X * (marker.Visual.Width - 8) - point.Width / 2);
        Canvas.SetTop(point, Canvas.GetTop(marker.Visual) + 4 + position.Y * (marker.Visual.Height - 8) - point.Height / 2);
    }

    private static void SetMarkerColor(Marker marker)
    {
        marker.Visual.Background = marker.PartOfShortcut ? ShortcutAccent : marker.Pressed ? Pressed :
            marker.PartiallyPulled || marker.Assigned ? Assigned : Recess;
        marker.Visual.BorderBrush = marker.PartOfShortcut ? ShortcutAccent : marker.DesktopSuggested ? DesktopAccent :
            marker.Pressed || marker.PartiallyPulled ? Mint :
            marker.Assigned ? AssignedEdge : ShellEdge;
        marker.Text.Foreground = marker.PartOfShortcut ? ShortcutText : marker.Pressed ? PressedText :
            marker.DesktopSuggested ? DesktopAccent : marker.PartiallyPulled || marker.Assigned ? Mint : Quiet;
    }

    private void RefreshPanel(List<Marker> markers, StackPanel rows, ILookup<string, ControllerHint> hints, bool layoutKnown)
    {
        rows.Children.Clear();
        foreach (Marker marker in markers)
        {
            ControllerHint[] bindings = hints[marker.Name].ToArray();
            bool assigned = bindings.Length > 0;
            marker.Assigned = assigned;
            SetMarkerColor(marker);

            string status = layoutKnown ? "Нет назначения в этом слое" : "Раскладка не определена";
            if (layoutKnown && marker.Name is "Steam" or "Быстрый доступ")
                status = "Системная кнопка Steam";
            string description = assigned ? string.Join("\n", bindings.Select(WithDetail)) : status;
            string title = marker.Sensor == null ? marker.Name : $"{marker.Name} · {marker.Sensor}";
            ToolTip.SetTip(marker.Visual, $"{title}\n{description}");
            AutomationProperties.SetName(marker.Visual, $"{title}. {description}");

            if (assigned)
                rows.Children.Add(BindingRow(marker.Name, bindings, appendDetails: marker.ShowDetails));
        }
    }

    private static string WithDetail(ControllerHint hint) =>
        hint.Detail.Length == 0 ? hint.Text : $"{hint.Detail} — {hint.Text}";

    private Grid BindingRow(string name, IEnumerable<ControllerHint> hints, bool appendDetails)
    {
        var entries = hints.ToArray();
        var title = Label(name, 12, Mint, wrap: true);
        title.FontWeight = FontWeight.SemiBold;
        var value = Label("", 12, Bright, wrap: true);
        for (int i = 0; i < entries.Length; i++)
        {
            if (i > 0)
                value.Inlines!.Add(new Run("  ·  "));
            var entry = entries[i];
            var output = new Run(appendDetails || entries.Length > 1 ? WithDetail(entry) : entry.Text);
            value.Inlines!.Add(output);
            if (entry.PressButton != 0 || entry.Analog != null || entry.DesktopInput != null)
                bindingOutputs.Add((entry, output));
        }
        SetColumn(value, 1);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("96,*"), ColumnSpacing = 8, Margin = new Thickness(0, 1),
            Children = { title, value }
        };
    }

    private static Grid Columns(Control left, Control right)
    {
        SetColumn(right, 1);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 16, Children = { left, right }
        };
    }

    private static Control Diagram(string caption, Canvas canvas, params TextBlock[] sensors)
    {
        var section = new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = caption, Foreground = Quiet, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
                new Viewbox { Child = canvas, Stretch = Stretch.Uniform, MaxHeight = 176 }
            }
        };
        foreach (var sensor in sensors)
            section.Children.Add(sensor);
        return section;
    }

    private Canvas DrawFront()
    {
        Canvas canvas = Body();
        Inset(canvas, 41, 43, 63, 66, 19);
        Inset(canvas, 235, 43, 63, 66, 19);
        Button(canvas, front, "Крестовина ↑", "↑", 61, 46, 22, 21);
        Button(canvas, front, "Крестовина ←", "←", 40, 67, 22, 21);
        Button(canvas, front, "Крестовина →", "→", 82, 67, 22, 21);
        Button(canvas, front, "Крестовина ↓", "↓", 61, 88, 22, 21);
        Button(canvas, front, "Y", "Y", 255, 46, 22, 22, round: true);
        Button(canvas, front, "X", "X", 234, 67, 22, 22, round: true);
        Button(canvas, front, "B", "B", 276, 67, 22, 22, round: true);
        Button(canvas, front, "A", "A", 255, 88, 22, 22, round: true);
        Button(canvas, front, "Левый стик", "L3", 106, 47, 43, 43, round: true, sensor: "Положение и ёмкостное касание");
        Button(canvas, front, "Правый стик", "R3", 191, 47, 43, 43, round: true, sensor: "Положение и ёмкостное касание");
        Button(canvas, front, "View", "View", 122, 22, 45, 19);
        Button(canvas, front, "Menu", "Menu", 177, 22, 45, 19);
        Button(canvas, front, "Левый трекпад", "L Pad", 63, 112, 63, 51, sensor: "Координаты, касание и давление");
        Button(canvas, front, "Правый трекпад", "R Pad", 213, 112, 63, 51, sensor: "Координаты, касание и давление");
        Button(canvas, front, "Steam", "Steam", 130, 123, 44, 19);
        Button(canvas, front, "Быстрый доступ", "QAM", 177, 123, 32, 19);
        Button(canvas, front, "Гироскоп", "IMU", 149, 91, 43, 19, sensor: "6 осей: гироскоп и акселерометр");
        return canvas;
    }

    private Canvas DrawBack()
    {
        Canvas canvas = Body();
        Inset(canvas, 134, 48, 72, 82, 21);
        Inset(canvas, 150, 69, 40, 29, 8);
        Button(canvas, back, "R1", "R1", 45, 14, 72, 20);
        Button(canvas, back, "L1", "L1", 223, 14, 72, 20);
        Button(canvas, back, "R2", "R2", 45, 36, 65, 22, sensor: "Аналоговый ход и полное нажатие");
        Button(canvas, back, "L2", "L2", 230, 36, 65, 22, sensor: "Аналоговый ход и полное нажатие");
        Button(canvas, back, "R4", "R4", 58, 72, 62, 22);
        Button(canvas, back, "L4", "L4", 220, 72, 62, 22);
        Button(canvas, back, "R5", "R5", 53, 97, 62, 22);
        Button(canvas, back, "L5", "L5", 225, 97, 62, 22);
        Button(canvas, back, "Правый Grip Sense", "Grip R", 38, 129, 70, 28, sensor: "Ёмкостное касание рукоятки");
        Button(canvas, back, "Левый Grip Sense", "Grip L", 232, 129, 70, 28, sensor: "Ёмкостное касание рукоятки");
        return canvas;
    }

    private static Canvas Body()
    {
        var canvas = new Canvas { Width = 340, Height = 182 };
        canvas.Children.Add(new Avalonia.Controls.Shapes.Path
        {
            Fill = Shell, Stroke = ShellEdge, StrokeThickness = 1.8,
            Data = Geometry.Parse("M64,15 L276,15 C302,15 312,26 316,47 L330,133 C335,159 318,175 294,173 "
                + "C270,171 253,164 232,163 L108,163 C87,164 70,171 46,173 "
                + "C22,175 5,159 10,133 L24,47 C28,26 38,15 64,15 Z")
        });
        return canvas;
    }

    private static void Inset(Canvas canvas, int x, int y, int width, int height, int radius) =>
        At(canvas, new Border
        {
            Width = width, Height = height, CornerRadius = new CornerRadius(radius),
            Background = Recess, BorderBrush = ShellEdge, BorderThickness = new Thickness(0.6)
        }, x, y);

    private static void Button(Canvas canvas, List<Marker> markers, string name, string label, int x, int y,
        int width, int height, bool round = false, string? sensor = null)
    {
        var text = Label(label, label.Length > 3 ? 10 : 12, Quiet);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.FontWeight = FontWeight.SemiBold;
        var border = new Border
        {
            Width = width, Height = height, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(round ? height / 2.0 : 6), Child = text
        };
        var button = name switch
        {
            "Крестовина ↑" => ControllerButtons.Up, "Крестовина ↓" => ControllerButtons.Down,
            "Крестовина ←" => ControllerButtons.Left, "Крестовина →" => ControllerButtons.Right,
            "Левый стик" => ControllerButtons.L3, "Правый стик" => ControllerButtons.R3,
            "Левый трекпад" => ControllerButtons.LeftPad, "Правый трекпад" => ControllerButtons.RightPad,
            "Steam" => ControllerButtons.Guide, "Быстрый доступ" => ControllerButtons.QuickAccess,
            "Левый Grip Sense" => ControllerButtons.LeftGripTouch, "Правый Grip Sense" => ControllerButtons.RightGripTouch,
            _ => Enum.TryParse<ControllerButtons>(name, out var named) ? named : ControllerButtons.None
        };
        var marker = new Marker(name, border, text, sensor, button, name.EndsWith("трекпад", StringComparison.Ordinal)
            || name.EndsWith("стик", StringComparison.Ordinal) || name is "L2" or "R2");
        markers.Add(marker);
        At(canvas, border, x, y);
        if (button is ControllerButtons.L3 or ControllerButtons.R3 or ControllerButtons.LeftPad or ControllerButtons.RightPad)
        {
            marker.Point = new Ellipse { IsVisible = false, IsHitTestVisible = false };
            canvas.Children.Add(marker.Point);
        }
    }

    private static void At(Canvas canvas, Control control, int x, int y)
    {
        Canvas.SetLeft(control, x);
        Canvas.SetTop(control, y);
        canvas.Children.Add(control);
    }

    private static TextBlock Label(string text, double size, IBrush color, bool wrap = false) => new()
    {
        Text = text, FontSize = size, Foreground = color, VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap
    };

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    private sealed record Marker(string Name, Border Visual, TextBlock Text, string? Sensor, ControllerButtons Button, bool ShowDetails)
    {
        public bool Assigned { get; set; }
        public bool Pressed { get; set; }
        public bool PartiallyPulled { get; set; }
        public bool PartOfShortcut { get; set; }
        public bool DesktopSuggested { get; set; }
        public Ellipse? Point { get; set; }
    }
}
