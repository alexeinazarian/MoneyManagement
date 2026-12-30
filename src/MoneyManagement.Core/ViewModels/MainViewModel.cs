using System.Collections.ObjectModel;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;

namespace MoneyManagement.Core.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly ConversionService _conversionService;
    private readonly OutputPathService _outputPathService;
    private readonly IOnlineCompanyLookupService _lookupService;
    private readonly IDialogService _dialogService;

    private string _inputCsvPath = string.Empty;
    private string _outputDirectory = string.Empty;
    private string _statusMessage = "Select a Rabobank CSV file to begin.";
    private CompanyGroup? _selectedCompany;
    private List<TransactionRecord> _allTransactions = [];
    private bool _hasLoadedFile;

    public ObservableCollection<CompanyGroup> CompanyGroups { get; } = [];
    public ObservableCollection<string> AvailableCategories { get; } = [];

    public ConversionService ConversionService => _conversionService;

    public string InputCsvPath
    {
        get => _inputCsvPath;
        set
        {
            if (SetProperty(ref _inputCsvPath, value))
            {
                OnPropertyChanged(nameof(OutputQifPathPreview));
                OnPropertyChanged(nameof(CanGenerateQif));
            }
        }
    }

    public string OutputDirectory
    {
        get => _outputDirectory;
        set
        {
            if (SetProperty(ref _outputDirectory, value))
            {
                OnPropertyChanged(nameof(OutputQifPathPreview));
                OnPropertyChanged(nameof(CanGenerateQif));
            }
        }
    }

    public string OutputQifPathPreview
    {
        get
        {
            if (string.IsNullOrWhiteSpace(InputCsvPath) || string.IsNullOrWhiteSpace(OutputDirectory))
            {
                return string.Empty;
            }

            return _outputPathService.GetOutputQifPath(InputCsvPath, OutputDirectory);
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public CompanyGroup? SelectedCompany
    {
        get => _selectedCompany;
        set => SetProperty(ref _selectedCompany, value);
    }

    public bool HasLoadedFile
    {
        get => _hasLoadedFile;
        private set
        {
            if (SetProperty(ref _hasLoadedFile, value))
            {
                OnPropertyChanged(nameof(CanGenerateQif));
                GenerateQifCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanGenerateQif =>
        HasLoadedFile &&
        !string.IsNullOrWhiteSpace(InputCsvPath) &&
        !string.IsNullOrWhiteSpace(OutputDirectory);

    public int TotalTransactionCount => _allTransactions.Count;
    public int UnknownCompanyCount => CompanyGroups.Count(g => g.IsUnknownCategory);
    public int ConflictCount => CompanyGroups.Count(g => g.HasConflict);
    public int AmountOverrideCount => _allTransactions.Count(t => t.OverriddenByAmountRule);

    public string StorageLocationInfo => $"Local data: {_conversionService.StorageService.StorageDirectory}";

    public RelayCommand BrowseInputCsvCommand { get; }
    public RelayCommand BrowseOutputDirectoryCommand { get; }
    public RelayCommand OpenCategoryManagerCommand { get; }
    public RelayCommand GenerateQifCommand { get; }
    public RelayCommand AssignUnknownCommand { get; }
    public RelayCommand ConfirmAliasCommand { get; }
    public RelayCommand InspectTransactionsCommand { get; }
    public AsyncRelayCommand SearchOnlineCommand { get; }

    public MainViewModel(
        ConversionService conversionService,
        IOnlineCompanyLookupService lookupService,
        IDialogService dialogService,
        OutputPathService? outputPathService = null)
    {
        _conversionService = conversionService ?? throw new ArgumentNullException(nameof(conversionService));
        _lookupService = lookupService ?? throw new ArgumentNullException(nameof(lookupService));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _outputPathService = outputPathService ?? new OutputPathService();

        BrowseInputCsvCommand = new RelayCommand(BrowseInputCsv);
        BrowseOutputDirectoryCommand = new RelayCommand(BrowseOutputDirectory);
        OpenCategoryManagerCommand = new RelayCommand(OpenCategoryManager);
        GenerateQifCommand = new RelayCommand(() => GenerateQif(), () => CanGenerateQif);
        AssignUnknownCommand = new RelayCommand(p => AssignUnknown(p as CompanyGroup));
        ConfirmAliasCommand = new RelayCommand(p => ConfirmFuzzyAlias(p as CompanyGroup));
        InspectTransactionsCommand = new RelayCommand(p => InspectTransactions(p as CompanyGroup));
        SearchOnlineCommand = new AsyncRelayCommand(p => SearchOnlineAsync(p as CompanyGroup));

        RefreshAvailableCategories();
    }

    public void RefreshAvailableCategories()
    {
        var ordered = _conversionService.Store.Categories
            .OrderBy(c => c.IsSystem ? 0 : 1)
            .ThenBy(c => c.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(c => c.FullName)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (!ordered.Contains(CategoryDefinition.UnknownCategoryName, StringComparer.Ordinal))
        {
            ordered.Insert(0, CategoryDefinition.UnknownCategoryName);
        }

        // Update in place instead of calling Clear(): Reset wipes SelectedItem on every bound
        // OneWay ComboBox in the DataGrid, making assigned categories appear blank.
        // Insert new items before removing obsolete ones so renames transition smoothly.
        for (var i = 0; i < ordered.Count; i++)
        {
            var desired = ordered[i];
            if (!AvailableCategories.Contains(desired))
            {
                AvailableCategories.Insert(i, desired);
            }
        }

        for (var i = AvailableCategories.Count - 1; i >= 0; i--)
        {
            if (!ordered.Contains(AvailableCategories[i], StringComparer.Ordinal))
            {
                AvailableCategories.RemoveAt(i);
            }
        }
    }

    public void BrowseInputCsv()
    {
        var path = _dialogService.PickInputCsvFile(_conversionService.Settings.LastInputDirectory);
        if (!string.IsNullOrWhiteSpace(path))
        {
            LoadCsvFile(path);
        }
    }

    public bool LoadCsvFile(string csvPath)
    {
        try
        {
            var (transactions, groups) = _conversionService.LoadCsv(csvPath);

            _allTransactions = transactions;
            CompanyGroups.Clear();
            foreach (var group in groups)
            {
                CompanyGroups.Add(group);
            }

            InputCsvPath = csvPath;
            HasLoadedFile = true;

            var inputDir = Path.GetDirectoryName(Path.GetFullPath(csvPath));
            if (!string.IsNullOrWhiteSpace(inputDir))
            {
                _conversionService.SaveRememberedInputDirectory(inputDir);
            }

            // Resolve output directory: first time -> input folder; afterwards -> remembered directory (or fallback + notify)
            var resolved = _outputPathService.ResolveOutputDirectory(csvPath, _conversionService.Settings);
            OutputDirectory = resolved.DirectoryPath;
            if (resolved.UsedFallback && !string.IsNullOrWhiteSpace(resolved.WarningMessage))
            {
                _dialogService.ShowWarning("Output Folder Unavailable", resolved.WarningMessage);
            }

            NotifySummaryChanged();
            StatusMessage = $"Loaded {transactions.Count} transaction(s) grouped into {groups.Count} company row(s). Review categories and click Generate QIF.";
            return true;
        }
        catch (CsvImportException ex)
        {
            _dialogService.ShowError("CSV Import Error", ex.Message);
            StatusMessage = $"Failed to load CSV: {ex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            _dialogService.ShowError("Unexpected Error", $"Could not load the CSV file.\n\n{ex.Message}");
            StatusMessage = $"Error: {ex.Message}";
            return false;
        }
    }

    public void BrowseOutputDirectory()
    {
        var initial = !string.IsNullOrWhiteSpace(OutputDirectory)
            ? OutputDirectory
            : (!string.IsNullOrWhiteSpace(InputCsvPath) ? Path.GetDirectoryName(InputCsvPath) : null);

        var chosen = _dialogService.PickOutputDirectory(initial);
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            SetOutputDirectory(chosen);
        }
    }

    public bool SetOutputDirectory(string directory)
    {
        if (!_outputPathService.IsDirectoryWritable(directory, out var error))
        {
            _dialogService.ShowError(
                "Invalid Output Folder",
                $"The selected output folder is not writable:\n{directory}\n\n{error}");
            return false;
        }

        OutputDirectory = directory;
        _conversionService.SaveRememberedOutputDirectory(directory);
        StatusMessage = $"Output folder set to: {directory}";
        return true;
    }

    public void AssignCategoryToGroup(CompanyGroup group, string newCategory, bool confirmAliasMerge = false, MatchKind? sourceKind = null)
    {
        _conversionService.AssignCategory(group, newCategory, saveToStore: true, confirmAliasMerge: confirmAliasMerge, sourceKind: sourceKind);
        RefreshAvailableCategories();
        NotifySummaryChanged();
        StatusMessage = $"Saved '{group.CanonicalName}' → '{group.SelectedCategory}'.";
    }

    public void AssignUnknown(CompanyGroup? group)
    {
        if (group == null)
        {
            return;
        }

        AssignCategoryToGroup(group, CategoryDefinition.UnknownCategoryName, sourceKind: MatchKind.ManualAssignment);
    }

    public void ConfirmFuzzyAlias(CompanyGroup? group)
    {
        if (group?.MatchedProfile == null)
        {
            return;
        }

        _conversionService.ConfirmFuzzyAlias(group);
        NotifySummaryChanged();
        StatusMessage = $"Confirmed alias '{group.OriginalNamesDisplay}' for '{group.CanonicalName}' ({group.SelectedCategory}).";
    }

    public void OpenCategoryManager()
    {
        var previousCategories = CompanyGroups.ToDictionary(g => g, g => g.SelectedCategory);
        _dialogService.OpenCategoryManager();
        RefreshAvailableCategories();
        _conversionService.ReevaluateAllGroups(CompanyGroups);

        // If a category was renamed or deleted while the manager was open, ensure bound
        // OneWay ComboBoxes re-read the updated value now that AvailableCategories is synced.
        foreach (var group in CompanyGroups)
        {
            if (previousCategories.TryGetValue(group, out var previous) &&
                !string.Equals(previous, group.SelectedCategory, StringComparison.Ordinal))
            {
                group.NotifySelectedCategoryChanged();
            }
        }

        NotifySummaryChanged();
    }

    public void InspectTransactions(CompanyGroup? group)
    {
        if (group == null)
        {
            return;
        }

        _dialogService.OpenTransactionsViewer(group);
    }

    public async Task SearchOnlineAsync(CompanyGroup? group, CancellationToken cancellationToken = default)
    {
        if (group == null)
        {
            return;
        }

        var queryName = group.OriginalNames.Count > 0 ? group.OriginalNames[0] : group.CanonicalName;
        var cleanQuery = queryName.Contains(" [") ? queryName[..queryName.LastIndexOf(" [", StringComparison.Ordinal)] : queryName;

        group.IsLookupInProgress = true;
        StatusMessage = $"Searching online for '{cleanQuery}' (company name only)...";

        try
        {
            var result = await _lookupService.LookupAsync(cleanQuery, _conversionService.Store.Categories, cancellationToken);
            group.LastLookupResult = result;
            StatusMessage = result.Succeeded
                ? $"Online search complete for '{cleanQuery}'. Review and confirm the proposal."
                : $"Online search found no usable info for '{cleanQuery}'. Proposed '?'.";
            _dialogService.OpenOnlineLookup(group, result);
        }
        finally
        {
            group.IsLookupInProgress = false;
        }
    }

    public bool GenerateQif()
    {
        if (!CanGenerateQif)
        {
            return false;
        }

        if (!_outputPathService.IsDirectoryWritable(OutputDirectory, out var error))
        {
            _dialogService.ShowError(
                "Output Folder Not Writable",
                $"Cannot write QIF file to:\n{OutputDirectory}\n\n{error}");
            return false;
        }

        var outputPath = _outputPathService.GetOutputQifPath(InputCsvPath, OutputDirectory);
        if (File.Exists(outputPath) && !_dialogService.ConfirmOverwrite(outputPath))
        {
            StatusMessage = "Export cancelled (existing file was not overwritten).";
            return false;
        }

        try
        {
            _conversionService.ExportQif(outputPath, _allTransactions, CompanyGroups);
            _conversionService.SaveRememberedOutputDirectory(OutputDirectory);
            NotifySummaryChanged();

            var unknownTxCount = _allTransactions.Count(t =>
                string.Equals(t.ResolvedCategory, CategoryDefinition.UnknownCategoryName, StringComparison.Ordinal));

            var message = $"QIF file generated successfully:\n{outputPath}\n\n" +
                          $"Transactions written: {_allTransactions.Count}\n" +
                          $"Assigned '?': {unknownTxCount}";

            _dialogService.ShowInfo("QIF Export Complete", message);
            StatusMessage = $"Exported {_allTransactions.Count} transaction(s) to {outputPath}";
            return true;
        }
        catch (Exception ex)
        {
            _dialogService.ShowError("Export Error", ex.Message);
            StatusMessage = $"Export failed: {ex.Message}";
            return false;
        }
    }

    public void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(TotalTransactionCount));
        OnPropertyChanged(nameof(UnknownCompanyCount));
        OnPropertyChanged(nameof(ConflictCount));
        OnPropertyChanged(nameof(AmountOverrideCount));
        OnPropertyChanged(nameof(OutputQifPathPreview));
        GenerateQifCommand.RaiseCanExecuteChanged();
    }
}
