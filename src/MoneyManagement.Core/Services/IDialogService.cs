using MoneyManagement.Core.Models;

namespace MoneyManagement.Core.Services;

/// <summary>
/// Abstracts UI dialogs so ViewModels stay cleanly testable without WPF.
/// </summary>
public interface IDialogService
{
    string? PickInputCsvFile(string? initialDirectory);
    string? PickOutputDirectory(string? initialDirectory);
    bool ConfirmOverwrite(string filePath);
    void ShowInfo(string title, string message);
    void ShowWarning(string title, string message);
    void ShowError(string title, string message);
    void OpenCategoryManager();
    void OpenTransactionsViewer(CompanyGroup group);
    void OpenOnlineLookup(CompanyGroup group, OnlineLookupResult result);
}
