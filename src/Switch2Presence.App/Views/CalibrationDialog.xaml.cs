using System.Windows;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.App.Views;

/// <summary>Mide la capturadora con y sin señal para averiguar qué cambia en ese modelo concreto.</summary>
public partial class CalibrationDialog : Window
{
    private readonly CancellationTokenSource _closed = new();
    private ProbeResult? _on;
    private bool _done;

    public CalibrationDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => Motion.Enter((FrameworkElement)Content, 8);
        Localize.Apply(this);
        this.FitToScreen();
        Closed += (_, _) => _closed.Cancel();
        ShowStep();
    }

    private void ShowStep()
    {
        StepTitle.Text = _on is null ? Tr("Paso 1 de 2: con la consola encendida") : Tr("Paso 2 de 2: sin señal");
        StepText.Text = _on is null
            ? Tr("Enciende la Switch 2 en su base y comprueba que se ve un juego en movimiento. Cierra OBS y cualquier programa que use la capturadora.")
            : Tr("Apaga la consola por completo o quita el cable HDMI. Deja la capturadora conectada por USB y espera unos segundos.");
        NextButton.Content = Tr("Medir");
    }

    private async void Next(object s, RoutedEventArgs e)
    {
        if (_done) { Close(); return; }
        NextButton.IsEnabled = false;
        Result.Text = Tr("Midiendo durante unos segundos…");
        try
        {
            var r = await App.Host.Capture.MeasureAsync(_closed.Token);
            if (r.Outcome == ProbeOutcome.InUse) throw new InvalidOperationException(Tr("Otro programa está usando la capturadora. Ciérralo y repite."));
            if (r.Outcome is ProbeOutcome.Error or ProbeOutcome.Missing) throw new InvalidOperationException(SignalProbe.Explain(r.HResult));
            Log.Info($"Medida de calibración: {r}");
            if (_on is null)
            {
                if (r.Outcome != ProbeOutcome.Frames) throw new InvalidOperationException(Tr("No llega vídeo. Revisa el cable HDMI y que la consola esté encendida en la base."));
                _on = r;
                Result.Text = Tr("Primera medida guardada.");
                ShowStep();
                return;
            }
            var profile = App.Host.Capture.Calibrate(_on, r);
            _done = true;
            var usable = profile.Criterion != SignalCriterion.NotDetectable;
            StepTitle.Text = usable ? Tr("Calibración terminada") : Tr("No se puede distinguir la señal");
            StepText.Text = Tr("Esta capturadora ") + SettingsPage.Describe(profile.Criterion) + (usable ? Tr(" Ya puedes volver a conectar la consola.") : Tr(" Podrás seguir publicando juegos y detener la actividad a mano."));
            Result.Text = "";
            NextButton.Content = Tr("Listo");
            CancelButton.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Result.Text = ex.Message; }
        finally { NextButton.IsEnabled = true; }
    }
}
