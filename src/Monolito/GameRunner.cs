using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Monolito;

/// <summary>Abre o jogo e acompanha quando começa e termina.</summary>
public sealed class GameRunner
{
    private CancellationTokenSource? _watch;

    public event Action<Game>? Started;
    public event Action<Game, int, bool>? Exited; // jogo, minutos jogados, trocado por outro

    public Game? Running { get; private set; }
    private volatile int[] _pids = []; // processos do jogo aberto, para voltar a ele ou fechar

    /// <summary>Traz a janela do jogo para a frente.</summary>
    public bool Focus()
    {
        foreach (var window in Windows())
        {
            if (IsIconic(window)) ShowWindow(window, 9 /* restaurar */);
            SetForegroundWindow(window); // se o Windows recusar, o launcher saindo da frente já mostra o jogo
            return true;
        }
        return false;
    }

    public bool HasWindow => Windows().Count > 0;

    /// <summary>Pede para o jogo fechar, como clicar no X. Nunca mata o processo.</summary>
    public bool CloseGame() => Windows().Count(window => PostMessage(window, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero)) > 0;

    private List<IntPtr> Windows()
    {
        var windows = new List<IntPtr>();
        foreach (var pid in _pids)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (p.MainWindowHandle != IntPtr.Zero) windows.Add(p.MainWindowHandle);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
        }
        return windows;
    }

    /// <summary>Pasta onde o jogo está instalado, ou null quando não dá para saber (link de site).</summary>
    public static string? Folder(Game game, Store store)
    {
        if (Directory.Exists(game.InstallDir)) return game.InstallDir;
        var path = game.Path?.Trim().Trim('"');
        if (string.IsNullOrEmpty(path) || IsWeb(path)) return null;
        if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
        {
            // atalho da Steam na área de trabalho: a pasta é a do jogo importado
            if (!File.Exists(path)) return null;
            var id = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path), @"steam://rungameid/(\d+)");
            var dir = id.Success ? store.Find("steam-" + id.Groups[1].Value)?.InstallDir : null;
            return Directory.Exists(dir) ? dir : null;
        }
        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            var target = ShortcutTarget(path);
            if (Directory.Exists(target)) return target;
            if (!string.IsNullOrEmpty(target)) path = target;
        }
        var folder = System.IO.Path.GetDirectoryName(path);
        return Directory.Exists(folder) ? folder : null;
    }

    /// <summary>Espaço ocupado pela pasta; desiste se demorar demais.</summary>
    public static long? Size(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var clock = Stopwatch.StartNew();
        long total = 0;
        try
        {
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
            {
                total += file.Length;
                if (clock.Elapsed > TimeSpan.FromSeconds(20)) return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return total;
    }

    public void Launch(Game game, bool launcher = false)
    {
        var before = Process.GetProcesses().Select(p => p.Id).ToHashSet();
        Process? process = null;
        // pastas onde o jogo pode aparecer
        var folders = new List<string?> { game.InstallDir };

        switch (launcher ? "manual" : game.Source)
        {
            case "steam":
                Open("steam://rungameid/" + game.AppId);
                break;
            case "epic":
                Open($"com.epicgames.launcher://apps/{game.AppId}?action=launch&silent=true");
                break;
            default:
                var path = (launcher ? game.LauncherPath : game.Path)?.Trim() ?? "";
                if (IsWeb(path))
                {
                    Open(path);
                    return;
                }
                if (!File.Exists(path))
                    throw new InvalidOperationException(launcher
                        ? "Não achei o launcher deste jogo. Edite o jogo e escolha o arquivo de novo."
                        : "Não achei o programa. Edite o jogo e escolha o arquivo de novo.");
                // a pasta de início importa: muitos jogos guardam cache de shaders relativo a ela
                var custom = launcher ? null : game.WorkDir?.Trim();
                if (!string.IsNullOrEmpty(custom) && !Directory.Exists(custom))
                    throw new InvalidOperationException("A pasta de início deste jogo não existe mais.");
                var start = string.IsNullOrEmpty(custom) ? System.IO.Path.GetDirectoryName(path)! : custom;

                folders = [ProgramFolder(path), custom];
                if (System.IO.Path.GetExtension(path).ToLowerInvariant() is ".bat" or ".cmd")
                    folders.Add(System.IO.Path.GetDirectoryName(path));
                // o launcher abre o jogo, que pode estar em outra pasta
                if (launcher && File.Exists(game.Path)) folders.Add(ProgramFolder(game.Path));
                process = ProcessLauncher.Start(new StartRequest(path, (launcher ? game.LauncherArgs : game.Args) ?? "", start,
                    ProcessLauncher.ParseEnv(game.Env), game.Priority), game.RunAsAdmin);
                break;
        }

        _watch?.Cancel();
        _watch = new CancellationTokenSource();
        var token = _watch.Token;
        // fora da linha da interface, para nao engasgar as animacoes
        _ = Task.Run(() => WatchAsync(game, process, folders, before, token, launcher));
    }

    /// <summary>Pasta do programa (seguindo atalho), ou null quando o arquivo não é um programa.</summary>
    private static string? ProgramFolder(string path)
    {
        var target = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutTarget(path) : path;
        return target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? System.IO.Path.GetDirectoryName(target) : null;
    }

    public static bool IsWeb(string path) =>
        path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("http://", StringComparison.OrdinalIgnoreCase);


    public static void Open(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    private async Task WatchAsync(Game game, Process? process, List<string?> folders, HashSet<int> before, CancellationToken token, bool launcher)
    {
        var roots = folders.Select(WatchedRoot).OfType<string>().ToArray();
        var named = System.IO.Path.GetFileNameWithoutExtension(game.WatchProcess?.Trim());
        // com o nome informado, ele é o jogo; pelo launcher, vale o nome ou a pasta
        var byName = !string.IsNullOrEmpty(named);
        var onlyName = byName && !launcher;
        var boosted = new HashSet<int>();
        _pids = [];
        bool Alive()
        {
            // enquanto os processos já achados seguem vivos, não precisa varrer o PC de novo
            var pids = _pids.Where(id => (!onlyName && Inside(id, roots)) || (byName && IsNamed(id, named!))).ToArray();
            if (pids.Length == 0)
            {
                if (byName) pids = Named(named!, before);
                if (pids.Length == 0 && !onlyName) pids = ProcessesIn(roots, before);
            }
            if (!onlyName && process != null && !process.HasExited && !pids.Contains(process.Id)) pids = [.. pids, process.Id];
            _pids = pids;
            foreach (var id in pids.Where(boosted.Add)) Boost(id, game.Priority);
            return pids.Length > 0 || (!onlyName && game.Source == "steam" && !launcher && Steam.IsRunning(game.AppId!));
        }

        Stopwatch? played = null;
        var interrupted = false;
        try
        {
            var waited = Stopwatch.StartNew();
            while (!Alive())
            {
                if (waited.Elapsed > TimeSpan.FromMinutes(3)) return;
                await Task.Delay(1000, token);
            }
            played = Stopwatch.StartNew();
            Running = game;
            Started?.Invoke(game);

            // tolera a troca entre o lançador do jogo e o jogo em si
            for (var missing = 0; missing < 3;)
            {
                await Task.Delay(2000, token);
                missing = Alive() ? 0 : missing + 1;
            }
        }
        catch (OperationCanceledException) { interrupted = true; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // processo elevado que não dá para consultar: desiste de acompanhar
        }
        if (played == null) return;
        if (Running == game) Running = null;
        Exited?.Invoke(game, (int)Math.Round(played.Elapsed.TotalMinutes), interrupted);
    }

    private static string? WatchedRoot(string? directory)
    {
        if (string.IsNullOrEmpty(directory)) return null;
        var full = System.IO.Path.GetFullPath(directory).TrimEnd('\\') + "\\";
        // pastas genéricas pegariam programas que não são o jogo
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        return full.Length <= 3 || full.StartsWith(windows, StringComparison.OrdinalIgnoreCase) ? null : full;
    }

    private static int[] Named(string name, HashSet<int> before)
    {
        var found = new List<int>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
                if (!before.Contains(p.Id)) found.Add(p.Id);
        }
        return [.. found];
    }

    private static bool IsNamed(int pid, string name)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return false; }
    }

    private static void Boost(int pid, string? priority)
    {
        if (priority == null) return;
        try
        {
            using var p = Process.GetProcessById(pid);
            ProcessLauncher.SetPriority(p, priority);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
    }

    private static bool Inside(int pid, string[] roots) =>
        ImagePath(pid) is { } image && roots.Any(root => image.StartsWith(root, StringComparison.OrdinalIgnoreCase));

    private static int[] ProcessesIn(string[] roots, HashSet<int> before)
    {
        if (roots.Length == 0) return [];
        var found = new List<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (!before.Contains(p.Id) && Inside(p.Id, roots))
                    found.Add(p.Id);
            }
        }
        return [.. found];
    }
    private static string? ImagePath(int pid)
    {
        var handle = OpenProcess(0x1000 /* consulta limitada */, false, pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var name = new StringBuilder(1024);
            var size = name.Capacity;
            return QueryFullProcessImageName(handle, 0, name, ref size) ? name.ToString() : null;
        }
        finally { CloseHandle(handle); }
    }

    private static string? ShortcutTarget(string link) => ProcessLauncher.Shortcut(link)?.Target;

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
}
