using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Aurora;

/// <summary>Aurora.exe --selftest pasta: testa o programa real, tira capturas e escreve report.txt.</summary>
public sealed class SelfTest(MainForm form, string output)
{
    private readonly StringBuilder _report = new();
    private readonly List<string> _errors = [];
    private int _failures;
    private bool _finished;

    public async Task PrepareAsync()
    {
        // se a janela fechar no meio, o relatório diz por quê
        form.FormClosing += (_, e) =>
        {
            if (_finished) return;
            form.ExitCode = 2;
            File.WriteAllText(Path.Combine(output, "report.txt"), _report + $"\nINTERROMPIDO: a janela fechou no meio ({e.CloseReason})");
        };
        form.Core.GetDevToolsProtocolEventReceiver("Runtime.exceptionThrown").DevToolsProtocolEventReceived +=
            (_, e) => _errors.Add(e.ParameterObjectAsJson);
        form.Core.GetDevToolsProtocolEventReceiver("Log.entryAdded").DevToolsProtocolEventReceived +=
            (_, e) => { if (e.ParameterObjectAsJson.Contains("\"level\":\"error\"")) _errors.Add(e.ParameterObjectAsJson); };
        await form.Core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
        await form.Core.CallDevToolsProtocolMethodAsync("Log.enable", "{}");
        form.Store.Settings.Music = false;
        form.Store.Settings.Sounds = false;
        form.Store.Settings.Name = "Jogador";
    }

    private void Check(string name, bool ok)
    {
        if (!ok) _failures++;
        _report.AppendLine($"{(ok ? "OK   " : "FALHA")} {name}");
    }

    private async Task<string> Js(string code)
    {
        var r = await form.Core.ExecuteScriptWithResultAsync(code);
        if (!r.Succeeded) _errors.Add(code + " => " + r.Exception.Message);
        return r.ResultAsJson;
    }
    private async Task<bool> True(string code) => await Js($"!!({code})") == "true";

