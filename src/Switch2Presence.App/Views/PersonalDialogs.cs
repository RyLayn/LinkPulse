using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App.Views;

/// <summary>Crear y cambiar listas, filtros, perfiles y los bloques de Inicio.</summary>
internal static class PersonalDialogs
{
    private static PersonalStore Store => App.Host.Personal;

    /// <summary>Pide un nombre. Null si se cancela.</summary>
    public static string? AskName(DependencyObject from, string title, string initial = "")
    {
        var panel = new StackPanel();
        var window = Form.Window(from, title, panel, 420);
        var box = Form.Box(panel, Tr("Nombre"), initial, PersonalStore.MaxName);
        var (row, save) = Form.Actions(window, Tr("Guardar"));
        panel.Children.Add(row);
        void Check() => save.IsEnabled = PersonalStore.Name(box.Text).Length > 0;
        box.TextChanged += (_, _) => Check();
        Check();
        window.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return window.ShowDialog() == true ? PersonalStore.Name(box.Text) : null;
    }

    /// <summary>Crea una lista o cambia la que se le da. Devuelve la guardada, o null si se canceló o se eliminó.</summary>
    public static GameList? List(DependencyObject from, GameList? list = null)
    {
        var now = list ?? new GameList(PersonalStore.NewId(), "", "corazon", App.Host.Settings.Current.ThemeColor is var c && Swatch.All.Any(w => w.Id == c) ? c : Swatch.All[0].Id, PersonalStore.Now);
        var panel = new StackPanel();
        var window = Form.Window(from, list is null ? Tr("Nueva lista") : Tr("Cambiar lista"), panel, 520);
        var box = Form.Box(panel, Tr("Nombre"), now.Name, PersonalStore.MaxName);
        panel.Children.Add(Form.Text(Tr("Por ejemplo: Con mi hermano, o Para el viaje."), margin: new Thickness(0, 6, 0, 0)));
        panel.Children.Add(Form.Text(Tr("Icono"), "Body", new Thickness(0, 14, 0, 8)));
        panel.Children.Add(Form.Icons(now.Icon, i => now = now with { Icon = i }));
        panel.Children.Add(Form.Text(Tr("Color"), "Body", new Thickness(0, 6, 0, 8)));
        var colors = new WrapPanel();
        foreach (var w in Swatch.All)
        {
            var dot = new RadioButton { Style = Form.Look("Dot"), Width = 38, Height = 38, GroupName = "color de lista", ToolTip = Tr(w.Name), IsChecked = w.Id == now.Color, Background = Controls.Icon.Tint(w.Id) };
            AutomationProperties.SetName(dot, Tr(w.Name));
            dot.Checked += (_, _) => now = now with { Color = w.Id };
            colors.Children.Add(dot);
        }
        panel.Children.Add(colors);
        var gone = false;
        var remove = list is null ? null : Form.Button(Tr("Eliminar lista"), "BtnGhost", () =>
        {
            if (!Ask.Confirm(window, Tf($"¿Eliminar la lista «{list.Name}»?"), Tr("Los juegos siguen en la biblioteca, con su historial y su ficha."), Tr("Eliminar"))) return;
            Store.Remove(list);
            gone = true;
            window.DialogResult = false;
        });
        var (row, save) = Form.Actions(window, Tr("Guardar"), remove);
        panel.Children.Add(row);
        void Check() => save.IsEnabled = PersonalStore.Name(box.Text).Length > 0;
        box.TextChanged += (_, _) => Check();
        Check();
        window.Loaded += (_, _) => { box.Focus(); box.CaretIndex = box.Text.Length; };
        if (window.ShowDialog() != true || gone) return null;
        now = now with { Name = PersonalStore.Name(box.Text) };
        Store.Save(now);
        return now;
    }

    private static readonly (string Piece, string Name)[] PieceNames =
        [("juego", "Juego"), ("consola", "Consola"), ("modo", "Modo"), ("jugadores", "Jugadores"), ("mensaje", "Mensaje"), ("horas", "Horas jugadas"), ("codigo", "Código de amigo")];

