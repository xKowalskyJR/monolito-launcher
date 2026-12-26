using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Monolito;

/// <summary>Monolito.exe --selftest pasta: testa o programa real, tira capturas e escreve report.txt.</summary>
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
        // grava na hora: se algo travar, dá para ver até onde foi
        File.WriteAllText(Path.Combine(output, "andamento.txt"), _report.ToString());
    }

    private async Task<string> Js(string code)
    {

        var call = form.Core.ExecuteScriptWithResultAsync(code);
        if (await Task.WhenAny(call, Task.Delay(15000)) != call)
            throw new TimeoutException("a tela parou de responder em: " + code);
        var r = await call;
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
            await UpdateChecks();
            Check("boas-vindas: só na primeira abertura", FirstRunDetected(Path.Combine(output, "primeira")));
            await Interface();
            await Pads();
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

        LaunchOptions();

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
        Check("biblioteca: arquivo corrompido vira cópia", new Store(dir).Games.Count == 0 && Directory.GetFiles(dir, "library.json.corrompido-*").Length == 1);
    }

    private void LaunchOptions()
    {
        var env = ProcessLauncher.ParseEnv("# nota\r\nA=1\r\n B = \"com espaço\" \r\nC=x=y\r\n");
        Check("abrir: lê as variáveis de ambiente", env.Count == 3 && env["A"] == "1" && env["B"] == "com espaço" && env["C"] == "x=y");
        var old = JsonSerializer.Deserialize<Game>("""{"id":"a","title":"Antigo","path":"C:\\a.exe"}""", Store.Json)!;
        Check("abrir: jogo antigo carrega com os padrões", old is { WorkDir: null, Env: null, RunAsAdmin: false, Priority: null, OnLaunch: null, WatchProcess: null });

        // .bat direto, com pasta de início, variável, argumento com aspas; e o mesmo pelo ajudante de administrador
        var dir = Directory.CreateDirectory(Path.Combine(output, "abrir com espaço")).FullName;
        var start = Directory.CreateDirectory(Path.Combine(dir, "pasta de inicio")).FullName;
        var bat = Path.Combine(dir, "jogo teste.bat");
        var result = Path.Combine(dir, "resultado.txt");
        File.WriteAllText(bat, $"@chcp 65001>nul\r\n@echo %MONO_TESTE%^|%CD%^|%~1> \"{result}\"\r\n", new UTF8Encoding(false));
        var request = new StartRequest(bat, "\"um dois\"", start, ProcessLauncher.ParseEnv("MONO_TESTE=ok"), "above");
        bool Ran() => File.Exists(result) && File.ReadAllText(result).Trim() == $"ok|{start}|um dois";
        using (var p = ProcessLauncher.Start(request, false)) p?.WaitForExit(10000);
        Check("abrir: variáveis, pasta de início e aspas chegam ao programa", Ran());
        File.Delete(result);
        var code = ProcessLauncher.RunElevated(ProcessLauncher.Encode(request));
        for (var i = 0; i < 200 && !Ran(); i++) Thread.Sleep(100);
        Check("abrir: o ajudante de administrador recebe os mesmos dados", code == 0 && Ran());

        var ping = Path.Combine(Environment.SystemDirectory, "PING.EXE");
        using var high = ProcessLauncher.Start(new StartRequest(ping, "-n 3 127.0.0.1", dir, new() { ["MONO_TESTE"] = "1" }, "high"), false)!;
        Check("abrir: aplica a prioridade alta", high.PriorityClass == System.Diagnostics.ProcessPriorityClass.High);
        high.Kill();
    }

    // uso de processador (de um núcleo) e memória, somando o programa e os processos da tela
    private async Task<string> Usage(int seconds = 10)
    {
        double Cpu(out long memory)
        {
            var ids = form.Core.Environment.GetProcessInfos().Select(p => p.ProcessId).Append(Environment.ProcessId);
            double total = 0;
            memory = 0;
            foreach (var id in ids)
            {
                try
                {
                    using var p = System.Diagnostics.Process.GetProcessById(id);
                    total += p.TotalProcessorTime.TotalMilliseconds;
                    memory += p.PrivateMemorySize64;
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
            }
            return total;
        }
        var start = Cpu(out _);
        await Task.Delay(seconds * 1000);
        var used = Cpu(out var bytes) - start;
        return $"cpu {used / (seconds * 10.0):0.0}% memória {bytes / 1048576} MB";
    }

    private async Task Measure()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        form.Scan();
        _report.AppendLine($"     medida: procurar jogos {clock.ElapsedMilliseconds} ms");
        _report.AppendLine("     medida: parado no início: " + await Usage());
        using (var controllers = new Controllers())
        {
            controllers.Start();
            _report.AppendLine("     medida: lendo controles: " + await Usage());
        }
        // 70 s sem mexer em nada
        await Task.Delay(65000);
        _report.AppendLine("     medida: esquecido há mais de um minuto: " + await Usage());
        form.WindowState = FormWindowState.Minimized;
        await Task.Delay(5000);
        _report.AppendLine("     medida: minimizado: " + await Usage());
        form.Restore();
        await Task.Delay(1000);
    }

    private static bool FirstRunDetected(string dir)
    {
        Directory.CreateDirectory(dir);
        var before = new Store(dir);
        if (!before.FirstRun) return false;
        before.SaveGames();
        return !new Store(dir).FirstRun;
    }

    private async Task Interface()
    {
        Check("tela carregou", await WaitFor("window.appReady"));
        // quem estiver usando o PC não atrapalha o teste
        await Js("for (const t of ['keydown','mousemove','mousedown','click','wheel']) addEventListener(t, e => { if (e.isTrusted) { e.stopImmediatePropagation(); e.preventDefault(); } }, { capture: true, passive: false }); document.body.style.pointerEvents = 'none'");
        Check("abertura animada some", await WaitFor("document.querySelector('#splash').classList.contains('gone')"));
        _report.AppendLine($"     medida: tela pronta em {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalMilliseconds:0} ms");
        // espera as capas que vêm da internet
        await Task.Delay(6000);
        // MONOLITO_SO=jogo: só abrir e fechar um jogo
        if (Environment.GetEnvironmentVariable("MONOLITO_SO") == "jogo")
        {
            await Launching();
            File.WriteAllText(Path.Combine(output, "report.txt"), _report.ToString());
            Environment.Exit(_errors.Count == 0 && !_report.ToString().Contains("FALHA") ? 0 : 1);
        }
        if (Environment.GetEnvironmentVariable("MONOLITO_SO") == "novidades")
        {
            await NewScreens();
            File.WriteAllText(Path.Combine(output, "report.txt"), _report.ToString());
            Environment.Exit(_errors.Count == 0 && !_report.ToString().Contains("FALHA") ? 0 : 1);
        }
        if (Environment.GetEnvironmentVariable("MONOLITO_SO") == "central")
        {
            await CentralScreen();
            File.WriteAllText(Path.Combine(output, "report.txt"), _report.ToString());
            Environment.Exit(_errors.Count == 0 && !_report.ToString().Contains("FALHA") ? 0 : 1);
        }
        // MONOLITO_MEDIR=1 mede processador e memória (leva mais de um minuto)
        if (Environment.GetEnvironmentVariable("MONOLITO_MEDIR") != null) await Measure();
        _report.AppendLine("     jogos encontrados: " + string.Join(", ", form.Store.Visible.Where(g => g.Type == "game").Select(g => g.Title)));
        Check("relógio com o dia e o mês inteiros", await True("/^\\d\\d:\\d\\d$/.test(document.querySelector('#clock b').textContent) && /^\\S{3}, \\d{1,2} (jan|fev|mar|abr|mai|jun|jul|ago|set|out|nov|dez)$/.test(document.querySelector('#clock small').textContent)"));
        await Shot("01-inicio");
        await Js("openWelcome()");
        await Task.Delay(600);
        Check("boas-vindas: pede nome e foto", await True("!!document.querySelector('.welcome input.field') && document.querySelectorAll('.welcome .avatars button').length === 14"));
        await Shot("00-boas-vindas");
        await Js("command('back')");
        Check("boas-vindas: voltar não pula a tela", await True("!!document.querySelector('.welcome:not(.leaving)')"));
        await Js("(() => { const i = document.querySelector('.welcome input'); i.value = 'Jogador'; i.dispatchEvent(new Event('input')); document.querySelector('.welcome .go').click(); })()");
        Check("boas-vindas: continuar salva o nome e fecha", await WaitFor("!document.querySelector('.welcome') && state.settings.name === 'Jogador'", 10));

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

        Check("só jogos: sem abas e sem atalhos de mídia", await True("!document.querySelector('.tab') && state.games.every(g => g.type === 'game')"));

        await Js("openProfile()");
        Check("perfil abre com nome, foto e estatísticas", await True("document.querySelector('.who .face') && /jogos/.test(document.querySelector('.who small').textContent)"));
        await Shot("04-perfil");
        const string top = "overlays.at(-1).root.querySelector('.scroll').scrollTop";
        await Press("next", "next");
        Check("perfil: R1 desce a tela", await WaitFor(top + " > 100", 4));
        await Press("prev", "prev", "prev");
        Check("perfil: L1 volta ao topo", await WaitFor(top + " === 0", 4));
        await Press("down", "down", "down", "down");
        await Task.Delay(500);
        await Press("up", "up", "up", "up", "up", "up", "up", "up");
        Check("perfil: o direcional volta até o topo", await WaitFor(top + " === 0", 4));
        await Js("document.querySelector('.avatars .av').click()");
        Check("perfil: avatar pronto vira a foto", await WaitFor("state.settings.photo === 'avatars/astronauta.svg' && [...document.querySelectorAll('.avatars img')].every(i => i.naturalWidth > 0) && document.querySelector('#avatar img')?.naturalWidth > 0", 5));
        await Js("document.querySelector('.item.color').click()");
        Check("perfil: a cor abre o leque", await True("document.querySelectorAll('.fan .swatch').length === 10 && document.querySelector('.swatch.focus')"));
        await Task.Delay(600);
        await Shot("04c-perfil-cores");
        await Press("right", "ok");
        Check("perfil: escolher a cor no leque fecha e aplica", await True("!document.querySelector('.swatch') && document.querySelector('.item.color.focus') && state.settings.color !== '#1b56d6'"));
        var photo = Path.Combine(output, "foto.png");
        File.Copy(Path.Combine(output, "01-inicio.png"), photo, true);
        await Js($"state.settings.photo = {JsonSerializer.Serialize(Art.Import(form.Store, photo))}; applySettings()");
        Check("perfil: a foto escolhida aparece no avatar", await WaitFor("document.querySelector('#avatar img')?.naturalWidth > 0", 5));
        await Press("back");

        await Js($"openArtPicker(state.games[0])");
        Check("busca de capas traz resultados com imagem", await WaitFor("document.querySelector('.art .card img')?.naturalWidth > 0", 20));
        await Shot("04b-capas");
        await Js("const q = overlays.at(-1).root.querySelector('.searchbar'); q.value = 'Grand Theft Auto VI'; q.onchange()");
        Check("capas: as miniaturas do GTA VI carregam", await WaitFor("(() => { const i = [...document.querySelectorAll('.art .card img')].slice(0, 4); return /Auto VI/.test(document.querySelector('.art .card')?.textContent) && i.length === 4 && i.every(x => x.naturalWidth > 0); })()", 25));
        await Press("down");
        await Task.Delay(600);
        await Shot("04d-capas-gta6");
        await Js("document.querySelector('.art .card').click()");
        Check("capas: o resultado abre a página com ícone, fundo e botão Usar", await WaitFor("document.querySelector('.store.ready .icon img')?.naturalWidth > 0 && document.querySelector('.store .bg img')?.naturalWidth > 0 && document.querySelector('.store .cta').textContent === 'Usar'", 30));
        await Task.Delay(600);
        await Shot("04e-capas-loja");
        await Press("back");
        Check("capas: voltar da página mantém os resultados", await True("!document.querySelector('.store:not(.leaving)') && document.querySelector('.art .card')"));
        await Press("back");

        await Js("openLibrary()");
        await Press("right", "down");
        Check("biblioteca abre com foco", await True("document.querySelector('.card.focus')"));
        await Shot("05-biblioteca");
        await Press("next");
        Check("biblioteca: R1 troca de aba", await True("state.tab !== 'all' || document.querySelectorAll('.chip').length === 2"));
        await Press("prev");
        Check("biblioteca: L1 volta para Todos", await True("state.tab === 'all' && /Todos/.test(document.querySelector('.chip.on').textContent)"));
        await Press("search", "search");
        Check("biblioteca: quadrado troca a ordem", await True("state.sort === 2 && document.querySelector('.chip.sort').textContent === 'Ordem: Mais jogados'"));
        await Press("up", "up", "up");
        Check("biblioteca: para cima chega nas abas", await True("document.querySelector('.chip.focus')"));
        await Shot("05b-biblioteca-abas");
        await Press("search");
        await Press("back");

        await Js("openInfo(state.games[0])");
        Check("informações do jogo mostram o tamanho no disco", await WaitFor("(() => { const b = [...document.querySelectorAll('.info .stat b')]; return b.length === 4 && b[3].textContent !== 'calculando…'; })()", 30));
        await Task.Delay(900);
        await Shot("05c-informacoes");
        await Press("back");
        await Js("openOptions(state.games.find(g => g.installDir) || state.games[0])");
        Check("opções: jogo da loja também abre a pasta", await True("!state.games.some(g => g.installDir) || [...document.querySelectorAll('.side .item')].some(b => b.textContent === 'Abrir pasta do jogo')"));
        await Press("back");

        await Js("openSettings()");
        await Press("down", "down");
        await Shot("06-configuracoes");
        await Press("back");

        await Press("control");
        Check("central de controle abre", await True("document.querySelectorAll('.ccb').length === 8 && document.querySelector('.ccinfo')"));
        await Press("right", "left");
        await Shot("07-central");
        await Press("control");
        Check("central de controle fecha", await True("!overlays.length"));

        // cadastro completo usando o teclado virtual, como no controle
        await Js("state.device = 'ps'; openEditor(null, 'game')");
        await Js("overlays.at(-1).root.querySelector('input').click()");
        Check("teclado virtual abre", await True("document.querySelector('.osk')"));
        Check("teclado virtual cabe dentro do painel", await True("(() => { const b = document.querySelector('.osk').getBoundingClientRect(); return [...document.querySelectorAll('.key')].every(k => { const r = k.getBoundingClientRect(); return r.left >= b.left - 1 && r.right <= b.right + 1; }); })()"));
        await Press("ok", "right", "ok");
        await Shot("08-teclado");
        await Press("options");
        Check("teclado virtual preenche o nome", await True("overlays.at(-1).root.querySelector('input').value.length === 2"));
        await Shot("09-cadastro");
        await Press("back");

        // editar: launcher próprio, linha de comando e prévia
        var marker = Path.Combine(output, "launcher-aberto.txt");
        File.Delete(marker);
        var script = Path.Combine(output, "launcher-falso.bat");
        File.WriteAllText(script, $"@echo %1> \"{marker}\"\r\n");
        var mine = form.Store.Upsert(new Game { Title = "Com launcher", Path = script, LauncherPath = script, LauncherArgs = "-do-launcher" });
        Check("launcher próprio: salva junto do jogo", new Store(form.Store.DataDir).Find(mine.Id) is { LauncherArgs: "-do-launcher" });
        await Js($"refresh({JsonSerializer.Serialize(form.Store.Visible, Store.Json)})");
        await Js($"openOptions(state.games.find(g => g.id === '{mine.Id}'))");
        Check("launcher próprio: aparece Abrir launcher no menu", await True("[...document.querySelectorAll('.side .item')].some(b => b.textContent === 'Abrir launcher')"));
        await Press("back");

        await Js($"state.device = 'key'; openEditor(state.games.find(g => g.id === '{mine.Id}'))");
        await Task.Delay(700);
        Check("editar: mostra os campos do launcher e a prévia", await True("document.querySelectorAll('.editor input.field').length === 8 && document.querySelector('.preview strong').textContent === 'Com launcher'"));
        await Shot("09a-editar");
        await Press("right", "right", "right");
        Check("editar: direita chega no Salvar", await True("document.querySelector('.editor .group .item.focus')"));
        await Press("left");
        Check("editar: esquerda volta para o formulário", await True("document.querySelector('.editor .form .focus')"));
        const string Row = "[...document.querySelectorAll('.editor .item')].find(b => b.textContent.startsWith('{0}'))";
        await Js(string.Format(Row, "Opções avançadas") + ".click()");
        Check("avançadas: abre com variáveis, administrador, prioridade e processo", await True("document.querySelector('.editor textarea') && /administrador/.test(document.querySelector('.editor .box:not([hidden])').textContent) && /Prioridade/.test(document.querySelector('.editor .form').textContent)"));
        await Js(string.Format(Row, "Prioridade") + ".click()");
        Check("avançadas: a prioridade abre uma lista", await True("[...document.querySelectorAll('.side .item')].map(b => b.firstChild.textContent).join() === 'Normal,Acima do normal,Alta'"));
        await Press("down", "down", "ok");
        await Js(string.Format(Row, "Ao abrir o jogo") + ".click()");
        await Press("down", "down", "down", "ok");
        await Js("const a = document.querySelector('.editor textarea'); a.value = 'A=1\\nB=dois'; a.oninput()");
        await Js(string.Format(Row, "Ações antes") + ".click()");
        await Js("document.querySelector('.editor textarea').scrollIntoView()");
        await Task.Delay(700);
        await Shot("09a2-avancadas");
        await Js("[...document.querySelectorAll('.editor .item')].find(b => /launcher próprio/.test(b.textContent)).click()");
        await Press("options");
        Check("editar: desmarcar o launcher e salvar tira a opção", await WaitFor($"!overlays.length && !state.games.find(g => g.id === '{mine.Id}').launcherPath", 5));
        Check("avançadas: salvam junto do jogo", new Store(form.Store.DataDir).Find(mine.Id) is { Priority: "high", OnLaunch: "tray", Env: "A=1\nB=dois", RunAsAdmin: false });
        form.Store.Games.RemoveAll(g => g.Id == mine.Id);
        form.Store.SaveGames();
        await Js($"refresh({JsonSerializer.Serialize(form.Store.Visible, Store.Json)})");

        // cadastro: digitar o nome já traz as capas
        await Js("state.device = 'key'; openEditor(null)");
        await Js("const n = overlays.at(-1).root.querySelector('input'); n.value = 'Portal 2'; n.oninput(); n.blur()");
        Check("cadastro: o nome já traz as capas", await WaitFor("document.querySelector('.slot.cover img')?.naturalWidth > 0 && document.querySelectorAll('.pick').length > 0", 25));
        await Js("document.querySelector('.picks').scrollIntoView({ block: 'center' })");
        await Shot("09b-cadastro-capas");
        await Press("back");

        await Js("state.device = 'key'; openEditor(null)");
        await Js("const g = overlays.at(-1).root.querySelector('input'); g.value = 'God of War Ragnarök'; g.oninput(); g.blur()");
        Check("capas da PlayStation: ícone quadrado e fundo", await WaitFor("(() => { const i = document.querySelector('.slot.cover img'); return i?.naturalWidth > 0 && i.naturalWidth === i.naturalHeight && document.querySelector('.slot.hero img')?.naturalWidth > 0 && [...document.querySelectorAll('.pick em')].some(e => e.textContent === 'PlayStation'); })()", 30));
        await Js("document.querySelector('.picks').scrollIntoView({ block: 'end' })");
        await Shot("09c-cadastro-playstation");
        await Press("back");

        Check("versão aparece no canto e na abertura", await True($"document.querySelector('#ver').textContent === 'v{MainForm.CurrentVersion}' && document.querySelector('#splashver').textContent === 'v{MainForm.CurrentVersion}'"));
        await Js("state.device = 'key'; openSearch()");
        await Js("const i = overlays.at(-1).root.querySelector('input'); i.value = 'zzzz'; i.oninput()");
        Check("busca sem resultado fica vazia", await True("!document.querySelector('.results .card')"));
        await Js("i.value = ''; i.oninput(); i.blur()");
        await Shot("10-busca");
        await Press("back");

        // barra de atualização na abertura (só a tela, sem atualizar de verdade)
        await Js("document.querySelector('#splash').classList.remove('gone', 'off'); showProgress({ percent: 62, text: 'Preparando a versão nova…' })");
        await Shot("11-atualizando");
        Check("atualização: barra aparece abaixo do nome", await True("document.querySelector('#upd.on') && document.querySelector('#upd').getBoundingClientRect().top > document.querySelector('#splashver').getBoundingClientRect().bottom"));
        await Js("hideSplash()");
        await Task.Delay(900);
    }

    private async Task Pads()
    {
        // DualSense por Bluetooth: cima+xis, analógico para a direita, um dedo no touchpad
        var r = new byte[78];
        r[0] = 0x31; r[2] = 255; r[3] = 128; r[9] = 0x20; r[10] = 0x20; r[11] = 0x01;
        r[34] = 0x00; r[35] = 0x40; r[36] = 0x06; r[37] = 0x20;
        var s = Controllers.ParseSony(r, dualSense: true, bluetooth: true);
        Check("dualsense bluetooth: botões e analógico", s is { X: 1, Y: 0 } && s.Buttons == (1u << 0 | 1u << 12 | 1u << 9 | 1u << 16));
        Check("dualsense bluetooth: touchpad", s is { TouchX: 1600, TouchY: 512 });
        var usb = new byte[64];
        usb[0] = 0x01; usb[1] = usb[2] = 128; usb[8] = 0x48; usb[10] = 0x02; usb[33] = 0x80;
        var u = Controllers.ParseSony(usb, true, false);
        Check("dualsense cabo: bolinha e clique do touchpad, sem dedo", u is { TouchX: null } && u.Buttons == (1u << 1 | 1u << 17));
        var simple = new byte[78];
        simple[0] = 0x01; simple[1] = simple[2] = 128; simple[5] = 0x82;
        Check("dualsense modo simples: triângulo e direita", Controllers.ParseSony(simple, true, true)?.Buttons == (1u << 3 | 1u << 15));
        Check("relatório desconhecido é ignorado", Controllers.ParseSony(new byte[78], true, true) == null);
        var charged = new byte[78];
        charged[0] = 0x31; charged[2] = charged[3] = 128; charged[9] = 8; charged[54] = 0x17;
        Check("mesmo controle no cabo e no Bluetooth aparece uma vez, pelo cabo", Controllers.Unique(
            [new PadDevice("bt", "ps", "DualSense") { Wireless = true, Serial = "a" }, new PadDevice("usb", "ps", "DualSense") { Serial = "a" }, new PadDevice("x", "xbox", "Controle Xbox")])
            is [{ Key: "usb" }, { Key: "x" }]);
        Check("dualsense: lê a bateria e se está carregando", Controllers.ParseSony(charged, true, true) is { Battery: 75, Charging: true });
        var novo = Path.Combine(output, "troca-novo");
        var velho = Path.Combine(output, "troca-velho");
        Directory.CreateDirectory(Path.Combine(novo, "sub"));
        Directory.CreateDirectory(velho);
        File.WriteAllText(Path.Combine(novo, "a.dll"), "novo");
        File.WriteAllText(Path.Combine(novo, "sub", "b.txt"), "extra");
        File.WriteAllText(Path.Combine(velho, "a.dll"), "antigo");
        Updater.Swap(novo, velho);
        Updater.CleanOld(velho);
        Check("atualização: troca os arquivos e limpa os antigos", File.ReadAllText(Path.Combine(velho, "a.dll")) == "novo"
            && File.Exists(Path.Combine(velho, "sub", "b.txt")) && !Directory.Exists(novo) && Directory.GetFiles(velho, "*.velho").Length == 0);
        var psn = Art.ParsePsnSearch("""{"links":[{"id":"A-1","name":"Jogo™","game_contentType":"Jogo completo","playable_platform":["PS4™"],"images":[{"type":10,"url":"q4"}]},{"id":"A-2","name":"Jogo","game_contentType":"Jogo completo","playable_platform":["PS5"],"images":[{"type":10,"url":"q5"}]},{"id":"B","name":"Sem arte","images":[{"type":1,"url":"x"}]}]}""");
        Check("capas: PlayStation prefere PS5, sem repetir e sem item sem arte", psn is [{ Id: "A-2", Thumb: var thumb }] && thumb!.EndsWith("/A-2/image?w=240&h=240"));
        Check("capas: acha o logo na página da PlayStation", Art.PsnLogo("""x{"role":"LOGO","type":"IMAGE","url":"https://image.api.playstation.com/a/l.png"}y""") == "https://image.api.playstation.com/a/l.png?w=800" && Art.PsnLogo("nada") == null);
        var six = new Game { Id = "gta6" };
        var lojaSeis = new Store(Path.Combine(output, "loja6"));
        await Art.ApplyAsync(lojaSeis, six, "psn", "EP1004-PPSA01547_00-GTAVISTANDARD001");
        Check("capas: GTA VI vem com ícone, fundo e o logo dele", six is { Cover: not null, Hero: not null, Logo: not null });
        Check("capas: usa a arte da tela do PS5 (com os personagens)", Art.PsnHubArt("""x{"role":"GAMEHUB_COVER_ART","type":"IMAGE","url":"https://image.api.playstation.com/a/h.png"}""") == "https://image.api.playstation.com/a/h.png?w=1920" && Art.PsnHubArt("nada") == null);
        var other = new List<ArtChoice> { new("steam", "1", "Grand Theft Auto: Vice City – The Definitive Edition", null) };
        Check("capas: GTA VI não pega o logo do Vice City", Art.Best(other, "Grand Theft Auto VI") == null && Art.Best(other, "Grand Theft Auto: Vice City") != null);
        var buried = Art.ParsePsnSearch("""{"links":[{"id":"V","name":"Saga V","game_contentType":"Jogo completo","images":[{"type":10,"url":"a"}]},{"id":"VI","name":"Saga VI","game_contentType":"Conjunto","images":[{"type":10,"url":"b"}]}]}""", "saga vi");
        Check("capas: o nome buscado vem primeiro, mesmo sendo conjunto", buried is [{ Id: "VI" }, { Id: "V" }] && Art.Best(buried, "saga vi")?.Id == "VI");
        var live = (await Art.ChoicesAsync(new Store(Path.Combine(output, "loja")), "Grand Theft Auto VI")).Items;
        Check("capas: acha o GTA VI na PlayStation", live.FirstOrDefault() is { Source: "psn" } top && Art.Normalize(top.Name) == "grandtheftautovi");
        Check("capas: limpa o nome antes de buscar", Art.CleanTerm("GTA V™ (x64)") == "Grand Theft Auto V" && Art.Normalize("Ragnarök™") == "ragnarok");
        var steam = Art.ParseSteamSearch("""{"total":1,"items":[{"id":5,"name":"Dirt Town","tiny_image":"u"}]}""");
        Check("capas: lê a busca da Steam e só aceita nome parecido", Art.Best(steam, "dirt town")?.Id == "5" && Art.Best(steam, "Outro Jogo") == null);
        var mixed = Art.Ranked([new("psn", "1", "Dirt Bike Retro", null), new("psn", "2", "DIRT 5", null), new("steam", "3", "Dirt Town", null)], "Dirt Town");
        Check("capas: o nome igual ao buscado vem antes dos parecidos", mixed[0].Id == "3" && mixed[1].Id == "1");
        var sgdb = Art.ParseGridDbGames("""{"success":true,"data":[{"id":7,"name":"X"}]}""");
        Check("capas: lê as respostas do SteamGridDB", sgdb is [{ Id: "7", Source: "griddb" }] && Art.FirstImage("""{"success":true,"data":[{"url":"a","thumb":"b"}]}""", "thumb") == "b" && Art.FirstImage("""{"success":true,"data":[]}""", "url") == null);
        Check("atualização: escolhe a maior versão", Updater.Latest(["abc\trefs/tags/v1.2.0", "def\trefs/tags/v1.10.0", "x\trefs/tags/teste"]) == new Version(1, 10, 0));
    }

    /// <summary>Atualização da portátil: um pacote de mentira servido aqui mesmo, e a release de verdade só consultada.</summary>
    private async Task UpdateChecks()
    {
        var parsed = Releases.Parse("""{"tag_name":"v9.8.7","assets":[{"name":"Monolito-portable.zip","url":"u","size":5,"digest":"sha256:ab"}]}""");
        Check("atualização: lê a release", parsed is { AssetUrl: "u", Size: 5, Sha256: "ab" } && parsed.Version == new Version(9, 8, 7));

        var current = new Version(MainForm.CurrentVersion);
        var content = Path.Combine(output, "pacote");
        Directory.CreateDirectory(content);
        File.Copy(Environment.ProcessPath!, Path.Combine(content, "Monolito.exe"), true);
        Release? Pick(params string[] names) => Releases.Parse(JsonSerializer.Serialize(new
        {
            tag_name = "v9.8.7",
            assets = names.Select(n => new { name = n, url = n, size = 5 }).ToArray(),
        }));
        const string Old = "Monolito-portable.zip", Named = "Monolito-portable-9.8.7.zip", Other = "Monolito-portable-9.8.6.zip";
        Check("atualização: prefere o zip com a versão da tag", Pick(Old, Named)?.AssetUrl == Named && Pick(Named)?.AssetUrl == Named);
        Check("atualização: release antiga, sem versão no nome, ainda serve", Pick(Other, Old)?.AssetUrl == Old);
        Check("atualização: zip de outra versão é ignorado", Pick(Other) == null);

        var zip = Path.Combine(output, "pacote.zip");
        File.Delete(zip);
        System.IO.Compression.ZipFile.CreateFromDirectory(content, zip);
        var bytes = File.ReadAllBytes(zip);

        using var server = new System.Net.HttpListener();
        var address = "http://localhost:47613/";
        server.Prefixes.Add(address);
        server.Start();
        var serving = Task.Run(async () =>
        {
            while (server.IsListening)
            {
                try
                {
                    var call = await server.GetContextAsync();
                    await call.Response.OutputStream.WriteAsync(bytes);
                    call.Response.Close();
                }
                catch (Exception e) when (e is System.Net.HttpListenerException or ObjectDisposedException) { return; }
            }
        });

        var folder = Path.Combine(output, "portatil");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "Monolito.exe"), "antigo");
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var steps = new List<int>();

        async Task<bool> Refused(Release release)
        {
            try { await Releases.InstallAsync(release, folder, (_, _) => { }); return false; }
            catch (InvalidOperationException) { return File.ReadAllText(Path.Combine(folder, "Monolito.exe")) == "antigo"; }
        }
        Check("atualização: pacote alterado é recusado e nada muda", await Refused(new Release(current, address, bytes.Length, new string('0', 64))));
        Check("atualização: versão diferente da anunciada é recusada", await Refused(new Release(new Version(99, 0, 0), address, bytes.Length, hash)));
        await Releases.InstallAsync(new Release(current, address, bytes.Length, hash), folder, (percent, _) => steps.Add(percent));
        Updater.CleanOld(folder);
        Check("atualização: baixa, confere e instala com progresso", new FileInfo(Path.Combine(folder, "Monolito.exe")).Length > 1000
            && steps.Count > 2 && steps.SequenceEqual(steps.Order()) && steps[^1] == 100);
        server.Stop();
        await serving;

        try { Check("atualização: acha a última release no GitHub", (await Releases.LatestAsync()).Size > 1_000_000); }
        catch (InvalidOperationException e) { Check("atualização: acha a última release no GitHub (" + e.Message + ")", false); }
    }

    private Task Pad(int[] buttons, double x = 0, int[]? touch = null)
    {
        form.SendPad(new PadSnapshot("ps", buttons, [x, 0], touch, [new PadDevice("t", "ps", "DualSense")]));
        return Task.Delay(120);
    }

    private async Task Tap(int button)
    {
        await Pad([button]);
        await Pad([]);
    }

    // controle simulado: entra pelo mesmo caminho das mensagens do controle de verdade
    private async Task Controller()
    {
        await Js("overlays.length && closeAll(); state.zone = 'row'; state.index = 1; buildRow(); render()");
        await Pad([]);
        Check("controle: ícones trocam sozinhos para PlayStation", await True("state.device === 'ps' && document.querySelector('#hints b.ps svg')"));
        await Tap(15);
        Check("controle: direcional anda na fileira", await WaitFor("state.index === 2", 3));
        await Tap(3);
        Check("controle: triângulo abre as opções", await WaitFor("document.querySelector('.side')", 3));
        await Tap(1);
        Check("controle: bolinha volta", await WaitFor("!overlays.length", 3));
        form.SendPad(new PadSnapshot("ps", [], [0, 0], null, [new PadDevice("t2", "ps", "DualSense") { Wireless = true, Battery = 75 }]));
        Check("controle: aviso de conectado com a bateria", await WaitFor("/DualSense conectado.*Controle 1.*Bateria 75%/.test(document.querySelector('#padtoast.on')?.textContent)", 5));
        await Task.Delay(500);
        await Shot("10b-controle-conectado");
        await Pad([], -1);
        await Task.Delay(800);
        await Pad([]);
        Check("controle: analógico segurado repete", await True("state.index === 0"));
        await Pad([], 0, [400, 500]);
        await Pad([], 0, [700, 500]);
        await Pad([]);
        Check("touchpad: deslizar anda na fileira", await True("state.index === 1"));
        await Pad([], 0, [700, 300]);
        await Pad([], 0, [700, 600]);
        await Pad([]);
        Check("touchpad: deslizar para baixo vai ao botão Jogar", await True("state.zone === 'actions'"));
        await CentralScreen();
        await NewScreens();
        await Js("Bridge.emit('active', { on: false })");
        await Tap(15);
        Check("controle: ignorado quando o launcher está sem foco (Alt+Tab)", await True("state.index === 0"));
        await Js("Bridge.emit('active', { on: true }); state.device = 'key'; renderHints()");
        Check("janela sem borda e não fica por cima de outras (Alt+Tab livre)", !form.TopMost && form.FormBorderStyle == FormBorderStyle.None);
    }

    private async Task NewScreens()
    {
        // luz do controle: posição da cor em cada tipo de relatório e cor tirada da capa
        var usb = PadLight.Report(true, false, Color.FromArgb(10, 20, 30), 48);
        var air = PadLight.Report(true, true, Color.FromArgb(10, 20, 30), 547);
        var four = PadLight.Report(false, false, Color.FromArgb(10, 20, 30), 32);
        Check("luz: cor no lugar certo (cabo, Bluetooth e DualShock 4)",
            usb[0] == 2 && usb[2] == 4 && usb[45] == 10 && usb[46] == 20 && usb[47] == 30
            && air.Length == 547 && air[0] == 0x31 && air[47] == 10 && air[49] == 30 && BitConverter.ToUInt32(air, 74) != 0
            && four[0] == 5 && four[6] == 10 && four[8] == 30);
        using (var red = new Bitmap(64, 64))
        {
            using (var g = Graphics.FromImage(red)) g.Clear(Color.FromArgb(150, 20, 20));
            var color = PadLight.Dominant(red)!.Value;
            Check("luz: capa vermelha acende vermelho", color.R == 255 && color.G < 60 && color.B < 60);
        }
        using (var controllers = new Controllers())
        {
            controllers.Start();
            await Task.Delay(1500);
            var sony = controllers.Snapshot().Pads.Count(p => p.Kind == "ps");
            controllers.SetLight(Color.FromArgb(0, 255, 90));
            await Task.Delay(1200);
            _report.AppendLine($"     luz: {sony} controle(s) Sony ligados, {controllers.Lit} acesso(s) aceitaram a cor");
            if (sony > 0) Check("luz: o controle aceitou a cor", controllers.Lit > 0);
        }

        // lembrete de pausa: aparece na hora certa, sem roubar o foco, mesmo sem tela
        form.Store.Settings.BreakMinutes = 30;
        for (var i = 0; i < 59; i++) form.BreakTick();
        var early = form.Notice == null;
        form.BreakTick();
        Check("pausa: aviso só ao completar o tempo", early && form.Notice is { Visible: true } && form.Notice.Message == "Você está há 30 minutos jogando");
        await Task.Delay(500);
        if (form.Notice != null)
        {
            using var picture = new Bitmap(form.Notice.Width, form.Notice.Height);
            form.Notice.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
            picture.Save(Path.Combine(output, "n1-aviso-de-pausa.png"));
            form.Notice.Close();
        }
        Check("pausa: texto em horas", BreakNotice.Text_(120) == "Você está há 2 horas jogando" && BreakNotice.Text_(90) == "Você está há 1 hora e 30 minutos jogando");

        // jogos grátis: só o que está com 100% de desconto agora
        var now = DateTimeOffset.UtcNow;
        object Offer(string title, int percent, int from, int to, string slug) => new
        {
            title, productSlug = slug, keyImages = Array.Empty<object>(),
            price = new { totalPrice = new { fmtPrice = new { originalPrice = "R$ 59,90" } } },
            promotions = new { promotionalOffers = new[] { new { promotionalOffers = new[] { new {
                startDate = now.AddDays(from).ToString("o"), endDate = now.AddDays(to).ToString("o"),
                discountSetting = new { discountPercentage = percent } } } } } },
        };
        var elements = new[] { Offer("De graça", 0, -1, 3, "de-graca"), Offer("Com desconto", 50, -1, 3, "x"), Offer("Semana que vem", 0, 2, 9, "y") };
        var list = FreeGames.Parse(System.Text.Json.JsonSerializer.Serialize(new { data = new { Catalog = new { searchStore = new { elements } } } }), now);
        Check("grátis: entra só o que está de graça agora", list.Count == 1 && list[0].Title == "De graça" && list[0].Url.EndsWith("/p/de-graca") && list[0].Price == "R$ 59,90");

        await Js("showFree([{ title: 'Jogo grátis de teste', image: '', url: 'https://store.epicgames.com/pt-BR/p/x', until: new Date(Date.now() + 3e8).toISOString(), price: 'R$ 59,90' }]); state.zone = 'row'; state.index = 0; render()");
        await Press("up");
        var first = await True("topButtons()[state.topIndex].dataset.act === 'search'");
        await Press("left");
        Check("grátis: card no alto, alcançado com o controle", first && await True("document.querySelector('#free.focus') && !document.querySelector('#free').hidden"));
        Check("perfil: nome ao lado da foto", await True("document.querySelector('#who').textContent === state.settings.name && document.querySelector('#who').offsetWidth > 0"));

        // tempo jogado: card novo e alteração com confirmação
        await Js("Bridge.call('saveGame', { title: 'Jogo de horas', type: 'game', source: 'manual', path: 'C:/nao-existe.exe' }).then(r => { refresh(r.games); window.made = r.id; })");
        await WaitFor("window.made", 5);
        var game = form.Store.Visible.First(g => g.Title == "Jogo de horas");
        game.PlayMinutes = 72;
        game.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await Js("Bridge.call('rescan').then(r => { refresh(r.games); state.zone = 'row'; state.index = homeItems().findIndex(x => x.id === window.made); render(); })");
        Check("tempo jogado: card mostra 1h 12min", await WaitFor("document.querySelector('#time b')?.textContent === '1h12min' && /Jogado hoje/.test(document.querySelector('#time').textContent)", 5));
        await Shot("n2-inicio");
        await Js("document.querySelector('#free').click()");
        Check("grátis: lista para resgatar", await WaitFor("document.querySelector('.freelist .item')?.textContent.includes('de R$ 59,90')", 3));
        await Shot("n3-gratis");
        await Press("back");
        await Task.Delay(500);
        await Js("openEditor(state.games.find(g => g.id === window.made))");
        await Task.Delay(500);
        const string Field = "[...document.querySelectorAll('.editor .lbl')].find(l => l.textContent === '{0}').nextElementSibling";
        await Js($"var f = {string.Format(Field, "Horas")}; f.value = '25'; f.oninput(); f.scrollIntoView({{ block: 'center' }})");
        await Shot("n4-editar-horas");
        await Js("overlays.at(-1).finish()");
        Check("horas: pergunta antes de alterar", await WaitFor("/de 1h 12m para 25h 12m/.test(document.querySelector('.dialog p')?.textContent)", 3) && game.PlayMinutes == 72);
        await Shot("n5-confirmar");
        await Press("ok"); // o foco começa em Cancelar
        await Task.Delay(500);
        Check("horas: cancelar não muda nada", game.PlayMinutes == 72 && await True("!!document.querySelector('.editor')"));
        await Js("overlays.at(-1).finish()");
        await WaitFor("document.querySelector('.dialog .danger')", 3);
        await Js("document.querySelector('.dialog .danger').click()");
        Check("horas: confirmar grava o novo tempo", await WaitFor("!overlays.length", 5) && game.PlayMinutes == 25 * 60 + 12);
        // bateria fraca: só sem fio, uma vez, e avisa de novo depois de carregar
        form.Notice?.Close();
        PadDevice Pad1(int battery, bool wireless, bool charging) => new("bat", "ps", "DualSense") { Battery = battery, Wireless = wireless, Charging = charging };
        form.BatteryCheck([Pad1(5, false, true)]);
        var quiet = form.Notice is not { Visible: true };
        form.BatteryCheck([Pad1(15, true, false)]);
        var warned = form.Notice is { Visible: true } && form.Notice.Message == "Controle com 15% de bateria";
        form.Notice?.Close();
        form.BatteryCheck([Pad1(5, true, false)]);
        var once = form.Notice is not { Visible: true };
        form.BatteryCheck([Pad1(55, false, true)]);
        form.BatteryCheck([Pad1(15, true, false)]);
        Check("bateria: avisa sem fio, uma vez, e de novo depois de carregar", quiet && warned && once && form.Notice is { Visible: true });
        form.Notice?.Close();

        // carregado: só de quem foi visto carregando
        form.Notice?.Close();
        form.BatteryCheck([new("cheio", "ps", "DualSense") { Battery = 100 }]);
        var silent = form.Notice is not { Visible: true };
        form.BatteryCheck([new("cheio", "ps", "DualSense") { Battery = 85, Charging = true }]);
        form.BatteryCheck([new("cheio", "ps", "DualSense") { Battery = 100 }]);
        Check("bateria: avisa quando termina de carregar", silent && form.Notice is { Visible: true } && form.Notice.Message == "Controle carregado");
        form.Notice?.Close();

        // vibração: posição dos motores e o controle de verdade aceitando
        var shake = PadLight.Rumble(true, false, 170, 48);
        var shakeAir = PadLight.Rumble(true, true, 170, 547);
        Check("vibração: motores no lugar certo", shake[1] == 3 && shake[3] == 170 && shake[4] == 170 && shakeAir[3] == 3 && shakeAir[5] == 170 && BitConverter.ToUInt32(shakeAir, 74) != 0);
        using (var controllers = new Controllers())
        {
            controllers.Start();
            await Task.Delay(1500);
            var sony = controllers.Snapshot().Pads.Count(p => p.Kind == "ps");
            await controllers.BuzzAsync();
            _report.AppendLine($"     vibração: {controllers.Buzzed} controle(s) Sony aceitaram");
            if (sony > 0) Check("vibração: o controle aceitou", controllers.Buzzed > 0);
        }
        Check("abrir com o Windows: vai para a bandeja", MainForm.AutostartCommand(@"C:\x\Monolito.exe", true) == "\"C:\\x\\Monolito.exe\" --bandeja"
            && MainForm.AutostartCommand(@"C:\x\Monolito.exe", false) == "\"C:\\x\\Monolito.exe\"");

        // controle como mouse: os comandos gerados (sem mexer no mouse de verdade)
        var sent = new List<(uint Flags, int X, int Y, int Data)>();
        var mouse = new PadMouse((f, x, y, d) => sent.Add((f, x, y, d)));
        PadSnapshot With(int[] buttons, double x = 0) => new("ps", buttons, [x, 0], null, []);
        mouse.Tick(With([0]));
        var held = sent.Count == 0; // já apertado ao ligar não clica
        mouse.Tick(With([]));
        mouse.Tick(With([0], 1));
        mouse.Tick(With([], 0));
        mouse.Tick(With([13]));
        Check("mouse: clique, movimento e rolagem", held && sent.SequenceEqual([(2u, 0, 0, 0), (1u, 20, 0, 0), (4u, 0, 0, 0), (0x800u, 0, 0, -120)]));
        sent.Clear();
        mouse.Tick(With([1]));
        mouse.Release();
        Check("mouse: desligar solta o botão preso", sent.SequenceEqual([(8u, 0, 0, 0), (0x10u, 0, 0, 0)]));
        form.Store.Settings.PadMouse = true;
        form.ShareCheck(With([8]));
        Check("mouse: liga segurando Share", await Until(() => form.MouseMode, 3));
        form.SetMouse(false);
        form.Notice?.Close();

        // o que está tocando
        var real = await NowPlaying.GetAsync();
        _report.AppendLine("     tocando agora no Windows: " + (real == null ? "nada" : "algo (lido sem erro)"));
        await Press("control");
        await Js("overlays.at(-1).media({ title: 'Música de teste', artist: 'Banda', app: 'Spotify', playing: true, art: null })");
        Check("tocando: cartão na tela do PS com os três botões", await True("!document.querySelector('.ccmedia').hidden && document.querySelectorAll('.mbtn').length === 3 && /Banda · Spotify/.test(document.querySelector('.ccmedia').textContent)"));
        await Shot("n7-tocando");
        await Press("back");
        await Task.Delay(500);

        // backup: ida e volta, sem a chave pessoal e recusando arquivo estranho
        var zipFile = Path.Combine(output, "backup.zip");
        var keyBefore = form.Store.Settings.GridDbKey;
        form.Store.Settings.GridDbKey = "segredo";
        Backup.Export(form.Store, zipFile);
        var other = new Store(Path.Combine(output, "restaurado"));
        Backup.Import(other, zipFile);
        Check("backup: leva jogos e horas, sem a chave", other.Games.Count == form.Store.Games.Count
            && other.Games.Any(g => g.Title == "Jogo de horas" && g.PlayMinutes == 25 * 60 + 12) && other.Settings.GridDbKey == "");
        form.Store.Settings.GridDbKey = keyBefore;
        var junk = Path.Combine(output, "estranho.zip");
        File.WriteAllText(junk, "isto não é um zip");
        var refused = false;
        try { Backup.Import(other, junk); }
        catch (InvalidOperationException) { refused = true; }
        Check("backup: recusa arquivo que não é do Monólito", refused && other.Games.Count == form.Store.Games.Count);

        await Js("openSettings()");
        await Task.Delay(400);
        Check("configurações: pausa, luz e grátis", await True("['Lembrete de pausa','Luz do controle na cor do jogo','Mostrar jogos grátis da Epic'].every(t => [...document.querySelectorAll('.panel .item')].some(i => i.textContent.startsWith(t)))"));
        await Shot("n6-configuracoes");
        await Press("back");
        await Task.Delay(500);
    }

    private async Task CentralScreen()
    {
        form.SendPad(new PadSnapshot("ps", [], [0, 0], null, [new PadDevice("t2", "ps", "DualSense") { Wireless = true, Battery = 75 }]));
        await Press("control");
        Check("central: cartão do controle com bateria", await True("/DualSense.*sem fio.*75%/.test(document.querySelector('.ccpad')?.textContent) && document.querySelectorAll('.level i.on').length === 8"));
        form.SendPad(new PadSnapshot("ps", [], [0, 0], null, [new PadDevice("t2", "ps", "DualSense") { Battery = 5, Charging = true }]));
        Check("central: atualiza ao ligar o cabo com a tela aberta", await WaitFor("/no cabo.*5%.*Carregando/.test(document.querySelector('.ccpad')?.textContent)", 3));
        await Task.Delay(700);
        await Shot("07b-central-controle");
        var zone = await Js("state.zone + state.index");
        await Pad([], 0, [900, 200]);
        await Pad([], 0, [900, 600]);
        await Pad([], 0, [900, 900]);
        await Pad([]);
        Check("touchpad: deslizar para baixo fecha a central sem mexer na tela de trás", await WaitFor("!overlays.length", 3) && await Js("state.zone + state.index") == zone);
        await Js("state.zone = 'row'; state.index = 0; render()");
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
        form.Store.Settings.CloseOnPlay = false;
        var folder = Path.Combine(output, "jogo-falso");
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "jogofalso.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe, true);
        var game = form.Store.Upsert(new Game { Title = "Jogo de teste", Path = exe, Args = "-n 18 127.0.0.1" });
        form.Store.Settings.MinimizeOnPlay = true;
        await Js($"refresh({JsonSerializer.Serialize(form.Store.Visible, Store.Json)})");
        Check("pasta do jogo: acha a pasta do programa", (await Js($"Bridge.call('openFolder', {{ id: '{game.Id}' }}).then(r => window.folder_ = r.folder)")).Length > 0 && await WaitFor("window.folder_?.endsWith('jogo-falso')", 5));
        await Js($"launch(state.games.find(g => g.id === '{game.Id}'))");
        // a foto tem de sair antes de a janela ir para a bandeja: escondida, a tela não responde à captura
        await Task.Delay(100);
        await Shot("12-abrindo");

        Check("enquanto abre, o launcher fica por cima do jogo", await Until(() => form.TopMost, 1));
        var minimized = false;
        for (var i = 0; i < 150 && !minimized; i++, await Task.Delay(100))
            minimized = form.WindowState == FormWindowState.Minimized;
        Check("depois de entregar a tela, não fica mais por cima", await Until(() => !form.TopMost, 5));
        Check("jogo abre e o launcher vai para a bandeja (padrão)", minimized && await Until(() => !form.Visible, 5));

        var asleep = false;
        for (var i = 0; i < 80 && !asleep; i++, await Task.Delay(100)) asleep = form.Asleep;
        Check("com o jogo aberto a tela do launcher dorme", asleep);
        _report.AppendLine("     memória do launcher dormindo (MB): " + Environment.WorkingSet / 1048576);

        var restored = false;
        for (var i = 0; i < 350 && !restored; i++, await Task.Delay(100))
            restored = minimized && form.Visible && form.WindowState == FormWindowState.Normal;
        Check("jogo fecha e o launcher volta a aparecer", restored);
        Check("ao voltar a tela acorda sem a tela de abrindo", !form.Asleep && await WaitFor("!overlays.length && !state.running", 5));
        const string State = "JSON.stringify({ telas: overlays.map(o => o.root.className + ' ' + o.root.textContent.slice(0, 40)), fileira: homeItems().slice(0, 3).map(i => i.title), aviso: document.querySelector('#toast').textContent, ocupado: !!launch.busy })";
        Check("último jogado fica em primeiro na fileira", await WaitFor($"!overlays.length && homeItems()[0].id === '{game.Id}'"));
        _report.AppendLine("     estado: " + await Js(State));

        form.Store.Settings.CloseOnPlay = true;
        await Task.Delay(1600);
        await Js($"launch(state.games.find(g => g.id === '{game.Id}'))");
        Check("opção fechar ao jogar: some e solta a tela", await Until(() => form.InBackground && !form.Visible && form.Core == null, 15));
        await Task.Delay(2000);
        form.Restore();
        await form.Revived;
        Check("aberto de novo durante o jogo: mostra o jogo como rodando", await WaitFor($"window.appReady && state.running === '{game.Id}'", 15));
        Check("e o jogo termina normalmente depois", await WaitFor("!state.running", 40) && !form.CloseRequested);

        await Task.Delay(1600);
        var played = game.LastPlayed;
        await Js($"launch(state.games.find(g => g.id === '{game.Id}'))");
        Check("fechado de novo ao jogar", await Until(() => form.InBackground, 15));
        var hidden = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Check("fechado, continua contando até o jogo terminar e só então encerra", await Until(() => form.CloseRequested, 45));
        Check("o tempo do jogo foi salvo com o launcher fechado", new Store(form.Store.DataDir).Find(game.Id) is { } kept && kept.LastPlayed >= hidden && kept.LastPlayed > played);
        form.Store.Settings.CloseOnPlay = false;
        form.Restore();
        await form.Revived;
        await WaitFor("window.appReady && !state.running", 15);
        await Js("closeAll()");

        await ReturnToGame();

        await Js("launch({ id: 'nao-existe', title: 'x' })");
        Check("erro ao abrir mostra aviso e não trava", await WaitFor("document.querySelector('#toast.on') && !overlays.length"));
        _report.AppendLine("     estado: " + await Js(State));
    }

    private async Task<bool> Until(Func<bool> done, int seconds)
    {
        for (var i = 0; i < seconds * 10 && !done(); i++) await Task.Delay(100);
        return done();
    }

    // um programa com janela faz o papel do jogo: voltar para ele e fechar
    private async Task ReturnToGame()
    {
        var folder = Path.Combine(output, "jogo-janela");
        Directory.CreateDirectory(folder);
        var exe = Path.Combine(folder, "jogojanela.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "charmap.exe"), exe, true);
        foreach (var language in Directory.GetDirectories(Environment.SystemDirectory, "??-??"))
        {
            var texts = Path.Combine(language, "charmap.exe.mui");
            if (!File.Exists(texts)) continue;
            var target = Directory.CreateDirectory(Path.Combine(folder, Path.GetFileName(language)));
            File.Copy(texts, Path.Combine(target.FullName, "jogojanela.exe.mui"), true);
        }
        // o launcher fica em outra pasta, recebe a linha de comando e abre o jogo
        var launcherDir = Directory.CreateDirectory(Path.Combine(output, "launcher-falso")).FullName;
        var launcher = Path.Combine(launcherDir, "launcher.bat");
        var marker = Path.Combine(launcherDir, "aberto.txt");
        File.Delete(marker);
        File.WriteAllText(launcher, $"@echo %1> \"{marker}\"\r\n@start \"\" \"{exe}\"\r\n");
        var before = Path.Combine(launcherDir, "antes.txt");
        var after = Path.Combine(launcherDir, "depois.txt");
        File.Delete(before);
        File.Delete(after);
        var game = form.Store.Upsert(new Game
        {
            Title = "Jogo com janela", Path = exe, LauncherPath = launcher, LauncherArgs = "-do-launcher",
            OnLaunch = "tray", WatchProcess = "jogojanela.exe",
            PreCommand = $"echo antes> \"{before}\"", PostCommand = $"echo depois> \"{after}\"",
        });
        await Task.Delay(1600);
        await Js($"refresh({JsonSerializer.Serialize(form.Store.Visible, Store.Json)})");
        await Js($"launch(state.games.find(g => g.id === '{game.Id}'), true)");
        Check("launcher próprio: abre como um jogo e o Monólito sai da frente", await Until(() => form.WindowState == FormWindowState.Minimized, 20));
        Check("ocultar na bandeja: a janela some", await Until(() => !form.Visible, 5));
        Check("ação de antes rodou", File.Exists(before) && !File.Exists(after));
        Check("launcher próprio: recebe a linha de comando dele", await Until(() => File.Exists(marker), 10) && File.ReadAllText(marker).Trim() == "-do-launcher");
        await Task.Delay(500);
        form.Restore();
        Check("voltando ao launcher o jogo aparece como jogando agora", await WaitFor($"state.running === '{game.Id}' && !document.querySelector('.launching:not(.leaving)')"));
        await Js($"state.zone = 'row'; state.index = homeItems().findIndex(g => g.id === '{game.Id}'); render()");
        await Task.Delay(600);
        await Shot("13-jogando-agora");
        Check("o botão vira Continuar", await True("document.querySelector('#play').textContent === 'Continuar'"));
        Check("o botão mostra o selo de launcher", await True("document.querySelector('#play .haslauncher svg')"));
        await Press("control");
        Check("central mostra voltar ao jogo e fechar o jogo", await True("/Voltar ao jogo/.test(document.querySelector('.cc').textContent) && /Fechar o jogo/.test(document.querySelector('.cc').textContent)"));
        await Task.Delay(500);
        await Shot("13b-central-jogando");
        await Press("ok");
        Check("voltar ao jogo leva de volta para ele", await Until(() => form.WindowState == FormWindowState.Minimized, 5));
        await Task.Delay(3000);
        form.Restore();
        await Task.Delay(500);
        await Js("ask('closeGame')");
        Check("fechar o jogo encerra e o launcher volta", await Until(() => form.Visible && form.WindowState == FormWindowState.Normal && !form.Asleep, 20) && await WaitFor("!state.running", 20));
        Check("ação de depois rodou", await Until(() => File.Exists(after), 10));
    }
}
