using System.Security;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using BindHint.Input;

namespace BindHint.Desktop;

internal sealed class SettingsWindow : Window
{
    private readonly CheckBox autostart = new() { Content = "Запускать BindHint при входе в Windows" };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap };
    private bool lastKnownValue;
    private bool restoringValue;
    private readonly Button done = new() { Content = "Готово", HorizontalAlignment = HorizontalAlignment.Right };

    public SettingsWindow(WindowIcon icon, ShortcutEditor shortcuts)
    {
        Shortcuts = shortcuts;
        Title = "Настройки BindHint";
        Icon = icon;
        Width = 470;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 760;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        done.Click += (_, _) => Close();
        Content = new ScrollViewer { Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                autostart,
                status,
                shortcuts,
                done
            }
        } };
        status.IsVisible = false;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                autostart.IsChecked = lastKnownValue = WindowsAutostart.IsEnabled();
                autostart.IsCheckedChanged += OnAutostartChanged;
            }
            catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException)
            {
                autostart.IsEnabled = false;
                ShowStatus("Не удалось прочитать настройки автозагрузки Windows.");
            }
        }
        else
        {
            autostart.IsEnabled = false;
        }
    }

    public ShortcutEditor Shortcuts { get; }

    public void HandleControllerCommand(ControllerCommand command)
    {
        if (command == ControllerCommand.Back)
        {
            Close();
            return;
        }
        var targets = new[] { autostart }.Cast<Control>().Concat(Shortcuts.NavigationControls).Append(done)
            .Where(control => control.IsVisible && control.IsEnabled).ToArray();
        int current = Array.FindIndex(targets, control => control.IsFocused);
        if (command == ControllerCommand.Accept && current >= 0)
        {
            switch (targets[current])
            {
                case ToggleButton toggle:
                    toggle.IsChecked = toggle.IsChecked != true;
                    break;
                case Button button:
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    break;
                case ComboBox combo when combo.ItemCount > 0:
                    combo.SelectedIndex = (combo.SelectedIndex + 1) % combo.ItemCount;
                    break;
            }
        }
        else if (command != ControllerCommand.None && targets.Length > 0)
        {
            int offset = command is ControllerCommand.Up or ControllerCommand.Left ? -1 : 1;
            int next = current < 0 ? 0 : (current + offset + targets.Length) % targets.Length;
            targets[next].BringIntoView();
            targets[next].Focus();
        }
    }

    private void OnAutostartChanged(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (restoringValue || !OperatingSystem.IsWindows())
            return;

        bool enabled = autostart.IsChecked == true;
        try
        {
            WindowsAutostart.SetEnabled(enabled);
            lastKnownValue = enabled;
            status.IsVisible = false;
        }
        catch (Exception error) when (error is SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            restoringValue = true;
            autostart.IsChecked = lastKnownValue;
            restoringValue = false;
            ShowStatus(error is InvalidOperationException ? error.Message : "Не удалось изменить автозагрузку Windows.");
        }
    }

    private void ShowStatus(string message)
    {
        status.Text = message;
        status.IsVisible = true;
    }
}
