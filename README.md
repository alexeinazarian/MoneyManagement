# MoneyManagement — Rabobank CSV to QIF Converter

A native Windows desktop application built with **.NET 8 and WPF** that converts Rabobank CSV bank exports into Quicken QIF files, preserving the original C converter's exact QIF format while adding intelligent company recognition, learned aliases, category & subcategory management, category-level integer amount rules, conflict handling, and privacy-safe user-initiated online company lookup.

---

## Technology Stack Choice

- **UI**: **WPF (.NET 8, `net8.0-windows`)** — mature, fast, native Windows desktop framework with clean MVVM data binding, strong DataGrid support, native Windows file/folder dialogs (`OpenFileDialog`, `OpenFolderDialog`), and long-term maintainability.
- **Core logic & ViewModels**: **Pure C# class library (`net8.0`)** — zero UI dependency, so CSV parsing, normalisation, fuzzy matching, amount rules, JSON storage, online lookup, and ViewModels are independently testable on both Windows and Linux.
- **Storage**: **Local JSON files** — human-readable, easy to inspect/back up, zero database server dependency, written atomically via temp file + replace.
- **Tests**: **xUnit (`net8.0`)**.

---

## Behaviour Preserved from the Original C Code

- **Input format**: Rabobank CSV exports (comma-delimited, double-quoted, Dutch decimal comma `,`, dates `YYYY-MM-DD`). Both headered and headerless CSVs are supported with proper RFC-4180 parsing (no 255-byte truncation or empty-column shifting) and UTF-8 / Windows-1252 encoding detection.
- **1:1 transactions**: Every CSV transaction produces exactly one QIF transaction in the same order.
- **Exact QIF output format** (no `!Type:Bank` header, no payee/memo lines):
  ```qif
  D03/10'25
  U-45.20
  T-45.20
  Lfood:supermarket
  ^
  ```
  - `D`: `MM/DD'YY` converted from `YYYY-MM-DD`.
  - `U` and `T`: decimal comma converted to `.`, sign preserved verbatim (including `+` when present in CSV).
  - `L`: assigned category (subcategories formatted as `Parent:Subcategory`).
  - `^`: transaction terminator.
- **All predefined mappings imported**: Every category, company name, alias, and `kenteken` (license plate) prefix (`26-SVH-3` → `passat:tax`, `Z-652-PD` → `peugeot:tax`) from the original C code is pre-seeded on first run.
- **Intentional updates per specification**:
  - Unknown/unmatched transactions write `L?` instead of `Lx`.
  - `TELE2`: original C checked `-14.38` and `-17.47`; under the signed-integer truncation rule, `phone:tele2` stores `[-14, -17]`.
  - `Rabobank` / `Kosten (Extra) Rabocard`: original C checked `"-6"` and `"-0"`; truncating `-0.xx` towards zero yields `0`, so `bank:rabototaal pakket` stores `[-6, 0]`.
  - `OpGroen (VH AON) / KNMV` & `OPGROEN VH AON MEEUS`: original C mapped them to three categories by amount (`house:AON` `[-45, -6]`, `passat:AON` `[-56]`, `peugeot:AON` `[-54]`). All three categories and their amount lists are imported, and `OpGroen` is flagged as a **conflict** defaulting to `?` until you choose a category.
  - Exact/alias matches run *before* normalisation/fuzzy matching so `AH to go ASML 5513` (`food:cantine`) stays distinct from `Albert Heijn` (`food:supermarket`), and `Rabobank 3572` (`food:cantine`) stays distinct from `Rabobank` (`bank:rabototaal pakket`).

---

## Architecture

