using System.Text.Json;

namespace Monolito;

public sealed class Game
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Type { get; set; } = "game";     // só "game" aparece na tela
    public string Source { get; set; } = "manual"; // manual | steam | epic
    public string? AppId { get; set; }
    public string? Path { get; set; }
    public string? Args { get; set; }
    public string? InstallDir { get; set; }
    public string? LauncherPath { get; set; } // launcher próprio do jogo, aberto à parte
    public string? LauncherArgs { get; set; }
    public string? WorkDir { get; set; }      // pasta de início; vazio = a do executável
    public string? Env { get; set; }          // uma variável NOME=valor por linha
    public bool RunAsAdmin { get; set; }
    public string? Priority { get; set; }     // null | above | high
    public string? OnLaunch { get; set; }     // null (usa Configurações) | keep | minimize | tray | close
    public string? WatchProcess { get; set; } // processo que é o jogo de verdade
    public string? PreCommand { get; set; }
    public string? PostCommand { get; set; }
    public string? Cover { get; set; }
    public string? Hero { get; set; }
    public string? Logo { get; set; }
    public int PlayMinutes { get; set; }
    public long LastPlayed { get; set; }
    public bool Favorite { get; set; }
    public bool Hidden { get; set; }
    public bool Missing { get; set; } // importado que não está mais instalado
}

public sealed class Settings
{
    public string Name { get; set; } = Environment.UserName;
    public bool Sounds { get; set; } = true;
    public bool Music { get; set; } = true;
    public int Volume { get; set; } = 60;
    public bool BootAnimation { get; set; } = true;
    public bool MinimizeOnPlay { get; set; } = true;
    /// <summary>"Minimizar" vai para a bandeja, sem ficar na barra de tarefas. Quem já usava o padrão passa a ter isso.</summary>
    public bool TrayOnPlay { get; set; } = true;
    public bool ReturnOnExit { get; set; } = true;
    public bool Autostart { get; set; }
    public bool OnlineArt { get; set; } = true;
    public bool CheckUpdates { get; set; } = true;
    public bool CloseOnPlay { get; set; }
    public bool PadLight { get; set; } = true;
    public int BreakMinutes { get; set; } = 120; // 0 = sem aviso de pausa
    public bool FreeGames { get; set; } = true;
    public bool LowBattery { get; set; } = true;
    public bool PadMouse { get; set; } = true;
    public bool Rumble { get; set; } = true; // vibrar junto dos avisos
    public bool StartInTray { get; set; } = true; // ligando o PC, começa escondido na bandeja
    public string GridDbKey { get; set; } = "";
    public string? Photo { get; set; }
    public string Color { get; set; } = "#1b56d6";
    public string Motto { get; set; } = "";
}

public sealed class Store
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _libraryFile, _settingsFile;
    public string DataDir { get; }
    public string ArtDir { get; }
    public List<Game> Games { get; private set; }
    public Settings Settings { get; set; }
    /// <summary>Nada salvo ainda: a tela de boas-vindas aparece antes de procurar jogos.</summary>
    public bool FirstRun { get; set; }

    public Store(string dataDir)
    {
        DataDir = dataDir;
        ArtDir = System.IO.Path.Combine(dataDir, "art");
        Directory.CreateDirectory(ArtDir);
        _libraryFile = System.IO.Path.Combine(dataDir, "library.json");
        _settingsFile = System.IO.Path.Combine(dataDir, "settings.json");
        FirstRun = !File.Exists(_libraryFile) && !File.Exists(_settingsFile);
        Games = Load<List<Game>>(_libraryFile) ?? [];
        Settings = Load<Settings>(_settingsFile) ?? new Settings();
    }

    private static T? Load<T>(string file) where T : class
    {
        if (!File.Exists(file)) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json);
        }
        catch (JsonException)
        {
            // arquivo corrompido: guarda uma cópia em vez de perder os dados
            File.Copy(file, $"{file}.corrompido-{DateTime.Now:yyyyMMdd-HHmmss}", true);
            return null;
        }
    }

    private static void Write(string file, object value)
    {
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, file, true);
    }

    public void SaveGames() => Write(_libraryFile, Games);
    /// <summary>Troca tudo de uma vez (importar backup).</summary>
    public void Replace(List<Game> games, Settings settings)
    {
        Games = games;
        Settings = settings;
        SaveGames();
        SaveSettings();
        FirstRun = false;
    }
    public void SaveSettings() => Write(_settingsFile, Settings);

    public IEnumerable<Game> Visible => Games.Where(g => !g.Missing && g.Type == "game"); // atalhos de mídia antigos ficam guardados, sem aparecer
    public Game? Find(string id) => Games.FirstOrDefault(g => g.Id == id);

    /// <summary>Cria ou atualiza com os campos que a tela pode editar.</summary>
    public Game Upsert(Game incoming)
    {
        var game = Find(incoming.Id);
        if (game == null)
        {
            game = new Game { Id = Guid.NewGuid().ToString("n"), Source = "manual" };
            Games.Add(game);
        }
        game.Title = incoming.Title.Trim();
        game.Type = "game";
        if (game.Source == "manual")
        {
            game.Path = incoming.Path?.Trim().Trim('"');
            game.Args = incoming.Args?.Trim();
            game.LauncherPath = incoming.LauncherPath?.Trim().Trim('"');
            game.LauncherArgs = incoming.LauncherArgs?.Trim();
            game.WorkDir = incoming.WorkDir?.Trim().Trim('"');
            game.Env = incoming.Env?.Trim();
            game.RunAsAdmin = incoming.RunAsAdmin;
        }
        game.Priority = incoming.Priority;
        game.OnLaunch = incoming.OnLaunch;
        game.WatchProcess = incoming.WatchProcess?.Trim().Trim('"');
        game.PreCommand = incoming.PreCommand?.Trim();
        game.PostCommand = incoming.PostCommand?.Trim();
        game.Cover = incoming.Cover;
        game.Hero = incoming.Hero;
        game.Logo = incoming.Logo;
        game.Favorite = incoming.Favorite;
        game.Hidden = incoming.Hidden;
        SaveGames();
        return game;
    }

    /// <summary>Junta o que foi achado nas lojas sem apagar o que você personalizou.</summary>
    public int Merge(IReadOnlyCollection<Game> found, IReadOnlyCollection<string> scannedSources)
    {
        var added = 0;
        foreach (var f in found)
        {
            var game = Find(f.Id);
            if (game == null)
            {
                Games.Add(f);
                added++;
                continue;
            }
            game.Missing = false;
            game.InstallDir = f.InstallDir;
            game.PlayMinutes = Math.Max(game.PlayMinutes, f.PlayMinutes);
            game.LastPlayed = Math.Max(game.LastPlayed, f.LastPlayed);
            game.Cover ??= f.Cover;
            game.Hero ??= f.Hero;
            game.Logo ??= f.Logo;
        }
        var ids = found.Select(f => f.Id).ToHashSet();
        foreach (var game in Games.Where(g => scannedSources.Contains(g.Source) && !ids.Contains(g.Id)))
            game.Missing = true;
        SaveGames();
        return added;
    }
}
