using System.Collections.Specialized;
using System.Runtime.InteropServices;
using DsmAccess.Core.FileStation;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// A clipboard held by another program is reported in words, never as an unhandled
/// exception, as "There is nothing to copy." or as "no files". The real clipboard is never touched: copy functions and readers are fakes that
/// throw what WinForms throws (an <see cref="ExternalException"/> with CLIPBRD_E_CANT_OPEN) or return what it returned on the desktop.
/// </summary>
public sealed class BusyClipboardTests
{
    private static ExternalException HeldByAnotherProgram() => new("busy", PlainClipboard.CantOpen);

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Copy_address_in_the_create_link_window_reports_a_busy_clipboard_instead_of_throwing(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            var (_, transport) = AdminWriteFixture.Setup();
            using var form = new ShareCreateForm(
                new FileStationService(transport), new FileStationItem("a.txt", "/docs/a.txt", false, 1, null), () => new DateTime(2026, 11, 21));
            _ = form.Handle;

            // The window copies through PlainClipboard (busy-aware), not Clipboard.SetText (which threw into the .NET exception dialog).
            Assert.Equal(typeof(PlainClipboard), form.CopyText.Method.DeclaringType);
            Assert.Equal(nameof(PlainClipboard.Copy), form.CopyText.Method.Name);

            form.UrlBox.Text = "https://example.invalid/s/L9";
            string? copied = null;
            form.CopyText = text =>
            {
                copied = text;
                return SecretCopyResult.Copied;
            };
            form.CopyUrl();
            Assert.Equal("https://example.invalid/s/L9", copied);
            Assert.Equal(Strings.ShareCopied, form.Status.Text);

            form.CopyText = text => PlainClipboard.Copy(text, _ => throw HeldByAnotherProgram());
            form.CopyUrl();
            Assert.Equal(Strings.ClipboardBusy, form.Status.Text); // no longer the earlier "copied"

            form.CopyText = text => PlainClipboard.Copy(text, _ => throw new ExternalException("other", unchecked((int)0x80004005)));
            form.CopyUrl();
            Assert.Equal(Strings.ClipboardFailed, form.Status.Text);
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void Copy_output_in_the_terminal_names_a_busy_clipboard_instead_of_saying_there_is_nothing_to_copy(string language)
    {
        NavigationRig.InLanguage(language, () =>
        {
            Assert.Equal(Strings.CtTermCopied, ContainerTerminalForm.CopyOutcomeText(SecretCopyResult.Copied));
            var busy = ContainerTerminalForm.CopyOutcomeText(PlainClipboard.Copy("output", _ => throw HeldByAnotherProgram()));
            Assert.Equal(Strings.ClipboardBusy, busy);
            Assert.NotEqual(Strings.CtTermNothingToCopy, busy);
            Assert.Equal(Strings.ClipboardFailed, ContainerTerminalForm.CopyOutcomeText(SecretCopyResult.Failed));
        });
    }

    [Fact]
    public void Paste_files_from_windows_tells_files_empty_busy_and_listed_but_unreadable_apart()
    {
        var one = new StringCollection { @"C:\dane\a.txt" };

        var files = WindowsFileClipboard.Read(() => true, () => one);
        Assert.Equal(FileClipboardState.Files, files.State);
        Assert.Equal([@"C:\dane\a.txt"], files.Paths);

        Assert.Equal(FileClipboardState.Empty, WindowsFileClipboard.Read(() => false, () => throw new InvalidOperationException("not read without files")).State);
        Assert.Equal(FileClipboardState.Busy, WindowsFileClipboard.Read(() => throw HeldByAnotherProgram(), () => one).State);
        Assert.Equal(FileClipboardState.Busy, WindowsFileClipboard.Read(() => true, () => throw HeldByAnotherProgram()).State);

        // Measured on the desktop with .NET 10.0.15 after one successful paste: files listed, none given, no exception.
        var unreadable = WindowsFileClipboard.Read(() => true, () => []);
        Assert.Equal(FileClipboardState.Unreadable, unreadable.State);
        Assert.Empty(unreadable.Paths);
        Assert.Equal(FileClipboardState.Unreadable, WindowsFileClipboard.Read(() => true, () => null).State);
        Assert.Equal(FileClipboardState.Unreadable, WindowsFileClipboard.Read(() => true, () => [string.Empty]).State);
    }

    [Theory]
    [InlineData("pl", "Nic nie wysłano")]
    [InlineData("en", "Nothing was sent")]
    public void The_unreadable_file_clipboard_text_says_that_nothing_was_sent_and_differs_from_no_files(string language, string nothingSent)
    {
        NavigationRig.InLanguage(language, () =>
        {
            Assert.Contains(nothingSent, Strings.FsClipboardUnreadable, StringComparison.Ordinal);
            Assert.NotEqual(Strings.FsClipboardEmpty, Strings.FsClipboardUnreadable);
            Assert.NotEqual(Strings.FsClipboardBusy, Strings.FsClipboardUnreadable);
        });
    }
}
