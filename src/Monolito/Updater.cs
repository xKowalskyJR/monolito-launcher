using System.ComponentModel;
using System.Diagnostics;

namespace Monolito;

/// <summary>
/// Atualização pelo git: o programa mora em dist\ dentro da pasta do projeto, então basta
/// ver se há uma tag de versão mais nova no GitHub. Usa o login do git que já está no PC,
/// por isso funciona com repositório privado e sem guardar senha nenhuma.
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

    /// <summary>Maior tag no formato vX.Y.Z.</summary>
    public static Version? Latest(IEnumerable<string> lines) => lines
        .Select(l => l.Trim().Split('/').Last())
        .Select(t => t.StartsWith('v') && Version.TryParse(t[1..], out var v) ? v : null)
        .Where(v => v != null)
        .Max();

    public static async Task<(bool Available, string Latest)> CheckAsync(string current)
    {
        var root = FindRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("Para atualizar, rode o programa pela pasta do projeto.");
        var output = await GitAsync(root, "ls-remote", "--tags", "--refs", "origin");
        var latest = Latest(output.Split('\n'))
            ?? throw new InvalidOperationException("Nenhuma versão publicada ainda.");
        return (latest > Version.Parse(current), latest.ToString());
    }

    /// <summary>Abre o script que espera o launcher fechar, baixa, compila e reabre.</summary>
    public static void Apply()
    {
        var root = FindRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("Para atualizar, rode o programa pela pasta do projeto.");
        var start = new ProcessStartInfo("powershell.exe") { WorkingDirectory = root, UseShellExecute = false };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(root, "atualizar.ps1"), "-EsperarPid", Environment.ProcessId.ToString() })
            start.ArgumentList.Add(a);
        Process.Start(start)?.Dispose();
    }

    private static async Task<string> GitAsync(string root, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        // nunca ficar preso esperando senha numa janela escondida
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "never";
        try
        {
            using var git = Process.Start(start)!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var output = git.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = git.StandardError.ReadToEndAsync(timeout.Token);
            await git.WaitForExitAsync(timeout.Token);
            if (git.ExitCode != 0) throw new InvalidOperationException("Não consegui falar com o GitHub: " + (await error).Trim().Split('\n')[0]);
            return await output;
        }
        catch (Win32Exception) { throw new InvalidOperationException("Git não encontrado neste PC."); }
        catch (OperationCanceledException) { throw new InvalidOperationException("O GitHub demorou demais para responder."); }
    }
}