```
MoneyManagement.sln
├── src/
│   ├── MoneyManagement.Core/          # Cross-platform .NET 8 domain & MVVM library
│   │   ├── Data/
│   │   │   └── SeedData.cs            # All imported C-code categories, aliases, amount lists, kentekens
│   │   ├── Models/                    # CategoryDefinition, CompanyProfile, CompanyGroup, TransactionRecord, etc.
│   │   ├── Services/
│   │   │   ├── RabobankCsvParser.cs   # RFC-4180 parser, UTF-8 / Win-1252 detection, Dutch decimals
│   │   │   ├── CompanyNameNormalizer.cs # Store numbers, branches, abbreviations (AH), punctuation, legal forms
│   │   │   ├── CompanyMatcher.cs      # Kenteken -> Exact -> Alias -> Normalised -> Fuzzy -> Conflict
│   │   │   ├── AmountRuleService.cs   # Truncate towards zero (sign preserved), '?' override warnings
│   │   │   ├── QifWriter.cs           # Exact C QIF output format with atomic file write
│   │   │   ├── OutputPathService.cs   # Default input folder, remembered dir, fallback + writability check
│   │   │   ├── OnlineCompanyLookupService.cs # Privacy-safe DuckDuckGo + Wikipedia lookup (name only)
│   │   │   ├── JsonStorageService.cs  # Atomic persistence of data.json & settings.json
│   │   │   └── ConversionService.cs   # End-to-end orchestration
│   │   └── ViewModels/                # MainViewModel, CategoryManagerViewModel, OnlineLookupViewModel
│   └── MoneyManagement.App/           # Native Windows WPF desktop UI (net8.0-windows)
│       ├── Services/WpfDialogService.cs
│       └── Views/
│           ├── MainWindow.xaml        # CSV/output pickers, review table, warnings, Generate QIF
│           ├── CategoryManagerWindow.xaml # Create categories/subcategories & shared integer amount lists
│           ├── TransactionsWindow.xaml    # Inspect individual transactions & '?' overrides
│           └── OnlineLookupWindow.xaml    # Review summary, sources, proposed category & confidence
└── tests/
    └── MoneyManagement.Tests/         # xUnit test suite + sample Rabobank CSV
```

---

## Local Data Storage

All data is stored locally in JSON inside:

```
%AppData%\MoneyManagement\
├── data.json       # Categories, amount lists, companies, aliases, kentekens, conflicts, abbreviations
└── settings.json   # Remembered output directory and last input directory
```

- On first launch, if `data.json` does not exist, it is created automatically with all predefined categories, aliases, kentekens, and amount lists imported from the original C code.
- **Privacy**: The CSV file and its financial contents are never uploaded anywhere. The only outbound network request possible is a **user-initiated** click on **Search online**, which sends **only the company name** to DuckDuckGo Instant Answer and Wikipedia public APIs.

---

## Building and Running on Windows

### Prerequisites
- Windows 10 or Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

### Build & Run
```powershell
# Restore and build the entire solution
dotnet build MoneyManagement.sln -c Release

# Run the WPF desktop application
dotnet run --project src/MoneyManagement.App/MoneyManagement.App.csproj
```

To publish a standalone executable:
```powershell
dotnet publish src/MoneyManagement.App/MoneyManagement.App.csproj -c Release -r win-x64 --self-contained false
```

*(Or open `MoneyManagement.sln` in Visual Studio 2022 and press **F5**.)*

---

## Running the Tests

```powershell
dotnet test tests/MoneyManagement.Tests/MoneyManagement.Tests.csproj
```

The test suite covers:
- Sample Rabobank CSV to exact QIF output conversion (1:1 transaction count and order)
- Headerless Rabobank CSV and Windows-1252 special characters (`ë`, `é`, `ï`)
- Clear errors for missing, empty, invalid, and malformed CSV files
- Recognition & grouping of `"Albert Heijn 1626"`, `"AH Leenderweg"`, and `"AH Eindhoven 8563"`
- Exact-match precedence (`AH to go ASML 5513`, `Rabobank 3572`) and `kenteken` detection
- Uncertain fuzzy matches not auto-merging until confirmed, then saved for reuse
- `OpGroen` conflict detection defaulting to `?` until resolved
- Assignment of `?`, creation of categories and `Parent:Subcategory` subcategories, manual reassignment
- Amount-dependent categories: truncation towards zero, sign preservation (`49.99` ≠ `-49`), `?` override on non-match, empty list allowing all amounts, and shared category amount lists
- Reuse of saved aliases and category assignments across sessions
- Default output directory on first use, remembering chosen output directory, fallback warning when missing/unwritable, and overwrite confirmation
- Online lookup privacy (company name only) and offline fallback to `?` without silent assignment
