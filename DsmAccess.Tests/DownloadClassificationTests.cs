using System.Security.Cryptography;
using System.Text;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// What a download answer is, decided from its start and never from the declared type alone, with the
/// destination untouched whenever the answer is not the file. Most tests run through <see cref="DsmTransport.DownloadToFileAsync"/>
/// against a fake NAS; the memory-bound checks call the classifier on a counting stream.
/// </summary>
public sealed class DownloadClassificationTests : IDisposable
{
    private readonly DownloadHarness _h = new();

    public void Dispose() => _h.Dispose();

    private const string FailedEnvelope = """{"success":false,"error":{"code":408}}""";
    private const string SignInPage = "<!DOCTYPE html><html><head><title>Sign in</title></head><body><form method=\"post\"><input type=\"text\" name=\"u\"><input type=\"password\" name=\"p\"></form></body></html>";

    private async Task<long> Save(string? mediaType, string body, bool attachment = false, DownloadExpectation? expectation = null)
    {
        using var transport = _h.Answering(mediaType, body, attachment);
        return await transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination, expectation: expectation);
    }

    private async Task<DsmException> SaveFails(string? mediaType, string body, bool attachment = false, DownloadExpectation? expectation = null)
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        using var transport = _h.Answering(mediaType, body, attachment);
        var ex = await Record.ExceptionAsync(() => transport.DownloadToFileAsync(
            DownloadHarness.DownloadApi, "download", null, _h.Destination, expectation: expectation));
        await AssertNothingWritten();
        return Assert.IsType<DsmException>(ex);
    }

    private async Task AssertNothingWritten()
    {
        Assert.Equal("precious", await File.ReadAllTextAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
    }

    // ---------------------------------------------------------------- a DSM error with a misleading type

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/plain")]
    [InlineData("text/html")]
    [InlineData("application/octet-stream")]
    [InlineData(null)]
    public async Task A_dsm_error_envelope_is_an_error_whatever_type_it_is_labelled_with(string? mediaType)
    {
        var ex = await SaveFails(mediaType, FailedEnvelope);

        Assert.Equal(DsmErrorKind.ApiError, ex.Kind);
        Assert.Equal(408, ex.Code);
    }

    [Fact]
    public async Task A_dsm_error_envelope_is_recognised_behind_a_byte_order_mark_and_whitespace()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        var body = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("\r\n  " + FailedEnvelope + "\r\n")).ToArray();
        using var transport = _h.Answering("text/plain", body);

        var ex = await Record.ExceptionAsync(() => transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination));

        Assert.Equal(408, Assert.IsType<DsmException>(ex).Code);
        await AssertNothingWritten();
    }

    [Fact]
    public async Task An_error_envelope_longer_than_the_first_look_is_still_recognised()
    {
        var items = string.Join(",", Enumerable.Range(0, 600).Select(i => $$"""{"code":418,"path":"/shared/folder/item{{i}}"}"""));
        var body = "{\"success\":false,\"error\":{\"code\":1100,\"errors\":[" + items + "]}}";
        Assert.True(Encoding.UTF8.GetByteCount(body) > DownloadClassifier.SniffBytes * 2);

        var ex = await SaveFails("text/plain", body);

        Assert.Equal(DsmErrorKind.ItemOperationFailed, ex.Kind);
        Assert.Equal(600, ex.ItemErrors.Count);
    }

    [Fact]
    public async Task A_mislabelled_session_end_error_ends_the_session_like_any_other_answer()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        using var transport = _h.Answering("text/plain", """{"success":false,"error":{"code":119}}""");
        var ended = new List<int>();
        transport.SessionEnded += (_, e) => ended.Add(e.Code);

        var ex = await Record.ExceptionAsync(() => transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination));

        Assert.Equal(DsmErrorKind.SessionExpired, Assert.IsType<DsmException>(ex).Kind);
        Assert.Equal([119], ended);
        Assert.False(transport.HasSession);
        await AssertNothingWritten();
    }

    [Fact]
    public async Task An_error_envelope_with_extra_properties_is_an_error_only_when_the_nas_calls_the_answer_json()
    {
        // Not a DSM envelope (an extra top-level property): the user's own file when labelled text or sent as an attachment. Labelled
        // JSON without an attachment mark, the envelope essentials are enough (what the old "type contains json" rule accepted).
        const string Body = """{"success":false,"error":{"code":1},"note":"my own report"}""";

        Assert.Equal(Body.Length, await Save("text/plain", Body));
        Assert.Equal(Body, await File.ReadAllTextAsync(_h.Destination));
        Assert.Equal(Body.Length, await Save("application/json", Body, attachment: true));

        var ex = await SaveFails("application/json", Body);
        Assert.Equal(DsmErrorKind.ApiError, ex.Kind);
    }

    // ---------------------------------------------------------------- a user's JSON is a file

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_json_document_labelled_json_is_saved_byte_for_byte(bool attachment)
    {
        const string Document = """{"name":"report","items":[1,2,3],"nested":{"success":"yes","error":null}}""";

        var written = await Save("application/json", Document, attachment);

        Assert.Equal(Document.Length, written);
        Assert.Equal(Document, await File.ReadAllTextAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
    }

    [Theory]
    [InlineData("[1,2,3]")]
    [InlineData("\"just a string\"")]
    [InlineData("""{"description":"success is not the end","success":"maybe"}""")]
    [InlineData("success: true, the build is green")]
    [InlineData("{ this starts with a brace but is not JSON")]
    public async Task Content_that_merely_mentions_success_or_starts_with_a_brace_is_a_file(string body)
    {
        Assert.Equal(body.Length, await Save("application/json", body));
        Assert.Equal(body, await File.ReadAllTextAsync(_h.Destination));
    }

    [Fact]
    public async Task A_json_document_larger_than_the_error_window_is_saved()
    {
        var document = "{\"items\":[" + string.Join(",", Enumerable.Range(0, 600_000)) + "]}";
        Assert.True(document.Length > 3 * 1024 * 1024);

        var written = await Save("application/json", document);

        Assert.Equal(document.Length, written);
        Assert.Equal(document, await File.ReadAllTextAsync(_h.Destination));
    }

    [Fact]
    public async Task A_complete_success_envelope_is_a_file_only_when_the_nas_does_not_call_it_a_json_answer()
    {
        const string Body = """{"success":true,"data":{"a":1}}""";

        // As an attachment, or under another type, it is the user's document.
        Assert.Equal(Body.Length, await Save("application/json", Body, attachment: true));
        Assert.Equal(Body.Length, await Save("text/plain", Body));

        // JSON-labelled and not an attachment: DSM answered the download with an API result instead of the file.
        var ex = await SaveFails("application/json", Body);
        Assert.Equal(DsmErrorKind.InvalidResponse, ex.Kind);
        Assert.Equal("api-answer", ex.Detail);
    }

    [Fact]
    public async Task A_body_larger_than_the_window_is_a_file_even_if_it_has_the_shape_of_an_envelope()
    {
        var body = "{\"success\":true,\"data\":\"" + new string('x', 2 * 1024 * 1024) + "\"}";

        var written = await Save("application/json", body);

        Assert.Equal(body.Length, written);

        // And a failed-envelope-shaped body beyond a smaller window.
        var padded = "{\"success\":false,\"error\":{\"code\":408,\"errors\":{\"message\":\"" + new string('y', 10_000) + "\"}}}";
        using var transport = _h.Answering("text/plain", padded);
        transport.Limits = new DsmResponseLimits { MaxErrorBodyBytes = 4096 };
        Assert.Equal(padded.Length, await transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination));
    }

    // ---------------------------------------------------------------- HTML: a sign-in page versus a real file

    [Theory]
    [InlineData("text/html")]
    [InlineData("application/octet-stream")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public async Task A_sign_in_page_is_not_a_file_whatever_type_it_is_labelled_with(string? mediaType)
    {
        var ex = await SaveFails(mediaType, SignInPage);

        Assert.Equal(DsmErrorKind.UnexpectedDownload, ex.Kind);
        Assert.Equal("page", ex.Detail);
    }

    [Fact]
    public async Task A_redirect_page_is_not_a_file()
    {
        var ex = await SaveFails("text/html", "<html><head><meta http-equiv=\"refresh\" content=\"0; url=http://portal.example/login\"></head><body></body></html>");

        Assert.Equal("page", ex.Detail);
    }

    [Fact]
    public async Task A_real_html_file_is_saved()
    {
        const string Page = "<!DOCTYPE html><html><head><title>Notes</title></head><body><h1>Meeting</h1><p>Agenda</p></body></html>";

        Assert.Equal(Page.Length, await Save("text/html", Page));
        Assert.Equal(Page, await File.ReadAllTextAsync(_h.Destination));
    }

    [Fact]
    public async Task A_html_file_with_a_password_field_is_saved_when_the_nas_sends_it_as_an_attachment()
    {
        Assert.Equal(SignInPage.Length, await Save("text/html", SignInPage, attachment: true));
        Assert.Equal(SignInPage, await File.ReadAllTextAsync(_h.Destination));
    }

    [Fact]
    public async Task An_html_export_may_be_html_but_not_a_sign_in_page()
    {
        const string Table = "<html><body><table><tr><td>2026/11/21</td><td>event</td></tr></table></body></html>";

        Assert.Equal(Table.Length, await Save("text/html", Table, expectation: DownloadExpectation.HtmlExport));

        var ex = await SaveFails("text/html", SignInPage, expectation: DownloadExpectation.HtmlExport);
        Assert.Equal("page", ex.Detail);
    }

    [Fact]
    public async Task A_csv_export_is_never_a_web_page_even_as_an_attachment()
    {
        // 11.4.1: DSM returned HTML for a wrong parameter; a CSV file must not become an HTML page with a .csv name.
        var ex = await SaveFails("text/csv", "<html><body>oops</body></html>", attachment: true, expectation: DownloadExpectation.CsvExport);
        Assert.Equal("page", ex.Detail);

        var csv = "﻿\"Time\",\"Event\"\r\n\"2026/11/21 10:00:00\",\"Login\"\r\n";
        Assert.Equal(Encoding.UTF8.GetByteCount(csv), await Save("text/html", csv, expectation: DownloadExpectation.CsvExport));
    }

    [Fact]
    public async Task An_export_labelled_json_that_is_not_an_envelope_is_refused_and_an_error_envelope_is_reported()
    {
        var json = await SaveFails("application/json", """{"rows":[]}""", expectation: DownloadExpectation.CsvExport);
        Assert.Equal(DsmErrorKind.InvalidResponse, json.Kind);

        var error = await SaveFails("text/plain", FailedEnvelope, expectation: DownloadExpectation.HtmlExport);
        Assert.Equal(DsmErrorKind.ApiError, error.Kind);
    }

    // ---------------------------------------------------------------- empty answers

    [Fact]
    public async Task An_empty_file_is_a_file()
    {
        var written = await Save("application/octet-stream", string.Empty);

        Assert.Equal(0, written);
        Assert.True(File.Exists(_h.Destination));
        Assert.Empty(await File.ReadAllBytesAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
    }

    [Fact]
    public async Task An_empty_generated_export_is_refused_and_keeps_the_earlier_file()
    {
        var ex = await SaveFails("text/csv", string.Empty, expectation: DownloadExpectation.CsvExport);

        Assert.Equal(DsmErrorKind.UnexpectedDownload, ex.Kind);
        Assert.Equal("empty", ex.Detail);
    }

    // ---------------------------------------------------------------- length: known versus unknown

    [Fact]
    public async Task A_body_shorter_than_its_announced_length_is_rejected_and_the_target_is_kept()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        using var transport = _h.Transport(_ => new HttpResponseMessage { Content = new ShapedContent("only ten b"u8.ToArray(), 100) });

        var ex = await Assert.ThrowsAsync<TransferIntegrityException>(
            () => transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination));

        Assert.Equal(100, ex.ExpectedBytes);
        Assert.Equal(10, ex.ReceivedBytes);
        await AssertNothingWritten();
    }

    [Fact]
    public async Task A_body_longer_than_its_announced_length_is_rejected_too()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        using var transport = _h.Transport(_ => new HttpResponseMessage { Content = new ShapedContent("0123456789"u8.ToArray(), 5) });

        await Assert.ThrowsAsync<TransferIntegrityException>(
            () => transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination));

        await AssertNothingWritten();
    }

    [Fact]
    public async Task A_missing_content_length_is_an_unknown_length_and_not_a_check()
    {
        var reports = new List<TransferProgress>();
        using var transport = _h.Transport(_ => new HttpResponseMessage { Content = new ShapedContent("twelve bytes"u8.ToArray(), null) });

        var written = await transport.DownloadToFileAsync(
            DownloadHarness.DownloadApi, "download", null, _h.Destination, new SynchronousProgress<TransferProgress>(reports.Add));

        Assert.Equal(12, written);
        Assert.Equal("twelve bytes", await File.ReadAllTextAsync(_h.Destination));
        Assert.All(reports.SkipLast(1), r => Assert.Null(r.TotalBytes)); // no total is invented while the length is unknown
    }

    // ---------------------------------------------------------------- cancellation

    [Fact]
    public async Task Cancelling_while_the_start_of_the_answer_is_awaited_keeps_the_target()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        using var cts = new CancellationTokenSource();
        using var transport = _h.Transport(_ => new HttpResponseMessage { Content = new StallingContent([]) });

        var download = transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination, cancellationToken: cts.Token);
        await Task.Delay(150);
        await cts.CancelAsync();

        var ex = await Assert.ThrowsAsync<DsmException>(() => download);
        Assert.Equal(DsmErrorKind.Cancelled, ex.Kind);
        await AssertNothingWritten();
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));
    }

    [Fact]
    public async Task Cancelling_after_the_file_started_arriving_removes_the_temporary_file_and_keeps_the_target()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        using var cts = new CancellationTokenSource();
        using var transport = _h.Transport(_ => new HttpResponseMessage { Content = new StallingContent(new byte[64 * 1024]) });

        var download = transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination, cancellationToken: cts.Token);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_h.LeftoverFiles().Length == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        Assert.Single(_h.LeftoverFiles()); // the temporary file exists while the transfer runs
        await cts.CancelAsync();

        var ex = await Assert.ThrowsAsync<DsmException>(() => download);
        Assert.Equal(DsmErrorKind.Cancelled, ex.Kind);
        await AssertNothingWritten();
    }

    // ---------------------------------------------------------------- each endpoint states what it promises

    private DsmTransport Endpoint(string api, int version, string path, Func<RecordedRequest, HttpResponseMessage> responder)
    {
        var nas = new FakeNas();
        nas.Apis[api] = new FakeApi(path, 1, version);
        nas.OnFunc(api, "export", responder);
        nas.OnFunc(api, "download", responder);
        var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return transport;
    }

    [Fact]
    public void A_log_export_format_selects_the_expectation()
    {
        Assert.Same(DownloadExpectation.CsvExport, DownloadExpectation.ForExport("csv"));
        Assert.Same(DownloadExpectation.CsvExport, DownloadExpectation.ForExport("CSV"));
        Assert.Same(DownloadExpectation.HtmlExport, DownloadExpectation.ForExport("html"));
        Assert.Same(DownloadExpectation.UserFile, DownloadExpectation.ForExport("zip"));
        Assert.False(DownloadExpectation.CsvExport.AllowEmpty);
        Assert.True(DownloadExpectation.UserFile.AllowEmpty);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("html")]
    public async Task The_system_log_export_refuses_an_empty_answer_and_a_sign_in_page_and_keeps_the_file(string format)
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        var answers = new Queue<string>(["", SignInPage]);
        using var transport = Endpoint("SYNO.Core.SyslogClient.Log", 1, "entry.cgi", _ => DownloadHarness.Typed("text/plain", answers.Dequeue()));
        var service = new DsmAccess.Core.Administration.AdministrationService(transport);

        var empty = await Assert.ThrowsAsync<DsmException>(() => service.ExportLogAsync("system", format, _h.Destination));
        var page = await Assert.ThrowsAsync<DsmException>(() => service.ExportLogAsync("system", format, _h.Destination));

        Assert.Equal("empty", empty.Detail);
        Assert.Equal("page", page.Detail);
        await AssertNothingWritten();
    }

    [Fact]
    public async Task The_system_log_export_saves_a_csv_and_an_html_export()
    {
        using var transport = Endpoint("SYNO.Core.SyslogClient.Log", 1, "entry.cgi", request =>
            DownloadHarness.Typed("text/html", request.Params["format"] == "csv" ? "\"Time\",\"Event\"\r\n" : "<html><body><table></table></body></html>"));
        var service = new DsmAccess.Core.Administration.AdministrationService(transport);

        Assert.Equal(16, await service.ExportLogAsync("system", "csv", _h.Destination));
        Assert.True(await service.ExportLogAsync("system", "html", Path.Combine(_h.Directory, "log.html")) > 0);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("html")]
    public async Task The_container_log_export_refuses_json_that_is_not_an_envelope_and_an_error_envelope(string format)
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        var answers = new Queue<HttpResponseMessage>([DownloadHarness.Typed("application/json", """{"rows":[]}"""), DownloadHarness.Typed("text/plain", FailedEnvelope)]);
        using var transport = Endpoint("SYNO.Docker.Log", 1, "entry.cgi", _ => answers.Dequeue());
        var service = new DsmAccess.Core.Containers.ContainerService(transport);

        var json = await Assert.ThrowsAsync<DsmException>(() => service.ExportLogAsync(format, _h.Destination));
        var error = await Assert.ThrowsAsync<DsmException>(() => service.ExportLogAsync(format, _h.Destination));

        Assert.Equal(DsmErrorKind.InvalidResponse, json.Kind);
        Assert.Equal(408, error.Code);
        await AssertNothingWritten();
    }

    [Fact]
    public async Task A_backup_file_and_a_file_station_download_are_user_files()
    {
        // JSON, an empty file and HTML are legitimate there, unlike in a generated export.
        using var hyper = Endpoint("SYNO.SDS.Backup.Client.Explore.File", 1, "entry.cgi", _ => DownloadHarness.Typed("application/json", """{"kept":"as is"}""", attachment: true));
        var backup = new DsmAccess.Core.HyperBackup.HyperBackupService(hyper);
        Assert.Equal(16, await backup.DownloadAsync(1, "v1", "node", "Test/notes.json", "notes.json", _h.Destination));

        using var stationEmpty = Endpoint("SYNO.FileStation.Download", 2, "entry.cgi", _ => DownloadHarness.Typed("application/octet-stream", string.Empty));
        var station = new DsmAccess.Core.FileStation.FileStationService(stationEmpty);
        Assert.Equal(0, await station.DownloadAsync(["/docs/empty.txt"], Path.Combine(_h.Directory, "empty.txt")));
        Assert.Empty(await File.ReadAllBytesAsync(Path.Combine(_h.Directory, "empty.txt")));
    }

    // ---------------------------------------------------------------- bounded and lossless

    private static readonly DownloadResponseFacts JsonFacts = new("application/json", false, null);

    private static async Task<(ClassifiedDownload Verdict, long Read, byte[] Replayed)> ClassifyAsync(
        byte[] body, DownloadResponseFacts facts, DownloadExpectation? expectation = null, long window = 1024 * 1024)
    {
        await using var counting = new CountingStream(new MemoryStream(body));
        var verdict = await DownloadClassifier.ClassifyAsync(counting, facts, expectation ?? DownloadExpectation.UserFile, window, CancellationToken.None);
        var readForDecision = counting.BytesRead;
        using var all = new MemoryStream();
        if (verdict.Content is { } content)
        {
            await content.CopyToAsync(all);
        }

        verdict.Envelope?.Dispose();
        return (verdict, readForDecision, all.ToArray());
    }

    [Fact]
    public async Task An_ordinary_json_file_is_decided_after_the_first_look_and_replayed_whole()
    {
        var body = Encoding.UTF8.GetBytes("{\"records\":[" + string.Join(",", Enumerable.Range(0, 800_000)) + "]}");
        Assert.True(body.Length > 5 * 1024 * 1024);

        var (verdict, read, replayed) = await ClassifyAsync(body, new DownloadResponseFacts("application/json", true, null));

        Assert.NotNull(verdict.Content);
        Assert.True(read <= DownloadClassifier.SniffBytes, $"looked at {read} bytes");
        Assert.Equal(SHA256.HashData(body), SHA256.HashData(replayed));
    }

    [Fact]
    public async Task A_json_file_labelled_json_is_looked_at_only_up_to_the_window()
    {
        var body = Encoding.UTF8.GetBytes("{\"records\":[" + string.Join(",", Enumerable.Range(0, 800_000)) + "]}");

        var (verdict, read, replayed) = await ClassifyAsync(body, JsonFacts, window: 256 * 1024);

        Assert.NotNull(verdict.Content);
        Assert.True(read <= 256 * 1024 + 1, $"looked at {read} bytes");
        Assert.Equal(SHA256.HashData(body), SHA256.HashData(replayed));
    }

    [Fact]
    public async Task A_large_html_file_is_looked_at_only_up_to_the_page_limit_and_replayed_whole()
    {
        var body = Encoding.UTF8.GetBytes("<html><body>" + string.Concat(Enumerable.Repeat("<p>line of a real document</p>", 200_000)) + "</body></html>");

        var (verdict, read, replayed) = await ClassifyAsync(body, new DownloadResponseFacts("text/html", false, null));

        Assert.NotNull(verdict.Content);
        Assert.True(read <= DownloadClassifier.HtmlInspectBytes, $"looked at {read} bytes");
        Assert.Equal(SHA256.HashData(body), SHA256.HashData(replayed));
    }

    [Fact]
    public async Task Binary_data_is_not_looked_at_beyond_the_first_look()
    {
        var body = new byte[4 * 1024 * 1024];
        Random.Shared.NextBytes(body);
        body[0] = 0x50; // not a brace or an angle bracket

        var (verdict, read, replayed) = await ClassifyAsync(body, new DownloadResponseFacts("application/zip", true, null));

        Assert.NotNull(verdict.Content);
        Assert.Equal(DownloadClassifier.SniffBytes, read);
        Assert.Equal(SHA256.HashData(body), SHA256.HashData(replayed));
    }

    [Fact]
    public async Task A_source_that_returns_one_byte_at_a_time_gets_the_same_verdicts()
    {
        var error = Encoding.UTF8.GetBytes(FailedEnvelope);
        await using var trickle = new OneByteAtATime(new MemoryStream(error));
        var verdict = await DownloadClassifier.ClassifyAsync(trickle, new DownloadResponseFacts("text/plain", false, null), DownloadExpectation.UserFile, 1 << 20, CancellationToken.None);
        using (verdict.Envelope)
        {
            Assert.Equal(408, verdict.Envelope!.Error!.Code);
        }

        var document = Encoding.UTF8.GetBytes("""{"a":[1,2,3]}""");
        await using var trickle2 = new OneByteAtATime(new MemoryStream(document));
        var file = await DownloadClassifier.ClassifyAsync(trickle2, JsonFacts, DownloadExpectation.UserFile, 1 << 20, CancellationToken.None);
        using var copy = new MemoryStream();
        await file.Content!.CopyToAsync(copy);
        Assert.Equal(document, copy.ToArray());
    }

    private sealed class OneByteAtATime(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer[..Math.Min(1, buffer.Length)], cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, Math.Min(1, count));
        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
