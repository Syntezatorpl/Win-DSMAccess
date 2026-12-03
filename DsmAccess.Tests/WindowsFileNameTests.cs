using System.Text;
using DsmAccess.Core.Transfer;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// A name PROPOSED from NAS data is made safe for Windows; a destination the USER chose is judged and never
/// adjusted. The two are tested separately on purpose.
/// </summary>
public sealed class WindowsFileNameTests
{
    // ---------------------------------------------------------------- suggestions

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("con.txt", "_con.txt")]
    [InlineData("NUL.tar.gz", "_NUL.tar.gz")]
    [InlineData("Prn", "_Prn")]
    [InlineData("aux.log", "_aux.log")]
    [InlineData("COM1", "_COM1")]
    [InlineData("lpt9.log", "_lpt9.log")]
    [InlineData("COM0", "_COM0")]
    [InlineData("COM¹.txt", "_COM¹.txt")]
    [InlineData("LPT³", "_LPT³")]
    [InlineData("CONIN$", "_CONIN$")]
    [InlineData("CON .txt", "_CON .txt")]
    [InlineData("COM10.txt", "COM10.txt")]
    [InlineData("console.txt", "console.txt")]
    [InlineData("nullable", "nullable")]
    [InlineData("my.con", "my.con")]
    public void A_proposal_never_names_a_device(string nasName, string expected)
    {
        Assert.Equal(expected, WindowsFileNames.Suggest(nasName));
    }

    [Theory]
    [InlineData("report.", "report")]
    [InlineData("report. . ", "report")]
    [InlineData("  spaced name.txt  ", "spaced name.txt")]
    [InlineData("a:b", "a_b")]
    [InlineData("a?b*c", "a_b_c")]
    [InlineData("a<b>c|d\"e", "a_b_c_d_e")]
    [InlineData("dir\\file", "dir_file")]
    [InlineData("dir/file", "dir_file")]
    [InlineData("tab\tname", "tab_name")]
    [InlineData("bell\u0007name", "bell_name")]
    [InlineData("del\u007fname", "del_name")]
    [InlineData(".gitignore", ".gitignore")]
    [InlineData("a.b.c", "a.b.c")]
    public void A_proposal_has_no_forbidden_characters_and_no_trailing_dot_or_space(string nasName, string expected)
    {
        Assert.Equal(expected, WindowsFileNames.Suggest(nasName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("...")]
    [InlineData(" . . ")]
    public void A_name_with_nothing_left_becomes_the_fallback(string? nasName)
    {
        Assert.Equal("download", WindowsFileNames.Suggest(nasName));
        Assert.Equal("plik", WindowsFileNames.Suggest(nasName, "plik"));
        Assert.Equal("_CON", WindowsFileNames.Suggest(nasName, "CON")); // the fallback obeys the same rules
    }

    [Fact]
    public void Unicode_names_are_kept_and_decomposed_text_is_normalised()
    {
        Assert.Equal("zażółć gęślą jaźń.txt", WindowsFileNames.Suggest("zażółć gęślą jaźń.txt"));
        Assert.Equal("日本語のファイル.bin", WindowsFileNames.Suggest("日本語のファイル.bin"));
        Assert.Equal("smile 😀.txt", WindowsFileNames.Suggest("smile 😀.txt")); // the surrogate pair stays whole
        Assert.Equal("\u00e9t\u00e9.txt", WindowsFileNames.Suggest("e\u0301te\u0301.txt")); // decomposed (macOS style) becomes NFC
    }

    [Fact]
    public void An_unpaired_surrogate_and_bidirectional_overrides_are_replaced()
    {
        Assert.Equal("a_b", WindowsFileNames.Suggest("a\uD800b"));
        Assert.Equal("a_b", WindowsFileNames.Suggest("a\uDC00b"));
        // U+202E would display "invoice\u202Efdp.exe" as "invoiceexe.pdf".
        Assert.Equal("invoice_fdp.exe", WindowsFileNames.Suggest("invoice\u202Efdp.exe"));
        Assert.Equal("a_b_c", WindowsFileNames.Suggest("a\u2066b\u2069c"));
    }

    [Fact]
    public void A_long_name_is_cut_at_a_character_boundary_and_keeps_its_extension()
    {
        var longAscii = WindowsFileNames.Suggest(new string('a', 300) + ".pdf");
        Assert.Equal(WindowsFileNames.MaxSuggestedLength, longAscii.Length);
        Assert.EndsWith(".pdf", longAscii);

        var emoji = string.Concat(Enumerable.Repeat("😀", 300)) + ".txt";
        var cut = WindowsFileNames.Suggest(emoji);
        Assert.True(cut.Length <= WindowsFileNames.MaxSuggestedLength);
        Assert.EndsWith(".txt", cut);
        _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetBytes(cut); // throws on a split surrogate pair

        // "x" with two combining marks has no precomposed form, so each character stays 3 UTF-16 units; the cut falls between characters.
        var combining = string.Concat(Enumerable.Repeat("x\u0301\u0302", 120)) + ".txt";
        var cutCombining = WindowsFileNames.Suggest(combining);
        Assert.EndsWith(".txt", cutCombining);
        var stem = cutCombining[..^4];
        Assert.True(cutCombining.Length <= WindowsFileNames.MaxSuggestedLength);
        Assert.Equal(0, stem.Length % 3);
        Assert.Equal(stem, string.Concat(Enumerable.Repeat("x\u0301\u0302", stem.Length / 3)));
    }

    [Fact]
    public void Every_proposal_is_a_valid_destination_name()
    {
        string[] hostile =
        [
            "CON", "nul.txt", "COM9", "a:b", "x.", "x ", "...", "<>|?*", "\u202Eevil.exe", "e\u0301", "😀", new string('x', 500), "LPT¹.", "CONOUT$ ", "a\\..\\b",
            "\uD800", "?", "\"", " ", "con. ", "AUX.", "..\\..\\windows\\system32",
        ];
        var folder = TestPaths.NewTempDirectory();
        try
        {
            foreach (var name in hostile)
            {
                var suggested = WindowsFileNames.Suggest(name);

                Assert.NotEmpty(suggested);
                Assert.True(suggested.Length <= WindowsFileNames.MaxSuggestedLength, name);
                Assert.False(WindowsFileNames.IsReservedDeviceName(suggested), name);
                Assert.DoesNotContain(suggested, WindowsFileNames.IsForbiddenInName);
                Assert.True(DestinationPath.Check(Path.Combine(folder, suggested)).IsValid, $"{name} -> {suggested}");
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Suggesting_is_deterministic_and_idempotent()
    {
        foreach (var name in new[] { "CON.txt", "a:b?.", "e\u0301", new string('z', 400) + ".bin" })
        {
            var once = WindowsFileNames.Suggest(name);
            Assert.Equal(once, WindowsFileNames.Suggest(name));
            Assert.Equal(once, WindowsFileNames.Suggest(once));
        }
    }

    [Fact]
    public void Names_that_differ_only_in_case_collide_as_windows_sees_them()
    {
        // a:b and a?b both propose "a_b": a caller that proposes several names for one folder must not assume the proposals differ.
        Assert.Equal(WindowsFileNames.Suggest("a:b"), WindowsFileNames.Suggest("a?b"));
        Assert.Equal(DestinationRegistry.KeyOf(@"C:\x\Report.TXT"), DestinationRegistry.KeyOf(@"c:\X\report.txt"));
        Assert.NotEqual(DestinationRegistry.KeyOf(@"C:\x\a.txt"), DestinationRegistry.KeyOf(@"C:\x\b.txt"));
    }

    // ---------------------------------------------------------------- explicit destinations

    [Theory]
    [InlineData(@"C:\Users\Test\report.bin")]
    [InlineData(@"C:\Users\Test\ŻÓŁW 日本語 😀.txt")]
    [InlineData(@"C:/Users/Test/slashes.txt")]
    [InlineData(@"C:\Users\Test\..\Other\up.txt")]
    [InlineData(@"C:\Users\Test\.gitignore")]
    [InlineData(@"C:\Users\Test\COM10.txt")]
    [InlineData(@"C:\Users\Test\a.b.c")]
    [InlineData(@"C:\Users\Test\console")]
    [InlineData(@"\\server\share\dir\file.txt")]
    [InlineData(@"\\?\C:\Users\Test\long.txt")]
    [InlineData(@"\\?\UNC\server\share\file.txt")]
    [InlineData("relative.txt")]
    [InlineData(@"sub\relative.txt")]
    public void A_destination_that_windows_keeps_as_typed_is_accepted(string path)
    {
        Assert.True(DestinationPath.Check(path).IsValid, path);
    }

    [Theory]
    [InlineData(null, DestinationProblem.Empty)]
    [InlineData("", DestinationProblem.Empty)]
    [InlineData("   ", DestinationProblem.Empty)]
    [InlineData(@"C:\Users\Test\", DestinationProblem.NoFileName)]
    [InlineData(@"C:\Users\Test\..", DestinationProblem.NoFileName)]
    [InlineData(@"C:\", DestinationProblem.NoFileName)]
    [InlineData(@"\\server\share", DestinationProblem.NoFileName)]
    [InlineData(@"C:\Users\Test\CON", DestinationProblem.ReservedName)]
    [InlineData(@"C:\Users\Test\nul.txt", DestinationProblem.ReservedName)]
    [InlineData(@"C:\Users\Test\COM1.log", DestinationProblem.ReservedName)]
    [InlineData(@"C:\Users\Test\LPT¹", DestinationProblem.ReservedName)]
    [InlineData(@"C:\CON\file.txt", DestinationProblem.ReservedName)]
    [InlineData(@"C:\Users\Test\report.txt.", DestinationProblem.TrailingDotOrSpace)]
    [InlineData(@"C:\Users\Test\report.txt ", DestinationProblem.TrailingDotOrSpace)]
    [InlineData(@"C:\Users\Test \report.txt", DestinationProblem.TrailingDotOrSpace)]
    [InlineData(@"C:\Users\Test\report.txt:stream", DestinationProblem.InvalidCharacter)]
    [InlineData(@"C:\Users\Test\a<b.txt", DestinationProblem.InvalidCharacter)]
    [InlineData(@"C:\Users\Test\a?b.txt", DestinationProblem.InvalidCharacter)]
    [InlineData("C:\\Users\\Test\\a\"b.txt", DestinationProblem.InvalidCharacter)]
    [InlineData("C:\\Users\\Test\\a\tb.txt", DestinationProblem.InvalidCharacter)]
    [InlineData("C:file.txt", DestinationProblem.InvalidCharacter)]
    [InlineData(@"\\.\COM1", DestinationProblem.DeviceNamespace)]
    [InlineData(@"\\.\C:\file.txt", DestinationProblem.DeviceNamespace)]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume1\file.txt", DestinationProblem.DeviceNamespace)]
    [InlineData(@"\\?\Volume{01234567-89ab-cdef-0123-456789abcdef}\file.txt", DestinationProblem.DeviceNamespace)]
    public void A_destination_that_windows_would_change_or_misread_is_refused_with_its_reason(string? path, DestinationProblem expected)
    {
        var check = DestinationPath.Check(path);

        Assert.Equal(expected, check.Problem);
        var ex = Assert.Throws<InvalidDestinationException>(() => DestinationPath.Require(path));
        Assert.Equal(expected, ex.Problem);
    }

    [Fact]
    public void An_overlong_name_and_an_overlong_path_are_refused()
    {
        var name = new string('n', 256);
        var tooLongName = DestinationPath.Check(@"C:\Users\Test\" + name + ".txt");
        Assert.Equal(DestinationProblem.NameTooLong, tooLongName.Problem);
        Assert.Equal(name + ".txt", tooLongName.Component);

        var deep = @"C:\" + string.Join('\\', Enumerable.Repeat(new string('d', 250), 130)) + @"\file.txt";
        Assert.Equal(DestinationProblem.PathTooLong, DestinationPath.Check(deep).Problem);

        Assert.True(DestinationPath.Check(@"C:\Users\Test\" + new string('n', 255)).IsValid); // exactly the NTFS limit is fine
    }

    [Fact]
    public void An_existing_folder_is_not_a_destination()
    {
        var folder = TestPaths.NewTempDirectory();
        try
        {
            Assert.Equal(DestinationProblem.IsDirectory, DestinationPath.Check(folder).Problem);
            Assert.True(DestinationPath.Check(Path.Combine(folder, "new.txt")).IsValid);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void An_accepted_destination_is_returned_exactly_as_typed_only_made_absolute()
    {
        // NFD spelling, mixed case and an inner dot segment: nothing is normalised or lower-cased, a typed name is never rewritten.
        var typed = @"C:\Users\Test\Sub\..\Re" + "e\u0301" + "port.TXT";

        Assert.Equal(@"C:\Users\Test\Re" + "e\u0301" + "port.TXT", DestinationPath.Require(typed));
    }

    [Fact]
    public async Task A_refused_destination_creates_nothing()
    {
        var folder = TestPaths.NewTempDirectory();
        try
        {
            using var source = new MemoryStream("data"u8.ToArray());
            var typed = Path.Combine(folder, "newdir", "report.txt.");

            var ex = await Assert.ThrowsAsync<InvalidDestinationException>(() => AtomicFileDownloader.DownloadAsync(source, typed));

            Assert.Equal(DestinationProblem.TrailingDotOrSpace, ex.Problem);
            Assert.Empty(Directory.GetFileSystemEntries(folder));
            Assert.False(DestinationRegistry.IsReserved(typed.TrimEnd('.')));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
