using System.Windows;
using Microsoft.Win32;
using MoneyManagement.App.Views;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.App.Services;

public sealed class WpfDialogService : IDialogService
{
    private readonly Window _owner;
    private readonly ConversionService _conversionService;
    private MainViewModel? _mainViewModel;

    public WpfDialogService(Window owner, ConversionService conversionService)
    {
        _owner = owner;
        _conversionService = conversionService;
    }

    public void AttachMainViewModel(MainViewModel mainViewModel)
    {
        _mainViewModel = mainViewModel;
    }

    public string? PickInputCsvFile(string? initialDirectory)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Select Rabobank CSV File",
            Filter = "CSV Files (*.csv)|*.csv|All Files (*.*)|*.*",
            CheckFileExists = true
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && System.IO.Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog(_owner) == true ? dialog.FileName : null;
    }

    public string? PickOutputDirectory(string? initialDirectory)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Output Folder for QIF File"
        };

        if (!string.IsNullOrWhiteSpace(initialDirectory) && System.IO.Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        return dialog.ShowDialog(_owner) == true ? dialog.FolderName : null;
    }

    public bool ConfirmOverwrite(string filePath)
    {
        var result = MessageBox.Show(
            _owner,
            $"The output file already exists:\n\n{filePath}\n\nDo you want to overwrite it?",
            "Confirm Overwrite",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        return result == MessageBoxResult.Yes;
    }

    public void ShowInfo(string title, string message)
        => MessageBox.Show(_owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowWarning(string title, string message)
        => MessageBox.Show(_owner, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public void ShowError(string title, string message)
        => MessageBox.Show(_owner, message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    public void OpenCategoryManager()
    {
        CategoryManagerWindow? window = null;
        var vm = new CategoryManagerViewModel(
            _conversionService,
            _mainViewModel?.CompanyGroups,
            confirmDelete: (title, message) => MessageBox.Show(
                window ?? _owner,
                message,
                title,
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No) == MessageBoxResult.Yes,
            pickPdfFile: () =>
            {
                var dialog = new OpenFileDialog
                {
                    Title = "Select Category List PDF File",
                    Filter = "PDF Files (*.pdf)|*.pdf|All Files (*.*)|*.*",
                    CheckFileExists = true
                };
                return dialog.ShowDialog(window ?? _owner) == true ? dialog.FileName : null;
            },
            showImportPreview: (report, existingCategories) =>
            {
                var previewVm = new PdfImportPreviewViewModel(report, existingCategories);
                var previewWindow = new PdfImportPreviewWindow(previewVm) { Owner = window ?? _owner };
                return previewWindow.ShowDialog() == true ? previewVm.GetSelectedNewFullPaths() : null;
            },
            showInfo: (title, message) => MessageBox.Show(window ?? _owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information),
            showError: (title, message) => MessageBox.Show(window ?? _owner, message, title, MessageBoxButton.OK, MessageBoxImage.Error));
        window = new CategoryManagerWindow(vm) { Owner = _owner };
        window.ShowDialog();
    }

    public void OpenTransactionsViewer(CompanyGroup group)
    {
        var window = new TransactionsWindow(group) { Owner = _owner };
        window.ShowDialog();
    }

    public void OpenOnlineLookup(CompanyGroup group, OnlineLookupResult result)
    {
        if (_mainViewModel == null)
        {
            return;
        }

        var vm = new OnlineLookupViewModel(group, result, _mainViewModel.AvailableCategories);
        var window = new OnlineLookupWindow(vm) { Owner = _owner };
        if (window.ShowDialog() == true)
        {
            _mainViewModel.AssignCategoryToGroup(group, vm.SelectedCategory, sourceKind: MatchKind.InternetSearch);
        }
    }
}
