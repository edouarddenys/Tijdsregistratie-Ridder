using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Tijdsregistratie.Core;
using WinForms = System.Windows.Forms;

namespace Tijdsregistratie.App.Services;

/// <summary>Icoon in het systeemvak, met de status als kleur.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly Dictionary<TimerState, Icon> _icons = new();
    private TimerState? _shown;

    public TrayIcon(Action onOpen, IEnumerable<(string Text, Action Action)> menu)
    {
        var strip = new WinForms.ContextMenuStrip();
        foreach (var (text, action) in menu)
        {
            if (text == "-") strip.Items.Add(new WinForms.ToolStripSeparator());
            else strip.Items.Add(text, null, (_, _) => action());
        }
        _icon = new WinForms.NotifyIcon
        {
            Text = "Tijdsregistratie",
            ContextMenuStrip = strip,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => onOpen();
        _icon.BalloonTipClicked += (_, _) => onOpen();
        foreach (var s in Enum.GetValues<TimerState>()) _icons[s] = CreateIcon(ColorFor(s));
        Update(TimerState.Idle, "Tijdsregistratie");
    }

    public static System.Windows.Media.Color MediaColorFor(TimerState s)
    {
        var c = ColorFor(s);
        return System.Windows.Media.Color.FromRgb(c.R, c.G, c.B);
    }

    private static Color ColorFor(TimerState s) => s switch
    {
        TimerState.Running => Color.FromArgb(46, 160, 67),
        TimerState.Paused => Color.FromArgb(230, 145, 30),
        _ => Color.FromArgb(140, 140, 140),
    };

    public void Update(TimerState state, string tooltip)
    {
        if (_shown != state)
        {
            _icon.Icon = _icons[state];
            _shown = state;
        }
        _icon.Text = tooltip.Length > 127 ? tooltip[..127] : tooltip;
    }

    public void ShowBalloon(string title, string text) =>
        _icon.ShowBalloonTip(5000, title, text, WinForms.ToolTipIcon.Info);

    /// <summary>Tekent een klokje in de statuskleur (geen apart .ico-bestand nodig).</summary>
    private static Icon CreateIcon(Color color)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var fill = new SolidBrush(color);
            g.FillEllipse(fill, 1, 1, 30, 30);
            using var pen = new Pen(Color.White, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 16, 16, 16, 7);
            g.DrawLine(pen, 16, 16, 23, 19);
        }
        var handle = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(handle).Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var i in _icons.Values) i.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);
}
