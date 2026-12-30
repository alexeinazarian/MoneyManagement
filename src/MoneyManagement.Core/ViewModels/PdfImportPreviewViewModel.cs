using System.Collections.ObjectModel;
using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.ViewModels;

public sealed class PdfImportPreviewItem : ObservableObject
{
    private bool _isSelected;
    private readonly Action<PdfImportPreviewItem, bool>? _onSelectionChanged;

    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public string? ParentPath { get; init; }
    public int Level { get; init; }
    public string Type { get; init; } = string.Empty;
    public int PageNumber { get; init; }

    public bool AlreadyExists { get; init; }
    public bool HasExcludedParent { get; init; }
    public string? ExcludedParentPath { get; init; }

    public bool IsNew => !AlreadyExists && !HasExcludedParent;
    public bool CanSelect => IsNew;

    public string StatusText => HasExcludedParent
        ? $"Skipped (parent '{ExcludedParentPath}' excluded)"
        : AlreadyExists
            ? "Already exists"
            : "New";

    /// <summary>
    /// Visual indentation matching hierarchy depth in the preview list while preserving the full path.
    /// </summary>
    public string IndentedFullPath => $"{new string(' ', Level * 4)}{FullPath}";

    /// <summary>
    /// Indentation margin for XAML layout.
    /// </summary>
    public double IndentPixels => Level * 18.0;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!CanSelect && value)
            {
                return;
            }

            if (SetProperty(ref _isSelected, value))
            {
                _onSelectionChanged?.Invoke(this, value);
            }
        }
    }

    internal void SetSelectedSilently(bool value)
    {
        if (!CanSelect && value)
        {
            return;
        }

        SetProperty(ref _isSelected, value, nameof(IsSelected));
    }

    public PdfImportPreviewItem(Action<PdfImportPreviewItem, bool>? onSelectionChanged = null)
    {
        _onSelectionChanged = onSelectionChanged;
    }
}

public sealed class PdfImportPreviewViewModel : ObservableObject
{
    private bool _suppressCascade;

    public ParsedPdfCategoryReport Report { get; }
    public ObservableCollection<PdfImportPreviewItem> Items { get; } = [];
    public ObservableCollection<ParsedPdfCategoryEntry> ExcludedEntries { get; } = [];

    public int TotalEntriesCount => Report.TotalEntryCount;
    public int ImportableCount => Report.ImportableCount;
    public int ExcludedByTypeCount => Report.ExcludedByTypeCount;
    public int SkippedExcludedParentCount => Report.SkippedExcludedParentCount;
    public int AlreadyExistingCount => Items.Count(i => i.AlreadyExists);
    public int NewCount => Items.Count(i => i.IsNew);
    public int SelectedNewCount => Items.Count(i => i.IsNew && i.IsSelected);

    public bool HasExcludedEntries => ExcludedEntries.Count > 0;
    public bool CanImport => SelectedNewCount > 0;

    public string SummaryText
    {
        get
        {
            var parts = new List<string>
            {
                $"Found {TotalEntriesCount} entries",
                $"Importable: {ImportableCount}",
                $"New: {NewCount}",
                $"Already exist: {AlreadyExistingCount}",
                $"Excluded (non-Personal Type): {ExcludedByTypeCount}"
            };

            if (SkippedExcludedParentCount > 0)
            {
                parts.Add($"Skipped (parent excluded): {SkippedExcludedParentCount}");
            }

            return string.Join("   |   ", parts);
        }
    }

    public string SelectionSummaryText => $"Selected to import: {SelectedNewCount} new category/categories";

    public RelayCommand SelectAllNewCommand { get; }
    public RelayCommand SelectNoneCommand { get; }

    public PdfImportPreviewViewModel(
        ParsedPdfCategoryReport report,
        IReadOnlyCollection<CategoryDefinition> existingCategories)
    {
        Report = report ?? throw new ArgumentNullException(nameof(report));

        var existingNormalized = existingCategories
            .Select(c => CategoryDefinition.NormalizePathForComparison(c.FullName))
            .ToHashSet(StringComparer.Ordinal);
        existingNormalized.Add(CategoryDefinition.NormalizePathForComparison(CategoryDefinition.UnknownCategoryName));

        foreach (var entry in report.PreviewEntries)
        {
            var normalized = CategoryDefinition.NormalizePathForComparison(entry.FullPath);
            var alreadyExists = !entry.HasExcludedParent && existingNormalized.Contains(normalized);

            var item = new PdfImportPreviewItem(HandleSelectionChanged)
            {
                Name = entry.Name,
                FullPath = entry.FullPath,
                ParentPath = entry.ParentPath,
                Level = entry.Level,
                Type = entry.Type,
                PageNumber = entry.PageNumber,
                AlreadyExists = alreadyExists,
                HasExcludedParent = entry.HasExcludedParent,
                ExcludedParentPath = entry.ExcludedParentPath
            };

            item.SetSelectedSilently(item.IsNew);
            Items.Add(item);
        }

        foreach (var excluded in report.ExcludedByTypeEntries)
        {
            ExcludedEntries.Add(excluded);
        }

        SelectAllNewCommand = new RelayCommand(SelectAllNew);
        SelectNoneCommand = new RelayCommand(SelectNone);
    }

    public List<string> GetSelectedNewFullPaths()
        => Items.Where(i => i.IsNew && i.IsSelected)
            .Select(i => i.FullPath)
            .ToList();

    public void SelectAllNew()
    {
        _suppressCascade = true;
        try
        {
            foreach (var item in Items.Where(i => i.IsNew))
            {
                item.SetSelectedSilently(true);
            }
        }
        finally
        {
            _suppressCascade = false;
        }

        NotifySelectionChanged();
    }

    public void SelectNone()
    {
        _suppressCascade = true;
        try
        {
            foreach (var item in Items.Where(i => i.IsNew))
            {
                item.SetSelectedSilently(false);
            }
        }
        finally
        {
            _suppressCascade = false;
        }

        NotifySelectionChanged();
    }

    private void HandleSelectionChanged(PdfImportPreviewItem changed, bool isSelected)
    {
        if (_suppressCascade)
        {
            return;
        }

        _suppressCascade = true;
        try
        {
            if (isSelected)
            {
                // Auto-include new ancestor categories when a child is selected.
                var parentPath = changed.ParentPath;
                while (!string.IsNullOrWhiteSpace(parentPath))
                {
                    var parent = Items.FirstOrDefault(i =>
                        string.Equals(i.FullPath, parentPath, StringComparison.Ordinal));
                    if (parent == null)
                    {
                        break;
                    }

                    if (parent.IsNew)
                    {
                        parent.SetSelectedSilently(true);
                    }

                    parentPath = parent.ParentPath;
                }
            }
            else
            {
                // Deselect descendant categories when their parent is unchecked.
                var prefix = changed.FullPath + ":";
                foreach (var child in Items.Where(i =>
                             i.IsNew && i.FullPath.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    child.SetSelectedSilently(false);
                }
            }
        }
        finally
        {
            _suppressCascade = false;
        }

        NotifySelectionChanged();
    }

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedNewCount));
        OnPropertyChanged(nameof(SelectionSummaryText));
        OnPropertyChanged(nameof(CanImport));
    }
}