    private async Task<bool> WaitFor(string code, int seconds = 10)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            if (await True(code)) return true;
            await Task.Delay(100);
        }
        return false;
    }

    private async Task Press(params string[] commands)
    {
        foreach (var c in commands)
        {
            await Js($"command('{c}')");
            await Task.Delay(60);
        }
    }

    private async Task Shot(string name)
    {
        await Task.Delay(900);
        await using var file = File.Create(Path.Combine(output, name + ".png"));
        await form.Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    public async Task RunAsync()
    {
        try
        {
            Units();
            await Interface();
            await Controller();
            await Smoothness();
            await Launching();
            Check("nenhum erro de JavaScript ou de carregamento", _errors.Count == 0);
            foreach (var e in _errors.Take(10)) _report.AppendLine(e);
        }
        catch (Exception e)
        {
            Check("autoteste terminou sem exceção: " + e, false);
        }
        _report.AppendLine(_failures == 0 ? "\nTUDO PASSOU" : $"\n{_failures} FALHA(S)");
        File.WriteAllText(Path.Combine(output, "report.txt"), _report.ToString());
        _finished = true;
        form.ExitCode = _failures == 0 ? 0 : 1;
        form.Close();
    }

    private void Units()
    {
        var vdf = Vdf.Parse("\"A\" { // nota\n \"path\" \"C:\\\\Jogos\" \"b\" { \"c\" \"1\" } \"d\" \"2\" }");
        Check("vdf: caminho com barras", vdf.Child("a").Value("path") == @"C:\Jogos");
        Check("vdf: bloco aninhado", vdf.Child("A", "b").Value("c") == "1" && vdf.Child("A").Value("d") == "2");
        Check("vdf: texto truncado não trava", Vdf.Parse("\"A\" { \"b\" ").Count == 1);
        Check("steam: ignora ferramentas", Steam.IsTool("228980", "Steamworks Common Redistributables") && !Steam.IsTool("730", "Counter-Strike 2"));

        var epic = Path.Combine(output, "epic");
        Directory.CreateDirectory(epic);
        File.WriteAllText(Path.Combine(epic, "a.item"), JsonSerializer.Serialize(new { AppName = "x", DisplayName = "Jogo X", CatalogNamespace = "n", CatalogItemId = "c", InstallLocation = "C:/J", MainGameAppName = "x" }));
        File.WriteAllText(Path.Combine(epic, "dlc.item"), JsonSerializer.Serialize(new { AppName = "y", DisplayName = "DLC", MainGameAppName = "x" }));
        File.WriteAllText(Path.Combine(epic, "ruim.item"), "{");
        var found = Epic.Scan(epic);
        Check("epic: lê jogo e ignora DLC e arquivo quebrado", found.Count == 1 && found[0].AppId == "n%3Ac%3Ax" && found[0].InstallDir == @"C:\J");

        var dir = Path.Combine(output, "store-" + Guid.NewGuid().ToString("n"));
        var store = new Store(dir);
        var added = store.Upsert(new Game { Title = " Meu jogo ", Path = "\"C:\\a.exe\"" });
        store.Merge(Epic.Scan(epic), ["epic"]);
        var renamed = Epic.Scan(epic);
        renamed[0].Title = "Outro nome";
        store.Merge(renamed, ["epic"]);
        var again = new Store(dir);
        Check("biblioteca: salva e recarrega", again.Find(added.Id) is { Title: "Meu jogo", Path: @"C:\a.exe" });
        Check("biblioteca: reimportar não duplica nem renomeia", again.Games.Count(g => g.Source == "epic") == 1 && again.Find("epic-x")!.Title == "Jogo X");
        store.Merge([], ["epic"]);
        Check("biblioteca: desinstalado some da lista mas é lembrado", store.Visible.All(g => g.Id != "epic-x") && store.Find("epic-x") != null);
        File.WriteAllText(Path.Combine(dir, "library.json"), "{quebrado");
        Check("biblioteca: arquivo corrompido vira cópia", new Store(dir).Games.Count > 0 && Directory.GetFiles(dir, "library.json.corrompido-*").Length == 1);
    }

    private async Task Interface()
    {
        Check("tela carregou", await WaitFor("window.appReady"));
        Check("abertura animada some", await WaitFor("document.querySelector('#splash').classList.contains('gone')"));
        // espera as capas que vêm da internet
        await Task.Delay(6000);
        _report.AppendLine("     jogos encontrados: " + string.Join(", ", form.Store.Visible.Where(g => g.Type == "game").Select(g => g.Title)));
        await Shot("01-inicio");

        var start = await Js("state.index");
        await Press("right");
        Check("direita avança na fileira", await Js("state.index") != start);
        await Press("right");
        await Shot("02-inicio-outro");
        await Press("down");
        Check("baixo vai para o botão Jogar", await True("document.querySelector('#play.focus')"));
        await Press("right", "ok");
        Check("opções do jogo abrem", await True("document.querySelector('.side')"));
        await Shot("03-opcoes");
        await Press("back", "back");
        Check("voltar fecha e retorna à fileira", await True("!overlays.length && state.zone === 'row'"));

        await Press("nextTab");
        Check("aba Mídia", await True("state.tab === 'media' && homeItems().some(i => i.title === 'YouTube')"));
        await Shot("04-midia");
        await Press("prevTab");

        await Js("openLibrary()");
        await Press("right", "down");
        Check("biblioteca abre com foco", await True("document.querySelector('.card.focus')"));
        await Shot("05-biblioteca");
        await Press("back");

        await Js("openSettings()");
        await Press("down", "down");
        await Shot("06-configuracoes");
        await Press("back");

        await Press("control");
        Check("central de controle abre", await True("document.querySelectorAll('.ccb').length === 7"));
        await Press("right", "left");
        await Shot("07-central");
        await Press("control");
        Check("central de controle fecha", await True("!overlays.length"));

        // cadastro completo usando o teclado virtual, como no controle
        await Js("state.device = 'ps'; openEditor(null, 'game')");
        await Js("overlays.at(-1).root.querySelector('input').click()");
        Check("teclado virtual abre", await True("document.querySelector('.osk')"));
        await Press("ok", "right", "ok");
        await Shot("08-teclado");
        await Press("options");
        Check("teclado virtual preenche o nome", await True("overlays.at(-1).root.querySelector('input').value.length === 2"));
        await Shot("09-cadastro");
        await Press("back");

        await Js("state.device = 'key'; openSearch()");
        await Js("const i = overlays.at(-1).root.querySelector('input'); i.value = 'zzzz'; i.oninput()");
        Check("busca sem resultado fica vazia", await True("!document.querySelector('.results .card')"));
        await Js("i.value = ''; i.oninput(); i.blur()");
        await Shot("10-busca");
        await Press("back");
    }

    // controle simulado: passa pelo mesmo código que lê o controle de verdade
    private async Task Controller()
    {
        await Js("overlays.length && closeAll(); state.tab = 'game'; state.zone = 'row'; state.index = 1; buildRow(); render()");
        await Js("""
            window.fake = { id: 'DualSense Wireless Controller (Vendor: 054c)', buttons: Array.from({length: 17}, () => ({pressed: false})), axes: [0, 0] };
            navigator.getGamepads = () => [window.fake];
            document.hasFocus = () => true;
            window.tap = async i => { fake.buttons[i].pressed = true; await new Promise(r => setTimeout(r, 120)); fake.buttons[i].pressed = false; await new Promise(r => setTimeout(r, 120)); };
            """);
        await Task.Delay(300);
        await Js("tap(15)");
        Check("controle: direcional anda na fileira", await WaitFor("state.index === 2 && state.device === 'ps'", 3));
        await Js("tap(3)");
        Check("controle: triângulo abre as opções", await WaitFor("document.querySelector('.side')", 3));
        await Js("tap(1)");
        Check("controle: bolinha volta", await WaitFor("!overlays.length", 3));
        await Js("fake.axes = [-1, 0]; setTimeout(() => fake.axes = [0, 0], 900)");
        await Task.Delay(1400);
        Check("controle: analógico segurado repete", await True("state.index === 0"));
        await Js("document.hasFocus = () => false");
        await Task.Delay(200);
        await Js("tap(15)");
        await Task.Delay(500);
        Check("controle: ignorado quando o launcher está sem foco (Alt+Tab)", await True("state.index === 0"));
        await Js("navigator.getGamepads = () => []; state.device = 'key'");
        Check("janela sem borda e não fica por cima de outras (Alt+Tab livre)", !form.TopMost && form.FormBorderStyle == FormBorderStyle.None);
    }

    private async Task Smoothness()
    {
        await Js("""
            window.frames_ = null;
            (async () => {
              const times = []; let last = performance.now();
              for (let i = 0; i < 240; i++) {
                await new Promise(r => requestAnimationFrame(r));
                const now = performance.now(); times.push(now - last); last = now;
                if (i % 12 === 0) command(i % 192 < 96 ? 'right' : 'left');
              }
              times.sort((a, b) => a - b);
              window.frames_ = { median: times[120], p95: times[228] };
            })();
            """);
        var done = await WaitFor("window.frames_", 30);
        var result = await Js("window.frames_");
        _report.AppendLine("     tempo por quadro navegando (ms): " + result);
        Check("fluidez: metade dos quadros abaixo de 18 ms", done && await True("frames_.median < 18"));
    }

    private async Task Launching()
    {
        var folder = Path.Combine(output, "jogo-falso");
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "jogofalso.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe, true);
        var game = form.Store.Upsert(new Game { Title = "Jogo de teste", Path = exe, Args = "-n 8 127.0.0.1" });
        form.Store.Settings.MinimizeOnPlay = true;
        await Js($"refresh({JsonSerializer.Serialize(form.Store.Visible, Store.Json)})");
        await Js($"launch(state.games.find(g => g.id === '{game.Id}'))");

        var minimized = false;
        for (var i = 0; i < 80 && !minimized; i++, await Task.Delay(100))
            minimized = form.WindowState == FormWindowState.Minimized;
        Check("jogo abre e o launcher minimiza", minimized);

        var restored = false;
        for (var i = 0; i < 250 && !restored; i++, await Task.Delay(100))
            restored = minimized && form.WindowState == FormWindowState.Normal;
        Check("jogo fecha e o launcher volta", restored);
        Check("último jogado fica em primeiro na fileira", await WaitFor($"!overlays.length && homeItems()[1].id === '{game.Id}'"));

        await Js("launch({ id: 'nao-existe', title: 'x' })");
        Check("erro ao abrir mostra aviso e não trava", await WaitFor("document.querySelector('#toast.on') && !overlays.length"));
    }
}
