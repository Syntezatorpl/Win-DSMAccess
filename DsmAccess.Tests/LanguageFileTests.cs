using System.Globalization;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// The format of the language files (Languages\&lt;code&gt;.ini, TRANSLATING.md) and of the placeholders in their texts. Pure functions;
/// no window and no process-wide setting.
/// </summary>
public sealed class LanguageFileFormatTests
{
    [Fact]
    public void Parse_ReadsTheMetadataAndTheTextsOfEverySection()
    {
        var file = LanguageFile.Parse(
            "\uFEFF; A comment\r\n[Language]\r\nCode = de\r\nName = Deutsch\r\nCulture=de-DE\r\n\r\n[General]\r\n# Another comment\r\n"
            + "A=  Erster Text  \r\n[Other]\r\nB.C=x=y\r\n");

        Assert.Empty(file.Problems);
        Assert.Equal("de", file.Code);
        Assert.Equal("Deutsch", file.Name);
        Assert.Equal("de-DE", file.Culture);
        Assert.Equal(["A", "B.C"], file.Texts.Keys);
        Assert.Equal("Erster Text", file.Texts["A"]);
        Assert.Equal("x=y", file.Texts["B.C"]);
    }

    [Fact]
    public void Parse_EscapesAndContinuationLines()
    {
        var file = LanguageFile.Parse(string.Join('\n',
            "[Language]",
            "Code=en",
            "Name=English",
            "[Texts]",
            @"Lines=Line one\nLine two",
            @"Spaces=\sat both ends\s",
            @"Path=C:\\Users\\x",
            @"EndsWithBackslash=folder\\",
            @"Joined=first \",
            @"    second \",
            @"    third",
            @"Paragraphs=One:\n\",
            @"  - two",
            "Braces=Text {{literal}} {value}"));

        Assert.Empty(file.Problems);
        Assert.Equal("Line one\r\nLine two", file.Texts["Lines"]);
        Assert.Equal(" at both ends ", file.Texts["Spaces"]);
        Assert.Equal(@"C:\Users\x", file.Texts["Path"]);
        Assert.Equal(@"folder\", file.Texts["EndsWithBackslash"]);
        Assert.Equal("first second third", file.Texts["Joined"]);
        Assert.Equal("One:\r\n- two", file.Texts["Paragraphs"]);
        Assert.Equal("Text {{literal}} {value}", file.Texts["Braces"]); // the braces are the template's, not the file format's
    }

    [Fact]
    public void Parse_SkipsAndReportsLinesItCannotRead()
    {
        var file = LanguageFile.Parse(string.Join('\n',
            "[Language]",           // 1
            "Code=de",              // 2
            "Name=Deutsch",         // 3
            "[General]",            // 4
            "no equals sign",       // 5
            "=no key",              // 6
            "bad key!=x",           // 7
            "A=one",                // 8
            "A=two",                // 9
            @"B=bad \q escape",     // 10
            "[broken",              // 11
            "C=after the broken section")); // 12

        foreach (var line in new[] { 5, 6, 7, 9, 10, 11, 12 })
        {
            Assert.Contains(file.Problems, p => p.StartsWith($"Line {line}:", StringComparison.Ordinal));
        }

        Assert.Equal(7, file.Problems.Count);
        Assert.Equal("one", file.Texts["A"]);
        Assert.Equal(@"bad \q escape", file.Texts["B"]);
        Assert.False(file.Texts.ContainsKey("C"));
    }

    [Fact]
    public void Parse_ReportsAMissingLanguageSection()
    {
        var file = LanguageFile.Parse("[General]\nA=x\n");

        Assert.Null(file.Code);
        Assert.Null(file.Name);
        Assert.Equal(2, file.Problems.Count);
        Assert.Equal("x", file.Texts["A"]);
    }

    [Theory]
    [InlineData("en", true)]
    [InlineData("pl", true)]
    [InlineData("fil", true)]
    [InlineData("pt-BR", true)]
    [InlineData("zh-Hans", true)]
    [InlineData("EN", false)]
    [InlineData("e", false)]
    [InlineData("english", false)]
    [InlineData("en_US", false)]
    [InlineData("../en", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidCode(string? code, bool valid) => Assert.Equal(valid, LanguageFile.IsValidCode(code));

    [Fact]
    public void Format_ReplacesPlaceholdersAsStringInterpolationDoes()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pl-PL");
            var date = new DateTime(2026, 11, 20, 14, 5, 0);

            var text = TextTemplate.Format("{n:N0} | {d:0.0} | {p} | {date:d} | {s} | {nothing} | {other}",
                [("n", 1234567), ("d", 2.25), ("p", 0.5), ("date", date), ("s", "text"), ("nothing", null), ("other", new Uri("https://nas.example:5001/"))]);

            Assert.Equal($"{1234567:N0} | {2.25:0.0} | {0.5} | {date:d} | text |  | https://nas.example:5001/", text);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Format_ValuesCanComeInAnyOrderAndPlaceholdersCanRepeat()
    {
        Assert.Equal("b a b", TextTemplate.Format("{second} {first} {second}", [("first", "a"), ("second", "b")]));
        Assert.Equal("Profile \"x\" deleted.", TextTemplate.Format("Profile \"{name}\" deleted.", [("name", "x"), ("unused", 1)]));
    }

    [Theory]
    [InlineData("{{x}} {y}", "{x} 1")]
    [InlineData("no placeholders", "no placeholders")]
    [InlineData("a {missing} c", "a {missing} c")] // a placeholder without a value stays visible instead of disappearing
    [InlineData("a {y", "a {y")]                    // a template that is not well formed is shown as it is
    [InlineData("a } b {y}", "a } b {y}")]
    [InlineData("{1} {y}", "{1} {y}")]
    public void Format_BracesAndMalformedTemplates(string template, string expected) =>
        Assert.Equal(expected, TextTemplate.Format(template, [("y", 1)]));

    [Fact]
    public void Placeholders_NamesEveryPlaceholderOnce()
    {
        Assert.Equal(["a", "b"], TextTemplate.Placeholders("{a} {b:N0} {a}")!.Order());
        Assert.Empty(TextTemplate.Placeholders("{{a}} and no placeholder")!);
        Assert.Empty(TextTemplate.Placeholders("")!);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("}")]
    [InlineData("{}")]
    [InlineData("{a b}")]
    [InlineData("{1}")]
    [InlineData("{a")]
    [InlineData("text } {a}")]
    public void Placeholders_IsNullForMalformedTemplates(string template) => Assert.Null(TextTemplate.Placeholders(template));
}

/// <summary>
/// The language files of the repository: built into the program, readable without a problem, complete where they must be, and in
/// agreement with the code, which reads every text by its key and passes the values its placeholders name.
/// </summary>
[Collection(StringsLanguageCollection.Name)] // reads the built-in languages; other classes of the collection replace them for a while
public sealed class LanguageFilesTests
{
    private static string RepositoryFolder(string name) => Path.Combine(TextCalls.RepositoryRoot(), "DsmAccess.WinForms", name);

    private static LanguageFile BuiltIn(string code) => LanguageFile.Parse(UiLanguages.BuiltInFiles()[code]);

    [Fact]
    public void EveryFileOfTheRepositoryIsBuiltIntoTheProgram()
    {
        var files = Directory.GetFiles(RepositoryFolder(UiLanguages.FolderName), "*.ini")
            .ToDictionary(p => Path.GetFileNameWithoutExtension(p), File.ReadAllText, StringComparer.Ordinal);
        var builtIn = UiLanguages.BuiltInFiles();

        Assert.Contains("en", files.Keys);
        Assert.Contains("pl", files.Keys);
        Assert.Equal(files.Keys.Order(StringComparer.Ordinal), builtIn.Keys.Order(StringComparer.Ordinal));
        foreach (var (code, content) in files)
        {
            Assert.True(content == builtIn[code], $"{code}.ini differs from the copy built into the program; rebuild it.");
        }
    }

    [Fact]
    public void EveryBuiltInFileReadsWithoutAProblem()
    {
        foreach (var (code, content) in UiLanguages.BuiltInFiles())
        {
            var file = LanguageFile.Parse(content);

            Assert.True(file.Problems.Count == 0, $"{code}.ini:\n" + string.Join('\n', file.Problems));
            Assert.Equal(code, file.Code);
            Assert.False(string.IsNullOrWhiteSpace(file.Name), $"{code}.ini has no Name.");
            var culture = CultureInfo.GetCultureInfo(file.Culture ?? "", predefinedOnly: true);
            Assert.Equal(code.Split('-')[0], culture.TwoLetterISOLanguageName);
        }
    }

    [Fact]
    public void EveryEnglishTextIsUsable()
    {
        var english = BuiltIn(UiLanguages.ReferenceCode);

        Assert.True(english.Texts.Count > 1000);
        var broken = english.Texts
            .Where(p => string.IsNullOrWhiteSpace(p.Value) || TextTemplate.Placeholders(p.Value) is null)
            .Select(p => p.Key)
            .ToList();
        Assert.True(broken.Count == 0, "Empty or with braces that are not well formed: " + string.Join(", ", broken));
    }

    [Fact]
    public void EveryLanguageHasOnlyEnglishKeysWithTheEnglishPlaceholders()
    {
        var english = BuiltIn(UiLanguages.ReferenceCode);
        var placeholders = english.Texts.ToDictionary(p => p.Key, p => TextTemplate.Placeholders(p.Value)!, StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var code in UiLanguages.BuiltInFiles().Keys.Where(c => c != UiLanguages.ReferenceCode))
        {
            foreach (var (key, text) in BuiltIn(code).Texts)
            {
                if (!placeholders.TryGetValue(key, out var expected))
                {
                    problems.Add($"{code}.ini: {key} is not in en.ini.");
                }
                else if (string.IsNullOrWhiteSpace(text))
                {
                    problems.Add($"{code}.ini: {key} is empty.");
                }
                else if (TextTemplate.Placeholders(text) is not { } found || !found.SetEquals(expected))
                {
                    problems.Add($"{code}.ini: {key} must have exactly the placeholders of en.ini: "
                        + string.Join(", ", expected.Order().Select(n => "{" + n + "}")) + ".");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Fact]
    public void PolishHasEveryText()
    {
        var missing = BuiltIn(UiLanguages.ReferenceCode).Texts.Keys.Except(BuiltIn("pl").Texts.Keys).ToList();

        Assert.True(missing.Count == 0, "Missing from pl.ini: " + string.Join(", ", missing));
    }

    [Fact]
    public void TheCodeReadsEveryEnglishTextAndPassesTheValuesItNames()
    {
        var english = BuiltIn(UiLanguages.ReferenceCode);
        var calls = Directory.GetFiles(RepositoryFolder(""), "Strings*.cs").SelectMany(TextCalls.In).ToList();
        var problems = new List<string>();

        Assert.True(calls.Count > 1000, $"Only {calls.Count} texts found in the code.");
        foreach (var call in calls)
        {
            if (!english.Texts.TryGetValue(call.Key, out var text))
            {
                problems.Add($"{call.File}:{call.Line}: {call.Key} is not in en.ini.");
                continue;
            }

            var expected = TextTemplate.Placeholders(text) ?? new HashSet<string>();
            if (call.Names.Distinct().Count() != call.Names.Count || !expected.SetEquals(call.Names))
            {
                problems.Add($"{call.File}:{call.Line}: {call.Key} passes ({string.Join(", ", call.Names)}); en.ini names ({string.Join(", ", expected.Order())}).");
            }
        }

        var used = calls.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(english.Texts.Keys.Where(k => !used.Contains(k)).Select(k => $"en.ini: {k} is not used by the program."));
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Fact]
    public void TheBuiltInLanguagesAreAvailable()
    {
        Assert.Equal(["pl", "en"], UiLanguages.Available.Take(2).Select(l => l.Code));
        Assert.Equal("Polski", UiLanguages.Find("PL")!.Name);
        Assert.Equal("English", UiLanguages.Find("en")!.Name);
        Assert.Equal("pl-PL", UiLanguages.Find("pl")!.Culture.Name);
        Assert.Null(UiLanguages.Find("xx"));
        Assert.Null(UiLanguages.Find(null));
        Assert.Equal(BuiltIn("pl").Texts.Count, UiLanguages.Find("pl")!.Texts.Count);
    }
}

/// <summary>
/// The languages the program offers: the built-in files and those of a Languages folder next to the program, checked against English.
/// Every test reads its own folder in place of the one next to the test program and restores the usual languages afterwards.
/// </summary>
[Collection(StringsLanguageCollection.Name)] // the languages and the string table's language are process-wide
public sealed class UiLanguageLoadingTests
{
    private const string German = """
        ; A partial translation, as a translator tries it out.
        [Language]
        Code=de
        Name= Deutsch
        Culture=de-DE

        [General]
        LoginTitle=DSM Access – Anmeldung
        ProfileDeleted=Profil „{name}“ gelöscht.
        ; Wrong placeholder, empty text, missing placeholder, unknown key: English is shown instead.
        LanguageAuto=Automatisch ({sprache})
        LanguageChanged=
        ProfileDeletedPinFailed=Profil gelöscht.
        NoSuchKey=Etwas
        """;

    private const string Spanish = """
        [Language]
        Code=es
        Name=Español
        Culture=es-ES

        [General]
        LoginTitle=DSM Access – inicio de sesión
        """;

    private static string English(string key) => UiLanguages.Reference.Texts[key];

    private static void With(Action test, params (string FileName, string Content)[] files)
    {
        var folder = TestPaths.NewTempDirectory();
        foreach (var (name, content) in files)
        {
            File.WriteAllText(Path.Combine(folder, name), content);
        }

        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        try
        {
            UiLanguages.UseFolderForTests(folder);
            test();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
            UiLanguages.UseFolderForTests(null);
            Strings.SetLanguage(null);
        }
    }

    [Fact]
    public void AnExtraLanguageFollowsTheBuiltInOnesInTheList() => With(() =>
    {
        Assert.Equal(["pl", "en", "de", "es"], UiLanguages.Available.Select(l => l.Code));
        Assert.Equal(["Auto", "Polski", "English", "Deutsch", "Español"], UiLanguages.ListItems("Auto"));
        Assert.Equal(3, UiLanguages.ListIndex("DE"));
        Assert.Equal(1, UiLanguages.ListIndex("pl"));
        Assert.Equal(0, UiLanguages.ListIndex(AppSettings.LanguageSystem));
        Assert.Equal(0, UiLanguages.ListIndex("fr"));
        Assert.Equal(0, UiLanguages.ListIndex(null));
        Assert.Equal("de", UiLanguages.CodeAt(3));
        Assert.Equal("es", UiLanguages.CodeAt(4));
        Assert.Equal(AppSettings.LanguageSystem, UiLanguages.CodeAt(0));
        Assert.Equal(AppSettings.LanguageSystem, UiLanguages.CodeAt(5));
        Assert.Equal(AppSettings.LanguageSystem, UiLanguages.CodeAt(-1));
    }, ("es.ini", Spanish), ("de.ini", German));

    [Fact]
    public void ATextThatDoesNotMatchEnglishIsShownInEnglish() => With(() =>
    {
        Strings.SetLanguage("de");

        Assert.Equal("de", Strings.Language.Code);
        Assert.Equal("DSM Access – Anmeldung", Strings.LoginTitle);
        Assert.Equal("Profil „x“ gelöscht.", Strings.ProfileDeleted("x"));
        Assert.Equal(English("LanguageAuto"), Strings.LanguageAuto);
        Assert.Equal(English("LanguageChanged"), Strings.LanguageChanged);
        Assert.Equal(TextTemplate.Format(English("ProfileDeletedPinFailed"), [("name", "x")]), Strings.ProfileDeletedPinFailed("x"));
        Assert.Equal(English("ProfileLabel"), Strings.ProfileLabel); // not translated yet
        Assert.Equal(["LoginTitle", "ProfileDeleted"], UiLanguages.Find("de")!.Texts.Keys.Order(StringComparer.Ordinal));
    }, ("de.ini", German));

    [Fact]
    public void AFileThatIsNotALanguageFileOfItsNameIsLeftOut() => With(() =>
    {
        Assert.Equal(["pl", "en"], UiLanguages.Available.Select(l => l.Code));
    },
        ("fr.ini", German),                                           // its Code is de
        ("it.ini", "[General]\nLoginTitle=Accesso\n"),                // no [Language] section
        ("nl.ini", "[Language]\nCode=nl\n[General]\nLoginTitle=x\n"), // no Name
        ("x.ini", "[Language]\nCode=x\nName=X\n"),                    // not a language code
        ("de.txt", German),
        ("de.ini.bak", German));

    [Fact]
    public void AFileForABuiltInLanguageChangesOnlyTheTextsItHas()
    {
        var builtInPolish = LanguageFile.Parse(UiLanguages.BuiltInFiles()["pl"]).Texts;
        var builtInEnglishTitle = UiLanguages.Reference.Texts["LoginTitle"];

        With(() =>
        {
            var polish = UiLanguages.Find("pl")!;
            Assert.Equal("Inny tytuł", polish.Texts["LoginTitle"]);
            Assert.Equal(builtInPolish["ProfileDeleted"], polish.Texts["ProfileDeleted"]); // the broken text does not replace it
            Assert.Equal(builtInPolish.Count, polish.Texts.Count);
            Assert.Equal("Polski (test)", polish.Name);
            Assert.EndsWith("pl.ini", polish.Origin, StringComparison.Ordinal);

            Assert.Equal("Sign in (test)", UiLanguages.Find("en")!.Texts["LoginTitle"]);
            Assert.Equal(builtInEnglishTitle, UiLanguages.Reference.Texts["LoginTitle"]); // the fallback stays the built-in English
            Assert.Equal(["pl", "en"], UiLanguages.Available.Select(l => l.Code));

            Strings.SetLanguage("pl");
            Assert.Equal("Inny tytuł", Strings.LoginTitle);
            Assert.Equal(TextTemplate.Format(builtInPolish["ProfileDeleted"], [("name", "x")]), Strings.ProfileDeleted("x"));
        },
            ("pl.ini", "[Language]\nCode=pl\nName=Polski (test)\nCulture=pl-PL\n[General]\nLoginTitle=Inny tytuł\nProfileDeleted=Usunięto {nazwa}.\n"),
            ("en.ini", "[Language]\nCode=en\nName=English\n[General]\nLoginTitle=Sign in (test)\n"));
    }

    [Fact]
    public void TheDisplayLanguageOfWindowsChoosesTheLanguage() => With(() =>
    {
        Assert.Equal("pl", UiLanguages.ForCulture(CultureInfo.GetCultureInfo("pl-PL")).Code);
        Assert.Equal("en", UiLanguages.ForCulture(CultureInfo.GetCultureInfo("en-GB")).Code);
        Assert.Equal("de", UiLanguages.ForCulture(CultureInfo.GetCultureInfo("de-AT")).Code);
        Assert.Equal("pt-BR", UiLanguages.ForCulture(CultureInfo.GetCultureInfo("pt-BR")).Code);
        Assert.Equal("en", UiLanguages.ForCulture(CultureInfo.GetCultureInfo("pt-PT")).Code);
        Assert.Equal("en", UiLanguages.ForCulture(CultureInfo.GetCultureInfo("fr-FR")).Code);
        Assert.Equal("en", UiLanguages.ForCulture(CultureInfo.InvariantCulture).Code);

        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-CH");
        Strings.SetLanguage(AppSettings.LanguageSystem);
        Assert.Equal("de", Strings.Language.Code);
        Strings.SetLanguage("pt-br");
        Assert.Equal("pt-BR", Strings.Language.Code);
        Assert.Equal("Brasil", Strings.LoginTitle);
    },
        ("de.ini", German),
        ("pt-BR.ini", "[Language]\nCode=pt-BR\nName=Português (Brasil)\nCulture=pt-BR\n[General]\nLoginTitle=Brasil\n"));

    [Fact]
    public void DatesUseTheRegionalFormatWithTheMonthNamesOfTheLanguage() => With(() =>
    {
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        Strings.SetLanguage("de");
        Assert.Equal("de-DE", Strings.DateNamesCulture.Name);
        Strings.SetLanguage("pl");
        Assert.Equal("pl-PL", Strings.DateNamesCulture.Name);

        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-AT");
        Strings.SetLanguage("de");
        Assert.Equal("de-AT", Strings.DateNamesCulture.Name);
    }, ("de.ini", German));
}
