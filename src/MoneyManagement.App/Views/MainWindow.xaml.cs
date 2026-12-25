using System.Windows;
using System.Windows.Controls;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.App.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _viewModel;
    private bool _suppressSelectionChange;

    public MainWindow()
    {
        InitializeComponent();
    }

    public void Initialize(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
    }

    private void CategoryComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelectionChange || _viewModel == null)
        {
            return;
        }

        if (sender is not ComboBox combo || combo.DataContext is not CompanyGroup group)
        {
            return;
        }

        if (!combo.IsDropDownOpen && !combo.IsKeyboardFocusWithin)
        {
            // Ignore initial data-binding population events
            return;
        }

        if (combo.SelectedItem is not string chosen ||
            string.Equals(chosen, group.SelectedCategory, StringComparison.Ordinal))
        {
            return;
        }

        _suppressSelectionChange = true;
        try
        {
            // If this row was an uncertain fuzzy match and the user picked a category other than '?'
            // directly, keep it as a manual assignment for this company rather than blindly merging
            // unless they clicked "Confirm alias".
            _viewModel.AssignCategoryToGroup(group, chosen, confirmAliasMerge: false, sourceKind: MatchKind.ManualAssignment);
        }
        finally
        {
            _suppressSelectionChange = false;
        }
    }
}
