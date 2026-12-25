using System.Windows;
using MoneyManagement.Core.Models;

namespace MoneyManagement.App.Views;

public partial class TransactionsWindow : Window
{
    private readonly CompanyGroup _group;

    public TransactionsWindow(CompanyGroup group)
    {
        InitializeComponent();
        _group = group;

        HeaderText.Text = group.CanonicalName;
        SubHeaderText.Text = $"Assigned category: {group.SelectedCategory}   |   Original name(s): {group.OriginalNamesDisplay}";
        WarningBanner.Text = group.AmountWarningText;

        RefreshList();
    }

    private void OnlyQuestionMarkCheck_Changed(object sender, RoutedEventArgs e)
    {
        RefreshList();
    }

    private void RefreshList()
    {
        if (OnlyQuestionMarkCheck.IsChecked == true)
        {
            TransactionsGrid.ItemsSource = _group.Transactions
                .Where(t => string.Equals(t.ResolvedCategory, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal))
                .ToList();
        }
        else
        {
            TransactionsGrid.ItemsSource = _group.Transactions.ToList();
        }
    }
}
