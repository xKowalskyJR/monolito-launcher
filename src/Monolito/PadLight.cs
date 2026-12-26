using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Monolito;

/// <summary>Cor da barra de luz do DualSense/DualShock: a do jogo que está na tela.</summary>
public static class PadLight
{
    /// <summary>Monta o relatório de saída que troca só a cor, sem mexer em vibração nem gatilhos.</summary>
    public static byte[] Report(bool dualSense, bool bluetooth, Color color, int length, bool setup = true)
    {
        var size = bluetooth ? 78 : dualSense ? 48 : 32;
        var r = new byte[Math.Max(size, length)];
        int at;
        if (dualSense)
        {
            if (bluetooth) { r[0] = 0x31; r[2] = 0x10; at = 3; }
            else { r[0] = 0x02; at = 1; }
            r[at + 1] = 0x04;   // só a barra de luz
            if (setup)          // uma vez por conexão: assume o lugar do azul que o controle mostra ao ligar
            {
                r[at + 38] = 0x02;
                r[at + 41] = 0x02;
            }
            r[at + 44] = color.R; r[at + 45] = color.G; r[at + 46] = color.B;
        }
        else
        {
            if (bluetooth) { r[0] = 0x11; r[1] = 0xC0; at = 3; }
            else { r[0] = 0x05; at = 1; }
            r[at] = 0x02;       // só a barra de luz
            r[at + 5] = color.R; r[at + 6] = color.G; r[at + 7] = color.B;
        }
        // pelo Bluetooth o controle ignora o que vier sem a soma de conferência
        if (bluetooth) BitConverter.TryWriteBytes(r.AsSpan(74, 4), Crc(r.AsSpan(0, 74)));
        return r;
    }

    /// <summary>Liga (ou desliga, com força 0) os motores, sem mexer na cor.</summary>
    public static byte[] Rumble(bool dualSense, bool bluetooth, byte strength, int length)
    {
        var size = bluetooth ? 78 : dualSense ? 48 : 32;
        var r = new byte[Math.Max(size, length)];
        int at;
        if (dualSense)
        {
            if (bluetooth) { r[0] = 0x31; r[2] = 0x10; at = 3; }
            else { r[0] = 0x02; at = 1; }
            r[at] = 0x03;       // vibração simples, no lugar da tátil
            r[at + 2] = r[at + 3] = strength;
        }
        else
        {
            if (bluetooth) { r[0] = 0x11; r[1] = 0xC0; at = 3; }
            else { r[0] = 0x05; at = 1; }
            r[at] = 0x01;       // só os motores
            r[at + 3] = r[at + 4] = strength;
        }
        if (bluetooth) BitConverter.TryWriteBytes(r.AsSpan(74, 4), Crc(r.AsSpan(0, 74)));
        return r;
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        void Add(byte b)
        {
            crc ^= b;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        Add(0xA2); // cabeçalho de "relatório de saída" do Bluetooth
        foreach (var b in data) Add(b);
        return ~crc;
    }

    /// <summary>A cor que mais chama na capa; sem capa legível, uma cor tirada do nome.</summary>
    public static Color Of(Game game, string artDir)
    {
        foreach (var url in new[] { game.Cover, game.Hero })
        {
            if (url == null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host != Art.Host) continue;
            try
            {
                using var image = new Bitmap(Path.Combine(artDir, Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'))));
                if (Dominant(image) is { } color) return color;
            }
            catch (Exception e) when (e is ArgumentException or IOException or ExternalException) { } // webp, apagada...
        }
        var hue = game.Title.Aggregate(7, (h, c) => (h * 31 + c) % 360);
        return FromHue(hue, .85);
    }

    public static Color? Dominant(Bitmap image)
    {
        using var small = new Bitmap(image, 32, 32);
        double x = 0, y = 0, weight = 0;
        for (var i = 0; i < 32; i++)
            for (var j = 0; j < 32; j++)
            {
                var p = small.GetPixel(i, j);
                var max = Math.Max(p.R, Math.Max(p.G, p.B));
                var min = Math.Min(p.R, Math.Min(p.G, p.B));
                var w = Math.Pow((max - min) / 255.0, 2); // cinza, preto e branco quase não contam
                var angle = p.GetHue() * Math.PI / 180;
                x += w * Math.Cos(angle);
                y += w * Math.Sin(angle);
                weight += w;
            }
        if (weight < 2) return null; // capa sem cor nenhuma
        return FromHue((Math.Atan2(y, x) * 180 / Math.PI + 360) % 360, .9);
    }

    // brilho no máximo: a barra de luz é fraca e cor escura nem aparece
    private static Color FromHue(double hue, double saturation)
    {
        int Channel(int n)
        {
            var k = (n + hue / 60) % 6;
            return (int)Math.Round(255 * (1 - saturation * Math.Clamp(Math.Min(k, 4 - k), 0, 1)));
        }
        return Color.FromArgb(Channel(5), Channel(3), Channel(1));
    }
}
