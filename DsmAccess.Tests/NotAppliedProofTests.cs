using System.Net;
using DsmAccess.Core.Administration;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Packages;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Shared helpers of the redirect and SPK upload outcome tests.</summary>
internal static class RedirectFixture
{
    /// <summary>Statuses the redirect gate treats as redirects (refused for POST, and for GET when the target is not followable).</summary>
    public static readonly int[] Statuses = [301, 302, 303, 307, 308];

    /// <summary>A target the gate never follows (another origin), so GET answers reach the caller as refused redirects too.</summary>
    public const string ProxyLocation = "https://proxy.example:8443/login?next=/webapi";

    public const string ProxyOrigin = "https://proxy.example:8443";

    public static HttpResponseMessage Redirect(int status, string? location = ProxyLocation)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status);
        if (location is not null)
        {
            response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        }

        return response;
    }

    public static string TempFile(int bytes, string extension = ".spk")
    {
        var path = Path.Combine(TestPaths.NewTempDirectory(), "upload" + extension);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }
}

/// <summary>
/// An HTTP 3xx answer is never proof that a request did not take effect. The redirect is still refused (the gate is
/// unchanged), the HTTP status is kept apart from the DSM code, and every consumer of <see cref="DsmException.ProvesNotApplied"/> reports
/// an unknown outcome instead of "refused" or "not applied".
/// </summary>
public sealed class RedirectOutcomeTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private const string Api = "SYNO.Example";

    private static (FakeNas Nas, DsmTransport Transport) Setup(Func<RecordedRequest, HttpResponseMessage> answer)
    {
        var nas = new FakeNas();
        nas.Apis[Api] = new FakeApi("entry.cgi", 1, 1);
        nas.OnFunc(Api, "set", answer);
        nas.OnFunc(Api, "get", answer);
        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return (nas, transport);
    }

    public static TheoryData<int, string> Matrix()
    {
        var data = new TheoryData<int, string>();
        foreach (var status in RedirectFixture.Statuses)
        {
            data.Add(status, "post");
            data.Add(status, "get-mutation");
            data.Add(status, "get-read");
        }

        return data;
    }

    private static Task Send(DsmTransport transport, string shape) => shape switch
    {
        "post" => transport.PerformAsync(new DsmApi(Api, 1), "set", new Dictionary<string, DsmParameter> { ["x"] = "1" }, httpMethod: DsmHttpMethod.Post),
        "get-mutation" => transport.PerformAsync(new DsmApi(Api, 1), "set", new Dictionary<string, DsmParameter> { ["x"] = "1" }),
        _ => ReadAndDispose(transport),
    };

    private static async Task ReadAndDispose(DsmTransport transport)
    {
        using var _ = await transport.ReadAsync(new DsmApi(Api, 1), "get");
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task A_refused_redirect_is_not_proof_that_nothing_was_applied(int status, string shape)
    {
        var (nas, transport) = Setup(_ => RedirectFixture.Redirect(status));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => Send(transport, shape));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);       // the gate still refuses it (reads included)
        Assert.Null(ex.Code);                                       // no DSM code: DSM never answered
        Assert.Equal(status, ex.HttpStatus);                        // the HTTP status has its own field
        Assert.Equal(RedirectFixture.ProxyOrigin, ex.Detail);       // only the origin of the target is reported
        Assert.False(DsmException.ProvesNotApplied(ex));
        Assert.Single(nas.Requests, r => r.Api == Api);             // sent once, never repeated and never followed
        Assert.DoesNotContain(nas.Requests, r => r.Uri.Host == "proxy.example");
    }

    [Theory]
    [InlineData(302, null)]                                  // 3xx without Location
    [InlineData(303, "ftp://nas.local/x")]                   // unusable Location
    [InlineData(307, "https://user:pw@nas.local:5001/x")]    // Location with user information
    [InlineData(300, "/webapi/entry.cgi")]                   // a 3xx the gate does not treat as a redirect
    [InlineData(304, null)]
    public async Task Any_3xx_answer_to_a_mutation_proves_nothing_whatever_its_Location(int status, string? location)
    {
        var (nas, transport) = Setup(_ => RedirectFixture.Redirect(status, location));
        using var _ = transport;

        var post = await Assert.ThrowsAsync<DsmException>(() => Send(transport, "post"));
        var get = await Assert.ThrowsAsync<DsmException>(() => Send(transport, "get-mutation"));

        foreach (var ex in new[] { post, get })
        {
            Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
            Assert.Null(ex.Code);
            Assert.Equal(status, ex.HttpStatus);
            Assert.False(DsmException.ProvesNotApplied(ex));
        }

        Assert.Equal(2, nas.Requests.Count(r => r.Api == Api));
    }

    [Fact]
    public async Task A_DSM_error_code_is_still_proof_and_carries_no_HTTP_status()
    {
        var (_, transport) = Setup(_ => FakeNas.Json("""{"success":false,"error":{"code":3299}}"""));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => Send(transport, "post"));

        Assert.Equal(3299, ex.Code);
        Assert.Null(ex.HttpStatus);
        Assert.True(DsmException.ProvesNotApplied(ex));
    }

    [Fact]
    public void Marking_an_error_as_unknown_keeps_its_HTTP_status()
    {
        var ex = new DsmException(DsmErrorKind.RedirectRefused, "HTTP 303 redirect refused.") { HttpStatus = 303, Detail = RedirectFixture.ProxyOrigin };

        var unknown = ex.WithOutcomeUnknown();

        Assert.Equal(303, unknown.HttpStatus);
        Assert.Null(unknown.Code);
        Assert.Equal(RedirectFixture.ProxyOrigin, unknown.Detail);
        Assert.True(unknown.OutcomeUnknown);
    }

    // ------------------------------------------------------------ consumers

    [Theory]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(307)]
    public async Task A_redirected_administration_step_is_unknown_stops_the_batch_and_is_never_listed_as_refused(int status)
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.Group.Member");
        nas.OnFunc("SYNO.Core.Group.Member", "change", r => r.Params["group"] == "\"b\"" ? RedirectFixture.Redirect(status) : AdminWriteFixture.Ok);
        using var _ = transport;

        var result = await new AdministrationService(transport).ApplyMembershipsAsync("u", ["a", "b", "c"], []);

        Assert.Equal([AdminStepState.Applied, AdminStepState.Unknown, AdminStepState.NotAttempted], result.Steps.Select(s => s.State));
        Assert.Empty(result.InState(AdminStepState.Rejected));
        Assert.Single(nas.For("SYNO.Core.Group.Member", "change"), r => r.Params["group"] == "\"b\"");
    }

    [Theory]
    [InlineData(301)]
    [InlineData(303)]
    [InlineData(308)]
    public async Task A_redirected_File_Station_start_is_an_unknown_outcome_never_a_failure_that_changed_nothing(int status)
    {
        using var rig = FileStationRig.Create();
        rig.Nas.OnFunc("SYNO.FileStation.CopyMove", "start", _ => RedirectFixture.Redirect(status));

        var final = await rig.RunAsync(rig.Service.CopyMoveOperation(["/src/a.txt"], "/dest", move: false, FileConflictPolicy.Skip));

        Assert.Equal(OperationState.OutcomeUnknown, final.State);
        Assert.Equal(OperationReason.RequestUnconfirmed, final.Reason);
        Assert.Single(rig.Nas.For("SYNO.FileStation.CopyMove", "start"));
        Assert.Empty(rig.Nas.For("SYNO.FileStation.CopyMove", "status"));
    }

    [Theory]
    [InlineData(302)]
    [InlineData(307)]
    public async Task A_redirected_File_Station_upload_is_unknown_and_not_repeated(int status)
    {
        using var rig = FileStationRig.Create();
        var file = RedirectFixture.TempFile(50_000, ".bin");
        var uploads = 0;
        rig.Nas.Intercept = async (request, token) =>
        {
            if (!request.RequestUri!.Query.Contains("method=upload", StringComparison.Ordinal))
            {
                return null;
            }

            Interlocked.Increment(ref uploads);
            await request.Content!.CopyToAsync(Stream.Null, token);
            return RedirectFixture.Redirect(status);
        };

        var final = await rig.RunAsync(rig.Service.UploadOperation([file], "/dest", FileConflictPolicy.Skip));

        Assert.Equal(OperationState.OutcomeUnknown, final.State);
        Assert.Equal(OperationItemOutcome.Unknown, Assert.Single(final.Items).Outcome);
        Assert.Equal(1, uploads);
    }

    [Theory]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(308)]
    public async Task A_redirected_package_installation_is_unknown_and_its_staged_file_is_not_deleted(int status)
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "1.0"));
        rig.Nas.OnFunc("SYNO.Entry.Request", "request", _ => RedirectFixture.Redirect(status));

        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageStepState.OutcomeUnknown, ex.InterruptedState);
        Assert.False(ex.RefusedByInstallation);
        Assert.Single(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Theory]
    [InlineData(301)]
    [InlineData(307)]
    public async Task A_redirected_package_start_is_unknown_and_never_repeated(int status)
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages();
        rig.Nas.On("SYNO.Core.Package.Installation", "check", """{"success":true}""");
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "install", _ => RedirectFixture.Redirect(status));

        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageStepState.OutcomeUnknown, ex.InterruptedState);
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "install"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "status"));
    }

    [Fact]
    public async Task A_redirected_manual_installation_keeps_its_upload_and_is_not_read_as_a_signature_refusal()
    {
        using var rig = new PlanRig();
        rig.Nas.On("SYNO.Core.Package.Installation", "upload", PlanRig.Envelope("""{"task_id":"up1","id":"Manual","name":"Manual App","version":"2.1-3","status":"non_installed"}"""));
        rig.Nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        rig.Nas.OnFunc("SYNO.Entry.Request", "request", _ => RedirectFixture.Redirect(303));
        rig.Nas.On("SYNO.Core.Package.Installation", "clean", """{"success":true}""");
        var plan = await rig.Service.UploadManualAsync(RedirectFixture.TempFile(64));
        var approval = plan.Approve();

        var ex = await Assert.ThrowsAsync<DsmException>(() => rig.Service.InstallUploadedAsync(approval));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.False(plan.RefusedByInstallation);
        Assert.False(SignatureOutcome.MayBeSignatureRefusal(approval, ex));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "clean"));   // DSM may still be installing from it
    }

    [Fact]
    public async Task A_redirected_DSM_update_start_is_followed_as_unconfirmed_and_never_resent()
    {
        // Same NAS as the lost-answer test of DsmUpgradeTests: two progress answers, a restart, then the expected version.
        using var rig = new UpgradeRig();
        var restarted = false;
        rig.Every(UpgradeRig.DsmInfo, "getinfo", _ => FakeNas.Json(restarted ? UpgradeRig.Info(UpgradeRig.Expected, uptime: 1) : UpgradeRig.Info(UpgradeRig.Before)));
        rig.Nas.On(UpgradeRig.PreCheck, "get", UpgradeRig.PreCheckClean);
        rig.Nas.OnFunc(UpgradeRig.Upgrade, "start", _ => RedirectFixture.Redirect(302));
        var progress = 0;
        DsmUpgradeSnapshot? atFirstProgress = null;
        rig.Every(UpgradeRig.Upgrade, "progress", _ =>
        {
            atFirstProgress ??= rig.Tracking.Current!.Snapshot;
            return (progress += 50) <= 100 ? FakeNas.Json(UpgradeRig.Progress(progress)) : throw new HttpRequestException("reset");
        });
        var pings = 0;
        rig.Ping(() =>
        {
            if (++pings <= 2)
            {
                return UpgradeRig.Down();
            }

            restarted = true;
            return Task.FromResult(UpgradeRig.Booted(true));
        });
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));                 // never resent
        Assert.Equal(DsmUpgradeReason.StartUnconfirmed, atFirstProgress!.Reason); // followed, not "not started"
        Assert.Equal(DsmErrorKind.RedirectRefused, Assert.IsType<DsmException>(atFirstProgress.Error).Kind);
        Assert.True(final.StartAnswerLost);
        Assert.False(final.StartConfirmed);
        Assert.Equal(DsmUpgradeState.Verified, final.State);
    }

    [Fact]
    public async Task A_redirected_save_from_a_form_is_an_unknown_outcome()
    {
        var (_, transport) = Setup(_ => RedirectFixture.Redirect(303));
        using var _ = transport;
        var ex = await Assert.ThrowsAsync<DsmException>(() => Send(transport, "post"));

        var outcome = SaveOutcome.FromFailure(ex, e => "failed.");

        Assert.Equal(SaveState.OutcomeUnknown, outcome.State);
    }

    /// <summary>A File Station service on a fake NAS with an operation registry.</summary>
    private sealed record FileStationRig(FakeNas Nas, DsmTransport Transport, FileStationService Service, OperationRegistry Registry) : IDisposable
    {
        public static FileStationRig Create()
        {
            var nas = new FakeNas();
            nas.Apis["SYNO.FileStation.CopyMove"] = new FakeApi("entry.cgi", 1, 3);
            nas.Apis["SYNO.FileStation.Upload"] = new FakeApi("entry.cgi", 1, 3);
            var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
            transport.AdoptSession("SID", "TOK");
            var service = new FileStationService(transport) { TaskTracking = new TaskTrackingPolicy { PollInterval = TimeSpan.Zero } };
            return new FileStationRig(nas, transport, service, new OperationRegistry());
        }

        public async Task<OperationSnapshot> RunAsync(OperationRequest request)
        {
            var operation = Registry.TryStart(request).Operation ?? throw new InvalidOperationException("Not started.");
            return await operation.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }

        public void Dispose()
        {
            Registry.Dispose();
            Transport.Dispose();
        }
    }
}

