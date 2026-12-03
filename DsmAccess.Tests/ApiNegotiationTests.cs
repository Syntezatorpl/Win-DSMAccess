using System.Text;
using System.Text.Json;
using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

public class ApiNegotiationTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static DsmTransport NewTransport(HttpMessageHandler handler) => new(Endpoint, handler) { RetryDelay = TimeSpan.Zero };

    private static DsmCapabilities Caps(string name, int min, int max, string? format = null)
    {
        var caps = new DsmCapabilities();
        caps.Merge([new KeyValuePair<string, ApiInfoEntry>(name, new ApiInfoEntry("entry.cgi", min, max, format))]);
        return caps;
    }

    // ------------------------------------------------------------ version selection

    [Fact]
    public void Resolve_uses_the_highest_allowed_version_and_carries_path_and_format()
    {
        var resolved = Caps("SYNO.Example", 2, 5, "JSON").Resolve(new DsmApi("SYNO.Example", 4, 3));
        Assert.Equal(new ResolvedDsmApi("SYNO.Example", "entry.cgi", 4, "JSON"), resolved);
    }

    [Fact]
    public void Resolve_caps_the_preferred_version_to_the_server_maximum()
    {
        Assert.Equal(3, Caps("SYNO.Example", 1, 3).Resolve(new DsmApi("SYNO.Example", 6)).Version);
    }

    [Fact]
    public void Resolve_uses_the_server_maximum_when_it_is_inside_the_client_range()
    {
        Assert.Equal(5, Caps("SYNO.Example", 1, 5).Resolve(new DsmApi("SYNO.Example", 6)).Version);
    }

    [Fact]
    public void An_advertised_future_version_never_raises_the_version_above_the_client_contract()
    {
        // Regression: an API without a preferred version used to be sent the server maximum (999 here).
        var caps = Caps("SYNO.Example", 1, 999);

        Assert.Equal(3, caps.Resolve(new DsmApi("SYNO.Example", 3)).Version);
        Assert.Equal(1, caps.Resolve(new DsmApi("SYNO.Example", 1)).Version);
    }

    [Fact]
    public void Every_contract_declares_a_valid_client_range()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DsmApi("SYNO.Example", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DsmApi("SYNO.Example", 2, 3));
        Assert.Throws<ArgumentException>(() => new DsmApi(" ", 1));
    }

    [Fact]
    public void Every_implemented_contract_in_core_has_an_explicit_maximum_below_any_future_version()
    {
        // Reflection over every public static DsmApi field: none may float with the server maximum.
        var contracts = typeof(DsmApi).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static))
            .Where(f => f.FieldType == typeof(DsmApi))
            .Select(f => (DsmApi)f.GetValue(null)!)
            .ToList();

        Assert.True(contracts.Count > 40, $"Only {contracts.Count} contracts found.");
        Assert.All(contracts, api => Assert.InRange(api.MaximumVersion, api.MinimumVersion, 9));
    }

    [Fact]
    public async Task A_nas_advertising_version_999_is_sent_the_client_version_on_the_wire()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", """{"success":true,"data":{}}""");
        nas.Apis["SYNO.Example"] = new FakeApi("entry.cgi", 1, 999);
        using var transport = NewTransport(nas);

        using var _ = await transport.SendAsync(new DsmApi("SYNO.Example", 2), "get", authenticated: false);

        Assert.Equal("2", nas.For("SYNO.Example", "get").Single().Params["version"]);
    }

    [Fact]
    public void Resolve_throws_when_the_version_ranges_do_not_overlap()
    {
        // Client contract 3..4, NAS 1..2: no common version.
        var ex = Assert.Throws<DsmException>(() => Caps("SYNO.Example", 1, 2).Resolve(new DsmApi("SYNO.Example", 4, 3)));
        Assert.Equal(DsmErrorKind.UnsupportedApiVersion, ex.Kind);
        Assert.Equal("SYNO.Example", ex.ApiName);
    }

    [Fact]
    public void Resolve_throws_for_an_unknown_api()
    {
        var ex = Assert.Throws<DsmException>(() => new DsmCapabilities().Resolve(new DsmApi("SYNO.Missing", 3)));
        Assert.Equal(DsmErrorKind.UnsupportedApi, ex.Kind);
    }

    [Fact]
    public void Supports_checks_names_prefixes_and_version_ranges()
    {
        var caps = Caps("SYNO.Docker.Container", 1, 1);
        Assert.True(caps.Supports("SYNO.Docker.Container"));
        Assert.False(caps.Supports("synology.docker.container"));
        Assert.True(caps.SupportsPrefix("SYNO.Docker"));
        Assert.False(caps.SupportsPrefix("syno.docker"));
        Assert.True(caps.Supports(new DsmApi("SYNO.Docker.Container", 1)));
        Assert.False(caps.Supports(new DsmApi("SYNO.Docker.Container", 2, 2)));
    }

    [Fact]
    public void Merge_overwrites_existing_entries()
    {
        var caps = Caps("SYNO.Example", 1, 2);
        caps.Merge([new KeyValuePair<string, ApiInfoEntry>("SYNO.Example", new ApiInfoEntry("new.cgi", 1, 9, null))]);
        Assert.Equal("new.cgi", caps.Entry("SYNO.Example")!.Path);
    }

    [Fact]
    public void ParseInfo_reads_all_entries_and_the_optional_request_format()
    {
        using var doc = JsonDocument.Parse(
            """{"SYNO.API.Auth":{"path":"entry.cgi","minVersion":1,"maxVersion":7},"SYNO.FileStation.List":{"path":"entry.cgi","minVersion":1,"maxVersion":2,"requestFormat":"JSON"}}""");
        var parsed = DsmCapabilities.ParseInfo(doc.RootElement);
        Assert.Equal(2, parsed.Count);
        Assert.Null(parsed["SYNO.API.Auth"].RequestFormat);
        Assert.Equal("JSON", parsed["SYNO.FileStation.List"].RequestFormat);
    }

    [Theory]
    [InlineData("""{"A":{"path":"entry.cgi","minVersion":"1","maxVersion":2}}""")]
    [InlineData("""{"A":{"minVersion":1,"maxVersion":2}}""")]
    [InlineData("""{"A":{"path":"x","minVersion":1}}""")]
    [InlineData("""{"A":"nope"}""")]
    [InlineData("[]")]
    public void ParseInfo_is_strict(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var ex = Assert.Throws<DsmException>(() => DsmCapabilities.ParseInfo(doc.RootElement));
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
    }

    // ------------------------------------------------------------ discovery over HTTP

    [Fact]
    public async Task DiscoverAll_sends_the_documented_query_and_merges_the_result()
    {
        var nas = new FakeNas();
        using var transport = NewTransport(nas);

        await transport.DiscoverAllAsync();

        var request = Assert.Single(nas.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("/webapi/query.cgi", request.Uri.AbsolutePath);
        Assert.Equal("nas.local", request.Uri.Host);
        Assert.Equal(5001, request.Uri.Port);
        Assert.Equal("https", request.Uri.Scheme);
        Assert.Equal("SYNO.API.Info", request.Params["api"]);
        Assert.Equal("1", request.Params["version"]);
        Assert.Equal("query", request.Params["method"]);
        Assert.Equal("all", request.Params["query"]);
        Assert.True(transport.Capabilities.Supports("SYNO.API.Auth"));
        Assert.Equal(7, transport.Capabilities.Entry("SYNO.API.Auth")!.MaxVersion);
    }

    [Fact]
    public async Task Discover_with_names_joins_them_and_empty_list_queries_the_info_api()
    {
        var nas = new FakeNas();
        using var transport = NewTransport(nas);

        await transport.DiscoverAsync(["SYNO.API.Auth", "SYNO.Example"]);
        await transport.DiscoverAsync([]);

        Assert.Equal("SYNO.API.Auth,SYNO.Example", nas.Requests[0].Params["query"]);
        Assert.Equal("SYNO.API.Info", nas.Requests[1].Params["query"]);
    }

    [Fact]
    public async Task First_call_to_an_unknown_api_triggers_a_single_api_discovery_once()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", """{"success":true,"data":{"ok":true}}""");
        using var transport = NewTransport(nas);

        using var first = await transport.SendAsync(new DsmApi("SYNO.Example", 3), "get", authenticated: false);
        using var second = await transport.SendAsync(new DsmApi("SYNO.Example", 3), "get", authenticated: false);

        Assert.Equal(["SYNO.API.Info", "SYNO.Example", "SYNO.Example"], nas.Requests.Select(r => r.Api));
        Assert.Equal("SYNO.Example", nas.Requests[0].Params["query"]);
        Assert.Equal("3", nas.Requests[1].Params["version"]);
    }

    [Fact]
    public async Task Discovery_failure_is_mapped_from_the_error_envelope()
    {
        var handler = new DelegateHandler((_, _) => Task.FromResult(FakeNas.Json("""{"success":false,"error":{"code":102}}""")));
        using var transport = NewTransport(handler);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());
        Assert.Equal(DsmErrorKind.ApiError, ex.Kind);
        Assert.Equal(102, ex.Code);
    }

    [Fact]
    public async Task An_unknown_api_after_discovery_is_reported_as_unsupported()
    {
        var nas = new FakeNas();
        using var transport = NewTransport(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.SendAsync(new DsmApi("SYNO.Nope", 3), "get", authenticated: false));
        Assert.Equal(DsmErrorKind.UnsupportedApi, ex.Kind);
    }

    // ------------------------------------------------------------ parameters

    [Fact]
    public async Task Authenticated_calls_carry_sid_and_synotoken_as_query_parameters_never_as_headers()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", """{"success":true,"data":{}}""");
        using var transport = NewTransport(nas);
        transport.AdoptSession("session-id", "csrf-token");

        using var _ = await transport.SendAsync(new DsmApi("SYNO.Example", 3), "get");

        var call = nas.For("SYNO.Example", "get").Single();
        Assert.Equal("session-id", call.Params["_sid"]);
        Assert.Equal("csrf-token", call.Params["SynoToken"]);
        Assert.DoesNotContain(call.HeaderNames, h => h.Equals("X-SYNO-TOKEN", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Empty_synotoken_is_omitted()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", """{"success":true,"data":{}}""");
        using var transport = NewTransport(nas);
        transport.AdoptSession("sid", "");

        using var _ = await transport.SendAsync(new DsmApi("SYNO.Example", 3), "get");

        Assert.False(nas.For("SYNO.Example", "get").Single().Params.ContainsKey("SynoToken"));
    }

    [Fact]
    public async Task Unauthenticated_calls_never_carry_session_data()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", """{"success":true,"data":{}}""");
        using var transport = NewTransport(nas);
        transport.AdoptSession("sid", "tok");

        using var _ = await transport.SendAsync(new DsmApi("SYNO.Example", 3), "get", authenticated: false);

        var call = nas.For("SYNO.Example", "get").Single();
        Assert.False(call.Params.ContainsKey("_sid"));
        Assert.False(call.Params.ContainsKey("SynoToken"));
    }

    [Fact]
    public async Task Authenticated_call_without_a_session_fails_before_sending_the_request()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", """{"success":true,"data":{}}""");
        using var transport = NewTransport(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.SendAsync(new DsmApi("SYNO.Example", 3), "get"));

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
        Assert.DoesNotContain(nas.Requests, r => r.Api == "SYNO.Example");
    }

    [Fact]
    public void Framework_parameters_win_over_caller_parameters()
    {
        using var transport = NewTransport(new FakeNas());
        var parameters = new Dictionary<string, DsmParameter> { ["api"] = "evil", ["version"] = "99", ["method"] = "evil", ["x"] = "1" };

        var result = transport.BuildParameters(new ResolvedDsmApi("SYNO.Example", "entry.cgi", 2, null), "update", parameters, authenticated: false);

        Assert.Equal("SYNO.Example", result["api"]);
        Assert.Equal("2", result["version"]);
        Assert.Equal("update", result["method"]);
        Assert.Equal("1", result["x"]);
    }

    [Fact]
    public void Parameter_encoding_follows_the_request_format()
    {
        Assert.Equal("dossier été", DsmParameter.String("dossier été").Encoded(null));
        Assert.Equal("\"dossier été\"", DsmParameter.String("dossier été").Encoded("JSON"));
        Assert.Equal("\"dossier été\"", DsmParameter.String("dossier été").Encoded("json"));
        Assert.Equal("false", DsmParameter.Boolean(false).Encoded("FORM"));
        Assert.Equal("true", DsmParameter.Boolean(true).Encoded("JSON"));
        Assert.Equal("-1", DsmParameter.Integer(-1).Encoded("FORM"));
        Assert.Equal("12", DsmParameter.Integer(12).Encoded("JSON"));
        Assert.Equal("[\"a\",\"b\"]", DsmParameter.FromJson(new[] { "a", "b" }).Encoded("FORM"));
        Assert.Equal("[\"a\"]", DsmParameter.RawJson("[\"a\"]").Encoded("JSON"));
    }

    [Fact]
    public async Task Json_request_format_quotes_string_parameters_on_the_wire()
    {
        var nas = new FakeNas();
        nas.Apis["SYNO.Example"] = new FakeApi("entry.cgi", 1, 3, "JSON");
        nas.On("SYNO.Example", "update", """{"success":true,"data":{}}""");
        using var transport = NewTransport(nas);
        transport.AdoptSession("sid", null);

        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = "/Photos/Été 2026",
            ["enabled"] = DsmParameter.Boolean(true),
            ["limit"] = DsmParameter.Integer(12),
        };
        using var _ = await transport.SendAsync(new DsmApi("SYNO.Example", 3), "update", parameters);

        var call = nas.For("SYNO.Example", "update").Single();
        Assert.Equal("\"/Photos/Été 2026\"", call.Params["path"]);
        Assert.Equal("true", call.Params["enabled"]);
        Assert.Equal("12", call.Params["limit"]);
    }

    [Fact]
    public void Url_building_uses_explicit_port_webapi_prefix_and_percent_encoding()
    {
        using var transport = NewTransport(new FakeNas());
        var url = transport.BuildUrl("FileStation/file_share.cgi", new Dictionary<string, string> { ["path"] = "/Photos/Été 2026+x", ["method"] = "list" });

        Assert.Equal("https", url.Scheme);
        Assert.Equal("nas.local", url.Host);
        Assert.Equal(5001, url.Port);
        Assert.Equal("/webapi/FileStation/file_share.cgi", url.AbsolutePath);
        Assert.Contains("path=%2FPhotos%2F%C3%89t%C3%A9%202026%2Bx", url.Query);
        Assert.Contains("method=list", url.Query);
    }

    [Fact]
    public void Url_building_brackets_ipv6_hosts()
    {
        var endpoint = new DsmEndpoint(false, "fe80::1", 5000);
        using var transport = new DsmTransport(endpoint, new FakeNas(), insecureHttpConsent: TestConsent.For(endpoint));
        var url = transport.BuildUrl("query.cgi", null);
        Assert.Equal("http://[fe80::1]:5000/webapi/query.cgi", url.ToString());
    }

    [Fact]
    public void Form_encoding_sorts_keys_ordinally_when_asked()
    {
        var body = DsmTransport.EncodeForm(new Dictionary<string, string> { ["b"] = "2 3", ["a"] = "x&y", ["B"] = "+" }, sorted: true);
        Assert.Equal("B=%2B&a=x%26y&b=2%203", body);
    }

    // ------------------------------------------------------------ envelope + errors

    [Theory]
    [InlineData(105, DsmErrorKind.PermissionDenied)]
    [InlineData(106, DsmErrorKind.SessionExpired)]
    [InlineData(107, DsmErrorKind.SessionExpired)]
    [InlineData(119, DsmErrorKind.SessionExpired)]
    [InlineData(4562, DsmErrorKind.ApiError)]
    public void Maps_envelope_error_codes(int code, DsmErrorKind expected)
    {
        using var envelope = DsmEnvelope.Parse($$$"""{"success":false,"error":{"code":{{{code}}}}}""");
        var ex = DsmEnvelope.MapError(envelope.Error);
        Assert.Equal(expected, ex.Kind);
        Assert.Equal(code, ex.Code);
    }

    [Fact]
    public void Error_detail_without_code_falls_through_to_the_top_level_code()
    {
        using var envelope = DsmEnvelope.Parse("""{"success":false,"error":{"code":120,"errors":{"name":"extra_values","reason":"type"}}}""");
        var ex = DsmEnvelope.MapError(envelope.Error);
        Assert.Equal(DsmErrorKind.ApiError, ex.Kind);
        Assert.Equal(120, ex.Code);
        Assert.Null(ex.Detail);
    }

    [Fact]
    public void Error_detail_message_becomes_the_explanation()
    {
        using var envelope = DsmEnvelope.Parse("""{"success":false,"error":{"code":4580,"errors":{"message":"Failed to run\nthe package service."}}}""");
        var ex = DsmEnvelope.MapError(envelope.Error);
        Assert.Equal("Failed to run the package service.", ex.Detail);
    }

    [Fact]
    public void Empty_error_message_has_no_explanation()
    {
        using var envelope = DsmEnvelope.Parse("""{"success":false,"error":{"code":4580,"errors":{"message":"","worker_message":[]}}}""");
        Assert.Null(DsmEnvelope.MapError(envelope.Error).Detail);
    }

    [Fact]
    public void Item_errors_win_over_a_non_session_top_level_code()
    {
        using var envelope = DsmEnvelope.Parse("""{"success":false,"error":{"code":1100,"errors":[{"code":418,"path":"/documents/:"}]}}""");
        var ex = DsmEnvelope.MapError(envelope.Error);
        Assert.Equal(DsmErrorKind.ItemOperationFailed, ex.Kind);
        Assert.Equal(1100, ex.Code);
        Assert.Equal(418, ex.ItemCode);
        Assert.Equal("/documents/:", ex.Item);
    }

    [Fact]
    public void A_missing_error_body_is_an_invalid_response()
    {
        Assert.Equal(DsmErrorKind.InvalidResponse, DsmEnvelope.MapError(null).Kind);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"data":{}}""")]
    [InlineData("""{"success":"yes"}""")]
    [InlineData("""{"success":false,"error":{"code":"x"}}""")]
    [InlineData("""{"success":false,"error":{"code":1,"errors":["a"]}}""")]
    [InlineData("""{"success":false,"error":{"code":1,"errors":[{"code":"a"}]}}""")]
    public void Malformed_envelopes_are_decoding_errors(string json)
    {
        var ex = Assert.Throws<DsmException>(() => DsmEnvelope.Parse(json));
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
    }

    [Fact]
    public void Success_without_data_is_not_accepted_by_RequireData()
    {
        using var envelope = DsmEnvelope.Parse("""{"success":true}""");
        Assert.Equal(DsmErrorKind.InvalidResponse, Assert.Throws<DsmException>(() => envelope.RequireData()).Kind);
    }

    [Fact]
    public void Invalid_utf8_bytes_are_repaired_for_display_and_flagged()
    {
        var prefix = Encoding.UTF8.GetBytes("""{"success":true,"data":{"name":"a""");
        var suffix = Encoding.UTF8.GetBytes("""b"}}""");
        var body = prefix.Concat(new byte[] { 0xE9 }).Concat(suffix).ToArray();

        using var envelope = DsmEnvelope.Parse(body);

        Assert.Contains('�', envelope.RequireData().GetProperty("name").GetString()!);
        Assert.True(envelope.RepairedInvalidUtf8);
        using var clean = DsmEnvelope.Parse(Encoding.UTF8.GetBytes("""{"success":true,"data":{"name":"é"}}"""));
        Assert.False(clean.RepairedInvalidUtf8);
    }

    // ------------------------------------------------------------ transport behaviour

    [Fact]
    public async Task Non_2xx_status_is_an_invalid_response()
    {
        var handler = new DelegateHandler((_, _) => Task.FromResult(FakeNas.Json("{}", System.Net.HttpStatusCode.InternalServerError)));
        using var transport = NewTransport(handler);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());
        Assert.Equal(DsmErrorKind.InvalidResponse, ex.Kind);
    }

    [Fact]
    public async Task Idempotent_calls_retry_exactly_once_after_a_timeout()
    {
        var calls = 0;
        var handler = new DelegateHandler((_, _) =>
        {
            calls++;
            return calls == 1
                ? throw new TaskCanceledException("timeout")
                : Task.FromResult(FakeNas.Json("""{"success":true,"data":{}}"""));
        });
        using var transport = NewTransport(handler);

        await transport.DiscoverAllAsync();

        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Idempotent_calls_give_up_after_the_second_timeout()
    {
        var handler = new DelegateHandler((_, _) => throw new TaskCanceledException("timeout"));
        using var transport = NewTransport(handler);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.True(ex.IsTimeout);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task Single_attempt_calls_are_never_retried()
    {
        var nas = new FakeNas().OnFunc("SYNO.Example", "set", _ => throw new TaskCanceledException("timeout"));
        using var transport = NewTransport(nas);
        transport.AdoptSession("sid", null);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.PerformAsync(new DsmApi("SYNO.Example", 3), "set"));

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.True(ex.IsTimeout);
        Assert.Single(nas.For("SYNO.Example", "set"));
    }

    [Fact]
    public async Task Network_failures_are_mapped_and_cancellation_is_distinguished()
    {
        var failing = new DelegateHandler((_, _) => throw new HttpRequestException("no route to host"));
        using var transport = NewTransport(failing);
        var network = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());
        Assert.Equal(DsmErrorKind.Network, network.Kind);
        Assert.False(network.IsTimeout);
        Assert.Equal(1, failing.CallCount);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        using var transport2 = NewTransport(new FakeNas());
        var cancelled = await Assert.ThrowsAsync<DsmException>(() => transport2.DiscoverAllAsync(cts.Token));
        Assert.Equal(DsmErrorKind.Cancelled, cancelled.Kind);
        Assert.True(DsmException.IsCancellation(cancelled));
    }

    [Fact]
    public async Task Post_requests_send_a_sorted_form_body_without_a_query()
    {
        var nas = new FakeNas().On("SYNO.Example", "set", """{"success":true,"data":{}}""");
        using var transport = NewTransport(nas);

        var parameters = new Dictionary<string, DsmParameter> { ["zeta"] = "z", ["alpha"] = "a b" };
        await transport.PerformAsync(new DsmApi("SYNO.Example", 3), "set", parameters, authenticated: false, DsmHttpMethod.Post);

        var call = nas.For("SYNO.Example", "set").Single();
        Assert.Equal(HttpMethod.Post, call.Method);
        Assert.Equal(string.Empty, call.Uri.Query);
        Assert.Equal("alpha=a%20b&api=SYNO.Example&method=set&version=3&zeta=z", call.Body);
    }

    [Fact]
    public async Task Perform_throws_the_mapped_error_for_a_failed_call()
    {
        var nas = new FakeNas().On("SYNO.Example", "set", """{"success":false,"error":{"code":106}}""");
        using var transport = NewTransport(nas);
        transport.AdoptSession("sid", null);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.PerformAsync(new DsmApi("SYNO.Example", 3), "set"));
        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
    }

    [Fact]
    public void Error_classification_helpers()
    {
        Assert.True(new DsmException(DsmErrorKind.InvalidCredentials).IsCredentialFailure);
        Assert.True(new DsmException(DsmErrorKind.OtpEnforced).IsCredentialFailure);
        Assert.False(new DsmException(DsmErrorKind.Network).IsCredentialFailure);
        Assert.True(new DsmException(DsmErrorKind.PermissionDenied) { Code = 105 }.ProvesSessionIsAlive);
        Assert.False(new DsmException(DsmErrorKind.ApiError) { Code = 4562 }.ProvesSessionIsAlive);
        Assert.False(new DsmException(DsmErrorKind.UnsupportedApi).ProvesSessionIsAlive);
        Assert.False(new DsmException(DsmErrorKind.UnsupportedApiVersion).ProvesSessionIsAlive);
        Assert.False(new DsmException(DsmErrorKind.SessionExpired).ProvesSessionIsAlive);
        Assert.Equal("4562", DsmException.CodeText(4562));
    }
}
