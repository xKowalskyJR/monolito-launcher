using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Monolito;

/// <summary>Leitor do formato de texto da Valve (.vdf / .acf).</summary>
public static class Vdf
{
    public static Dictionary<string, object> Parse(string text)
    {
        var pos = 0;
        return Block(text, ref pos);
    }

    private static Dictionary<string, object> Block(string s, ref int pos)
    {
        var map = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        while (true)
        {
            var key = Token(s, ref pos, out var brace);
            if (key == null || (brace && key == "}")) return map;
            if (brace) continue;
            var value = Token(s, ref pos, out brace);
            if (value == null) return map;
            if (brace && value == "{") map[key] = Block(s, ref pos);
            else map[key] = value;
        }
    }

    private static string? Token(string s, ref int pos, out bool brace)
    {
        brace = false;
        while (pos < s.Length)
        {
            if (char.IsWhiteSpace(s[pos])) pos++;
            else if (s[pos] == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
                while (pos < s.Length && s[pos] != '\n') pos++;
            else break;
        }
        if (pos >= s.Length) return null;
        if (s[pos] is '{' or '}')
        {
            brace = true;
            return s[pos++].ToString();
        }
        var result = new StringBuilder();
        if (s[pos] == '"')
        {
            for (pos++; pos < s.Length && s[pos] != '"'; pos++)
            {
                if (s[pos] == '\\' && pos + 1 < s.Length) pos++;
                result.Append(s[pos]);
            }
            pos++;
        }
        else
        {
            while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] is not ('{' or '}' or '"'))
                result.Append(s[pos++]);
        }
        return result.ToString();
    }

    public static Dictionary<string, object>? Child(this Dictionary<string, object>? map, params string[] path)
    {
        foreach (var key in path)
            map = map != null && map.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
        return map;
    }

    public static string? Value(this Dictionary<string, object>? map, string key) =>
        map != null && map.TryGetValue(key, out var v) ? v as string : null;
}

public static class Steam
{
    public static string? Root =>
        (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string)?.Replace('/', '\\');

    public static bool IsRunning(string appId) =>
        Registry.GetValue($@"HKEY_CURRENT_USER\Software\Valve\Steam\Apps\{appId}", "Running", 0) is int and not 0;

    public static List<Game> Scan(Store store)
    {
        var games = new List<Game>();
        var root = Root;
        if (root == null || !Directory.Exists(root)) return games;

        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
        var folders = Read(Path.Combine(root, "steamapps", "libraryfolders.vdf")).Child("libraryfolders");
        foreach (var entry in folders?.Values.OfType<Dictionary<string, object>>() ?? [])
            if (entry.Value("path") is { } p) libraries.Add(p);

        var stats = PlayStats(root);
        foreach (var library in libraries)
        {
            var apps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var manifest in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var app = Read(manifest).Child("AppState");
                var id = app.Value("appid");
                var name = app.Value("name");
                var dir = app.Value("installdir");
                if (id == null || name == null || dir == null || IsTool(id, name)) continue;
                stats.TryGetValue(id, out var stat);
                var game = new Game
                {
                    Id = "steam-" + id, AppId = id, Source = "steam", Title = name,
                    InstallDir = Path.Combine(apps, "common", dir),
                    PlayMinutes = stat.Minutes, LastPlayed = stat.Last,
                };
                Art.FromSteamCache(store, root, game);
                games.Add(game);
            }
        }
        return games;
    }

    public static bool IsTool(string id, string name) =>
        id == "228980" || name.Contains("Redistributable", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Proton", StringComparison.Ordinal) || name.StartsWith("Steam Linux Runtime", StringComparison.Ordinal)
        || name == "SteamVR";

    private static Dictionary<string, (int Minutes, long Last)> PlayStats(string root)
    {
        var stats = new Dictionary<string, (int, long)>();
        var users = Path.Combine(root, "userdata");
        if (!Directory.Exists(users)) return stats;
        foreach (var user in Directory.EnumerateDirectories(users))
        {
            var apps = Read(Path.Combine(user, "config", "localconfig.vdf"))
                .Child("UserLocalConfigStore", "Software", "Valve", "Steam", "apps");
            foreach (var (id, value) in apps ?? [])
            {
                if (value is not Dictionary<string, object> app) continue;
                int.TryParse(app.Value("Playtime"), out var minutes);
                long.TryParse(app.Value("LastPlayed"), out var last);
                stats.TryGetValue(id, out var old);
                stats[id] = (Math.Max(minutes, old.Item1), Math.Max(last, old.Item2));
            }
        }
        return stats;
    }

    private static Dictionary<string, object> Read(string file)
    {
        try { return Vdf.Parse(File.ReadAllText(file)); }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }
}

public static class Epic
{
    public static string ManifestDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "Epic", "EpicGamesLauncher", "Data", "Manifests");

    public static List<Game> Scan(string directory)
    {
        var games = new List<Game>();
        if (!Directory.Exists(directory)) return games;
        foreach (var file in Directory.EnumerateFiles(directory, "*.item"))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                string Get(string key) =>
                    root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";

                var app = Get("AppName");
                var name = Get("DisplayName");
                // DLCs e complementos apontam para o jogo principal
                var main = Get("MainGameAppName");
                if (app == "" || name == "" || (main != "" && main != app)) continue;
                var ids = string.Join("%3A", Get("CatalogNamespace"), Get("CatalogItemId"), app);
                games.Add(new Game
                {
                    Id = "epic-" + app, AppId = ids, Source = "epic", Title = name,
                    InstallDir = Get("InstallLocation").Replace('/', '\\'),
                });
            }
            catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { }
        }
        return games;
    }
}
