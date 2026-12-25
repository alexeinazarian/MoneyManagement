using MoneyManagement.Core.Models;
using MoneyManagement.Core.Services;

namespace MoneyManagement.Core.Data;

/// <summary>
/// Imports all predefined categories, integer amount lists, companies, aliases,
/// and kenteken (license plate) prefixes from the original C code.
/// </summary>
public static class SeedData
{
    public static AppDataStore CreateDefaultStore()
    {
        var abbreviations = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ah"] = "albert heijn",
            ["ns"] = "nederlandse spoorwegen",
            ["bv"] = string.Empty,
            ["nv"] = string.Empty,
            ["vof"] = string.Empty,
            ["sarl"] = string.Empty,
            ["sca"] = string.Empty,
            ["gmbh"] = string.Empty
        };

        var normalizer = new CompanyNameNormalizer(abbreviations);

        var store = new AppDataStore
        {
            SchemaVersion = 1,
            Abbreviations = abbreviations,
            Categories =
            [
                CategoryDefinition.FromFullName("?", isSystem: true),
                CategoryDefinition.FromFullName("food:supermarket"),
                CategoryDefinition.FromFullName("food:cantine"),
                CategoryDefinition.FromFullName("house:water"),
                CategoryDefinition.FromFullName("house:mortgage"),
                CategoryDefinition.FromFullName("house:small stuff"),
                CategoryDefinition.FromFullName("house:tax"),
                CategoryDefinition.FromFullName("house:CV"),
                CategoryDefinition.FromFullName("house:repair"),
                CategoryDefinition.FromFullName("house:kitchen"),
                CategoryDefinition.FromFullName("house:energy", [-145, -159]),
                CategoryDefinition.FromFullName("house:AON", [-45, -6]),
                CategoryDefinition.FromFullName("hobby:painting"),
                CategoryDefinition.FromFullName("hygiene:haircut"),
                CategoryDefinition.FromFullName("hygiene:drogist"),
                CategoryDefinition.FromFullName("sport:waterpolo"),
                CategoryDefinition.FromFullName("sport:pilates"),
                CategoryDefinition.FromFullName("sport:basicfit"),
                CategoryDefinition.FromFullName("sport:accessories"),
                CategoryDefinition.FromFullName("passat:tax"),
                CategoryDefinition.FromFullName("passat:AON", [-56]),
                CategoryDefinition.FromFullName("peugeot:tax"),
                CategoryDefinition.FromFullName("peugeot:AON", [-54]),
                CategoryDefinition.FromFullName("child:laptop"),
                CategoryDefinition.FromFullName("present"),
                CategoryDefinition.FromFullName("Kancelyaria"),
                CategoryDefinition.FromFullName("clothes"),
                CategoryDefinition.FromFullName("clothes:jewellery"),
                CategoryDefinition.FromFullName("travel:trein"),
                CategoryDefinition.FromFullName("bank:rabototaal pakket", [-6, 0]),
                CategoryDefinition.FromFullName("fiets:InShared", [-9]),
                CategoryDefinition.FromFullName("phone:tele2", [-14, -17]),
                CategoryDefinition.FromFullName("phone:online", [-51, -38]),
                CategoryDefinition.FromFullName("phone:simple", [-5, -10]),
                CategoryDefinition.FromFullName("phone:odido", [-14])
            ]
        };

        void AddCompany(
            string canonicalName,
            string category,
            string[] aliases,
            string[]? kentekens = null,
            string[]? conflictCandidates = null,
            string? notes = null)
        {
            store.Companies.Add(new CompanyProfile
            {
                CanonicalName = canonicalName,
                NormalizedName = normalizer.Normalize(canonicalName),
                AssignedCategory = category,
                Aliases = aliases.Distinct(StringComparer.Ordinal).ToList(),
                KentekenPrefixes = kentekens?.ToList() ?? [],
                ConflictCandidates = conflictCandidates?.ToList() ?? [],
                Notes = notes ?? "Imported from original C converter"
            });
        }

        // food:supermarket
        AddCompany("Sligro", "food:supermarket", ["Sligro ZB 5040"]);
        AddCompany("Jumbo", "food:supermarket", ["Jumbo Utrecht Merel"]);
        AddCompany("Can Slagerij", "food:supermarket", ["Can Slagerij"]);
        AddCompany("Eindhoven Avantage", "food:supermarket", ["CCV*Eindhoven Avantage", "Eindhoven Avantage"]);
        AddCompany("Albert Heijn", "food:supermarket",
        [
            "Albert Heijn",
            "ALBERT HEIJN 1661",
            "AH Eindhoven 8563",
            "ALBERT HEIJN 1208",
            "AH Leenderweg",
            "Albert Heijn 1626",
            "ALBERT HEIJN 2204",
            "ALBERT HEIJN 2202",
            "Albert Heijn 4055",
            "Albert Heijn 1053",
            "ALBERT HEIJN 1394"
        ]);
        AddCompany("Lidl", "food:supermarket", ["lidl.nl via Rabo Smart Pay", "Lidl 609 Eindhoven"]);
        AddCompany("Hanos", "food:supermarket", ["Hanos Eindhoven BV"]);
        AddCompany("Supermarkt Nostalgie", "food:supermarket", ["Supermarkt Nostalgie"]);
        AddCompany("Holland & Barrett", "food:supermarket", ["Holland & Barrett"]);
        AddCompany("Simon Levelt", "food:supermarket", ["Simon Levelt Eindhoven", "Simon Levelt BV via Stichting Mollie Payments"]);
        AddCompany("Gall & Gall", "food:supermarket", ["Gall Gall", "Gall & Gall 7006", "Gall & Gall 6408"]);

