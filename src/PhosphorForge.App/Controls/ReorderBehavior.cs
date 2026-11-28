using System.Windows;
using System.Windows.Input;
using PhosphorForge.App.ViewModels;

namespace PhosphorForge.App.Controls;

/// <summary>
/// Drag &amp; Drop zum Umsortieren von Effekten: am Griff (Element mit <see cref="IsHandleProperty"/>)
/// ziehen und auf einem anderen Effekt derselben Kette loslassen.
/// </summary>
public static class ReorderBehavior
{
    public static readonly DependencyProperty IsHandleProperty = DependencyProperty.RegisterAttached(
        "IsHandle", typeof(bool), typeof(ReorderBehavior), new PropertyMetadata(false, OnIsHandleChanged));

    public static readonly DependencyProperty IsDropTargetProperty = DependencyProperty.RegisterAttached(
        "IsDropTarget", typeof(bool), typeof(ReorderBehavior), new PropertyMetadata(false, OnIsDropTargetChanged));

    private const string Format = "PhosphorForge.Effect";
    private static Point _start;

    public static bool GetIsHandle(DependencyObject d) => (bool)d.GetValue(IsHandleProperty);

    public static void SetIsHandle(DependencyObject d, bool value) => d.SetValue(IsHandleProperty, value);

    public static bool GetIsDropTarget(DependencyObject d) => (bool)d.GetValue(IsDropTargetProperty);

    public static void SetIsDropTarget(DependencyObject d, bool value) => d.SetValue(IsDropTargetProperty, value);

    private static void OnIsHandleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is UIElement el && (bool)e.NewValue)
        {
            el.PreviewMouseLeftButtonDown += (_, args) => _start = args.GetPosition(null);
            el.PreviewMouseMove += OnHandleMouseMove;
        }
    }

    private static void OnHandleMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || sender is not FrameworkElement el || el.DataContext is not EffectViewModel vm)
        {
            return;
        }

        var d = e.GetPosition(null) - _start;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        DragDrop.DoDragDrop(el, new DataObject(Format, vm), DragDropEffects.Move);
    }

    private static void OnIsDropTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement el || !(bool)e.NewValue)
        {
            return;
        }

        el.AllowDrop = true;
        el.DragOver += (_, args) =>
        {
            args.Effects = Accepts(el, args) ? DragDropEffects.Move : DragDropEffects.None;
            args.Handled = true;
        };
        el.Drop += (_, args) =>
        {
            if (Accepts(el, args) && args.Data.GetData(Format) is EffectViewModel source && el.DataContext is EffectViewModel target)
            {
                source.Owner.Move(source, target);
            }

            args.Handled = true;
        };
    }

    // Nur innerhalb derselben Kette umsortieren.
    private static bool Accepts(FrameworkElement el, DragEventArgs args) =>
        args.Data.GetDataPresent(Format)
        && args.Data.GetData(Format) is EffectViewModel source
        && el.DataContext is EffectViewModel target
        && ReferenceEquals(source.Owner, target.Owner);
}
