using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Monolito;

/// <summary>O que abrir, e como. Vai inteiro para o ajudante quando o jogo pede administrador.</summary>
public sealed record StartRequest(string File, string Args, string Folder, Dictionary<string, string> Env, string? Priority);

public static class ProcessLauncher
{
    public const string ElevatedSwitch = "--elevado";

    /// <summary>Lê as linhas NOME=valor. Linha vazia ou começando com # é ignorada.</summary>
    public static Dictionary<string, string> ParseEnv(string? text)
    {
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var equals = line.IndexOf('=');
            if (equals <= 0) throw new InvalidOperationException($"Variável de ambiente sem “=”: {line}");
            var value = line[(equals + 1)..].Trim();
            if (value.Length > 1 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
            env[line[..equals].Trim()] = Environment.ExpandEnvironmentVariables(value);
        }
        return env;
    }

    /// <summary>Abre o programa. Devolve o processo quando dá para acompanhar por ele.</summary>
    public static Process? Start(StartRequest request, bool admin)
    {
        try
        {
            if (!admin) return Direct(request);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 740) { } // o programa exige administrador
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw Cancelled(); }

        // um ajudante elevado aplica variáveis e prioridade. Os dados vão na linha de comando,
        // que ninguém consegue trocar enquanto o Windows pergunta se pode
        var info = new ProcessStartInfo(Application.ExecutablePath, $"{ElevatedSwitch} {Encode(request)}") { UseShellExecute = true, Verb = "runas" };
        try
        {
            using var helper = Process.Start(info);
            if (helper != null && helper.WaitForExit(20000) && helper.ExitCode != 0)
                throw new InvalidOperationException("Não consegui abrir o jogo como administrador.");
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223) { throw Cancelled(); }
        return null;
    }

    private static InvalidOperationException Cancelled() => new("Você cancelou o pedido de administrador.");

    public static string Encode(StartRequest request) => Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request)));

    /// <summary>Roda dentro do ajudante elevado.</summary>
    public static int RunElevated(string encoded)
    {
        try
        {
            var request = JsonSerializer.Deserialize<StartRequest>(Encoding.UTF8.GetString(Convert.FromBase64String(encoded)))!;
            Direct(request)?.Dispose();
            return 0;
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FormatException or JsonException or IOException)
        {
            return 1;
        }
    }

    private static Process? Direct(StartRequest request)
    {
        var (file, args, folder, env, priority) = request;
        var extension = Path.GetExtension(file).ToLowerInvariant();
        ProcessStartInfo info;
        // sem variáveis, o Windows abre como num duplo clique (.lnk, .url e .bat inclusive)
        if (env.Count == 0 || extension == ".url")
            info = new ProcessStartInfo(file, args) { UseShellExecute = true, WorkingDirectory = folder };
        else
        {
            // com variáveis o processo tem de ser criado direto: atalho e .bat precisam ser traduzidos
            if (extension == ".lnk" && Shortcut(file) is { Target.Length: > 0 } link)
            {
                file = link.Target;
                args = $"{link.Arguments} {args}".Trim();
                extension = Path.GetExtension(file).ToLowerInvariant();
            }
            if (extension is ".bat" or ".cmd")
            {
                args = $"/d /s /c \"\"{file}\" {args}\"";
                file = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            }
            info = new ProcessStartInfo(file, args) { UseShellExecute = false, WorkingDirectory = folder };
            foreach (var (name, value) in env) info.Environment[name] = value;
        }
        var process = Process.Start(info);
        if (process != null) SetPriority(process, priority);
        return process;
    }

    public static void SetPriority(Process process, string? priority)
    {
        ProcessPriorityClass? wanted = priority switch
        {
            "above" => ProcessPriorityClass.AboveNormal,
            "high" => ProcessPriorityClass.High,
            _ => null,
        };
        if (wanted == null) return;
        try { process.PriorityClass = wanted.Value; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException) { } // protegido ou já fechou
    }

    public static (string Target, string Arguments)? Shortcut(string link)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return null;
        try
        {
            dynamic shell = Activator.CreateInstance(type)!;
            var shortcut = shell.CreateShortcut(link);
            return ((string)shortcut.TargetPath, (string)shortcut.Arguments);
        }
        catch (COMException) { return null; }
    }

    /// <summary>Comando de antes ou depois do jogo, sem janela. Com espera, segura até terminar (ou o prazo).</summary>
    public static async Task RunCommandAsync(string command, string? folder, TimeSpan? wait = null)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{command.Trim()}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Directory.Exists(folder) ? folder : "",
        };
        using var process = Process.Start(info);
        if (process == null || wait == null) return;
        using var limit = new CancellationTokenSource(wait.Value);
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { } // continua rodando; o jogo não fica preso esperando
    }
}
