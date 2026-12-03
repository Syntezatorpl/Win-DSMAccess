using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// The multipart layout DSM 7.4.1-90080 Update 1 accepts for uploads. Measured through a logging
/// proxy on the test NAS: with the boundary quoted in the Content-Type header, or with the file part's Content-Type before its
/// Content-Disposition, SYNO.FileStation.Upload v3 answered error 401; with both as below (the macOS client's layout) the file was stored.
/// </summary>
public sealed class UploadMultipartLayoutTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private sealed record Captured(string ContentType, string Body);

    private static (DsmTransport Transport, List<Captured> Uploads) Setup()
    {
        var uploads = new List<Captured>();
        var nas = new FakeNas();
        nas.Apis[FileStationService.UploadApi.Name] = new FakeApi("entry.cgi", 1, 3);
        nas.Intercept = async (request, token) =>
        {
            if (request.Content?.Headers.ContentType?.MediaType != "multipart/form-data")
            {
                return null;
            }

            uploads.Add(new Captured(request.Content.Headers.ContentType.ToString(), await request.Content.ReadAsStringAsync(token)));
            return FakeNas.Json("""{"success":true,"data":{}}""");
        };
        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return (transport, uploads);
    }

    private static readonly Dictionary<string, string> Fields = new() { ["path"] = "/docs", ["create_parents"] = "true", ["overwrite"] = "skip" };

    private static void AssertMeasuredLayout(Captured upload)
    {
        const string marker = "boundary=";
        var boundary = upload.ContentType[(upload.ContentType.IndexOf(marker, StringComparison.Ordinal) + marker.Length)..];
        Assert.StartsWith("Boundary-", boundary, StringComparison.Ordinal); // not quoted
        Assert.Equal("multipart/form-data; boundary=" + boundary, upload.ContentType);

        var parts = upload.Body.Split("--" + boundary + "\r\n");
        Assert.Equal(Fields.Count + 2, parts.Length); // preamble (empty), the text fields, the file part
        foreach (var text in parts[1..^1])
        {
            Assert.StartsWith("Content-Disposition: form-data; name=\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Content-Type", text, StringComparison.Ordinal);
        }

        var fileLines = parts[^1].Split("\r\n");
        Assert.StartsWith("Content-Disposition: form-data; name=", fileLines[0], StringComparison.Ordinal);
        Assert.Contains("filename", fileLines[0], StringComparison.Ordinal);
        Assert.Equal("Content-Type: application/octet-stream", fileLines[1]);
        Assert.Equal(string.Empty, fileLines[2]);
        Assert.EndsWith("--" + boundary + "--\r\n", upload.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a.txt")]
    [InlineData("żółw.txt")] // non-ASCII: the framework writes the disposition (filename*), the order must stay the same
    public async Task An_upload_has_an_unquoted_boundary_and_the_file_part_disposition_before_its_type(string remoteName)
    {
        var (transport, uploads) = Setup();
        var local = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(local, "abc");
            using (transport)
            {
                await transport.UploadFileAsync(FileStationService.UploadApi, Fields, local, remoteName);
            }

            AssertMeasuredLayout(Assert.Single(uploads));
        }
        finally
        {
            File.Delete(local);
        }
    }

    [Fact]
    public async Task An_upload_that_returns_data_has_the_same_layout()
    {
        var (transport, uploads) = Setup();
        var local = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(local, "abc");
            using (transport)
            using (await transport.UploadFileForDataAsync(FileStationService.UploadApi, Fields, local, "app.spk", null, TimeSpan.FromSeconds(30), CancellationToken.None))
            {
            }

            AssertMeasuredLayout(Assert.Single(uploads));
        }
        finally
        {
            File.Delete(local);
        }
    }
}
