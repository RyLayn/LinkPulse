using System.Windows.Forms;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App;

/// <summary>Icono de la bandeja con el estado y las acciones principales.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly AppHost _host;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _game = new() { Enabled = false }, _discord = new() { Enabled = false }, _mode = new() { Enabled = false }, _signal = new() { Enabled = false };
    private readonly ToolStripMenuItem _pause, _resume, _stop;

    public TrayIcon(AppHost host, Action open, Action exit)
    {
        _host = host;
        _pause = new("Pausar", null, (_, _) => host.Activity.Pause());
        _resume = new("Reanudar", null, (_, _) => host.Activity.Resume());
        _stop = new("Detener actividad", null, (_, _) => host.Activity.Stop());
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        var openItem = new ToolStripMenuItem("Abrir aplicación", null, (_, _) => open());
        openItem.Font = new System.Drawing.Font(openItem.Font, System.Drawing.FontStyle.Bold);
        menu.Items.AddRange([openItem, new ToolStripSeparator(), _game, _discord, _mode, _signal, new ToolStripSeparator(), _pause, _resume, _stop, new ToolStripSeparator(), new ToolStripMenuItem("Cerrar", null, (_, _) => exit())]);
        menu.Opening += (_, _) => Refresh();
        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream;
        _icon = new NotifyIcon { Icon = new System.Drawing.Icon(stream, SystemInformation.SmallIconSize), ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
        host.Activity.Changed += OnChanged;
        host.Capture.CardChanged += OnCardChanged;
        Refresh();
    }

    private void OnChanged() => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Refresh);

    /// <summary>Solo avisa si hay un juego en marcha; en otro caso basta con lo que muestra la ventana.</summary>
    private void OnCardChanged(bool connected) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_host.Activity.Status == ActivityStatus.Stopped || !_icon.Visible) return;
        var title = connected ? "Capturadora conectada" : "Capturadora desconectada";
        _icon.ShowBalloonTip(6000, title, $"{Short(_host.Activity.Game!.Title).Replace("&&", "&")} sigue igual, con su tiempo. " +
            (connected ? "Vuelve a vigilarse la señal HDMI." : "Detén la actividad tú cuando termines."), ToolTipIcon.Info);
    });

    private void Refresh()
    {
        var a = _host.Activity;
        _game.Text = a.Status switch
        {
            ActivityStatus.Playing => $"{Short(a.Game!.Title)}, {PlayClock.Format(a.Elapsed)}",
            ActivityStatus.Paused => $"En pausa: {Short(a.Game!.Title)}",
            _ => "Sin actividad"
        };
        _discord.Text = "Discord: " + StatusText.Discord(_host.Discord).Title;
        _mode.Text = "Modo: " + StatusText.Mode(_host.Capture).Title;
        _signal.Text = "HDMI: " + StatusText.Signal(_host.Capture).Title;
        _pause.Enabled = a.Status == ActivityStatus.Playing;
        _resume.Enabled = a.Status != ActivityStatus.Playing && a.Game is not null;
        _stop.Enabled = a.Status != ActivityStatus.Stopped;
        var text = a.Status == ActivityStatus.Playing ? "Jugando a " + a.Game!.Title : "LinkPulse";
        _icon.Text = text.Length > 120 ? text[..120] : text;
    }

    private static string Short(string s) => (s.Length > 40 ? s[..39] + "…" : s).Replace("&", "&&");

    public void Dispose()
    {
        _host.Activity.Changed -= OnChanged;
        _host.Capture.CardChanged -= OnCardChanged;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
