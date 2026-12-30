using System.Collections.ObjectModel;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.Core.Models;

/// <summary>
/// Represents a grouped company row displayed on the review screen before QIF generation.
/// </summary>
public sealed class CompanyGroup : ObservableObject
{
    private string _selectedCategory = CategoryDefinition.UnknownCategoryName;
    private MatchKind _matchKind = MatchKind.Unmatched;
    private double _confidence;
    private string _matchExplanation = string.Empty;
    private bool _requiresAliasConfirmation;
    private bool _hasConflict;
    private int _amountMismatchCount;
    private string _amountWarningText = string.Empty;
    private OnlineLookupResult? _lastLookupResult;
    private bool _isLookupInProgress;
    private string _canonicalName = string.Empty;
    private string _normalizedName = string.Empty;

    public string GroupKey { get; set; } = string.Empty;

    public string CanonicalName
    {
        get => _canonicalName;
        set => SetProperty(ref _canonicalName, value);
    }

    public string NormalizedName
    {
        get => _normalizedName;
        set => SetProperty(ref _normalizedName, value);
    }

    /// <summary>
    /// All distinct raw company names from CSV grouped into this row.
    /// </summary>
    public List<string> OriginalNames { get; } = [];

    /// <summary>
    /// Matched saved CompanyProfile, if any.
    /// </summary>
    public CompanyProfile? MatchedProfile { get; set; }

    /// <summary>
    /// All individual CSV transactions belonging to this company group.
    /// </summary>
    public List<TransactionRecord> Transactions { get; } = [];

    /// <summary>
    /// Conflicting candidate categories when HasConflict is true.
    /// </summary>
    public ObservableCollection<string> ConflictCandidates { get; } = [];

    public string OriginalNamesDisplay => string.Join(" | ", OriginalNames);

    public int TransactionCount => Transactions.Count;

    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            var next = string.IsNullOrWhiteSpace(value)
                ? CategoryDefinition.UnknownCategoryName
                : value.Trim();
            if (SetProperty(ref _selectedCategory, next))
            {
                OnPropertyChanged(nameof(IsUnknownCategory));
            }
        }
    }

    public bool IsUnknownCategory =>
        string.Equals(SelectedCategory, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal);

    public void NotifySelectedCategoryChanged()
    {
        OnPropertyChanged(nameof(SelectedCategory));
        OnPropertyChanged(nameof(IsUnknownCategory));
    }

    public MatchKind MatchKind
    {
        get => _matchKind;
        set
        {
            if (SetProperty(ref _matchKind, value))
            {
                OnPropertyChanged(nameof(MatchKindDisplay));
                OnPropertyChanged(nameof(StatusSummary));
            }
        }
    }

    public string MatchKindDisplay => MatchResult.ToDisplayText(MatchKind);

    public double Confidence
    {
        get => _confidence;
        set
        {
            if (SetProperty(ref _confidence, value))
            {
                OnPropertyChanged(nameof(StatusSummary));
            }
        }
    }

    public string MatchExplanation
    {
        get => _matchExplanation;
        set => SetProperty(ref _matchExplanation, value);
    }

    /// <summary>
    /// True when matched via fuzzy matching and not yet confirmed by the user.
    /// </summary>
    public bool RequiresAliasConfirmation
    {
        get => _requiresAliasConfirmation;
        set
        {
            if (SetProperty(ref _requiresAliasConfirmation, value))
            {
                OnPropertyChanged(nameof(StatusSummary));
            }
        }
    }

    public bool HasConflict
    {
        get => _hasConflict;
        set
        {
            if (SetProperty(ref _hasConflict, value))
            {
                OnPropertyChanged(nameof(StatusSummary));
            }
        }
    }

    public int AmountMismatchCount
    {
        get => _amountMismatchCount;
        set
        {
            if (SetProperty(ref _amountMismatchCount, value))
            {
                OnPropertyChanged(nameof(HasAmountWarning));
            }
        }
    }

    public bool HasAmountWarning => AmountMismatchCount > 0;

    public string AmountWarningText
    {
        get => _amountWarningText;
        set => SetProperty(ref _amountWarningText, value);
    }

    public OnlineLookupResult? LastLookupResult
    {
        get => _lastLookupResult;
        set => SetProperty(ref _lastLookupResult, value);
    }

    public bool IsLookupInProgress
    {
        get => _isLookupInProgress;
        set => SetProperty(ref _isLookupInProgress, value);
    }

    public string StatusSummary
    {
        get
        {
            if (HasConflict)
            {
                return $"Conflict ({string.Join(", ", ConflictCandidates)})";
            }

            if (RequiresAliasConfirmation)
            {
                return $"{MatchKindDisplay} ({Confidence:P0})";
            }

            return Confidence > 0 && MatchKind is MatchKind.NormalizedMatch or MatchKind.InternetSearch
                ? $"{MatchKindDisplay} ({Confidence:P0})"
                : MatchKindDisplay;
        }
    }

    public void NotifyTransactionsChanged()
    {
        OnPropertyChanged(nameof(TransactionCount));
        OnPropertyChanged(nameof(OriginalNamesDisplay));
    }
}