    /// <summary>Crea un perfil de presencia o cambia el que se le da, con la tarjeta de Discord a la vista.</summary>
    public static PresenceProfile? Profile(DependencyObject from, PresenceProfile? profile = null)
    {
        var start = profile ?? new PresenceProfile(PersonalStore.NewId(), "", "estrella", "{consola}, {modo}", "{jugadores}, {mensaje}");
        var now = start;
        var panel = new StackPanel();
        var window = Form.Window(from, profile is null ? Tr("Nuevo perfil") : Tf($"Perfil «{start.Shown}»"), panel, 600);
        TextBox? name = start.IsBuiltIn ? null : Form.Box(panel, Tr("Nombre"), start.Name, PersonalStore.MaxName);
        if (name is not null)
        {
            panel.Children.Add(Form.Text(Tr("Icono"), "Body", new Thickness(0, 14, 0, 8)));
            panel.Children.Add(Form.Icons(now.Icon, i => now = now with { Icon = i }));
        }
        // Se escribe en el idioma de la aplicación y se guarda siempre igual.
        string Shown(string line) => PresenceLines.Named(Tr(line), Lang.English);
        var first = Form.Box(panel, Tr("Primera línea"), Shown(start.First), PresenceLines.MaxTemplate);
        var second = Form.Box(panel, Tr("Segunda línea"), Shown(start.Second), PresenceLines.MaxTemplate);
        var last = second;
        first.GotKeyboardFocus += (_, _) => last = first;
        second.GotKeyboardFocus += (_, _) => last = second;
        panel.Children.Add(Form.Text(Tr("Añade piezas: LinkPulse las cambia por el dato de cada partida. Las que no tengan nada que decir no se ven."), margin: new Thickness(0, 10, 0, 8)));
        var pieces = new WrapPanel();
        foreach (var (piece, label) in PieceNames)
        {
            var b = Form.Button("+ " + Tr(label), "Btn", () =>
            {
                var text = PresenceLines.Named("{" + piece + "}", Lang.English);
                var at = last.SelectionStart;
                if (last.Text.Length - last.SelectionLength + text.Length > last.MaxLength) return;
                last.SelectedText = text;
                last.CaretIndex = at + text.Length;
                last.Focus();
            });
            (b.FontSize, b.Padding, b.Margin) = (13, new Thickness(11, 6, 11, 6), new Thickness(0, 0, 8, 8));
            pieces.Children.Add(b);
        }
        panel.Children.Add(pieces);

        var a = App.Host.Activity;
        var (title, line1, line2, time) = (Form.Text(a.Game?.Title ?? Tr("Nombre del juego"), "Body"), Form.Text(""), Form.Text(""), Form.Text(PlayClock.Format(TimeSpan.FromMinutes(42))));
        title.FontWeight = FontWeights.SemiBold;
        time.SetResourceReference(TextBlock.ForegroundProperty, "Good");
        foreach (var t in new[] { title, line1, line2 }) (t.TextWrapping, t.TextTrimming) = (TextWrapping.NoWrap, TextTrimming.CharacterEllipsis);
        var cover = new Controls.CoverImage { Width = 84, Height = 84, DecodeWidth = 160, Url = a.PublishedCover ?? a.Game?.CoverUrl, AltUrl = a.Game?.AltCoverUrl, Margin = new Thickness(0, 0, 14, 0) };
        DockPanel.SetDock(cover, Dock.Left);
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var t in new[] { title, line1, line2, time }) lines.Children.Add(t);
        var link = Form.Text(Presence.ButtonLabel, "Body", new Thickness(0, 12, 0, 0));
        link.TextAlignment = TextAlignment.Center;
        var linkBox = new Border { Child = link, Style = Form.Look("Panel"), Padding = new Thickness(0, 0, 0, 10), Margin = new Thickness(0, 12, 0, 0) };
        linkBox.SetResourceReference(Border.BackgroundProperty, "Raised");
        var card = new StackPanel();
        card.Children.Add(new DockPanel { Children = { cover, lines } });
        card.Children.Add(linkBox);
        panel.Children.Add(Form.Text(Tr("Así se verá"), "Body", new Thickness(0, 10, 0, 8)));
        panel.Children.Add(new Border { Style = Form.Look("Panel"), Padding = new Thickness(14), Child = card });

        var showTime = Form.Check(Tr("Mostrar el tiempo que llevas jugando"), start.ShowTime);
        var button = Form.Check(Tr("Añadir un botón para que tus amigos descarguen LinkPulse"), start.LinkButton);
        showTime.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(showTime);
        panel.Children.Add(button);

