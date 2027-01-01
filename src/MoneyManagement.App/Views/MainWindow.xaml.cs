using System.Windows;
using MoneyManagement.App.Controls;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.App.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _viewModel;

    public MainWindow()
    {
        InitializeComponent();
    }

    public void Initialize(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void CategoryComboBox_CategorySelected(object sender, CategorySelectedEventArgs e)
    {
        if (_viewModel == null || sender is not FrameworkElement element || element.DataContext is not CompanyGroup group)
        {
            return;
        }

        if (string.Equals(e.Category, group.SelectedCategory, StringComparison.Ordinal))
        {
            return;
        }

        // If this row was an uncertain fuzzy match and the user picked a category other than '?'
        // directly, keep it as a manual assignment for this company rather than blindly merging
        // unless they clicked "Confirm alias".
        _viewModel.AssignCategoryToGroup(group, e.Category, confirmAliasMerge: false, sourceKind: MatchKind.ManualAssignment);
    }
}
