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

    public void Launch(Game game)
    {
        var before = Process.GetProcesses().Select(p => p.Id).ToHashSet();
        Process? process = null;
        var directory = game.InstallDir;

        switch (game.Source)
        {
            case "steam":
                Open("steam://rungameid/" + game.AppId);
                break;
            case "epic":
                Open($"com.epicgames.launcher://apps/{game.AppId}?action=launch&silent=true");
                break;
            default:
                var path = game.Path?.Trim() ?? "";
                if (IsWeb(path))
                {
                    Open(path);
                    return;
                }
                if (!File.Exists(path))
                    throw new InvalidOperationException("Não achei o programa. Edite o jogo e escolha o arquivo de novo.");
                var target = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutTarget(path) : path;
                if (target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    directory = Path.GetDirectoryName(target);
                process = Process.Start(new ProcessStartInfo(path, game.Args ?? "")
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(path),
                });
                break;
        }

        _watch?.Cancel();
        _watch = new CancellationTokenSource();
        var token = _watch.Token;
        // fora da linha da interface, para nao engasgar as animacoes
        _ = Task.Run(() => WatchAsync(game, process, directory, before, token));
    }

    public static bool IsWeb(string path) =>
        path.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Abre o launcher próprio do jogo, sem contar como tempo de jogo.</summary>
    public static void OpenLauncher(Game game)
    {
        var path = game.LauncherPath?.Trim() ?? "";
        if (!IsWeb(path) && !File.Exists(path))
            throw new InvalidOperationException("Não achei o launcher deste jogo. Edite o jogo e escolha o arquivo de novo.");
        Process.Start(new ProcessStartInfo(path, game.LauncherArgs ?? "")
        {
            UseShellExecute = true,
            WorkingDirectory = IsWeb(path) ? "" : System.IO.Path.GetDirectoryName(path),
        })?.Dispose();
    }

    public static void Open(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    private async Task WatchAsync(Game game, Process? process, string? directory, HashSet<int> before, CancellationToken token)
    {
        var root = WatchedRoot(directory);
        _pids = [];
        bool Alive()
        {
            // enquanto os processos já achados seguem vivos, não precisa varrer o PC de novo
            var pids = _pids.Where(id => root != null && ImagePath(id)?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true).ToArray();
            if (pids.Length == 0) pids = ProcessesIn(root, before);
            if (process != null && !process.HasExited && !pids.Contains(process.Id)) pids = [.. pids, process.Id];
            _pids = pids;
            return pids.Length > 0 || (game.Source == "steam" && Steam.IsRunning(game.AppId!));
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

    private static int[] ProcessesIn(string? root, HashSet<int> before)
    {
        if (root == null) return [];
        var found = new List<int>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (!before.Contains(p.Id) && ImagePath(p.Id)?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true)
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

    private static string? ShortcutTarget(string link)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return null;
        try
        {
            dynamic shell = Activator.CreateInstance(type)!;
            return (string)shell.CreateShortcut(link).TargetPath;
        }
        catch (COMException) { return null; }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
}
