using System.Windows;
using MoneyManagement.App.Services;
using MoneyManagement.App.Views;
using MoneyManagement.Core.Services;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var storage = new JsonStorageService();
        var conversionService = new ConversionService(storage);
        var lookupService = new OnlineCompanyLookupService();
        var outputPathService = new OutputPathService();

        var mainWindow = new MainWindow();
        var dialogService = new WpfDialogService(mainWindow, conversionService);
        var viewModel = new MainViewModel(conversionService, lookupService, dialogService, outputPathService);

        dialogService.AttachMainViewModel(viewModel);
        mainWindow.Initialize(viewModel);
        MainWindow = mainWindow;
        mainWindow.Show();
    }
}
