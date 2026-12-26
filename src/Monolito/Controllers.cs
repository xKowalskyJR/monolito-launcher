using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Monolito;

/// <summary>Estado no mesmo formato do "controle padrão": bit N = botão N.</summary>
public sealed record PadState(uint Buttons, double X, double Y, int? TouchX, int? TouchY)
{
    public static readonly PadState Empty = new(0, 0, 0, null, null);
    public int? Battery { get; init; } // 0 a 100; null = o controle não informou
    public bool Charging { get; init; }
    public bool Active => Buttons != 0 || Math.Abs(X) > .5 || Math.Abs(Y) > .5 || TouchX != null;
}

public sealed record PadDevice(string Key, string Kind, string Name) // Kind: ps | xbox
{
    public bool Wireless { get; init; }
    public int? Battery { get; init; }
    public bool Charging { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string? Serial { get; init; } // endereço do controle; não vai para a tela
}

public sealed record PadSnapshot(string Kind, int[] Buttons, double[] Axes, int[]? Touch, PadDevice[] Pads);

/// <summary>
/// Lê os controles direto do Windows: DualSense/DualShock por HID (com o touchpad)
/// e controles Xbox/compatíveis por XInput. Não depende do navegador nem do foco dele.
/// </summary>
public sealed class Controllers : IDisposable
{
    private readonly Dictionary<string, (PadDevice Device, PadState State, SafeFileHandle? Handle)> _pads = [];
    private readonly object _lock = new();
    private string _kind = "ps";
    private volatile bool _stop;
    public volatile bool Idle; // launcher em segundo plano: lê o controle com menos frequência
    public int Reports, Understood, LastReportId; // diagnóstico (--controle)
    /// <summary>Último relatório completo de cada controle Sony, para o diagnóstico.</summary>
    public readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Raw = new();

    // controles Sony ligados agora, para trocar a cor da barra de luz
    // o acesso de escrita fica aberto e a preparação é feita uma vez só: repetir a cada jogo engasgava o controle
    private sealed class Light(bool dualSense, bool bluetooth)
    {
        public readonly bool DualSense = dualSense, Bluetooth = bluetooth;
        public SafeFileHandle? Writer;
        public int Length;
        public bool Ready, Gone;
    }
    private readonly Dictionary<string, Light> _lights = [];
    private Color? _light;
    private readonly object _writing = new();
    /// <summary>Quantos controles aceitaram a última cor (diagnóstico).</summary>
    public int Lit;

    public void SetLight(Color color)
    {
        (string Path, Light Pad)[] pads;
        lock (_lock)
        {
            if (_light == color) return;
            _light = color;
            pads = _lights.Select(p => (p.Key, p.Value)).ToArray();
        }
        Task.Run(() =>
        {
            lock (_writing) Lit = pads.Count(p => Paint(p.Path, p.Pad, color));
        });
    }

    /// <summary>Quantos controles aceitaram a última vibração (diagnóstico).</summary>
    public int Buzzed;

