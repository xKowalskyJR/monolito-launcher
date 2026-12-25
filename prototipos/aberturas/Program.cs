using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

// Só para escolher a abertura do Monólito: mostra 6 versões da abertura de partículas. Não mexe em nada do launcher.
// --fotos <pasta> tira uma foto de cada modelo no meio e no fim da animação e fecha.
internal static class Program
{
[STAThread] // o navegador interno (WebView2) exige
private static void Main(string[] args)
{
ApplicationConfiguration.Initialize();
var shots = args.Length == 2 && args[0] == "--fotos" ? args[1] : null;
var form = new Form { Text = "Monólito · aberturas (teste)", FormBorderStyle = FormBorderStyle.None, WindowState = FormWindowState.Maximized, BackColor = Color.Black };
var view = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Black };
form.Controls.Add(view);
form.Shown += async (_, _) =>
{
    try
    {
        var data = Path.Combine(Path.GetTempPath(), "monolito-aberturas");
        await view.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, data));
        view.CoreWebView2.WebMessageReceived += (_, e) => form.BeginInvoke(form.Close);
        using var page = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("aberturas.html")!);
        view.NavigateToString(page.ReadToEnd());
        view.Focus();
        if (shots == null) return;
        await Task.Delay(1500);
        Directory.CreateDirectory(shots);
        for (var model = 1; model <= 6; model++)
        {
            await view.CoreWebView2.ExecuteScriptAsync($"play({model})");
            foreach (var (name, wait) in new[] { ("a", 600), ("b", 1100) })
            {
                await Task.Delay(wait);
                using var file = File.Create(Path.Combine(shots, $"{model}{name}.png"));
                await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
            }
            await Task.Delay(1500);
        }
        var errors = await view.CoreWebView2.ExecuteScriptAsync("window.errors");
        File.WriteAllText(Path.Combine(shots, "erros.txt"), errors);
        form.Close();
    }
    catch (Exception e)
    {
        MessageBox.Show(e.Message, "Aberturas (teste)");
        form.Close();
    }
};
Application.Run(form);
}
}
