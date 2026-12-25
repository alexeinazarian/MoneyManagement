using System.Windows;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.App.Views;

public partial class CategoryManagerWindow : Window
{
    public CategoryManagerWindow(CategoryManagerViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
