using System.Collections.ObjectModel;
using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.ViewModels;

public sealed class OnlineLookupViewModel : ObservableObject
{
    private string _selectedCategory;

    public CompanyGroup CompanyGroup { get; }
    public OnlineLookupResult Result { get; }
    public ObservableCollection<string> AvailableCategories { get; } = [];

    public string SelectedCategory
    {
        get => _selectedCategory;
        set => SetProperty(ref _selectedCategory, value);
    }

    public OnlineLookupViewModel(
        CompanyGroup companyGroup,
        OnlineLookupResult result,
        IEnumerable<string> availableCategories)
    {
        CompanyGroup = companyGroup;
        Result = result;

        foreach (var cat in availableCategories)
        {
            AvailableCategories.Add(cat);
        }

        if (!AvailableCategories.Contains(CategoryDefinition.UnknownCategoryName))
        {
            AvailableCategories.Insert(0, CategoryDefinition.UnknownCategoryName);
        }

        _selectedCategory = AvailableCategories.Contains(result.ProposedCategory)
            ? result.ProposedCategory
            : CategoryDefinition.UnknownCategoryName;
    }
}