/// <summary>
/// The SPK upload (<see cref="DsmTransport.UploadFileForDataAsync"/>) shares the upload core of File Station: an idle
/// watchdog while the body is sent, an unknown outcome for any failure after the whole body was sent, and the measured multipart layout
/// with sorted text fields.
/// </summary>
public sealed class SpkUploadOutcomeTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private static readonly DsmApi Upload = new("SYNO.Core.Package.Installation", 1);

    /// <summary>Upload requests that reached the fake NAS (counted on arrival: the fake NAS does not record a request it never answers).</summary>
    private sealed class UploadCounter
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Arrived() => Interlocked.Increment(ref _count);
    }

    private static (UploadCounter Uploads, DsmTransport Transport) Setup(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>> intercept)
    {
        var uploads = new UploadCounter();
        var nas = new FakeNas();
        nas.Apis[Upload.Name] = new FakeApi("entry.cgi", 1, 2);
        nas.Intercept = (request, token) =>
        {
            if (!request.RequestUri!.Query.Contains("method=upload", StringComparison.Ordinal))
            {
                return Task.FromResult<HttpResponseMessage?>(null);
            }

            uploads.Arrived();
            return intercept(request, token);
        };
        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return (uploads, transport);
    }

    private static async Task<DsmEnvelope> UploadSpk(DsmTransport transport, string file, TimeSpan timeout, CancellationToken token = default,
        IReadOnlyDictionary<string, string>? fields = null) =>
        await transport.UploadFileForDataAsync(Upload, fields ?? new Dictionary<string, string>(), file, "app.spk", null, timeout, token);

    [Fact]
    public async Task A_timeout_after_the_whole_body_was_sent_is_an_unknown_outcome_and_the_upload_is_not_repeated()
    {
        var file = RedirectFixture.TempFile(4096);
        var (uploads, transport) = Setup(async (request, token) =>
        {
            await request.Content!.CopyToAsync(Stream.Null, token); // the NAS stores the whole file...
            await Task.Delay(Timeout.InfiniteTimeSpan, token);        // ...and never answers
            return null;
        });
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => UploadSpk(transport, file, TimeSpan.FromMilliseconds(300)));

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.True(ex.IsTimeout);
        Assert.True(ex.OutcomeUnknown);
        Assert.False(DsmException.ProvesNotApplied(ex));
        Assert.Equal(1, uploads.Count);
    }

    [Fact]
    public async Task A_transfer_that_keeps_moving_bytes_is_not_ended_by_the_timeout()
    {
        // 8 chunks of the file part, each accepted after 80 ms: about 640 ms in all, more than twice the 300 ms limit, never idle for 300 ms.
        var file = RedirectFixture.TempFile(8 * 81920);
        var (_, transport) = Setup(async (request, token) =>
        {
            await request.Content!.CopyToAsync(new SlowSink(TimeSpan.FromMilliseconds(80)), token);
            return PlanRigEnvelope();
        });
        using var _ = transport;

        using var envelope = await UploadSpk(transport, file, TimeSpan.FromMilliseconds(300));

        Assert.True(envelope.Success);
    }

    [Theory]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(307)]
    public async Task A_redirect_after_the_upload_is_an_unknown_outcome(int status)
    {
        var file = RedirectFixture.TempFile(4096);
        var (uploads, transport) = Setup(async (request, token) =>
        {
            await request.Content!.CopyToAsync(Stream.Null, token);
            return RedirectFixture.Redirect(status);
        });
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => UploadSpk(transport, file, TimeSpan.FromSeconds(30)));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Equal(status, ex.HttpStatus);
        Assert.Null(ex.Code);
        Assert.True(ex.OutcomeUnknown);
        Assert.False(DsmException.ProvesNotApplied(ex));
        Assert.Equal(1, uploads.Count);
    }

    [Fact]
    public async Task A_redirect_answered_before_the_body_was_read_is_still_an_unknown_outcome()
    {
        // The client cannot tell whether the NAS (or a proxy) acted on a partial body: a redirect to an upload is always unknown.
        var file = RedirectFixture.TempFile(4096);
        var (_, transport) = Setup((_, _) => Task.FromResult<HttpResponseMessage?>(RedirectFixture.Redirect(303)));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => UploadSpk(transport, file, TimeSpan.FromSeconds(30)));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.True(ex.OutcomeUnknown);
    }

    [Fact]
    public async Task A_cancellation_after_the_whole_body_was_sent_is_an_unknown_cancellation()
    {
        var file = RedirectFixture.TempFile(4096);
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (_, transport) = Setup(async (request, token) =>
        {
            await request.Content!.CopyToAsync(Stream.Null, token);
            received.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return null;
        });
        using var _ = transport;
        using var cts = new CancellationTokenSource();

        var run = UploadSpk(transport, file, TimeSpan.FromSeconds(30), cts.Token);
        await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        var ex = await Assert.ThrowsAsync<DsmException>(() => run);

        Assert.True(DsmException.IsCancellation(ex));
        Assert.True(ex.OutcomeUnknown);
    }

    [Fact]
    public async Task A_DSM_error_answer_to_the_upload_is_proof_and_not_marked_unknown()
    {
        var file = RedirectFixture.TempFile(4096);
        var (_, transport) = Setup(async (request, token) =>
        {
            await request.Content!.CopyToAsync(Stream.Null, token);
            return FakeNas.Json("""{"success":false,"error":{"code":4520}}""");
        });
        using var _ = transport;

        using var envelope = await UploadSpk(transport, file, TimeSpan.FromSeconds(30));

        Assert.False(envelope.Success);                       // the caller reads the envelope (unchanged contract)
        var ex = Assert.Throws<DsmException>(() => envelope.RequireData());
        Assert.Equal(4520, ex.Code);
        Assert.False(ex.OutcomeUnknown);
        Assert.True(DsmException.ProvesNotApplied(ex));
    }

    [Fact]
    public async Task Both_uploads_write_the_same_multipart_body_with_sorted_text_fields()
    {
        var file = RedirectFixture.TempFile(16);
        var bodies = new List<(string ContentType, string Body)>();
        var (_, transport) = Setup(async (request, token) =>
        {
            bodies.Add((request.Content!.Headers.ContentType!.ToString(), await request.Content.ReadAsStringAsync(token)));
            return PlanRigEnvelope();
        });
        using var _ = transport;
        var fields = new Dictionary<string, string> { ["overwrite"] = "skip", ["additional"] = "[\"a\"]", ["path"] = "/x" }; // not in order

        await transport.UploadFileAsync(Upload, fields, file, "app.spk");
        using (await UploadSpk(transport, file, TimeSpan.FromSeconds(30), fields: fields))
        {
        }

        Assert.Equal(2, bodies.Count);
        var normalized = bodies.Select(b =>
        {
            var boundary = b.ContentType[(b.ContentType.IndexOf("boundary=", StringComparison.Ordinal) + "boundary=".Length)..];
            Assert.StartsWith("Boundary-", boundary, StringComparison.Ordinal);
            return (b.ContentType.Replace(boundary, "B", StringComparison.Ordinal), b.Body.Replace(boundary, "B", StringComparison.Ordinal));
        }).ToList();
        Assert.Equal(normalized[0], normalized[1]);
        var body = normalized[1].Item2;
        Assert.True(body.IndexOf("name=\"additional\"", StringComparison.Ordinal) < body.IndexOf("name=\"overwrite\"", StringComparison.Ordinal));
        Assert.True(body.IndexOf("name=\"overwrite\"", StringComparison.Ordinal) < body.IndexOf("name=\"path\"", StringComparison.Ordinal));
        Assert.True(body.IndexOf("name=\"path\"", StringComparison.Ordinal) < body.IndexOf("name=\"file\"", StringComparison.Ordinal));
    }

    private static HttpResponseMessage PlanRigEnvelope() => FakeNas.Json("""{"success":true,"data":{"task_id":"up1"}}""");

    /// <summary>A connection that accepts every chunk only after a delay (a slow uplink that keeps moving).</summary>
    private sealed class SlowSink(TimeSpan perWrite) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.Length >= 81920)
            {
                await Task.Delay(perWrite, cancellationToken);
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

/// <summary>Polish and English texts of a redirect whose outcome is unknown and of an SPK upload that may have reached the NAS.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class NotAppliedProofTextTests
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

    private static DsmException Redirect(bool unknown, string? target = RedirectFixture.ProxyOrigin)
    {
        var ex = new DsmException(DsmErrorKind.RedirectRefused, "HTTP 303 redirect refused.") { HttpStatus = 303, Detail = target };
        return unknown ? ex.WithOutcomeUnknown() : ex;
    }

    private static DsmException Timeout() =>
        new DsmException(DsmErrorKind.Network, "The upload got no answer from the NAS within 900 s.") { IsTimeout = true }.WithOutcomeUnknown();

    [Fact]
    public void An_SPK_upload_that_timed_out_after_sending_says_the_file_may_be_on_the_NAS()
    {
        var (pl, en) = Both(() => Strings.PkgUploadError(Timeout()));

        Assert.Equal(
            "Plik mógł zostać przesłany na NAS, ale NAS tego nie potwierdził: NAS nie odpowiedział w wyznaczonym czasie. "
            + "Wysyłania nie powtórzono i niczego nie zainstalowano. Sprawdź Centrum pakietów w DSM, zanim spróbujesz ponownie.", pl);
        Assert.Equal(
            "The file may have been uploaded to the NAS, but the NAS did not confirm it: the NAS did not answer in time. "
            + "The upload was not repeated and nothing was installed. Check Package Center in DSM before you try again.", en);
        Assert.DoesNotContain("logowanie", pl, StringComparison.OrdinalIgnoreCase); // not the sign-in text of an unknown network outcome
        Assert.DoesNotContain("sign-in", en, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void An_SPK_upload_answered_with_a_redirect_names_the_target_origin_and_says_the_file_may_be_on_the_NAS()
    {
        var (pl, en) = Both(() => Strings.PkgUploadError(Redirect(unknown: true)));

        Assert.Contains("Plik mógł zostać przesłany na NAS", pl, StringComparison.Ordinal);
        Assert.Contains($"serwer odpowiedział przekierowaniem do {RedirectFixture.ProxyOrigin}, a przekierowania nie są wykonywane.", pl, StringComparison.Ordinal);
        Assert.Contains("The file may have been uploaded to the NAS", en, StringComparison.Ordinal);
        Assert.Contains($"the server answered with a redirect to {RedirectFixture.ProxyOrigin}, and redirects are not followed.", en, StringComparison.Ordinal);

        var (plBare, enBare) = Both(() => Strings.PkgUploadError(Redirect(unknown: true, target: null)));
        Assert.Contains("serwer odpowiedział przekierowaniem, a przekierowania nie są wykonywane.", plBare, StringComparison.Ordinal);
        Assert.Contains("the server answered with a redirect, and redirects are not followed.", enBare, StringComparison.Ordinal);
    }

    [Fact]
    public void An_SPK_upload_failure_with_a_known_outcome_keeps_the_package_text()
    {
        var refused = new DsmException(DsmErrorKind.ApiError, "NAS error (code 4520).") { Code = 4520 };
        var local = new PackageCenterException(PackageIssue.InvalidSpk);

        Assert.Equal(Both(() => Strings.PkgError(refused)), Both(() => Strings.PkgUploadError(refused)));
        Assert.Equal(Both(() => Strings.PkgError(local)), Both(() => Strings.PkgUploadError(local)));
    }

    [Fact]
    public void A_redirect_whose_outcome_is_unknown_says_so_and_a_refused_read_does_not()
    {
        var (pl, en) = Both(() => Strings.DsmError(Redirect(unknown: true)));
        var (plRead, enRead) = Both(() => Strings.DsmError(Redirect(unknown: false)));

        Assert.EndsWith(" Nie wiadomo, czy NAS przyjął wysłane dane.", pl, StringComparison.Ordinal);
        Assert.EndsWith(" It is unknown whether the NAS accepted the data that was sent.", en, StringComparison.Ordinal);
        Assert.StartsWith(plRead, pl, StringComparison.Ordinal);
        Assert.StartsWith(enRead, en, StringComparison.Ordinal);
        Assert.DoesNotContain("nie wiadomo", plRead, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown", enRead, StringComparison.Ordinal);
    }

    [Fact]
    public void A_redirected_save_says_the_change_may_have_been_saved_never_that_it_was_not()
    {
        var (pl, en) = Both(() => SaveOutcome.FromFailure(Redirect(unknown: false), e => Strings.DsmError((DsmException)e)).Message);

        Assert.EndsWith(" " + Both(() => Strings.SaveOutcomeUnknownNote).Pl, pl, StringComparison.Ordinal);
        Assert.EndsWith(" " + Both(() => Strings.SaveOutcomeUnknownNote).En, en, StringComparison.Ordinal);
        Assert.DoesNotContain(Both(() => Strings.SaveNotAppliedNote).Pl, pl, StringComparison.Ordinal);
    }
}
