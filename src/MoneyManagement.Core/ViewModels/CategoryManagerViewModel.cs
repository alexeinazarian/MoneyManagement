using System.Collections.ObjectModel;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;

namespace MoneyManagement.Core.ViewModels;

public sealed class CategoryManagerViewModel : ObservableObject
{
    private readonly ConversionService _conversionService;
    private readonly IEnumerable<CompanyGroup> _activeGroups;
    private readonly Func<string, string, bool>? _confirmDelete;

    private CategoryDefinition? _selectedCategory;
    private string _newCategoryName = string.Empty;
    private string _newSubcategoryParent = string.Empty;
    private string _renameCategoryName = string.Empty;
    private string _renameCategoryParent = string.Empty;
    private string _amountValuesText = string.Empty;
    private string _feedbackMessage = string.Empty;
    private bool _hasError;

    public ObservableCollection<CategoryDefinition> Categories { get; } = [];
    public ObservableCollection<string> ParentCategoryNames { get; } = [];

    public CategoryDefinition? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                AmountValuesText = value == null ? string.Empty : string.Join(", ", value.AmountValues.OrderBy(v => v));
                RenameCategoryName = value == null || value.IsSystem ? string.Empty : value.Name;
                RenameCategoryParent = value == null || value.IsSystem ? string.Empty : value.Parent ?? string.Empty;
                OnPropertyChanged(nameof(CanEditSelectedAmountList));
                OnPropertyChanged(nameof(CanModifySelectedCategory));
                OnPropertyChanged(nameof(SharedCompaniesWarning));
                OnPropertyChanged(nameof(SelectedCategoryLabel));
                SaveAmountListCommand.RaiseCanExecuteChanged();
                RenameCategoryCommand.RaiseCanExecuteChanged();
                DeleteCategoryCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string SelectedCategoryLabel => SelectedCategory == null
        ? "No category selected."
        : SelectedCategory.IsSystem
            ? "The special '?' category cannot be renamed or deleted."
            : $"Selected: {SelectedCategory.FullName}";

    public string NewCategoryName
    {
        get => _newCategoryName;
        set => SetProperty(ref _newCategoryName, value);
    }

    public string NewSubcategoryParent
    {
        get => _newSubcategoryParent;
        set => SetProperty(ref _newSubcategoryParent, value);
    }

    public string RenameCategoryName
    {
        get => _renameCategoryName;
        set => SetProperty(ref _renameCategoryName, value);
    }

    public string RenameCategoryParent
    {
        get => _renameCategoryParent;
        set => SetProperty(ref _renameCategoryParent, value);
    }