        // house:water
        AddCompany("Brabant Water", "house:water", ["BRABANT WATER NV", "Brabant Water N.V."]);

        // hobby:painting
        AddCompany("Polishchuk", "hobby:painting", ["Polishchuk via Tikkie"]);

        // hygiene:haircut
        AddCompany("Haarmode Rob-Heezerweg", "hygiene:haircut", ["Haarmode Rob-Heezerweg"]);

        // house:mortgage
        AddCompany("Ontvangsten Hypotheekgelden", "house:mortgage", ["ONTVANGSTEN HYPOTHEEKGEL", "ONTV HYPOTHEEKGELDEN"]);

        // sport:waterpolo
        AddCompany("Zwem Sportcentrum Eikenburg", "sport:waterpolo", ["ZWEM SPORTCENTRUM EIKENB"]);
        AddCompany("P.S.V. Zwemsporten", "sport:waterpolo", ["P.S.V. Zwemsporten"]);

        // sport:pilates
        AddCompany("Essenz Pilates", "sport:pilates", ["Essenz Pilates via Stichting Mollie Payments"]);

        // food:cantine
        AddCompany("ASML", "food:cantine", ["ASML"]);
        AddCompany("Rabobank 3572", "food:cantine", ["Rabobank 3572", "RABOBANK 3572"],
            notes: "Imported from original C converter (workplace cantine; distinct from Rabobank bank fees)");
        AddCompany("AH to go ASML", "food:cantine", ["AH to go ASML 5513"],
            notes: "Imported from original C converter (workplace cantine; distinct from Albert Heijn supermarkets)");
        AddCompany("ASML To Go", "food:cantine", ["ASML To Go"]);
        AddCompany("ASML Plaza Albron", "food:cantine", ["ASML plaza 6-Albron", "ASML Plaza - Albron"]);
        AddCompany("Flight Forum 840", "food:cantine", ["Flight Forum 840"]);
        AddCompany("NYX VendingWork", "food:cantine", ["NYX*VendingWork"]);

        // house:small stuff
        AddCompany("Action", "house:small stuff", ["Action 1247", "Action 1282", "Action 1111"]);
        AddCompany("Amazon", "house:small stuff", ["Amazon EU SARL", "Amazon Payments Europe SCA"]);
        AddCompany("bol.com", "house:small stuff", ["bol.com"]);
        AddCompany("TK Maxx", "house:small stuff", ["TK Maxx"]);

        // house:tax
        AddCompany("Gemeente Eindhoven Belastingen", "house:tax", ["Gemeente Eindhoven Belastingen"]);

        // passat:tax (kenteken prefix)
        AddCompany("Passat (26-SVH-3)", "passat:tax", ["26-SVH-3"], kentekens: ["26-SVH-3"]);

        // child:laptop
        AddCompany("The Rent Company", "child:laptop", ["The Rent Company via Mollie", "THE RENT COMPANY BV"]);

        // peugeot:tax (kenteken prefix)
        AddCompany("Peugeot (Z-652-PD)", "peugeot:tax", ["Z-652-PD"], kentekens: ["Z-652-PD"]);

        // house:CV
        AddCompany("Abel", "house:CV", ["ABEL EN CO", "ABEL SERVICE BV"]);

        // house:repair
        AddCompany("Praxis", "house:repair", ["Praxis", "BCK*PRAXIS EINDHOVEN", "BCK*Praxis 322 Eindhov", "BCK*Praxis 2018 Eindho"]);

        // present
        AddCompany("Bloemenhuis Bouman", "present", ["Bloemenhuis Bouman"]);
        AddCompany("Corona Bloemen & Dier", "present", ["Corona Bloemen & Dier"]);
        AddCompany("V.O.F. Liebregts", "present", ["V.O.F. Liebregts"]);
        AddCompany("Intertoys", "present", ["Intertoys BV via Worldline NV/SA"]);

        // Kancelyaria
        AddCompany("Firma van Grinsven", "Kancelyaria", ["CCV*Firma van Grinsven"]);
        AddCompany("Bruna", "Kancelyaria", ["BrunaPostkantoorLee", "Bruna"]);

