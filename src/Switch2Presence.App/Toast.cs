using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Switch2Presence.App;

/// <summary>Aviso breve en una esquina de la pantalla. No quita el foco: se puede estar jugando.</summary>
public static partial class Toast
{
    [LibraryImport("user32.dll")] private static partial int GetWindowLongW(nint window, int index);
    [LibraryImport("user32.dll")] private static partial int SetWindowLongW(nint window, int index, int value);

    /// <summary>Una pregunta y, encima, una nota: la nota no debe tapar ni quitar la pregunta.</summary>
    private static Window? _question, _note;

    public static void Close() { _question?.Close(); _note?.Close(); }

    /// <param name="action">Botón principal, si lo hay. Con él, el aviso también se puede descartar.</param>
    public static void Show(Window? near, string title, string text, (string Label, Action Run)? action = null, double seconds = 4)
    {
        (action is null ? _note : _question)?.Close();
        TextBlock Line(string value, string style) => new() { Text = value, Style = (Style)Application.Current.FindResource(style), TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
        panel.Children.Add(Line(title, "H2"));
        var note = Line(text, "Note");
        note.Margin = new Thickness(0, 4, 0, 0);
        System.Windows.Automation.AutomationProperties.SetLiveSetting(note, System.Windows.Automation.AutomationLiveSetting.Polite);
        panel.Children.Add(note);
        var border = new Border { Child = panel, BorderThickness = new Thickness(1) };
        border.SetResourceReference(Border.BackgroundProperty, "Raised");
        border.SetResourceReference(Border.BorderBrushProperty, "Accent");
        var window = new Window { Title = "LinkPulse", Content = border, Width = 340, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual };
        window.SetResourceReference(Window.ForegroundProperty, "Text");
        if (action is { } a)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            var yes = new Button { Content = a.Label, Style = (Style)Application.Current.FindResource("BtnPrimary"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
            var no = new Button { Content = Tr("Ahora no"), Style = (Style)Application.Current.FindResource("BtnGhost") };
            yes.Click += (_, _) => { window.Close(); a.Run(); };
            no.Click += (_, _) => window.Close();
            row.Children.Add(yes);
            row.Children.Add(no);
            panel.Children.Add(row);
        }
        // Al pulsarlo tampoco debe quitar el foco (WS_EX_NOACTIVATE), y no aparece al cambiar de ventana (WS_EX_TOOLWINDOW).
        window.SourceInitialized += (_, _) => { var h = new WindowInteropHelper(window).Handle; _ = SetWindowLongW(h, -20, GetWindowLongW(h, -20) | 0x08000000 | 0x80); };
        var area = Area(near);
        window.Left = area.Right - 340 - 16;
        window.Top = area.Bottom - 120;
        window.SizeChanged += (_, _) => window.Top = area.Bottom - window.ActualHeight - 16 - (action is null && _question is { } q ? q.ActualHeight + 8 : 0);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) => { if (!window.IsMouseOver) window.Close(); };
        window.Closed += (_, _) => { timer.Stop(); if (_note == window) _note = null; if (_question == window) _question = null; };
        if (action is null) _note = window; else _question = window;
        window.Show();
        Motion.Enter(panel, 10);
        timer.Start();
    }

    /// <summary>Zona libre del monitor donde está la ventana, en unidades de WPF.</summary>
    private static Rect Area(Window? near)
    {
        if (near is null || PresentationSource.FromVisual(near) is not HwndSource { CompositionTarget: { } target } source) return SystemParameters.WorkArea;
        var w = System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea;
        return new Rect(target.TransformFromDevice.Transform(new Point(w.Left, w.Top)), target.TransformFromDevice.Transform(new Point(w.Right, w.Bottom)));
    }
}
