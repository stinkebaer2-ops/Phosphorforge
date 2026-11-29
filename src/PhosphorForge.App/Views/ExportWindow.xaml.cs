using System.ComponentModel;
using System.Windows;
using PhosphorForge.App.ViewModels;

namespace PhosphorForge.App.Views;

/// <summary>Export-Dialog (Audio/Video). Die Logik liegt in <see cref="ExportViewModel"/>.</summary>
public partial class ExportWindow : Window
{
    private readonly ExportViewModel _viewModel;

    public ExportWindow(ExportViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.Prepare();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Ein laufender Export wird nur nach Rückfrage abgebrochen.
        if (_viewModel.IsBusy)
        {
            if (MessageBox.Show(this, "Der Export läuft noch. Abbrechen und schließen?", "Exportieren", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _viewModel.CancelRunning();
            }
            else
            {
                e.Cancel = true;
            }
        }

        base.OnClosing(e);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
