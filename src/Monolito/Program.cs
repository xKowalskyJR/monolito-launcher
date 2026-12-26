namespace Monolito;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string? Option(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        // ajudante elevado: abre um jogo que pede administrador e sai
        if (Option(ProcessLauncher.ElevatedSwitch) is { } request)
        {
            Environment.ExitCode = ProcessLauncher.RunElevated(request);
            return;
        }

        // --controle arquivo.txt: mostra o que o launcher enxerga dos controles
        if (Option("--controle") is { } log)
        {
            ControllerProbe(Path.GetFullPath(log));
            return;
        }

        var selfTest = Option("--selftest");
        if (selfTest != null) selfTest = Path.GetFullPath(selfTest);
        var data = Option("--data")
            ?? (selfTest != null ? Path.Combine(selfTest, "data") : null)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonolitoLauncher");

        // depois de atualizar, espera o programa antigo sair antes de abrir
        if (int.TryParse(Option("--esperar"), out var previous))
        {
            try { System.Diagnostics.Process.GetProcessById(previous).WaitForExit(20000); }
            catch (ArgumentException) { } // já saiu
        }
        Updater.CleanOld(AppContext.BaseDirectory);

        // Uma instância só: abrir de novo traz a janela que já existe.
        // Outra pasta de dados conta como outro launcher (usado nos testes).
        var normal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MonolitoLauncher");
        var suffix = selfTest != null ? ".test"
            : Path.GetFullPath(data).Equals(normal, StringComparison.OrdinalIgnoreCase) ? ""
            : "." + Art.Normalize(Path.GetFullPath(data));
        using var mutex = new Mutex(true, "MonolitoLauncher" + suffix, out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "MonolitoLauncher.Show" + suffix);
        if (!first)
        {
            show.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        // na primeira abertura não começa escondido: a pessoa precisa ver a tela de boas-vindas
        using var form = new MainForm(Path.GetFullPath(data), selfTest, args.Contains("--windowed"),
            startHidden: args.Contains("--bandeja") && selfTest == null && previous == 0 && File.Exists(Path.Combine(data, "settings.json")));
        if (previous != 0) form.Shown += (_, _) => form.Restore();
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) =>
        {
            if (form.IsHandleCreated) form.BeginInvoke(form.Restore);
        }, null, Timeout.Infinite, false);
        Application.Run(form);
        wait.Unregister(null);
        Environment.ExitCode = form.ExitCode;
    }

    private static void ControllerProbe(string file)
    {
        using var controllers = new Controllers();
        var changes = 0;
        controllers.Changed += _ => Interlocked.Increment(ref changes);
        controllers.Start();
        Thread.Sleep(4000);
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(
            new { changes, controllers.Reports, controllers.Understood, controllers.LastReportId, raw = controllers.Raw, state = controllers.Snapshot() }, Store.Json));
    }
}
