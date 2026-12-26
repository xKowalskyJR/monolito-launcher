using System.Runtime.InteropServices;

namespace Monolito;

/// <summary>Usa o controle como mouse fora do launcher: analógico move, xis clica, bolinha é o botão direito.</summary>
public sealed class PadMouse(Action<uint, int, int, int>? send = null)
{
    private const uint Move = 0x0001, LeftDown = 0x0002, LeftUp = 0x0004, RightDown = 0x0008, RightUp = 0x0010, Wheel = 0x0800;
    private readonly Action<uint, int, int, int> _send = send ?? ((flags, dx, dy, data) => mouse_event(flags, dx, dy, data, IntPtr.Zero));
    private bool _left, _right, _fresh = true;
    private int _scroll;

    /// <summary>Chamado umas 60 vezes por segundo enquanto o modo está ligado.</summary>
    public void Tick(PadSnapshot pad)
    {
        var buttons = pad.Buttons;
        var cross = buttons.Contains(0);
        var circle = buttons.Contains(1);
        // o que já estava apertado na hora de ligar não vira clique
        if (_fresh)
        {
            if (cross || circle) return;
            _fresh = false;
        }
        if (cross != _left) _send((_left = cross) ? LeftDown : LeftUp, 0, 0, 0);
        if (circle != _right) _send((_right = circle) ? RightDown : RightUp, 0, 0, 0);

        // L1 deixa devagar para mirar em coisa pequena; R1 acelera
        var speed = buttons.Contains(4) ? 7 : buttons.Contains(5) ? 44 : 20;
        var dx = Step(pad.Axes[0], speed);
        var dy = Step(pad.Axes[1], speed);
        if (dx != 0 || dy != 0) _send(Move, dx, dy, 0);

        var direction = buttons.Contains(12) ? 1 : buttons.Contains(13) ? -1 : 0;
        if (direction == 0) _scroll = 0;
        else if (_scroll++ % 6 == 0) _send(Wheel, 0, 0, direction * 120);
    }

    // curva: perto do centro anda pouco
    private static int Step(double axis, int speed) => (int)Math.Round(axis * Math.Abs(axis) * speed);

    /// <summary>Solta o que estiver apertado, para não deixar o botão do mouse preso.</summary>
    public void Release()
    {
        if (_left) _send(LeftUp, 0, 0, 0);
        if (_right) _send(RightUp, 0, 0, 0);
        _left = _right = false;
        _fresh = true;
    }

    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, int dx, int dy, int data, IntPtr extra);
}
