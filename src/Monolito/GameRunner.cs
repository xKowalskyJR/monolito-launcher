using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Monolito;

/// <summary>Abre o jogo e acompanha quando começa e termina.</summary>
public sealed class GameRunner
{
    private CancellationTokenSource? _watch;

    public event Action<Game>? Started;
    public event Action<Game, int>? Exited; // jogo, minutos jogados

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

    public static void Open(string target) =>
        Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    private async Task WatchAsync(Game game, Process? process, string? directory, HashSet<int> before, CancellationToken token)
    {
        bool Alive() =>
            (game.Source == "steam" && Steam.IsRunning(game.AppId!))
            || (process != null && !process.HasExited)
            || AnyProcessIn(directory, before);

        try
        {
            var waited = Stopwatch.StartNew();
            while (!Alive())
            {
                if (waited.Elapsed > TimeSpan.FromMinutes(3)) return;
                await Task.Delay(1000, token);
            }
            var played = Stopwatch.StartNew();
            Started?.Invoke(game);

            // tolera a troca entre o lançador do jogo e o jogo em si
            for (var missing = 0; missing < 3;)
            {
                await Task.Delay(1500, token);
                missing = Alive() ? 0 : missing + 1;
            }
            Exited?.Invoke(game, (int)Math.Round(played.Elapsed.TotalMinutes));
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // processo elevado que não dá para consultar: desiste de acompanhar
        }
    }

    private static bool AnyProcessIn(string? directory, HashSet<int> before)
    {
        if (string.IsNullOrEmpty(directory)) return false;
        var full = Path.GetFullPath(directory).TrimEnd('\\') + "\\";
        // pastas genéricas pegariam programas que não são o jogo
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        if (full.Length <= 3 || full.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return false;

        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (!before.Contains(p.Id) && ImagePath(p.Id)?.StartsWith(full, StringComparison.OrdinalIgnoreCase) == true)
                    return true;
            }
        }
        return false;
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
}
