using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.App.Views;

public partial class OnlineLookupWindow : Window
{
    public OnlineLookupWindow(OnlineLookupViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void ConfirmButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        try
        {
            if (e.Uri.Scheme is "http" or "https")
            {
                Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            }
        }
        catch
        {
            // Ignore browser launch failures on restricted environments
        }

        e.Handled = true;
    }
}
