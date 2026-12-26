using System.Drawing.Drawing2D;

namespace Monolito;

/// <summary>
/// Aviso no canto da tela (pausa, bateria, modo mouse). É uma janela do Windows porque o launcher pode estar
/// sem tela (em segundo plano). Não rouba o foco do jogo e some sozinho.
/// </summary>
public sealed class BreakNotice : Form
{
    private readonly System.Windows.Forms.Timer _life = new() { Interval = 12000 };
    public string Message { get; }
    private readonly string _detail;

    public static string Text_(int minutes)
    {
        var hours = minutes / 60;
        var rest = minutes % 60;
        var time = hours == 0 ? $"{rest} minutos" : (hours == 1 ? "1 hora" : $"{hours} horas") + (rest > 0 ? $" e {rest} minutos" : "");
        return $"Você está há {time} jogando";
    }

    public BreakNotice(int minutes) : this(Text_(minutes), "Que tal levantar e beber água?") { }

    public BreakNotice(string message, string detail)
    {
        Message = message;
        _detail = detail;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(22, 27, 42);
        DoubleBuffered = true;
        var scale = DeviceDpi / 96f;
        Size = new Size((int)(430 * scale), (int)(118 * scale));
        var area = Screen.PrimaryScreen!.WorkingArea;
        Location = new Point(area.Right - Width - (int)(28 * scale), area.Bottom - Height - (int)(28 * scale));
        Click += (_, _) => Close();
        _life.Tick += (_, _) => Close();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 /* não ativa */ | 0x00000080 /* fora do Alt+Tab */ | 0x00000008 /* por cima */;
            return p;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _life.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var s = DeviceDpi / 96f;
        using var small = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var big = new Font("Segoe UI Semibold", 13f);
        using var normal = new Font("Segoe UI", 10f);
        using var dim = new SolidBrush(Color.FromArgb(150, 160, 185));
        g.DrawString("MONÓLITO", small, dim, 22 * s, 16 * s);
        g.DrawString(Message, big, Brushes.White, 20 * s, 40 * s);
        g.DrawString(_detail, normal, dim, 22 * s, 76 * s);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        using var path = new GraphicsPath();
        var r = (int)(28 * DeviceDpi / 96f);
        path.AddArc(0, 0, r, r, 180, 90);
        path.AddArc(Width - r, 0, r, r, 270, 90);
        path.AddArc(Width - r, Height - r, r, r, 0, 90);
        path.AddArc(0, Height - r, r, r, 90, 90);
        path.CloseFigure();
        Region = new Region(path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _life.Dispose();
        base.Dispose(disposing);
    }
}
