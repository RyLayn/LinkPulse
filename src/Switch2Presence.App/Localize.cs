using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.App;

/// <summary>Las pantallas están escritas en español; en inglés se cambian sus textos fijos al crearlas.</summary>
public static class Localize
{
    public static void Apply(DependencyObject root) { if (Lang.English) Walk(root); }

    private static void Walk(DependencyObject o)
    {
        Swap(o, AutomationProperties.NameProperty);
        Swap(o, FrameworkElement.ToolTipProperty);
        if (o is Window) Swap(o, Window.TitleProperty);
        if (o is ContentControl) Swap(o, ContentControl.ContentProperty);
        if (o is HeaderedContentControl) Swap(o, HeaderedContentControl.HeaderProperty);
        if (o is Run run && !BindingOperations.IsDataBound(run, Run.TextProperty) && run.Text.Trim() is var core && Tr(core) is var other && other != core) run.Text = run.Text.Replace(core, other);
        // Un texto suelto es un único Run; si hay varios, cada uno va por su cuenta.
        if (o is TextBlock { Inlines.Count: <= 1 }) Swap(o, TextBlock.TextProperty);
        if (o is ItemsControl list) for (var i = 0; list.ItemsSource is null && i < list.Items.Count; i++) if (list.Items[i] is string s && Tr(s) is var t && t != s) list.Items[i] = t;
        foreach (var child in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().ToList()) Walk(child);
    }

    private static void Swap(DependencyObject o, DependencyProperty p)
    {
        if (o.ReadLocalValue(p) is not string text || BindingOperations.IsDataBound(o, p)) return;
        // Un Run conserva los espacios que lo separan de sus vecinos.
        var core = text.Trim();
        if (Tr(core) is var t && t != core) o.SetValue(p, text.Replace(core, t));
    }
}

/// <summary>Para los textos que están dentro de una plantilla: {local:Tr 'Eliminar'}.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider services) => Tr(text);
}
