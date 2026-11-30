namespace BindHint.Steam;

public sealed record SteamProfile(long? AppId, string Status, SteamLayout? Layout = null, long? ExitedAppId = null,
    int? ForegroundGamePid = null);

public sealed class SteamProfileSource
{
    public const long DesktopAppId = 413080;
    private readonly string steamRoot;
    private readonly SnapshotFile<string[]> previousGameLog;
    private readonly SnapshotFile<string[]> gameLog;
    private readonly SnapshotFile<string[]> previousLayoutLog;
    private readonly SnapshotFile<string[]> layoutLog;
    private readonly Dictionary<string, SnapshotFile<SteamLayout>> profiles =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private (string[]? Previous, string[]? Current) gameLines;
    private (string[]? Previous, string[]? Current) layoutLines;
    private Dictionary<long, HashSet<int>> games = [];
    private Dictionary<(long AppId, int Controller), string> layouts = [];
    private readonly HashSet<long> exitedGames = [];
    private long? followedAppId;

    public SteamProfileSource(string steamRoot)
    {
        this.steamRoot = steamRoot;
        string logs = Path.Combine(steamRoot, "logs");
        previousGameLog = new(Path.Combine(logs, "gameprocess_log.previous.txt"), ReadLines);
        gameLog = new(Path.Combine(logs, "gameprocess_log.txt"), ReadLines);
        previousLayoutLog = new(Path.Combine(logs, "controller_ui.previous.txt"), ReadLines);
        layoutLog = new(Path.Combine(logs, "controller_ui.txt"), ReadLines);
    }

    public SteamProfile Read(int? foregroundPid = null, long? requestedAppId = null, bool retainPreviousGame = false)
    {
        long? gameInFocus = RunningGame(foregroundPid);
        long? appId = requestedAppId ?? gameInFocus;
        if (appId == null && retainPreviousGame && followedAppId is long previousApp && games.ContainsKey(previousApp))
            appId = previousApp;
        if (requestedAppId == null)
        {
            if (gameLines.Current != null && followedAppId is long previous && exitedGames.Contains(previous))
            {
                followedAppId = null;
                return new(null, "Игра закрыта.", ExitedAppId: previous);
            }
            if (appId is long selectedApp && (followedAppId == null || games.ContainsKey(followedAppId.Value) ||
                (foregroundPid is int pid && games[selectedApp].Contains(pid))))
                followedAppId = selectedApp;
        }
        if (appId == null)
            return new(null, games.Count > 1 ? "Переключитесь в нужную игру Steam."
                : "Запустите игру через Steam");

        var profile = ReadLayout(appId.Value);
        return foregroundPid is int foreground && games.TryGetValue(appId.Value, out var processes) && processes.Contains(foreground)
            ? profile with { ForegroundGamePid = foreground } : profile;
    }

    public SteamProfile ReadDesktop() => ReadLayout(DesktopAppId);

    private SteamProfile ReadLayout(long appId)
    {
        var currentLogs = (Previous: previousLayoutLog.Read(), Current: layoutLog.Read());
        if (layoutLines != currentLogs)
        {
            layouts = SteamLayoutLog.Read((currentLogs.Previous ?? []).Concat(currentLogs.Current ?? []), steamRoot);
            layoutLines = currentLogs;
        }

        SteamLayout? selected = null;
        bool unavailable = false;
        string[] paths = layouts.Where(entry => entry.Key.AppId == appId).Select(entry => entry.Value)
            .Distinct(profiles.Comparer).ToArray();
        foreach (string path in paths)
        {
            if (!profiles.TryGetValue(path, out var file))
                profiles[path] = file = new(path, reader => SteamLayout.Parse(reader.ReadToEnd()));
            var layout = file.Read();
            if (layout == null)
                unavailable = true;
            if (layout?.ControllerType != "controller_triton")
                continue;
            if (selected != null)
                return new(appId, "Steam загрузил несколько разных раскладок контроллера.");
            selected = layout;
        }

        if (selected != null && !unavailable)
            return new(appId, selected.Title, selected);

        return new(appId, unavailable ? "Файл раскладки Steam недоступен или имеет неподдерживаемый формат."
            : "Steam ещё не загрузил раскладку Steam Controller (2026) для этой игры.");
    }

    private long? RunningGame(int? foregroundPid)
    {
        var currentLogs = (Previous: previousGameLog.Read(), Current: gameLog.Read());
        if (gameLines != currentLogs)
        {
            exitedGames.Clear();
            games = SteamGameLog.Read((currentLogs.Previous ?? []).Concat(currentLogs.Current ?? []), exitedGames);
            gameLines = currentLogs;
        }
        return SteamGameLog.ChooseGame(games, foregroundPid);
    }

    private static string[] ReadLines(StreamReader reader)
    {
        var lines = new List<string>();
        while (reader.ReadLine() is string line)
            lines.Add(line);
        return lines.ToArray();
    }

    private sealed class SnapshotFile<T>(string path, Func<StreamReader, T> parse) where T : class
    {
        private (long Length, DateTime Modified)? stamp;
        private T? parsed;

        public T? Read()
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists)
                {
                    stamp = null;
                    parsed = null;
                    return null;
                }
                var freshStamp = (file.Length, file.LastWriteTimeUtc);
                if (stamp == freshStamp)
                    return parsed;

                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                parsed = parse(reader);
                stamp = freshStamp;
                return parsed;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                stamp = null;
                parsed = null;
                return null;
            }
        }
    }
}
