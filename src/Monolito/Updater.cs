using System.ComponentModel;
using System.Diagnostics;

namespace Monolito;

/// <summary>
/// Atualização. Rodando de dist\ dentro da pasta do projeto, usa o git: vê a tag mais nova, baixa e compila.
/// Em qualquer outra pasta (versão portátil), baixa o zip da última release (ver Releases).
/// </summary>
public static class Updater
{
    public static string? FindRoot(string start)
    {
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")) && File.Exists(Path.Combine(dir.FullName, "atualizar.ps1")))
                return dir.FullName;
        return null;
    }

    // a pasta do projeto, só quando o programa roda de dentro de dist\
    private static string? ProjectRoot()
    {
        var root = FindRoot(AppContext.BaseDirectory);
        return root != null && Path.GetFullPath(AppContext.BaseDirectory).TrimEnd('\\').Equals(Path.Combine(root, "dist"), StringComparison.OrdinalIgnoreCase)
            ? root : null;
    }

    /// <summary>Maior tag no formato vX.Y.Z.</summary>
    public static Version? Latest(IEnumerable<string> lines) => lines
        .Select(l => l.Trim().Split('/').Last())
        .Select(t => t.StartsWith('v') && Version.TryParse(t[1..], out var v) ? v : null)
        .Where(v => v != null)
        .Max();

    public static async Task<(bool Available, string Latest)> CheckAsync(string current)
    {
        var root = ProjectRoot();
        if (root == null)
        {
            var release = await Releases.LatestAsync();
            return (release.Version > Version.Parse(current), release.Version.ToString());
        }
        var output = await RunAsync(root, "git", TimeSpan.FromSeconds(20), "ls-remote", "--tags", "--refs", "origin");
        var latest = Latest(output.Split('\n'))
            ?? throw new InvalidOperationException("Nenhuma versão publicada ainda.");
        return (latest > Version.Parse(current), latest.ToString());
    }

    /// <summary>
    /// Baixa, compila numa pasta à parte e troca os arquivos, tudo sem abrir janela.
    /// Devolve o programa novo, pronto para ser aberto.
    /// </summary>
    public static async Task<string> UpdateAsync(Action<int, string> progress)
    {
        var root = ProjectRoot();
        if (root == null)
        {
            var folder = AppContext.BaseDirectory;
            await Releases.InstallAsync(await Releases.LatestAsync(), folder, progress);
            return Path.Combine(folder, "Monolito.exe");
        }
        var dist = Path.Combine(root, "dist");

        progress(8, "Baixando a versão nova…");
        await RunAsync(root, "git", TimeSpan.FromSeconds(90), "pull", "--ff-only", "--tags", "--quiet");

        var stage = Path.Combine(root, "dist-novo");
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        var build = RunAsync(root, "dotnet", TimeSpan.FromMinutes(5),
            "publish", Path.Combine("src", "Monolito", "Monolito.csproj"), "-c", "Release", "-o", stage, "--nologo");
        // o compilador não diz quanto falta: a barra anda devagar até ele terminar
        for (double percent = 30; !build.IsCompleted; percent += (88 - percent) * 0.05)
        {
            progress((int)percent, "Preparando a versão nova…");
            await Task.WhenAny(build, Task.Delay(400));
        }
        await build;

        progress(94, "Instalando…");
        Swap(stage, dist);
        progress(100, "Reiniciando…");
        return Path.Combine(dist, "Monolito.exe");
    }

    /// <summary>
    /// Põe os arquivos novos no lugar. O Windows deixa renomear um programa aberto, então o antigo
    /// vira .velho e é apagado na próxima abertura. Se algo falhar, volta tudo como estava.
    /// </summary>
    public static void Swap(string from, string to)
    {
        var done = new List<(string Target, string? Old)>();
        try
        {
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                string? old = null;
                if (File.Exists(target))
                {
                    old = $"{target}.{DateTime.UtcNow.Ticks:x}.velho";
                    File.Move(target, old);
                }
                done.Add((target, old));
                File.Move(file, target);
            }
        }
        catch
        {
            foreach (var (target, old) in Enumerable.Reverse(done))
            {
                if (File.Exists(target)) File.Delete(target);
                if (old != null) File.Move(old, target);
            }
            throw;
        }
        Directory.Delete(from, true);
    }

    public static void CleanOld(string folder)
    {
        foreach (var file in Directory.GetFiles(folder, "*.velho", SearchOption.AllDirectories))
        {
            try { File.Delete(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // fica para a próxima
        }
    }

    /// <summary>O login do GitHub que o git já guarda neste PC (só lido na hora, nunca gravado).</summary>
    public static async Task<string?> GitLoginAsync()
    {
        try
        {
            var output = await RunAsync(AppContext.BaseDirectory, "git", TimeSpan.FromSeconds(15), "protocol=https\nhost=github.com\n\n", "credential", "fill");
            return output.Split('\n').FirstOrDefault(l => l.StartsWith("password="))?[9..].Trim();
        }
        catch (InvalidOperationException) { return null; } // sem git ou sem login salvo
    }

    private static Task<string> RunAsync(string folder, string program, TimeSpan limit, params string[] args) =>
        RunAsync(folder, program, limit, null, args);

    private static async Task<string> RunAsync(string folder, string program, TimeSpan limit, string? input, params string[] args)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = input != null,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        // nunca ficar preso esperando senha numa janela escondida
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "never";
        try
        {
            using var process = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(limit);
            if (input != null)
            {
                await process.StandardInput.WriteAsync(input);
                process.StandardInput.Close();
            }
            try
            {
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode == 0) return await output;
                var reason = ((await error) + (await output)).Trim().Split('\n')[0];
                throw new InvalidOperationException($"A atualização parou no {program}: {reason}");
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException($"A atualização demorou demais no {program}.");
            }
        }
        catch (Win32Exception) { throw new InvalidOperationException($"Não achei o {program} neste PC."); }
    }
}
