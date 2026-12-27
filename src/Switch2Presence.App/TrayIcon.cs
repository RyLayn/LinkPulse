using System.Windows.Forms;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App;

/// <summary>Icono de la bandeja con el estado y las acciones principales.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly AppHost _host;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _game = new() { Enabled = false }, _discord = new() { Enabled = false }, _mode = new() { Enabled = false }, _signal = new() { Enabled = false };
    private readonly ToolStripMenuItem _pause, _resume, _stop, _recent = new(Tr("Jugar a")), _console = new(Tr("Modo de la consola")), _profile = new(Tr("Perfil de Discord"));

    public TrayIcon(AppHost host, Action open, Action exit)
    {
        _host = host;
        _pause = new(Tr("Pausar"), null, (_, _) => host.Activity.Pause());
        _resume = new(Tr("Reanudar"), null, (_, _) => host.Activity.Resume());
        _stop = new(Tr("Detener actividad"), null, (_, _) => host.Activity.Stop());
        var menu = new ContextMenuStrip { ShowImageMargin = false };
        var openItem = new ToolStripMenuItem(Tr("Abrir aplicación"), null, (_, _) => open());
        openItem.Font = new System.Drawing.Font(openItem.Font, System.Drawing.FontStyle.Bold);
        menu.Items.AddRange([openItem, new ToolStripSeparator(), _game, _discord, _mode, _signal, new ToolStripSeparator(), _recent, _console, _profile, _pause, _resume, _stop, new ToolStripSeparator(), new ToolStripMenuItem(Tr("Cerrar"), null, (_, _) => exit())]);
        ((ToolStripDropDownMenu)_console.DropDown).ShowCheckMargin = true;
        ((ToolStripDropDownMenu)_console.DropDown).ShowImageMargin = false;
        foreach (var mode in Enum.GetValues<ConsoleMode>()) _console.DropDownItems.Add(new ToolStripMenuItem(PlayDetail.Label(mode), null, (_, _) => host.Activity.SetDetail(host.Activity.Detail with { Mode = mode })) { Tag = mode });
        menu.Opening += (_, _) => { FillRecent(); FillProfiles(); Refresh(); };
        using var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico")).Stream;
        _icon = new NotifyIcon { Icon = new System.Drawing.Icon(stream, SystemInformation.SmallIconSize), ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) open(); };
        host.Activity.Changed += OnChanged;
        host.Capture.CardChanged += OnCardChanged;
        host.Activity.AutoStopped += OnAutoStopped;
        Refresh();
    }

    private void OnChanged() => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Refresh);

    /// <summary>Solo avisa si hay un juego en marcha; en otro caso basta con lo que muestra la ventana.</summary>
    private void OnCardChanged(bool connected) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_host.Activity.Status == ActivityStatus.Stopped || !_icon.Visible) return;
        var title = connected ? Tr("Capturadora conectada") : Tr("Capturadora desconectada");
        _icon.ShowBalloonTip(6000, title, Tf($"{Short(_host.Activity.Game!.Title).Replace("&&", "&")} sigue igual, con su tiempo. ") +
            (connected ? Tr("Vuelve a vigilarse la señal HDMI.") : Tr("Detén la actividad tú cuando termines.")), ToolTipIcon.Info);
    });

    private void OnAutoStopped(Core.Library.Game game, TimeSpan length) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_icon.Visible) _icon.ShowBalloonTip(8000, Tr("Partida detenida"), Tf($"{Short(game.Title).Replace("&&", "&")} llevaba {PlayClock.Words(length)}. Si sigues jugando, ábrela otra vez. Puedes cambiar el límite en Configuración."), ToolTipIcon.Info);
    });

    /// <summary>Los últimos juegos, para cambiar sin abrir la ventana.</summary>
    private void FillRecent()
    {
        _recent.DropDownItems.Clear();
        ((ToolStripDropDownMenu)_recent.DropDown).ShowImageMargin = false;
        foreach (var g in _host.Library.Query(null, Core.Library.LibraryFilter.Recent, Core.Library.LibrarySort.TitleAscending).Take(8))
            _recent.DropDownItems.Add(new ToolStripMenuItem(Short(g.Title), null, (_, _) => _host.Activity.Play(g)));
        _recent.Visible = _recent.DropDownItems.Count > 0;
    }

    private void FillProfiles()
    {
        _profile.DropDownItems.Clear();
        ((ToolStripDropDownMenu)_profile.DropDown).ShowCheckMargin = true;
        ((ToolStripDropDownMenu)_profile.DropDown).ShowImageMargin = false;
        var data = _host.Personal.Data;
        foreach (var p in data.Profiles) _profile.DropDownItems.Add(new ToolStripMenuItem(Short(p.Shown), null, (_, _) => _host.Personal.Use(p)) { Checked = p.Id == data.Active.Id });
    }

    private void Refresh()
    {
        var a = _host.Activity;
        _game.Text = a.Status switch
        {
            ActivityStatus.Playing => $"{Short(a.Game!.Title)}, {PlayClock.Format(a.Elapsed)}",
            ActivityStatus.Paused => Tf($"En pausa: {Short(a.Game!.Title)}"),
            _ => Tr("Sin actividad")
        };
        _discord.Text = "Discord: " + StatusText.Discord(_host.Discord).Title;
        _mode.Text = Tr("Modo: ") + StatusText.Mode(_host.Capture).Title;
        _signal.Text = "HDMI: " + StatusText.Signal(_host.Capture).Title;
        foreach (ToolStripMenuItem i in _console.DropDownItems) i.Checked = (ConsoleMode)i.Tag! == a.Detail.Mode;
        _pause.Enabled = a.Status == ActivityStatus.Playing;
        _resume.Enabled = a.Status != ActivityStatus.Playing && a.Game is not null;
        _stop.Enabled = a.Status != ActivityStatus.Stopped;
        var text = a.Status == ActivityStatus.Playing ? Tr("Jugando a ") + a.Game!.Title : "LinkPulse";
        _icon.Text = text.Length > 120 ? text[..120] : text;
    }

    private static string Short(string s) => (s.Length > 40 ? s[..39] + "…" : s).Replace("&", "&&");

    public void Dispose()
    {
        _host.Activity.Changed -= OnChanged;
        _host.Capture.CardChanged -= OnCardChanged;
        _host.Activity.AutoStopped -= OnAutoStopped;
        _icon.Visible = false;
        var (menu, image) = (_icon.ContextMenuStrip, _icon.Icon);
        _icon.Dispose();
        menu?.Dispose();
        image?.Dispose();
    }
}