    public string AmountValuesText
    {
        get => _amountValuesText;
        set => SetProperty(ref _amountValuesText, value);
    }

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        set => SetProperty(ref _feedbackMessage, value);
    }

    public bool HasError
    {
        get => _hasError;
        set => SetProperty(ref _hasError, value);
    }

    public bool CanEditSelectedAmountList => SelectedCategory != null && !SelectedCategory.IsSystem;

    public bool CanModifySelectedCategory => SelectedCategory != null && !SelectedCategory.IsSystem;

    public string SharedCompaniesWarning
    {
        get
        {
            if (SelectedCategory == null)
            {
                return "Select a category to view or edit its integer amount list.";
            }

            if (SelectedCategory.IsSystem)
            {
                return "The special '?' category always accepts all amounts and cannot be restricted.";
            }

            var companies = _conversionService.GetCompaniesUsingCategory(SelectedCategory.FullName);
            if (companies.Count == 0)
            {
                return $"This amount list belongs to '{SelectedCategory.FullName}'. Any company assigned to this category will share this list.";
            }

            var preview = companies.Count <= 6
                ? string.Join(", ", companies)
                : $"{string.Join(", ", companies.Take(6))} (+{companies.Count - 6} more)";

            return $"This amount list belongs to '{SelectedCategory.FullName}' and applies to ALL {companies.Count} assigned company/companies: {preview}";
        }
    }

    public RelayCommand AddCategoryCommand { get; }
    public RelayCommand RenameCategoryCommand { get; }
    public RelayCommand DeleteCategoryCommand { get; }
    public RelayCommand SaveAmountListCommand { get; }

    public CategoryManagerViewModel(
        ConversionService conversionService,
        IEnumerable<CompanyGroup>? activeGroups = null,
        Func<string, string, bool>? confirmDelete = null)
    {
        _conversionService = conversionService ?? throw new ArgumentNullException(nameof(conversionService));
        _activeGroups = activeGroups ?? [];
        _confirmDelete = confirmDelete;

        AddCategoryCommand = new RelayCommand(AddCategory);
        RenameCategoryCommand = new RelayCommand(RenameCategory, () => CanModifySelectedCategory);
        DeleteCategoryCommand = new RelayCommand(DeleteCategory, () => CanModifySelectedCategory);
        SaveAmountListCommand = new RelayCommand(SaveAmountList, () => CanEditSelectedAmountList);

        ReloadCategories();
    }

    public void ReloadCategories(string? selectFullName = null)
    {
        Categories.Clear();
        ParentCategoryNames.Clear();

        var ordered = _conversionService.Store.Categories
            .OrderBy(c => c.IsSystem ? 0 : 1)
            .ThenBy(c => c.FullName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in ordered)
        {
            Categories.Add(category);
            if (!category.IsSystem)
            {
                parents.Add(string.IsNullOrWhiteSpace(category.Parent) ? category.Name : category.Parent);
            }
        }

        ParentCategoryNames.Add(string.Empty);
        foreach (var p in parents.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            ParentCategoryNames.Add(p);
        }

        SelectedCategory = !string.IsNullOrWhiteSpace(selectFullName)
            ? Categories.FirstOrDefault(c => string.Equals(c.FullName, selectFullName, StringComparison.OrdinalIgnoreCase))
            : Categories.FirstOrDefault(c => !c.IsSystem) ?? Categories.FirstOrDefault();
    }

    public void AddCategory()
    {
        try
        {
            var created = _conversionService.CreateCategory(NewCategoryName, NewSubcategoryParent);
            NewCategoryName = string.Empty;
            ReloadCategories(created.FullName);
            HasError = false;
            FeedbackMessage = $"Created category '{created.FullName}'.";
        }
        catch (Exception ex)
        {
            HasError = true;
            FeedbackMessage = ex.Message;
        }
    }

    public void RenameCategory()
    {
        if (SelectedCategory == null)
        {
            return;
        }

        try
        {
            var result = _conversionService.RenameCategory(
                SelectedCategory.FullName,
                RenameCategoryName,
                RenameCategoryParent,
                _activeGroups);

            var targetFullName = result.NewFullName ?? result.OldFullName;
            ReloadCategories(targetFullName);
            HasError = false;

            if (string.Equals(result.OldFullName, targetFullName, StringComparison.Ordinal))
            {
                FeedbackMessage = $"Category name '{targetFullName}' is unchanged.";
            }
            else
            {
                FeedbackMessage = $"Renamed '{result.OldFullName}' to '{targetFullName}' " +
                                  $"({FormatAffectedSummary(result.UpdatedProfiles, result.UpdatedConflictProfiles, result.UpdatedActiveGroups, "updated")}).";
            }
        }
        catch (Exception ex)
        {
            HasError = true;
            FeedbackMessage = ex.Message;
        }
    }

    public void DeleteCategory()
    {
        if (SelectedCategory == null)
        {
            return;
        }

        var fullName = SelectedCategory.FullName;
        if (SelectedCategory.IsSystem)
        {
            HasError = true;
            FeedbackMessage = "The special '?' category cannot be deleted.";
            return;
        }

        var savedCompanies = _conversionService.GetCompaniesUsingCategory(fullName);
        var conflictCompanies = _conversionService.GetConflictCompaniesUsingCategory(fullName);
        var activeRows = _activeGroups.Count(g =>
            string.Equals(g.SelectedCategory, fullName, StringComparison.OrdinalIgnoreCase));

        if (_confirmDelete != null)
        {
            var details = new List<string>
            {
                $"Delete category '{fullName}'?"
            };

            if (savedCompanies.Count > 0 || activeRows > 0)
            {
                details.Add($"Affected assignments will be reassigned to '?': " +
                            $"{savedCompanies.Count} saved company/companies, {activeRows} active CSV row(s).");
            }
            else
            {
                details.Add("No companies are currently assigned to this category.");
            }

            if (conflictCompanies.Count > 0)
            {
                details.Add($"It will also be removed from {conflictCompanies.Count} conflict candidate list(s).");
            }

            if (!_confirmDelete("Confirm Delete Category", string.Join("\n\n", details)))
            {
                HasError = false;
                FeedbackMessage = $"Cancelled deleting '{fullName}'.";
                return;
            }
        }

        try
        {
            var result = _conversionService.DeleteCategory(fullName, _activeGroups);
            ReloadCategories();
            HasError = false;
            FeedbackMessage = $"Deleted '{result.OldFullName}' " +
                              $"({FormatAffectedSummary(result.UpdatedProfiles, result.UpdatedConflictProfiles, result.UpdatedActiveGroups, "reassigned to '?'")}).";
        }
        catch (Exception ex)
        {
            HasError = true;
            FeedbackMessage = ex.Message;
        }
    }

    public void SaveAmountList()
    {
        if (SelectedCategory == null)
        {
            return;
        }

        if (!AmountRuleService.TryParseAmountList(AmountValuesText, out var values, out var error))
        {
            HasError = true;
            FeedbackMessage = error ?? "Invalid amount list.";
            return;
        }

        try
        {
            var fullName = SelectedCategory.FullName;
            _conversionService.UpdateCategoryAmountValues(fullName, values, _activeGroups);
            ReloadCategories(fullName);
            HasError = false;
            FeedbackMessage = values.Count == 0
                ? $"Cleared amount list for '{fullName}' (applies to all amounts)."
                : $"Saved amount list [{string.Join(", ", values.OrderBy(v => v))}] for '{fullName}'.";
        }
        catch (Exception ex)
        {
            HasError = true;
            FeedbackMessage = ex.Message;
        }
    }

    private static string FormatAffectedSummary(int profiles, int conflictProfiles, int activeGroups, string verb)
    {
        var parts = new List<string>
        {
            $"{profiles} saved company/companies {verb}",
            $"{activeGroups} active row(s)"
        };

        if (conflictProfiles > 0)
        {
            parts.Add($"{conflictProfiles} conflict list(s)");
        }

        return string.Join(", ", parts);
    }
}
