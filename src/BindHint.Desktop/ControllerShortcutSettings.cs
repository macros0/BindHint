using System.Text.Json;
using System.Text.Json.Serialization;
using BindHint.Input;
using BindHint.Steam;

namespace BindHint.Desktop;

internal sealed record ControllerShortcutSettings(bool ShowOnGameStart = false, string? DevicePath = null,
    bool UseRawInput = false, ShortcutBinding[]? Assignments = null)
{
    private static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BindHint", "controller-shortcuts.json");

    [JsonIgnore]
    public IEnumerable<ShortcutBinding> Bindings => (Assignments ?? []).OfType<ShortcutBinding>();

    public static ControllerShortcutSettings Read()
    {
        try
        {
            return JsonSerializer.Deserialize<ControllerShortcutSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public bool TrySave()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temporary = $"{FilePath}.{Environment.ProcessId}.tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(this));
            File.Move(temporary, FilePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public ControllerShortcutSettings WithBinding(ShortcutBinding binding) =>
        this with { Assignments = [binding, .. Bindings.Where(item => item != binding)] };
}

internal sealed record ShortcutContext(SteamProfile Profile, bool WithoutSteam = false)
{
    public bool IsDesktop => Profile.AppId == SteamProfileSource.DesktopAppId;
    public string Label => IsDesktop ? "Рабочий стол" : Profile.Layout?.Title ?? $"Игра Steam {Profile.AppId}";

    public ShortcutScope? Scope(ControllerState? state)
    {
        string? revision = WithoutSteam ? "steam-closed" : Profile.Layout?.Revision;
        return revision != null && Profile.AppId is long appId && state?.Device.Path is { Length: > 0 } path
            ? new(appId, revision, path) : null;
    }
}
