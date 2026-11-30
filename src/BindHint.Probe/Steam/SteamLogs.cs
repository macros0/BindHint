using System.Globalization;
using System.Text.RegularExpressions;

namespace BindHint.Steam;

public static partial class SteamGameLog
{
    public static Dictionary<long, HashSet<int>> Read(IEnumerable<string> lines, HashSet<long>? exited = null)
    {
        var games = new Dictionary<long, HashSet<int>>();
        Apply(games, lines, exited);
        return games;
    }

    public static void Apply(Dictionary<long, HashSet<int>> games, IEnumerable<string> lines, HashSet<long>? exited = null)
    {
        foreach (string line in lines)
        {
            int start = line.IndexOf("] ", StringComparison.Ordinal);
            if (start < 0)
                continue;

            string message = line[(start + 2)..];
            if (message.StartsWith("Client version: ", StringComparison.Ordinal))
            {
                games.Clear();
                exited?.Clear();
                continue;
            }

            Match process = ProcessChange().Match(message);
            if (process.Success &&
                long.TryParse(process.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long appId) &&
                int.TryParse(process.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
            {
                if (process.Groups[2].Value == "adding")
                {
                    exited?.Remove(appId);
                    if (!games.TryGetValue(appId, out var pids))
                        games[appId] = pids = [];
                    pids.Add(pid);
                }
                else if (games.TryGetValue(appId, out var pids) && pids.Remove(pid) && pids.Count == 0)
                {
                    games.Remove(appId);
                }
                continue;
            }

            Match removed = GameRemoved().Match(message);
            if (removed.Success &&
                long.TryParse(removed.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long removedApp))
            {
                games.Remove(removedApp);
                exited?.Add(removedApp);
            }
        }
    }

    public static long? ChooseGame(Dictionary<long, HashSet<int>> games, int? foregroundPid)
    {
        if (games.Count == 1)
            return games.Keys.Single();
        if (foregroundPid is not int pid)
            return null;

        var matches = games.Where(game => game.Value.Contains(pid)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0].Key : null;
    }

    [GeneratedRegex(@"^AppID (\d+) (adding|no longer tracking) PID (\d+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex ProcessChange();

    [GeneratedRegex(@"^Remove (\d+) from running list\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex GameRemoved();
}

public static partial class SteamLayoutLog
{
    public static Dictionary<(long AppId, int Controller), string> Read(IEnumerable<string> lines, string? steamRoot = null)
    {
        var layouts = new Dictionary<(long AppId, int Controller), string>();
        foreach (string line in lines)
        {
            Match loaded = LoadedConfig().Match(line);
            if (!loaded.Success ||
                !long.TryParse(loaded.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long appId) ||
                !int.TryParse(loaded.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int controller))
                continue;

            string path = loaded.Groups[3].Value.Trim().Trim('"');
            if (steamRoot != null && (path.StartsWith("controller_base/", StringComparison.OrdinalIgnoreCase) ||
                path.StartsWith("controller_base\\", StringComparison.OrdinalIgnoreCase)) &&
                !path.Split('/', '\\').Contains(".."))
                path = Path.Combine(steamRoot, path);
            if (Path.IsPathFullyQualified(path))
                layouts[(appId, controller)] = path;
        }
        return layouts;
    }

    [GeneratedRegex(@"\]\s+Loaded Config for .*? Path for App ID (\d+), Controller (\d+):\s*(.+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex LoadedConfig();
}