    /// <summary>Dois toques curtos na mão, para os avisos que o jogo em tela cheia esconde.</summary>
    public Task BuzzAsync()
    {
        (string Path, Light Pad)[] pads;
        int[] xbox;
        lock (_lock)
        {
            pads = _lights.Select(p => (p.Key, p.Value)).ToArray();
            xbox = _pads.Keys.Where(k => k.StartsWith("xinput-", StringComparison.Ordinal)).Select(k => int.Parse(k[7..])).ToArray();
        }
        return Task.Run(async () =>
        {
            void Motors(byte strength)
            {
                lock (_writing) Buzzed = pads.Count(p => Send(p.Path, p.Pad, length => PadLight.Rumble(p.Pad.DualSense, p.Pad.Bluetooth, strength, length)));
                var both = new XVibration { Left = (ushort)(strength * 257), Right = (ushort)(strength * 257) };
                foreach (var index in xbox) XInputSetState(index, ref both);
            }
            for (var i = 0; i < 2; i++)
            {
                Motors(170);
                var felt = Buzzed;
                await Task.Delay(170);
                Motors(0); // sempre desliga, para o motor não ficar ligado
                Buzzed = felt;
                await Task.Delay(130);
            }
        });
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XVibration { public ushort Left, Right; }
    [DllImport("xinput1_4.dll")] private static extern int XInputSetState(int index, ref XVibration vibration);

    // acesso próprio para escrever: o da leitura está sempre ocupado esperando o controle
    private static bool Paint(string path, Light pad, Color color)
    {
        if (!Send(path, pad, length => PadLight.Report(pad.DualSense, pad.Bluetooth, color, length, setup: !pad.Ready))) return false;
        return pad.Ready = true;
    }

    private static bool Send(string path, Light pad, Func<int, byte[]> build)
    {
        if (pad.Gone) return false;
        if (pad.Writer == null)
        {
            var handle = Hid.Open(path);
            if (handle.IsInvalid) { handle.Dispose(); return false; }
            pad.Writer = handle;
            pad.Length = Hid.OutputLength(handle);
        }
        var report = build(pad.Length);
        if (Hid.WriteFile(pad.Writer, report, report.Length, out _, IntPtr.Zero)) return true;
        pad.Writer.Dispose();
        pad.Writer = null;
        return false;
    }

    public event Action<PadSnapshot>? Changed;

    public void Start()
    {
        new Thread(ScanSony) { IsBackground = true, Name = "controles-hid" }.Start();
        new Thread(PollXInput) { IsBackground = true, Name = "controles-xinput" }.Start();
    }

    public PadSnapshot Snapshot()
    {
        lock (_lock)
        {
            uint buttons = 0;
            double x = 0, y = 0;
            int[]? touch = null;
            foreach (var (_, state, _) in _pads.Values)
            {
                buttons |= state.Buttons;
                if (Math.Abs(state.X) > Math.Abs(x)) x = state.X;
                if (Math.Abs(state.Y) > Math.Abs(y)) y = state.Y;
                if (state.TouchX is { } tx && state.TouchY is { } ty) touch ??= [tx, ty];
            }
            return new PadSnapshot(_kind, Enumerable.Range(0, 18).Where(i => (buttons & (1u << i)) != 0).ToArray(),
                [x, y], touch, Unique(_pads.Values.Select(p => p.Device with { Battery = p.State.Battery, Charging = p.State.Charging })));
        }
    }

    /// <summary>Um controle ligado no cabo continua pareado por Bluetooth: conta uma vez, pelo cabo.</summary>
    public static PadDevice[] Unique(IEnumerable<PadDevice> pads) =>
        pads.GroupBy(p => p.Serial ?? p.Key).Select(g => g.OrderBy(p => p.Wireless).First()).ToArray();

    private static string? SerialOf(SafeFileHandle handle, bool dualSense, bool bluetooth)
    {
        var data = new byte[256];
        if (bluetooth)
        {
            if (!Hid.HidD_GetSerialNumberString(handle, data, data.Length)) return null;
            var text = System.Text.Encoding.Unicode.GetString(data).Split('\0')[0].ToLowerInvariant();
            return text.Length == 12 ? text : null;
        }
        data = new byte[64];
        data[0] = (byte)(dualSense ? 0x09 : 0x12);
        if (!Hid.HidD_GetFeature(handle, data, data.Length)) return null;
        var address = data.AsSpan(1, 6).ToArray();
        Array.Reverse(address); // o controle manda o endereço de trás para a frente
        return address.All(b => b == 0) ? null : Convert.ToHexString(address).ToLowerInvariant();
    }

    private void Update(PadDevice device, PadState state, SafeFileHandle? handle = null)
    {
        lock (_lock)
        {
            var known = _pads.TryGetValue(device.Key, out var old);
            if (known && old.State == state) return;
            _pads[device.Key] = (device, state, handle ?? old.Handle);
            // os ícones seguem o controle que está sendo usado (ou acabou de conectar)
            if (state.Active || !known) _kind = device.Kind;
        }
        Changed?.Invoke(Snapshot());
    }

    private void Remove(string key)
    {
        lock (_lock)
        {
            if (!_pads.Remove(key)) return;
            if (_pads.Count > 0) _kind = _pads.Values.First().Device.Kind;
        }
        Changed?.Invoke(Snapshot());
    }

    // ---------- Sony (HID) ----------
    private const int Sony = 0x054C;
    private static readonly Dictionary<int, string> SonyNames = new()
    {
        [0x0CE6] = "DualSense", [0x0DF2] = "DualSense Edge", [0x05C4] = "DualShock 4", [0x09CC] = "DualShock 4",
    };

    private void ScanSony()
    {
        var open = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (!_stop)
        {
            foreach (var path in Hid.Paths())
            {
                lock (open) if (open.Contains(path)) continue;
                // o id já vem no caminho; evita abrir teclado, mouse etc.
                if (!path.Contains("054c", StringComparison.OrdinalIgnoreCase)) continue;
                var handle = Hid.Open(path);
                if (handle.IsInvalid) continue;
                var attributes = new Hid.Attributes { Size = Marshal.SizeOf<Hid.Attributes>() };
                if (!Hid.HidD_GetAttributes(handle, ref attributes) || attributes.VendorId != Sony
                    || !SonyNames.TryGetValue(attributes.ProductId, out var name))
                {
                    handle.Dispose();
                    continue;
                }
                lock (open) open.Add(path);
                var bluetooth = path.Contains("00001124", StringComparison.OrdinalIgnoreCase);
                var dualSense = attributes.ProductId is 0x0CE6 or 0x0DF2;
                new Thread(() =>
                {
                    ReadSony(path, handle, new PadDevice(path, "ps", name) { Wireless = bluetooth, Serial = SerialOf(handle, dualSense, bluetooth) }, dualSense, bluetooth);
                    lock (open) open.Remove(path);
                }) { IsBackground = true, Name = "controle-" + name }.Start();
            }
            Thread.Sleep(Idle ? 5000 : 2000);
        }
    }

    private void ReadSony(string path, SafeFileHandle handle, PadDevice device, bool dualSense, bool bluetooth)
    {
        try
        {
            using var stream = new FileStream(handle, FileAccess.Read, 1);
            if (bluetooth)
            {
                // pedir este relatório faz o controle mandar os dados completos (com touchpad)
                var feature = new byte[dualSense ? 64 : 64];
                feature[0] = (byte)(dualSense ? 0x05 : 0x02);
                Hid.HidD_GetFeature(handle, feature, feature.Length);
            }
            Update(device, PadState.Empty, handle);
            Color? light;
            var lamp = new Light(dualSense, bluetooth);
            lock (_lock) { _lights[path] = lamp; light = _light; }
            if (light is { } color) lock (_writing) Paint(path, lamp, color);
            var report = new byte[1024];
            var seen = 0;
            while (!_stop)
            {
                var read = stream.Read(report, 0, report.Length);
                if (read <= 0) break;
                Reports++;
                LastReportId = report[0];
                if (read > 56) Raw[path] = $"id={report[0]:x2} tamanho={read} bt={bluetooth} b52-56={Convert.ToHexString(report, 52, 5)}";
                if (Idle && ++seen % 8 != 0) continue; // ~85 por segundo ainda pega qualquer aperto
                if (ParseSony(report.AsSpan(0, read), dualSense, bluetooth) is not { } state) continue;
                Understood++;
                Update(device, state);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or UnauthorizedAccessException or ArgumentException or Win32Exception)
        {
            // controle desligado ou desconectado
        }
        finally
        {
            Light? gone;
            lock (_lock) _lights.Remove(path, out gone);
            if (gone != null) lock (_writing) { gone.Gone = true; gone.Writer?.Dispose(); }
            Remove(path);
        }
    }

    public static PadState? ParseSony(ReadOnlySpan<byte> r, bool dualSense, bool bluetooth)
    {
        if (r.Length < 10) return null;
        int sticks, buttons, touch = -1;
        if (dualSense)
        {
            if (r[0] == 0x31 && r.Length >= 40) { sticks = 2; buttons = 9; touch = 34; }
            else if (r[0] == 0x01 && bluetooth) { sticks = 1; buttons = 5; }          // modo simples
            else if (r[0] == 0x01 && r.Length >= 40) { sticks = 1; buttons = 8; touch = 33; }
            else return null;
        }
        else
        {
            if (r[0] == 0x11 && r.Length >= 42) { sticks = 3; buttons = 7; touch = 37; }
            else if (r[0] == 0x01) { sticks = 1; buttons = 5; if (!bluetooth && r.Length >= 40) touch = 35; }
            else return null;
        }

        uint mask = 0;
        void Set(bool on, int button) { if (on) mask |= 1u << button; }
        var b0 = r[buttons];
        var b1 = r[buttons + 1];
        var b2 = r[buttons + 2];
        var hat = b0 & 0x0F;
        Set(hat is 7 or 0 or 1, 12);
        Set(hat is 3 or 4 or 5, 13);
        Set(hat is 5 or 6 or 7, 14);
        Set(hat is 1 or 2 or 3, 15);
        Set((b0 & 0x10) != 0, 2);   // quadrado
        Set((b0 & 0x20) != 0, 0);   // xis
        Set((b0 & 0x40) != 0, 1);   // bolinha
        Set((b0 & 0x80) != 0, 3);   // triângulo
        Set((b1 & 0x01) != 0, 4);
        Set((b1 & 0x02) != 0, 5);
        Set((b1 & 0x10) != 0, 8);   // create/share
        Set((b1 & 0x20) != 0, 9);   // options
        Set((b2 & 0x01) != 0, 16);  // PS
        Set((b2 & 0x02) != 0, 17);  // clique do touchpad

        int? tx = null, ty = null;
        if (touch >= 0 && (r[touch] & 0x80) == 0)
        {
            // arredonda para não mandar mensagem a cada tremida do dedo
            tx = (r[touch + 1] | (r[touch + 2] & 0x0F) << 8) / 16 * 16;
            ty = ((r[touch + 2] >> 4) | r[touch + 3] << 4) / 16 * 16;
        }
        var (battery, charging) = SonyBattery(r, dualSense, bluetooth);
        return new PadState(mask, Axis((r[sticks] - 127.5) / 127.5), Axis((r[sticks + 1] - 127.5) / 127.5), tx, ty)
            { Battery = battery, Charging = charging };
    }

    // onde a bateria fica em cada relatório completo (o modo simples não traz)
    private static (int?, bool) SonyBattery(ReadOnlySpan<byte> r, bool dualSense, bool bluetooth)
    {
        if (dualSense)
        {
            var at = r[0] == 0x31 ? 54 : r[0] == 0x01 && !bluetooth ? 53 : -1;
            if (at < 0 || r.Length <= at) return (null, false);
            var level = r[at] & 0x0F;
            return (r[at] >> 4) switch
            {
                0 => (Math.Min(level * 10 + 5, 100), false),
                1 => (Math.Min(level * 10 + 5, 100), true),
                2 => (100, false),
                _ => (null, false),
            };
        }
        var index = r[0] == 0x11 ? 32 : r[0] == 0x01 && !bluetooth ? 30 : -1;
        if (index < 0 || r.Length <= index) return (null, false);
        var value = r[index] & 0x0F;
        var cable = (r[index] & 0x10) != 0;
        return (value >= 10 ? 100 : value * 10 + 5, cable && value < 11);
    }

    // zona morta e passos de 0.1
    private static double Axis(double v) => Math.Abs(v) < .25 ? 0 : Math.Round(Math.Clamp(v, -1, 1), 1);

    // ---------- Xbox e compatíveis (XInput) ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct Gamepad { public ushort Buttons; public byte LeftTrigger, RightTrigger; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)]
    private struct XState { public uint Packet; public Gamepad Pad; }

    // ordinal 100 = igual ao GetState, mas inclui o botão Guide
    [DllImport("xinput1_4.dll", EntryPoint = "#100")] private static extern int XInputGetStateEx(int index, out XState state);

    [StructLayout(LayoutKind.Sequential)]
    private struct XBattery { public byte Type, Level; }
    [DllImport("xinput1_4.dll")] private static extern int XInputGetBatteryInformation(int index, byte device, out XBattery battery);

    private static readonly (ushort Mask, int Button)[] XMap =
    [
        (0x0001, 12), (0x0002, 13), (0x0004, 14), (0x0008, 15), (0x0010, 9), (0x0020, 8), (0x0100, 4),
        (0x0200, 5), (0x0400, 16), (0x1000, 0), (0x2000, 1), (0x4000, 2), (0x8000, 3),
    ];

    private void PollXInput()
    {
        var connected = new bool[4];
        var power = new XBattery[4];
        long searched = -1000;
        for (var tick = 0; !_stop; tick++)
        {
            // perguntar por controle ausente é lento: uma vez por segundo
            var search = Environment.TickCount64 - searched >= 1000;
            if (search) searched = Environment.TickCount64;
            for (var i = 0; i < 4; i++)
            {
                if (!connected[i] && !search) continue;
                XState state;
                try { connected[i] = XInputGetStateEx(i, out state) == 0; }
                catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return; }
                var key = "xinput-" + i;
                if (!connected[i]) { Remove(key); continue; }
                uint mask = 0;
                foreach (var (bit, button) in XMap)
                    if ((state.Pad.Buttons & bit) != 0) mask |= 1u << button;
                // a bateria muda devagar: perguntar de vez em quando basta (tipo 1 = com fio)
                if (tick % 600 == 0 || power[i].Type == 0) XInputGetBatteryInformation(i, 0, out power[i]);
                var wireless = power[i].Type is 2 or 3;
                Update(new PadDevice(key, "xbox", "Controle Xbox") { Wireless = wireless },
                    new PadState(mask, Axis(state.Pad.LX / 32767.0), Axis(-state.Pad.LY / 32767.0), null, null)
                        { Battery = wireless ? power[i].Level switch { 0 => 5, 1 => 30, 2 => 65, _ => 100 } : null });
            }
            Thread.Sleep(!connected.Contains(true) ? 500 : Idle ? 40 : 8); // 40 ms ainda pega o botão PS segurado
        }
    }

    public void Dispose()
    {
        _stop = true;
        lock (_lock)
            foreach (var pad in _pads.Values) pad.Handle?.Dispose();
    }

    private static class Hid
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Attributes { public int Size; public ushort VendorId, ProductId, Version; }
        [StructLayout(LayoutKind.Sequential)]
        private struct InterfaceData { public int Size; public Guid Class; public int Flags; public IntPtr Reserved; }

        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
        [DllImport("hid.dll")] public static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);
        [DllImport("hid.dll")] public static extern bool HidD_GetFeature(SafeFileHandle device, byte[] report, int length);
        [DllImport("hid.dll")] public static extern bool HidD_GetSerialNumberString(SafeFileHandle device, byte[] buffer, int length);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern IntPtr SetupDiGetClassDevs(ref Guid guid, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref InterfaceData data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int required, IntPtr info);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern SafeFileHandle CreateFile(string name, uint access, int share, IntPtr security, int disposition, int flags, IntPtr template);

