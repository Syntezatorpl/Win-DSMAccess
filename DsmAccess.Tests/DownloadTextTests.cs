using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>The string table's language is process-wide; test classes that switch it share this collection so they never overlap.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StringsLanguageCollection
{
    public const string Name = "StringsLanguage";
}

/// <summary>
/// Every message of the local side of a download exists in natural Polish and English, names what happened and what was (not)
/// changed, and never shows the English diagnostic text of an exception to a Polish user. Built from exceptions as the core raises them;
/// no window is created.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class DownloadTextTests
{
    private static (string Pl, string En) Both(Func<string> text)
    {
        try
        {
            Strings.SetLanguage("pl");
            var pl = text();
            Strings.SetLanguage("en");
            return (pl, text());
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    private static void AssertBothLanguages(Exception ex, params string[] mustContain)
    {
        var (pl, en) = Both(() => FileStationForm.ErrorText(ex));
        Assert.NotEqual(pl, en);
        Assert.False(string.IsNullOrWhiteSpace(pl));
        Assert.False(string.IsNullOrWhiteSpace(en));
        Assert.DoesNotContain(ex.Message, pl); // the English diagnostic is not shown to a Polish user
        foreach (var part in mustContain)
        {
            Assert.Contains(part, pl);
            Assert.Contains(part, en);
        }
    }

    [Theory]
    [InlineData(DestinationProblem.Empty)]
    [InlineData(DestinationProblem.NoFileName)]
    [InlineData(DestinationProblem.DeviceNamespace)]
    [InlineData(DestinationProblem.InvalidCharacter)]
    [InlineData(DestinationProblem.TrailingDotOrSpace)]
    [InlineData(DestinationProblem.ReservedName)]
    [InlineData(DestinationProblem.NameTooLong)]
    [InlineData(DestinationProblem.PathTooLong)]
    [InlineData(DestinationProblem.IsDirectory)]
    public void Every_refused_destination_is_explained_in_both_languages(DestinationProblem problem)
    {
        var withName = problem is DestinationProblem.InvalidCharacter or DestinationProblem.TrailingDotOrSpace or DestinationProblem.ReservedName or DestinationProblem.NameTooLong;
        var ex = new InvalidDestinationException(problem, withName ? "raport.txt." : null, @"C:\x\raport.txt.");

        AssertBothLanguages(ex, withName ? ["raport.txt."] : []);
    }

    [Fact]
    public void A_refused_trailing_dot_says_that_nothing_was_saved()
    {
        var (pl, en) = Both(() => Strings.DestinationProblemText(DestinationProblem.TrailingDotOrSpace, "raport.txt."));

        Assert.Contains("nic nie zapisano", pl);
        Assert.Contains("nothing was saved", en);
    }

    [Fact]
    public void A_long_name_is_shortened_for_the_message()
    {
        var name = new string('x', 255);

        var (pl, en) = Both(() => Strings.DestinationProblemText(DestinationProblem.NameTooLong, name));

        Assert.True(pl.Length < 200, pl);
        Assert.True(en.Length < 200, en);
        Assert.Contains("…", pl);
    }

    [Fact]
    public void A_busy_destination_names_the_file_and_what_to_do()
    {
        AssertBothLanguages(new DestinationBusyException(@"C:\Downloads\raport.pdf"), @"C:\Downloads\raport.pdf");

        var (pl, en) = Both(() => FileStationForm.ErrorText(new DestinationBusyException(@"C:\Downloads\raport.pdf")));
        Assert.Contains("Poczekaj", pl);
        Assert.Contains("Wait", en);
    }

    [Fact]
    public void An_incomplete_transfer_gives_both_sizes_and_says_the_file_was_not_saved()
    {
        var ex = new TransferIntegrityException("Incomplete transfer: expected 2048 bytes, received 1024.", 2048, 1024);

        var (pl, en) = Both(() => FileStationForm.ErrorText(ex));

        Assert.Contains("2", pl);
        Assert.Contains("1", pl);
        Assert.Contains("nie zapisano", pl);
        Assert.Contains("was not saved", en);
        Assert.DoesNotContain("Incomplete transfer", pl);
    }

    [Fact]
    public void A_verification_failure_without_sizes_keeps_its_own_text()
    {
        var ex = new TransferIntegrityException("hash mismatch");

        Assert.Equal("hash mismatch", FileStationForm.ErrorText(ex));
    }

    [Theory]
    [InlineData(0x80070070, "miejsca", "space")]
    [InlineData(0x80070027, "miejsca", "space")]
    [InlineData(0x80070020, "używany", "in use")]
    [InlineData(0x800700CE, "za długa", "too long")]
    public void Disk_errors_have_their_own_texts(uint hresult, string polish, string english)
    {
        var ex = new IOException("The process cannot access the file.", unchecked((int)hresult));

        var (pl, en) = Both(() => FileStationForm.ErrorText(ex));

        Assert.Contains(polish, pl);
        Assert.Contains(english, en);
        Assert.DoesNotContain("The process cannot", pl);
    }

    [Fact]
    public void Denied_access_is_explained_and_other_io_errors_keep_the_system_text()
    {
        var (pl, en) = Both(() => FileStationForm.ErrorText(new UnauthorizedAccessException("Access to the path is denied.")));
        Assert.Contains("odmówił dostępu", pl);
        Assert.Contains("denied access", en);

        Assert.Equal("Something else.", FileStationForm.ErrorText(new IOException("Something else.", unchecked((int)0x80004005))));
    }

    [Theory]
    [InlineData("page", "stronę", "web page")]
    [InlineData("empty", "pustą", "empty")]
    [InlineData("api-answer", "interfejsu API", "API message")]
    public void An_answer_that_is_not_the_file_is_explained_in_both_languages(string detail, string polish, string english)
    {
        var kind = detail == "api-answer" ? DsmErrorKind.InvalidResponse : DsmErrorKind.UnexpectedDownload;
        var ex = new DsmException(kind, "English diagnostic text.") { Detail = detail };

        var (pl, en) = Both(() => FileStationForm.ErrorText(ex));

        Assert.Contains(polish, pl);
        Assert.Contains(english, en);
        Assert.DoesNotContain("diagnostic", pl);
        Assert.DoesNotContain("diagnostic", en);
    }

    [Fact]
    public void The_sign_in_page_message_tells_the_user_what_to_do()
    {
        var (pl, en) = Both(() => Strings.UnexpectedDownload("page"));

        Assert.Contains("Zaloguj się ponownie", pl);
        Assert.Contains("Sign in again", en);
    }

    [Fact]
    public void The_save_refusal_dialog_and_default_name_exist_in_both_languages()
    {
        var (titlePl, titleEn) = Both(() => Strings.SaveRefusedTitle);
        var (namePl, nameEn) = Both(() => Strings.DownloadDefaultName);

        Assert.NotEqual(titlePl, titleEn);
        Assert.NotEqual(namePl, nameEn);
        Assert.Equal("plik", namePl);
    }
}
