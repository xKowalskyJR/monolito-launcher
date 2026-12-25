namespace Aurora;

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

        var selfTest = Option("--selftest");
        if (selfTest != null) selfTest = Path.GetFullPath(selfTest);
        var data = Option("--data")
            ?? (selfTest != null ? Path.Combine(selfTest, "data") : null)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AuroraLauncher");

        // Uma instância só: abrir de novo traz a janela que já existe.
        var suffix = selfTest != null ? ".test" : "";
        using var mutex = new Mutex(true, "AuroraLauncher" + suffix, out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "AuroraLauncher.Show" + suffix);
        if (!first)
        {
            show.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        using var form = new MainForm(Path.GetFullPath(data), selfTest, args.Contains("--windowed"));
        var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) =>
        {
            if (form.IsHandleCreated) form.BeginInvoke(form.Restore);
        }, null, Timeout.Infinite, false);
        Application.Run(form);
        wait.Unregister(null);
        Environment.ExitCode = form.ExitCode;
    }
}