        public static SafeFileHandle Open(string path) =>
            CreateFile(path, 0xC0000000 /* leitura e escrita */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);

        [StructLayout(LayoutKind.Sequential)]
        private struct Caps
        {
            public ushort Usage, UsagePage, InputLength, OutputLength, FeatureLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] Rest;
        }
        [DllImport("hid.dll")] private static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr data);
        [DllImport("hid.dll")] private static extern bool HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out Caps caps);
        [DllImport("kernel32.dll")] public static extern bool WriteFile(SafeFileHandle file, byte[] data, int length, out int written, IntPtr overlapped);

        // o Windows só aceita a escrita no tamanho que o aparelho declara
        public static int OutputLength(SafeFileHandle device)
        {
            if (!HidD_GetPreparsedData(device, out var data)) return 0;
            try { return HidP_GetCaps(data, out var caps) == 0x00110000 ? caps.OutputLength : 0; }
            finally { HidD_FreePreparsedData(data); }
        }

        public static List<string> Paths()
        {
            var paths = new List<string>();
            HidD_GetHidGuid(out var guid);
            var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12 /* presentes, por interface */);
            if (set == new IntPtr(-1)) return paths;
            try
            {
                var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                for (var i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data); i++)
                {
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out var size, IntPtr.Zero);
                    if (size <= 0) continue;
                    var buffer = Marshal.AllocHGlobal(size);
                    try
                    {
                        Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, size, out _, IntPtr.Zero))
                            paths.Add(Marshal.PtrToStringUni(buffer + 4)!);
                    }
                    finally { Marshal.FreeHGlobal(buffer); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return paths;
        }
    }
}