        string Line(TextBox box, string before) => box.Text.Trim() == Shown(before).Trim() ? before : PersonalStore.Line(PresenceLines.Named(box.Text, false));
        PresenceProfile Read() => now with { Name = name is null ? start.Name : PersonalStore.Name(name.Text), First = Line(first, start.First), Second = Line(second, start.Second), ShowTime = showTime.IsChecked == true, LinkButton = button.IsChecked == true };
        var original = PresenceProfile.BuiltIn.FirstOrDefault(p => p.Id == start.Id);
        var left = profile is null ? null : original is not null
            ? original == start ? null : Form.Button(Tr("Volver al original"), "BtnGhost", () => { Store.Remove(start); window.DialogResult = false; })
            : Form.Button(Tr("Eliminar perfil"), "BtnGhost", () =>
            {
                if (!Ask.Confirm(window, Tf($"¿Eliminar el perfil «{start.Name}»?"), Tr("Lo que lo usaba volverá al perfil «Completo»."), Tr("Eliminar"))) return;
                Store.Remove(start);
                window.DialogResult = false;
            });
        var (row, save) = Form.Actions(window, Tr("Guardar"), left);
        panel.Children.Add(row);
        void Show()
        {
            var p = Read();
            (line1.Text, line2.Text) = a.LinesOf(p);
            line1.Visibility = line1.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            line2.Visibility = line2.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            time.Visibility = p.ShowTime ? Visibility.Visible : Visibility.Collapsed;
            linkBox.Visibility = p.LinkButton ? Visibility.Visible : Visibility.Collapsed;
            save.IsEnabled = p.Name.Length > 0;
        }
        foreach (var box in new[] { name, first, second }) if (box is not null) box.TextChanged += (_, _) => Show();
        foreach (var check in new[] { showTime, button }) { check.Checked += (_, _) => Show(); check.Unchecked += (_, _) => Show(); }
        Show();
        window.Loaded += (_, _) => { var box = name ?? first; box.Focus(); box.CaretIndex = box.Text.Length; };
        if (window.ShowDialog() != true) return null;
        now = Read();
        Store.Save(now);
        return now;
    }

    private static string BlockName(string id) => id switch
    {
        HomeLayout.Week => Tr("Tu semana"), HomeLayout.Status => Tr("Estado de Discord y la consola"), HomeLayout.Preview => Tr("Así se envía a Discord"), HomeLayout.Recent => Tr("Jugados hace poco y favoritos"), HomeLayout.Code => Tr("Tu código de amigo"),
        HomeLayout.Pending => Tr("Pendientes de jugar"), HomeLayout.New => Tr("Recién salidos en Switch 2"), HomeLayout.Soon => Tr("Próximamente en Switch 2"),
        _ => Tr("Lista: ") + Store.Data.Lists.FirstOrDefault(l => HomeLayout.ListPrefix + l.Id == id)?.Name
    };

    /// <summary>Qué bloques se ven en Inicio y en qué orden. Cada cambio se ve al momento detrás del diálogo.</summary>
    public static void Home(DependencyObject from)
    {
        var panel = new StackPanel();
        var window = Form.Window(from, Tr("Personalizar Inicio"), panel, 500);
        panel.Children.Add(Form.Text(Tr("Elige qué se ve debajo de tu partida y en qué orden. También puedes poner tus listas."), margin: new Thickness(0, 6, 0, 12)));
        var rows = new StackPanel();
        panel.Children.Add(rows);
        List<(string Id, bool Visible)> Blocks() => [.. HomeLayout.Of(App.Host.Settings.Current.HomeBlocks, Store.Data.Lists.Select(l => l.Id))];
        void Save(List<(string, bool)> b) => App.Host.Settings.Update(s => s.HomeBlocks = HomeLayout.Save(b));
        void Fill(string? focus = null, int button = 0)
        {
            rows.Children.Clear();
            var blocks = Blocks();
            for (var i = 0; i < blocks.Count; i++)
            {
                var (n, (id, visible)) = (i, blocks[i]);
                void Move(int to) { var b = Blocks(); var x = b[n]; b.RemoveAt(n); b.Insert(to, x); Save(b); Fill(id, to < n ? 0 : 1); }
                var check = Form.Check(BlockName(id), visible);
                AutomationProperties.SetName(check, BlockName(id));
                check.Margin = new Thickness(0);
                check.VerticalAlignment = VerticalAlignment.Center;
                check.Click += (_, _) => { var b = Blocks(); b[n] = (id, check.IsChecked == true); Save(b); };
                var (up, down) = (Form.Mini("\uE70E", Tr("Subir"), () => Move(n - 1)), Form.Mini("\uE70D", Tr("Bajar"), () => Move(n + 1)));
                (up.IsEnabled, down.IsEnabled) = (n > 0, n < blocks.Count - 1);
                var arrows = new StackPanel { Orientation = Orientation.Horizontal, Children = { up, down } };
                DockPanel.SetDock(arrows, Dock.Right);
                var row = new Border { Style = Form.Look("Panel"), Padding = new Thickness(14, 4, 6, 4), Margin = new Thickness(0, 0, 0, 6), Child = new DockPanel { Children = { arrows, check } } };
                rows.Children.Add(row);
                if (id != focus) continue;
                Motion.Settle(row);
                var arrow = button == 0 ? up : down;
                Dispatch(() => (arrow.IsEnabled ? arrow : button == 0 ? down : up).Focus());
            }
        }
        void Dispatch(Action run) => window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, run);
        Fill();
        var bottom = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false };
        var reset = Form.Button(Tr("Como venía"), "BtnGhost", () => { App.Host.Settings.Update(s => s.HomeBlocks = []); Fill(); });
        var done = Form.Button(Tr("Listo"), "BtnPrimary", window.Close);
        (done.IsDefault, done.IsCancel) = (true, true);
        DockPanel.SetDock(done, Dock.Right);
        bottom.Children.Add(reset);
        bottom.Children.Add(done);
        panel.Children.Add(bottom);
        window.ShowDialog();
    }

    /// <summary>Copia el código del tema o lo guarda en un archivo.</summary>
    public static void Share(DependencyObject from, SavedLook look)
    {
        var code = look.Look.Share(look.Name);
        switch (Ask.Choose(from, Tf($"Compartir «{look.Name}»"), (Tr("Copiar el código"), Tr("Una palabra que puedes pegar en cualquier chat. Quien la reciba la importa en Apariencia.")), (Tr("Guardar en un archivo"), Tr("Para enviarlo o tenerlo guardado."))))
        {
            case 0: if (Copy(code)) Toast.Show(Window.GetWindow(from), Tr("Código copiado"), Tr("Ya puedes pegarlo donde quieras.")); break;
            case 1:
                var ask = new Microsoft.Win32.SaveFileDialog { FileName = Core.Viewer.CapturePath.Folder(look.Name) + ThemeExtension, DefaultExt = ThemeExtension, Filter = Tr("Tema de LinkPulse") + "|*" + ThemeExtension };
                if (ask.ShowDialog(Window.GetWindow(from)) != true) return;
                try { System.IO.File.WriteAllText(ask.FileName, code); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Ask.Tell(from, Tr("No se pudo guardar el tema"), ex.Message); }
                break;
        }
    }

    private const string ThemeExtension = ".lptema";

    /// <summary>Trae un tema de un código o de un archivo. Null si no se eligió ninguno.</summary>
    public static SavedLook? Import(DependencyObject from)
    {
        string? text = null;
        var pasted = "";
        try { if (Look.FromShared(Clipboard.GetText()) is not null) pasted = Clipboard.GetText(); } catch (System.Runtime.InteropServices.COMException) { } // Otro programa lo está usando.
        var panel = new StackPanel();
        var window = Form.Window(from, Tr("Importar un tema"), panel, 460);
        var box = Form.Box(panel, Tr("Pega aquí el código"), pasted.Trim(), 100_000);
        var note = Form.Text("", margin: new Thickness(0, 8, 0, 0));
        panel.Children.Add(note);
        var open = Form.Button(Tr("Abrir un archivo…"), "Btn", () =>
        {
            var ask = new Microsoft.Win32.OpenFileDialog { Filter = Tr("Tema de LinkPulse") + "|*" + ThemeExtension + ";*.txt" };
            if (ask.ShowDialog(window) != true) return;
            try { box.Text = new System.IO.FileInfo(ask.FileName).Length > 100_000 ? "?" : System.IO.File.ReadAllText(ask.FileName).Trim(); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Ask.Tell(window, Tr("No se pudo abrir el archivo"), ex.Message); }
        });
        var (row, save) = Form.Actions(window, Tr("Importar"), open);
        panel.Children.Add(row);
        void Check()
        {
            var found = Look.FromShared(box.Text);
            save.IsEnabled = found is not null;
            note.Text = found is { } f ? Tf($"Tema «{f.Name}». Se guardará con los tuyos y se aplicará.") : box.Text.Trim().Length == 0 ? Tr("Empieza por «LP1.».") : Tr("Aquí no hay ningún tema de LinkPulse.");
            note.SetResourceReference(TextBlock.ForegroundProperty, found is null && box.Text.Trim().Length > 0 ? "Bad" : "Muted");
        }
        box.TextChanged += (_, _) => Check();
        Check();
        window.Loaded += (_, _) => box.Focus();
        if (window.ShowDialog() == true) text = box.Text;
        return Look.FromShared(text) is { } t ? new SavedLook(PersonalStore.NewId(), t.Name, t.Look, PersonalStore.Now) : null;
    }

    /// <summary>El portapapeles puede estar ocupado un instante por otro programa.</summary>
    public static bool Copy(string text)
    {
        try { Clipboard.SetDataObject(text, true); return true; }
        catch (System.Runtime.InteropServices.COMException ex) { Log.Warn("Portapapeles ocupado: " + ex.Message); return false; }
    }
}
