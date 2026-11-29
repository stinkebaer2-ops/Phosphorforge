using System.Windows;

namespace PhosphorForge.App.Views;

/// <summary>Übersicht aller Tastenkürzel (F1).</summary>
public partial class ShortcutsWindow : Window
{
    public ShortcutsWindow() => InitializeComponent();

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
