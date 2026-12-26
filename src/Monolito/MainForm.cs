using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace Monolito;

/// <summary>Janela sem borda do tamanho da tela. Não fica por cima de nada: Alt+Tab funciona normal.</summary>
public sealed class MainForm : Form
{
    private const string AppHost = "app.monolito";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly Store _store;
    private readonly GameRunner _runner = new();
    private WebView2 _web = NewWeb(); // trocada quando o launcher fica só contando o tempo
    private static WebView2 NewWeb() => new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(5, 7, 13) };
    private bool _background;
    /// <summary>"Fechado" ao jogar: sem janela e sem tela, só esperando o jogo terminar.</summary>
    public bool InBackground => _background;
    public Task Revived { get; private set; } = Task.CompletedTask;
    private readonly string? _selfTest;
    private readonly bool _windowed;

    public int ExitCode;
    public bool CloseRequested;
    private Controllers _controllers = new();
    private readonly System.Windows.Forms.Timer _psHold = new() { Interval = 800 };
    // minimizado (jogo rodando): a tela dorme para não disputar memória e processador
    private readonly System.Windows.Forms.Timer _doze = new() { Interval = 2000 };
    // a tela fica preta até o jogo aparecer; só então o launcher sai
    private readonly System.Windows.Forms.Timer _handoff = new() { Interval = 300 };
    private readonly System.Diagnostics.Stopwatch _sinceStart = new();
    private NotifyIcon? _tray;
    private Game? _playing; // o jogo que acabou de abrir
    // aviso de pausa: conta de meio em meio minuto (assim o PC suspenso não soma)
    private readonly System.Windows.Forms.Timer _break = new() { Interval = 30000 };
    private int _breakTicks;
    public BreakNotice? Notice { get; private set; }
    public Controllers Pads => _controllers;
    // controle como mouse: liga e desliga segurando Share fora do launcher
    private PadMouse _mouse = new();
    private readonly System.Windows.Forms.Timer _mouseTick = new() { Interval = 15 };
    private readonly System.Windows.Forms.Timer _shareHold = new() { Interval = 1000 };
    private bool _shareUsed;
    private PadSnapshot _lastPad = new("ps", [], [0, 0], null, []);
    private readonly HashSet<string> _lowWarned = [];
    private readonly HashSet<string> _charging = [];
    // ligado com o PC: só a bandeja e o controle, sem criar a tela até alguém pedir
    private bool _startHidden, _neverShown;
    public bool MouseMode => _mouseTick.Enabled;
    public Store Store => _store;
    public CoreWebView2 Core => _web.CoreWebView2;

    public MainForm(string dataDir, string? selfTest, bool windowed, bool startHidden = false)
    {
        _startHidden = startHidden;
        _selfTest = selfTest;
        _windowed = windowed;
        _store = new Store(dataDir);
        Text = "Monólito";
        BackColor = Color.FromArgb(5, 7, 13);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.Manual;
        if (windowed) Bounds = new Rectangle(80, 60, 1280, 720);
        else
        {
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.PrimaryScreen!.Bounds;
        }
        Controls.Add(_web);
        // no autoteste nada de fora interfere: nem foco, nem controle de verdade
        if (selfTest == null)
        {
            Activated += (_, _) => { SetMouse(false); _controllers.Idle = false; Wake(); Remember(low: false); _web.Focus(); Send("active", new { on = true }); SendPad(_controllers.Snapshot()); };
            // Alt+Tab: avisa a tela para calar a musica e ignorar o controle
            Deactivate += (_, _) => { _controllers.Idle = true; Send("active", new { on = false }); Remember(low: true); };
            Listen();
        }
        // segurar o botao PS traz o launcher de volta, mesmo de dentro de um jogo
        _psHold.Tick += (_, _) => { _psHold.Stop(); Restore(); };
        _runner.Started += g => BeginInvoke(() => OnGameStarted(g));
        _runner.Exited += (g, minutes, interrupted) => BeginInvoke(() => OnGameExited(g, minutes, interrupted));
        _doze.Tick += async (_, _) => await DozeAsync();
        _break.Tick += (_, _) => BreakTick();
        _mouseTick.Tick += (_, _) => _mouse.Tick(_lastPad);
        _shareHold.Tick += (_, _) => { _shareHold.Stop(); _shareUsed = true; SetMouse(!MouseMode); };
        _handoff.Tick += (_, _) =>
        {
            var seconds = _sinceStart.Elapsed.TotalSeconds;
            if (seconds < 1.5) return; // deixa o círculo terminar de fechar
            if (seconds < 8 && !_runner.HasWindow && GetForegroundWindow() == Handle) return;
            HandOff();
        };
    }

    protected override void SetVisibleCore(bool value)
    {
        if (value && _startHidden)
        {
            _startHidden = false;
            _background = _neverShown = true;
            CreateHandle(); // sem janela na tela, mas capaz de receber o atalho e o "abrir de novo"
            RegisterHotKey(Handle, 1, 0x0001 | 0x0002 /* Alt+Ctrl */, (int)Keys.Home);
            _controllers.Idle = true;
            if (_selfTest == null)
            {
                RefreshAutostart();
                _controllers.Start();
            }
            ShowTray();
            return; // a janela continua escondida
        }
        base.SetVisibleCore(value);
    }

    private void Listen() => _controllers.Changed += s => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => OnPad(s)); };

    // solta a tela e os controles (quase toda a memória); o programa só fica vivo para contar o tempo
    private void GoBackground()
    {
        _background = true;
        _psHold.Stop();
        _doze.Stop();
        // o controle só continua sendo lido se algum recurso precisar dele com o jogo aberto
        var buzz = _store.Settings.Rumble && _store.Settings.BreakMinutes > 0;
        if (!_store.Settings.LowBattery && !_store.Settings.PadMouse && !buzz) _controllers.Dispose();
        WindowState = FormWindowState.Minimized;
        Hide();
        Controls.Remove(_web);
        _web.Dispose();
        _web = NewWeb();
        Controls.Add(_web);
    }

    // abriram o launcher de novo com o jogo ainda rodando: monta a tela outra vez
    private async Task ReviveAsync()
    {
        _controllers.Dispose();
        _controllers = new Controllers();
        if (_selfTest == null) Listen();
        await CreateWebAsync();
        Core.Navigate($"https://{AppHost}/index.html");
        _web.Focus();
        if (_selfTest == null) _controllers.Start();
    }

    private string ModeFor(Game? game) => game?.OnLaunch switch
    {
        "keep" or "minimize" or "tray" or "close" => game.OnLaunch,
        _ => _store.Settings.CloseOnPlay ? "close" : !_store.Settings.MinimizeOnPlay ? "keep" : _store.Settings.TrayOnPlay ? "tray" : "minimize",
    };

    private void HandOff()
    {
        _handoff.Stop();
        TopMost = false;
        Send("handoff", new { });
        switch (ModeFor(_playing))
        {
            case "close": GoBackground(); break;
            case "minimize": WindowState = FormWindowState.Minimized; break;
            case "tray": HideToTray(); break;
        }
    }

    public void BreakTick()
    {
        var every = _store.Settings.BreakMinutes;
        if (every <= 0) return;
        _breakTicks++;
        if (_breakTicks % (every * 2) != 0) return;
        var minutes = _breakTicks / 2;
        ShowNotice(BreakNotice.Text_(minutes), "Que tal levantar e beber água?", buzz: true);
        if (_selfTest == null) System.Media.SystemSounds.Asterisk.Play();
    }

    private void HideToTray()
    {
        ShowTray();
        WindowState = FormWindowState.Minimized; // primeiro minimiza: é o que faz a tela dormir
        _web.Visible = false; // antes de esconder a janela: depois o navegador não fica sabendo e não dorme
        Hide();
    }

    private void ShowTray()
    {
        if (_tray == null)
        {
            _tray = new NotifyIcon { Icon = Icon, Text = "Monólito (clique para voltar)" };
            _tray.MouseClick += (_, _) => Restore();
        }
        _tray.Visible = true;
    }

    private void Remember(bool low)
    {
        if (_web.CoreWebView2 != null && !Core.IsSuspended)
            Core.MemoryUsageTargetLevel = low ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
    }

    public bool Asleep => _web.CoreWebView2?.IsSuspended == true;

    private async Task DozeAsync()
    {
        _doze.Stop();
        if (WindowState != FormWindowState.Minimized || _web.CoreWebView2 == null) return;
        _web.Visible = false;
        Core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        try { await Core.TrySuspendAsync(); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { } // sem suspender, segue só invisível
        if (WindowState != FormWindowState.Minimized) Wake();
    }

    private void Wake()
    {
        _doze.Stop();
        if (_web.CoreWebView2 == null) return;
        if (Core.IsSuspended) Core.Resume();
        if (_web.Visible) return;
        Core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        _web.Visible = true;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) _doze.Start();
        else Wake();
    }

    // permite minimizar clicando no ícone da barra de tarefas mesmo sem borda
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.Style |= 0x20000; // WS_MINIMIZEBOX
            return p;
        }
    }

    public void Restore()
    {
        if (_neverShown)
        {
            // primeira vez que a janela aparece: quem monta a tela é a carga normal dela (OnLoad)
            _background = _neverShown = false;
            _controllers.Dispose();
            _controllers = new Controllers();
            if (_selfTest == null) Listen();
        }
        else if (_background)
        {
            _background = false;
            Revived = ReviveAsync();
        }
        Show();
        if (_tray != null) _tray.Visible = false;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (!_windowed) Bounds = Screen.FromHandle(Handle).Bounds;
        Activate();
        SetForegroundWindow(Handle);
        _web.Focus();
    }

    private void OnPad(PadSnapshot pad)
    {
        _lastPad = pad;
        BatteryCheck(pad.Pads);
        if (GetForegroundWindow() == Handle)
        {
            _psHold.Stop();
            _shareHold.Stop();
            SendPad(pad);
            return;
        }
        ShareCheck(pad);
        if ((_background && !_neverShown) || !pad.Buttons.Contains(16)) _psHold.Stop();
        else if (!_psHold.Enabled) _psHold.Start();
    }

    public void ShareCheck(PadSnapshot pad)
    {
        if (!pad.Buttons.Contains(8)) { _shareHold.Stop(); _shareUsed = false; }
        else if (_store.Settings.PadMouse && _runner.Running == null && !_shareUsed && !_shareHold.Enabled) _shareHold.Start();
    }

    public void SetMouse(bool on)
    {
        if (on == MouseMode) return;
        _mouseTick.Enabled = on;
        _controllers.Idle = !on; // o mouse precisa de leitura rápida
        _mouse.Release();
        if (!IsHandleCreated || Disposing || IsDisposed) return;
        if (on) ShowNotice("Controle como mouse: ligado", "Xis clica, bolinha é o botão direito. Share desliga.");
        else if (GetForegroundWindow() != Handle) ShowNotice("Controle como mouse: desligado", "Segure Share para ligar de novo.");
    }

    public void BatteryCheck(PadDevice[] pads)
    {
        foreach (var pad in pads)
        {
            var key = pad.Serial ?? pad.Key;
            // só avisa "carregado" de um controle que foi visto carregando
            if (pad.Charging && pad.Battery < 100) _charging.Add(key);
            else if (!pad.Wireless && pad.Battery >= 100 && _charging.Remove(key) && _store.Settings.LowBattery)
                ShowNotice("Controle carregado", "Já pode tirar o cabo.", buzz: true);
            else if (pad.Wireless) _charging.Remove(key);
            if (pad.Charging || pad.Battery > 25) _lowWarned.Remove(key);
            else if (_store.Settings.LowBattery && pad.Wireless && pad.Battery <= 15 && _lowWarned.Add(key))
                ShowNotice($"Controle com {pad.Battery}% de bateria", "Ligue o cabo para não desligar no meio.", buzz: true);
        }
    }

    private void ShowNotice(string message, string detail, bool buzz = false)
    {
        Notice?.Close();
        Notice = new BreakNotice(message, detail);
        Notice.Show();
        if (buzz && _store.Settings.Rumble) _ = _controllers.BuzzAsync();
    }

    public void SendPad(PadSnapshot pad) => Send("pad", pad);

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RegisterHotKey(Handle, 1, 0x0001 | 0x0002 /* Alt+Ctrl */, (int)Keys.Home);
        try
        {
            await InitializeWebAsync();
        }
        catch (Exception ex)
        {
            ExitCode = 1;
            if (_selfTest == null)
                MessageBox.Show("Não consegui abrir a tela do launcher.\n\n" + ex.Message, "Monólito");
            else
                File.WriteAllText(Path.Combine(_selfTest, "report.txt"), ex.ToString());
            Close();
        }
    }

    private async Task CreateWebAsync()
    {
        var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
        var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_store.DataDir, "webview"), options);
        await _web.EnsureCoreWebView2Async(environment);

        var settings = Core.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.AreDevToolsEnabled = false;

        Core.SetVirtualHostNameToFolderMapping(AppHost, Path.Combine(AppContext.BaseDirectory, "wwwroot"), CoreWebView2HostResourceAccessKind.Deny);
        Core.SetVirtualHostNameToFolderMapping(Art.Host, _store.ArtDir, CoreWebView2HostResourceAccessKind.Allow);
        // a tela só mostra os próprios arquivos
        Core.NavigationStarting += (_, a) => a.Cancel = !a.Uri.StartsWith($"https://{AppHost}/", StringComparison.Ordinal);
        Core.NewWindowRequested += (_, a) => a.Handled = true;
        Core.WebMessageReceived += OnMessage;
        Core.ProcessFailed += (_, _) => BeginInvoke(() => Core.Reload());
    }

    private async Task InitializeWebAsync()
    {
        await CreateWebAsync();
        if (!Welcome) Scan(); // jogos instalados desde a ultima vez aparecem sozinhos
        SelfTest? test = _selfTest == null ? null : new SelfTest(this, _selfTest);
        if (test != null) await test.PrepareAsync();
        Core.Navigate($"https://{AppHost}/index.html");
        _web.Focus();
        if (test != null) _ = test.RunAsync();
        else _controllers.Start();
    }

    // na primeira abertura os jogos só são procurados depois do botão da tela de boas-vindas
    private bool Welcome => _selfTest == null && _store.FirstRun;

    public int Scan()
    {
        var found = Steam.Scan(_store);
        var sources = new List<string>();
        if (Steam.Root != null) sources.Add("steam");
        if (Directory.Exists(Epic.ManifestDir)) sources.Add("epic");
        found.AddRange(Epic.Scan(Epic.ManifestDir));
        var added = _store.Merge(found, sources);
        if (_store.Settings.OnlineArt) _ = FillMissingArtAsync();
        return added;
    }

    private async Task FillMissingArtAsync()
    {
        await Task.Yield();
        var changed = false;
        foreach (var game in _store.Visible.Where(g => g.Cover == null || g.Hero == null).ToList())
            changed |= await Art.FetchAsync(_store, game, replace: false);
        if (!changed || IsDisposed) return;
        _store.SaveGames();
        Send("games", new { games = _store.Visible });
    }

    private void Send(string name, object data)
    {
        if (_web.CoreWebView2 == null) return;
        if (Core.IsSuspended) Core.Resume();
        Core.PostWebMessageAsJson(JsonSerializer.Serialize(new { @event = name, data }, Store.Json));
    }

    private async void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        using var doc = JsonDocument.Parse(e.WebMessageAsJson);
        var id = doc.RootElement.GetProperty("id").GetInt32();
        var type = doc.RootElement.GetProperty("type").GetString()!;
        var data = doc.RootElement.GetProperty("data").Clone();
        object reply;
        try
        {
            reply = new { id, ok = true, result = await HandleAsync(type, data) };
        }
        catch (Exception ex)
        {
            reply = new { id, ok = false, error = ex.Message };
        }
        if (!IsDisposed) Core.PostWebMessageAsJson(JsonSerializer.Serialize(reply, Store.Json));
    }

    private async Task<object> HandleAsync(string type, JsonElement data)
    {
        string Field(string name) => data.GetProperty(name).GetString() ?? "";
        Game Target() => _store.Find(Field("id")) ?? throw new InvalidOperationException("Jogo não encontrado.");
        object Games() => new { games = _store.Visible };

        switch (type)
        {
            case "init":
                _store.Settings.Autostart = _selfTest == null ? AutostartEnabled() : false;
                if (_selfTest == null) RefreshAutostart();
                // primeira abertura depois de uma atualização
                var updated = File.Exists(UpdateMark) && File.ReadAllText(UpdateMark) == CurrentVersion;
                if (updated) File.Delete(UpdateMark);
                return new { games = _store.Visible, settings = _store.Settings, version = CurrentVersion, updated, pads = _controllers.Snapshot(), running = _runner.Running?.Id, welcome = Welcome };
            case "saveGame":
                var saved = _store.Upsert(data.Deserialize<Game>(Store.Json)!);
                return new { games = _store.Visible, id = saved.Id };
            case "padLight":
                if (_store.Settings.PadLight)
                {
                    var shownGame = _store.Find(Field("id"));
                    // abrir a capa fora da linha principal: ela também entrega os comandos do controle
                    var art = _store.ArtDir;
                    var profile = ColorTranslator.FromHtml(_store.Settings.Color);
                    var tint = shownGame == null ? profile : await Task.Run(() => PadLight.Of(shownGame, art));
                    _controllers.SetLight(tint);
                }
                return new { };
            case "setPlaytime":
                var timed = Target();
                if (timed.Source != "manual") throw new InvalidOperationException("As horas deste jogo vêm da loja.");
                timed.PlayMinutes = Math.Clamp(data.GetProperty("minutes").GetInt32(), 0, 60 * 100000);
                _store.SaveGames();
                return Games();
            case "freeGames":
                if (!_store.Settings.FreeGames || _selfTest != null) return new { games = Array.Empty<FreeGame>() };
                return new { games = await FreeGames.FetchAsync() };
            case "media":
                return new { track = _selfTest == null ? await NowPlaying.GetAsync() : null };
            case "mediaControl":
                if (_selfTest == null) await NowPlaying.ControlAsync(Field("action"));
                return new { };
            case "exportBackup":
                await Task.Yield();
                using (var save = new SaveFileDialog { Filter = "Backup do Monólito|*.zip", FileName = $"monolito-backup-{DateTime.Now:yyyy-MM-dd}.zip" })
                {
                    var chosenFile = save.ShowDialog(this) == DialogResult.OK ? save.FileName : null;
                    _web.Focus();
                    if (chosenFile == null) return new { saved = false };
                    Backup.Export(_store, chosenFile);
                    return new { saved = true };
                }
            case "pickBackup":
                await Task.Yield();
                using (var open = new OpenFileDialog { Filter = "Backup do Monólito|*.zip", CheckFileExists = true })
                {
                    var picked = open.ShowDialog(this) == DialogResult.OK ? open.FileName : null;
                    _web.Focus();
                    return new { path = picked };
                }
            case "importBackup":
                if (_runner.Running != null) throw new InvalidOperationException("Feche o jogo antes de importar.");
                Backup.Import(_store, Field("path"));
                return new { };
            case "openStore":
                var page = Field("url");
                // só páginas da própria loja
                if (!page.StartsWith("https://store.epicgames.com/", StringComparison.Ordinal))
                    throw new InvalidOperationException("Endereço inválido.");
                if (_selfTest == null) GameRunner.Open(page);
                return new { };
            case "deleteGame":
                var doomed = Target();
                if (doomed.Source != "manual") doomed.Hidden = true;
                else _store.Games.Remove(doomed);
                _store.SaveGames();
                return Games();
            case "rescan":
                var added = Scan();
                return new { games = _store.Visible, added };
            case "saveSettings":
                var settings = data.Deserialize<Settings>(Store.Json)!;
                settings.GridDbKey = settings.GridDbKey?.Trim() ?? "";
                var autostartChanged = settings.Autostart != _store.Settings.Autostart || settings.StartInTray != _store.Settings.StartInTray;
                if (autostartChanged && _selfTest == null) SetAutostart(settings.Autostart, settings.StartInTray);
                _store.Settings = settings;
                _store.SaveSettings();
                _store.FirstRun = false;
                return new { };
            case "pickFile":
                var kind = Field("kind");
                await Task.Yield(); // janela modal dentro de um evento do WebView2 pode travar
                if (kind == "folder") return PickFolder();
                return PickFile(kind);
            case "fetchArt":
                var game = Target();
                if (!_store.Settings.OnlineArt) throw new InvalidOperationException("A busca na internet está desligada nas configurações.");
                var found = await Art.FetchAsync(_store, game, replace: true);
                _store.SaveGames();
                return new { games = _store.Visible, found };
            case "searchArt":
                RequireOnline();
                var (items, warning) = await Art.ChoicesAsync(_store, Field("term"));
                var best = Art.Best(items, Field("term"));
                return new { items, warning, best = best == null ? -1 : items.IndexOf(best) };
            case "previewArt":
                RequireOnline();
                // capas de um jogo que ainda está sendo cadastrado
                var draft = new Game { Id = "capa-" + Guid.NewGuid().ToString("n")[..8] };
                var got = await Art.ApplyAsync(_store, draft, Field("source"), Field("choice"));
                return new { found = got, cover = draft.Cover, hero = draft.Hero, logo = draft.Logo };
            case "applyArt":
                var chosen = Target();
                RequireOnline();
                var applied = await Art.ApplyAsync(_store, chosen, Field("source"), Field("choice"));
                _store.SaveGames();
                return new { games = _store.Visible, found = applied };
            case "allArt":
                RequireOnline();
                var count = 0;
                foreach (var each in _store.Visible.ToList())
                    if (await Art.FetchAsync(_store, each, replace: true)) count++;
                _store.SaveGames();
                return new { games = _store.Visible, count };
            case "keyPage":
                GameRunner.Open("https://www.steamgriddb.com/profile/preferences/api");
                return new { };
            case "launch":
                var launched = Target();
                if (_runner.Running?.Id == launched.Id) { Resume(); return Games(); }
                if (!string.IsNullOrWhiteSpace(launched.PreCommand))
                    await ProcessLauncher.RunCommandAsync(launched.PreCommand, FolderForCommands(launched), TimeSpan.FromSeconds(60));
                _runner.Launch(launched, data.TryGetProperty("launcher", out var via) && via.GetBoolean());
                launched.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                _store.SaveGames();
                return Games();

            case "openFolder":
                var folder = GameRunner.Folder(Target(), _store)
                    ?? throw new InvalidOperationException("Não achei a pasta deste jogo.");
                // no autoteste não abre janela do Explorer por cima do teste
                if (_selfTest == null) GameRunner.Open(folder);
                return new { folder };
            case "gameInfo":
                var home = GameRunner.Folder(Target(), _store);
                var size = home == null ? null : await Task.Run(() => GameRunner.Size(home));
                return new { folder = home, size };
            case "resume":
                Resume();
                return new { };
            case "closeGame":
                if (!_runner.CloseGame()) throw new InvalidOperationException("Não achei a janela do jogo para fechar.");
                // mostra o jogo: se ele perguntar se quer salvar, a pergunta fica à vista
                if (_runner.Focus() && ModeFor(_playing) != "keep") WindowState = FormWindowState.Minimized;
                return new { };
            case "minimize":
                WindowState = FormWindowState.Minimized;
                return new { };
            case "power":
                Power(Field("action"));
                return new { };
            case "checkUpdate":
                if (_selfTest != null) return new { available = false, latest = CurrentVersion, tried = false };
                var (available, latest) = await Updater.CheckAsync(CurrentVersion);
                // se essa versão já foi tentada e não pegou, não insiste sozinho a cada abertura
                var tried = File.Exists(UpdateMark) && File.ReadAllText(UpdateMark) == latest;
                return new { available, latest, tried };
            case "update":
                var program = await Updater.UpdateAsync((percent, text) => Send("update", new { percent, text }));
                // só marca o que foi instalado: download que falhou é tentado de novo
                File.WriteAllText(UpdateMark, Field("latest"));
                Restart(program);
                return new { };
            case "exit":
                BeginInvoke(Close);
                return new { };
            default:
                throw new InvalidOperationException("Comando desconhecido: " + type);
        }
    }

    private string UpdateMark => Path.Combine(_store.DataDir, "atualizacao.txt");

    private void Restart(string program)
    {
        var start = new System.Diagnostics.ProcessStartInfo(program) { UseShellExecute = false };
        foreach (var a in new[] { "--esperar", Environment.ProcessId.ToString(), "--data", _store.DataDir })
            start.ArgumentList.Add(a);
        System.Diagnostics.Process.Start(start)?.Dispose();
        BeginInvoke(Close);
    }

    private void RequireOnline()
    {
        if (!_store.Settings.OnlineArt) throw new InvalidOperationException("A busca na internet está desligada nas configurações.");
    }

    internal static string CurrentVersion => Application.ProductVersion.Split('+')[0];

    private object PickFolder()
    {
        using var dialog = new FolderBrowserDialog { UseDescriptionForTitle = true, Description = "Pasta de início do jogo" };
        var ok = dialog.ShowDialog(this) == DialogResult.OK;
        _web.Focus();
        return ok ? new { path = dialog.SelectedPath } : new { };
    }

    private object PickFile(string kind)
    {
        using var dialog = new OpenFileDialog
        {
            Filter = kind == "image"
                ? "Imagens|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.bmp"
                : "Programas e atalhos|*.exe;*.lnk;*.url;*.bat;*.cmd|Todos os arquivos|*.*",
            DereferenceLinks = false,
            CheckFileExists = true,
        };
        var ok = dialog.ShowDialog(this) == DialogResult.OK;
        _web.Focus();
        if (!ok) return new { };
        if (kind == "image") return new { url = Art.Import(_store, dialog.FileName) };
        return new { path = dialog.FileName, name = GameName(dialog.FileName) };
    }

    /// <summary>Nome que o próprio programa declara; se não servir, o nome do arquivo.</summary>
    public static string GameName(string file)
    {
        var fromFile = Path.GetFileNameWithoutExtension(file);
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return fromFile;
        var product = System.Diagnostics.FileVersionInfo.GetVersionInfo(file).ProductName?.Trim();
        // nomes de motor ou do Windows não são o nome do jogo
        string[] generic = ["unreal", "unity", "bootstrap", "microsoft", "launcher"];
        return string.IsNullOrEmpty(product) || generic.Any(g => product.Contains(g, StringComparison.OrdinalIgnoreCase)) ? fromFile : product;
    }

    private string? FolderForCommands(Game game) =>
        Directory.Exists(game.WorkDir) ? game.WorkDir : GameRunner.Folder(game, _store);

    private void Resume()
    {
        if (!_runner.Focus()) throw new InvalidOperationException("Não achei a janela do jogo.");
        var mode = ModeFor(_playing);
        if (mode == "tray") HideToTray();
        else if (mode != "keep") WindowState = FormWindowState.Minimized;
    }

    private void OnGameStarted(Game game)
    {
        _playing = game;
        SetMouse(false);
        _breakTicks = 0;
        _break.Start();
        if (_store.Settings.PadLight) _controllers.SetLight(PadLight.Of(game, _store.ArtDir));
        Send("gameStarted", new { id = game.Id });
        // jogo que abre rápido não passa na frente da animação: o launcher fica por cima até entregar a tela
        if (ModeFor(game) != "keep") TopMost = true;
        _sinceStart.Restart();
        _handoff.Start();
    }

    private void OnGameExited(Game game, int minutes, bool interrupted)
    {
        game.PlayMinutes += minutes;
        game.LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _store.SaveGames();
        if (!string.IsNullOrWhiteSpace(game.PostCommand))
            _ = ProcessLauncher.RunCommandAsync(game.PostCommand, FolderForCommands(game));
        _handoff.Stop();
        TopMost = false;
        if (interrupted) return; // outro jogo foi aberto por cima: só guarda o tempo
        _break.Stop();
        Notice?.Close();
        if (_background)
        {
            // o tempo está salvo: agora fecha de verdade (no autoteste só anota o pedido)
            CloseRequested = true;
            if (_selfTest == null) Close();
            return;
        }
        if (_store.Settings.ReturnOnExit) Restore();
        Send("gameExited", new { games = _store.Visible, id = game.Id, minutes });
    }

    private static bool AutostartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("MonolitoLauncher") != null;
    }

    public static string AutostartCommand(string program, bool tray) => $"\"{program}\"" + (tray ? " --bandeja" : "");

    // quem já abria junto com o Windows passa a usar a opção atual (só se for este mesmo programa)
    private void RefreshAutostart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        var now = key?.GetValue("MonolitoLauncher") as string;
        if (now == null || !now.StartsWith($"\"{Application.ExecutablePath}\"", StringComparison.OrdinalIgnoreCase)) return;
        if (now != AutostartCommand(Application.ExecutablePath, _store.Settings.StartInTray)) SetAutostart(true, _store.Settings.StartInTray);
    }

    private static void SetAutostart(bool on, bool tray)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) key.SetValue("MonolitoLauncher", AutostartCommand(Application.ExecutablePath, tray));
        else key.DeleteValue("MonolitoLauncher", false);
    }

    private static void Power(string action)
    {
        switch (action)
        {
            case "sleep": Application.SetSuspendState(PowerState.Suspend, false, false); break;
            case "restart": System.Diagnostics.Process.Start("shutdown.exe", "/r /t 0"); break;
            case "shutdown": System.Diagnostics.Process.Start("shutdown.exe", "/s /t 0"); break;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 /* WM_HOTKEY */) Restore();
        base.WndProc(ref m);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        UnregisterHotKey(Handle, 1);
        _tray?.Dispose();
        _mouse.Release();
        _mouseTick.Dispose();
        _shareHold.Dispose();
        _break.Dispose();
        Notice?.Dispose();
        _controllers.Dispose();
        base.OnFormClosed(e);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
}