        // house:kitchen
        AddCompany("Blokker", "house:kitchen", ["BLOKKER149 EINDHOVEN EINDHOVEN", "BLOKKER047 EINDHOVEN EINDHOVEN", "BCK*BLOKKER0047EINDHOV"]);

        // sport:basicfit
        AddCompany("Basic-Fit", "sport:basicfit", ["Basic Fit Nederland B.V."]);

        // clothes:jewellery
        AddCompany("Juwelier Goldtime", "clothes:jewellery", ["CCV*Juwelier Goldtime"]);

        // travel:trein
        AddCompany("NS Reizigers", "travel:trein", ["NS Reizigers B.V."]);

        // sport:accessories
        AddCompany("Decathlon", "sport:accessories", ["BCK*Decathlon Benelux"]);

        // bank:rabototaal pakket (amount rule [-6, 0])
        AddCompany("Rabobank", "bank:rabototaal pakket", ["Rabobank", "Kosten (Extra) Rabocard"],
            notes: "Original C matched amount strings \"-6\" or \"-0\"; truncating towards zero maps -0.xx to 0.");

        // fiets:InShared (amount rule [-9])
        AddCompany("InShared", "fiets:InShared", ["InShared Nederland B.V."]);

        // hygiene:drogist
        AddCompany("Kruidvat", "hygiene:drogist", ["Kruidvat", "Kruidvat 6173", "Kruidvat 7606", "KRUIDVAT 6384", "Kruidvat 1171"]);
        AddCompany("Rituals", "hygiene:drogist", ["RitualsCosmetics"]);
        AddCompany("Douglas", "hygiene:drogist", ["Douglas", "Parfumerie Douglas Nederland B.V."]);
        AddCompany("Etos", "hygiene:drogist", ["ETOS 7901", "Etos B.V.", "Etos tongelresestraat"]);
        AddCompany("ICI Paris XL", "hygiene:drogist", ["ICI Paris XL Nederland"]);
        AddCompany("Puur Huid", "hygiene:drogist", ["Puur Huid B.V."]);
        AddCompany("Nederlandse Drogisterij Service", "hygiene:drogist", ["Nederlandse Drogisterij Service B.V via Stichting Mollie Payments"]);

        // clothes
        AddCompany("Bever", "clothes", ["Bever", "Bever B.V via Worldline Fin. Services EU"]);
        AddCompany("de Bijenkorf", "clothes", ["Bijenkorf", "de Bijenkorf"]);
        AddCompany("Livera", "clothes", ["Livera", "Livera B.V."]);
        AddCompany("Zalando", "clothes", ["Zalando Payments GmbH"]);
        AddCompany("vof Smitje", "clothes", ["vof Smitje"]);
        AddCompany("Eindhovense Schoen", "clothes", ["CCV*Eindhovense Schoen"]);
        AddCompany("Cristal Cleaning", "clothes", ["CCV*CRISTAL CLEANING E"]);
        AddCompany("Jeans Centre", "clothes", ["Jeans Centre"]);
        AddCompany("Nelson", "clothes", ["258 NELSON EINHOVEN"]);
        AddCompany("H&M", "clothes", ["NL0143 - H&M"]);
        AddCompany("Bershka", "clothes", ["Bershka Utrecht 11909"]);
        AddCompany("Mango", "clothes", ["MANGO UTRECHT H.Cath."]);
        AddCompany("Ralph Lauren", "clothes", ["Ralph Lauren Europe Sarl"]);
        AddCompany("Weekday", "clothes", ["NL0655 - Weekday"]);
        AddCompany("Claudia Strater", "clothes", ["Claudia Strater via MultiSafepay"]);

        // phone:tele2 (amount rule [-14, -17])
        AddCompany("TELE2", "phone:tele2", ["TELE2"],
            notes: "Original C matched -14.38 and -17.47; integer amount rule stores [-14, -17].");

        // phone:online (amount rule [-51, -38])
        AddCompany("Online.nl", "phone:online", ["Online.nl"]);

        // house:energy (amount rule [-145, -159])
        AddCompany("Vandebron Energie", "house:energy", ["Vandebron Energie B.V."]);
        AddCompany("Greenchoice", "house:energy", ["GREENCHOICE"]);

        // phone:simple (amount rule [-5, -10])
        AddCompany("Simpel", "phone:simple", ["Simpel"]);

        // phone:odido (amount rule [-14])
        AddCompany("Odido", "phone:odido", ["ODIDO NETHERLANDS B.V."]);

        // Conflicting historical mapping from C code: OpGroen mapped to 3 categories by amount
        AddCompany(
            "OpGroen (AON)",
            CategoryDefinition.UnknownCategoryName,
            ["OpGroen (VH AON) / KNMV", "OPGROEN VH AON MEEUS"],
            conflictCandidates: ["house:AON", "passat:AON", "peugeot:AON"],
            notes: "Original C mapped OpGroen to house:AON (-45, -6), passat:AON (-56), and peugeot:AON (-54). Please choose a category to resolve this conflict.");

        return store;
    }
}
