using System.Text.Json;

namespace BindHint.Desktop;

internal sealed record WindowSettings(int? X = null, int? Y = null, double Width = 720, double Height = 600,
    int BackgroundPercent = 82, bool ControllerSpread = false)
{
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BindHint", "window.json");

    public static WindowSettings Read()
    {
        try
        {
            return JsonSerializer.Deserialize<WindowSettings>(File.ReadAllText(FilePath)) ?? new();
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
            string tempPath = $"{FilePath}.{Environment.ProcessId}.tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(this));
            File.Move(tempPath, FilePath, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
