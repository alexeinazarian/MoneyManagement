using System.Windows;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.App.Views;

public partial class PdfImportPreviewWindow : Window
{
    public PdfImportPreviewViewModel ViewModel { get; }

    public PdfImportPreviewWindow(PdfImportPreviewViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
    }

    private void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
