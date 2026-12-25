using System.Net;
using System.Text;
using MoneyManagement.Core.Data;
using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;
using MoneyManagement.Core.ViewModels;

namespace MoneyManagement.Tests;

public sealed class OnlineLookupPrivacyTests : IDisposable
{
    private readonly string _tempDir;

    public OnlineLookupPrivacyTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_net_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SendsOnlyCompanyName_AndNeverFinancialInformation()
    {
        var capturedUrls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            capturedUrls.Add(req.RequestUri!.ToString());
            var json = """
                {
                  "Heading": "Coolblue",
                  "AbstractText": "Coolblue is a Dutch e-commerce company and online marketplace selling electronics and general retail items.",
                  "AbstractSource": "Wikipedia",
                  "AbstractURL": "https://en.wikipedia.org/wiki/Coolblue"
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        });

        var store = SeedData.CreateDefaultStore();
        var lookup = new OnlineCompanyLookupService(new HttpClient(handler));
        var result = await lookup.LookupAsync("Coolblue", store.Categories);

        Assert.True(result.Succeeded);
        Assert.NotEmpty(capturedUrls);
        Assert.All(capturedUrls, url =>
        {
            Assert.Contains("Coolblue", url);
            Assert.DoesNotContain("NL87RABO", url);
            Assert.DoesNotContain("1234", url);
            Assert.DoesNotContain("2025-", url);
        });
        Assert.Single(result.Sources);
        Assert.Equal("house:small stuff", result.ProposedCategory);
        Assert.True(result.Confidence > 0);
    }

    [Fact]
    public async Task NetworkFailure_ProposesQuestionMark_AndDoesNotSilentlyAssign()
    {
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("Offline"));
        var lookup = new OnlineCompanyLookupService(new HttpClient(handler));

        var storage = new JsonStorageService(Path.Combine(_tempDir, "storage"));
        var service = new ConversionService(storage);
        var dialogSpy = new LookupDialogSpy();
        var vm = new MainViewModel(service, lookup, dialogSpy);

        var group = new CompanyGroup
        {
            CanonicalName = "Mystery BV",
            NormalizedName = "mystery",
            SelectedCategory = "?"
        };
        group.OriginalNames.Add("Mystery BV");

        await vm.SearchOnlineAsync(group);

        Assert.NotNull(dialogSpy.LastResult);
        Assert.False(dialogSpy.LastResult!.Succeeded);
        Assert.Equal("?", dialogSpy.LastResult.ProposedCategory);
        // Never silently reassigned
        Assert.Equal("?", group.SelectedCategory);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class LookupDialogSpy : IDialogService
    {
        public OnlineLookupResult? LastResult { get; private set; }
        public string? PickInputCsvFile(string? initialDirectory) => null;
        public string? PickOutputDirectory(string? initialDirectory) => null;
        public bool ConfirmOverwrite(string filePath) => false;
        public void ShowInfo(string title, string message) { }
        public void ShowWarning(string title, string message) { }
        public void ShowError(string title, string message) { }
        public void OpenCategoryManager() { }
        public void OpenTransactionsViewer(CompanyGroup group) { }
        public void OpenOnlineLookup(CompanyGroup group, OnlineLookupResult result) => LastResult = result;
    }
}
