using System.Text;
using MoneyManagement.Core.Services;

namespace MoneyManagement.Tests;

public sealed class CsvToQifConversionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ConversionService _service;

    public CsvToQifConversionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mm_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _service = new ConversionService(new JsonStorageService(Path.Combine(_tempDir, "storage")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void ConvertsSampleCsvToExpectedQifFormat_OneToOneTransactions()
    {
        var csvPath = Path.Combine(_tempDir, "transactions.csv");
        File.WriteAllText(csvPath,
            """
            "IBAN/BBAN","Munt","BIC","Volgnr","Datum","Rentedatum","Bedrag","Saldo na trn","Tegenrekening IBAN/BBAN","Naam tegenpartij","Naam uiteindelijke partij","Naam initiërende partij","BIC tegenpartij","Code","Batch ID","Transactiereferentie","Machtigingskenmerk","Incassant ID","Betalingskenmerk","Omschrijving-1","Omschrijving-2","Omschrijving-3","Reden retour","Oorspr bedrag","Oorspr munt","Koers"
            "NL87RABO0394497392","EUR","RABONL2U","0000000001","2025-03-10","2025-03-10","-45,20","1200,00","","Albert Heijn 1626","","","","bc","","","","","","Betaalautomaat","","",""
            "NL87RABO0394497392","EUR","RABONL2U","0000000002","2025-03-11","2025-03-11","-14,38","1185,62","","TELE2","","","","ei","","","","","","Factuur","","",""
            "NL87RABO0394497392","EUR","RABONL2U","0000000003","2025-03-12","2025-03-12","-99,99","1085,63","","TELE2","","","","ei","","","","","","Extra","","",""
            "NL87RABO0394497392","EUR","RABONL2U","0000000004","2025-03-13","2025-03-13","+25,50","1111,13","","Unknown Bakery","","","","cb","","","","","","Terugbetaling","","",""
            "NL87RABO0394497392","EUR","RABONL2U","0000000005","2025-03-14","2025-03-14","-180,00","931,13","","Belastingdienst","","","","ei","","","","","","26-SVH-3 wegenbelasting","","",""
            """);

        var (transactions, groups) = _service.LoadCsv(csvPath);
        Assert.Equal(5, transactions.Count);

        var qifPath = Path.Combine(_tempDir, "transactions.qif");
        _service.ExportQif(qifPath, transactions, groups);

        var qifContent = File.ReadAllText(qifPath).Replace("\r\n", "\n");
        var expected =
            "D03/10'25\nU-45.20\nT-45.20\nLfood:supermarket\n^\n" +
            "D03/11'25\nU-14.38\nT-14.38\nLphone:tele2\n^\n" +
            "D03/12'25\nU-99.99\nT-99.99\nL?\n^\n" +
            "D03/13'25\nU+25.50\nT+25.50\nL?\n^\n" +
            "D03/14'25\nU-180.00\nT-180.00\nLpassat:tax\n^\n";

        Assert.Equal(expected, qifContent);
        // Exactly one QIF transaction terminator '^' per CSV transaction
        Assert.Equal(transactions.Count, qifContent.Count(c => c == '^'));
    }

    [Fact]
    public void ParsesHeaderlessRabobankCsv_AndHandlesWindows1252SpecialCharacters()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var csvPath = Path.Combine(_tempDir, "legacy_win1252.csv");
        var line = "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"0000000001\",\"2024-12-05\",\"2024-12-05\",\"-12,50\",\"100,00\",\"\",\"Café België\",\"\",\"\",\"\",\"bc\",\"\",\"\",\"\",\"\",\"\",\"Betaling\",\"\",\"\",\"\"\r\n";
        File.WriteAllBytes(csvPath, Encoding.GetEncoding(1252).GetBytes(line));

        var parser = new RabobankCsvParser();
        var txs = parser.ParseFile(csvPath);

        Assert.Single(txs);
        Assert.Equal("Café België", txs[0].OriginalCompanyName);
        Assert.Equal("12/05'24", txs[0].QifDate);
        Assert.Equal("-12.50", txs[0].QifAmount);
    }

    [Fact]
    public void ThrowsClearErrors_ForInvalidOrMalformedCsv()
    {
        var parser = new RabobankCsvParser();

        // Missing file
        Assert.Throws<CsvImportException>(() => parser.ParseFile(Path.Combine(_tempDir, "missing.csv")));

        // Empty content
        Assert.Throws<CsvImportException>(() => parser.ParseContent("   "));

        // Unclosed quote
        Assert.Throws<CsvImportException>(() => parser.ParseContent("\"NL87RABO0394497392\",\"EUR"));

        // Malformed date
        var badDate = "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
                      "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"not-a-date\",\"2025-01-01\",\"-10,00\",\"0,00\",\"\",\"AH\"";
        Assert.Throws<CsvImportException>(() => parser.ParseContent(badDate));

        // Malformed amount
        var badAmount = "\"IBAN/BBAN\",\"Munt\",\"BIC\",\"Volgnr\",\"Datum\",\"Rentedatum\",\"Bedrag\",\"Saldo na trn\",\"Tegenrekening IBAN/BBAN\",\"Naam tegenpartij\"\n" +
                        "\"NL87RABO0394497392\",\"EUR\",\"RABONL2U\",\"1\",\"2025-01-01\",\"2025-01-01\",\"abc\",\"0,00\",\"\",\"AH\"";
        Assert.Throws<CsvImportException>(() => parser.ParseContent(badAmount));
    }
}
