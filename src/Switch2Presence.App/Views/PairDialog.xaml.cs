using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Net.Codecrete.QrCodeGenerator;

namespace Switch2Presence.App.Views;

public partial class PairDialog : Window
{
    private readonly int _before = App.Host.Settings.Current.RemoteDevices.Count;
    private readonly DispatcherTimer _expiry = new() { Interval = TimeSpan.FromMinutes(5) };
    private string _link = "";

    public PairDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => Motion.Enter((FrameworkElement)Content, 8);
        Localize.Apply(this);
        Qr.Width = Qr.Height = Math.Clamp(SystemParameters.WorkArea.Height - 330, 190, 280);
        this.FitToScreen();
        NewCode();
        _expiry.Tick += (_, _) => NewCode();
        App.Host.Remote.Changed += OnRemote;
        Closed += (_, _) => { _expiry.Stop(); App.Host.Remote.Changed -= OnRemote; App.Host.Remote.CancelPairing(); };
    }

    private void NewCode()
    {
        _link = App.Host.Remote.CreatePairingLink();
        var qr = QrCode.EncodeText(_link, QrCode.Ecc.Medium);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            for (var y = 0; y < qr.Size; y++)
                for (var x = 0; x < qr.Size; x++)
                    if (qr.GetModule(x, y))
                    {
                        g.BeginFigure(new Point(x, y), true, true);
                        g.PolyLineTo([new Point(x + 1, y), new Point(x + 1, y + 1), new Point(x, y + 1)], false, false);
                    }
        }
        geometry.Freeze();
        Qr.Data = geometry;
        Status.Text = Tr("Esperando al móvil…");
        _expiry.Stop();
        _expiry.Start();
    }

    private void OnRemote() => Dispatcher.BeginInvoke(() =>
    {
        var devices = App.Host.Settings.Current.RemoteDevices;
        if (devices.Count <= _before) return;
        _expiry.Stop();
        Heading.Text = Tr("Móvil vinculado");
        QrPanel.Visibility = CopyButton.Visibility = Visibility.Collapsed;
        Status.Text = Tf($"{devices[^1].Name} ya puede cambiar tu juego.");
        Status.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "Good");
    });

    private void Copy(object s, RoutedEventArgs e)
    {
        try { Clipboard.SetText(_link); Status.Text = Tr("Enlace copiado. Ábrelo en el móvil antes de 5 minutos."); }
        catch (System.Runtime.InteropServices.COMException) { Status.Text = Tr("Otro programa está usando el portapapeles. Prueba otra vez."); }
    }
}
