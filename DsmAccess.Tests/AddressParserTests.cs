using DsmAccess.Core.Networking;

namespace DsmAccess.Tests;

public class AddressParserTests
{
    private static DsmEndpoint ParseDirect(string input)
    {
        var result = AddressParser.Parse(input);
        Assert.True(result.IsSuccess, $"'{input}' failed with {result.Error}");
        Assert.Equal(NasConnectionKind.Direct, result.Target!.Kind);
        return result.Target.Endpoint!;
    }

    [Theory]
    [InlineData("nas.dom", true, "nas.dom", 5001)]
    [InlineData("192.168.1.10", true, "192.168.1.10", 5001)]
    [InlineData("  nas.dom  ", true, "nas.dom", 5001)]
    [InlineData("192.168.1.10:5000", true, "192.168.1.10", 5000)]
    [InlineData("192.168.1.10:5001", true, "192.168.1.10", 5001)]
    [InlineData("nas.dom:8443", true, "nas.dom", 8443)]
    [InlineData("nas.dom/ignored/path", true, "nas.dom", 5001)]
    [InlineData("https://nas.dom", true, "nas.dom", 443)]
    [InlineData("https://nas.dom/", true, "nas.dom", 443)]
    [InlineData("https://nas.dom:8443", true, "nas.dom", 8443)]
    [InlineData("https://nas.dom:8443/", true, "nas.dom", 8443)]
    [InlineData("https://nas.dom:5001/webman/index.cgi?x=1#f", true, "nas.dom", 5001)]
    [InlineData("http://nas.dom", false, "nas.dom", 80)]
    [InlineData("http://nas.dom:5000", false, "nas.dom", 5000)]
    [InlineData("HTTPS://NAS.dom", true, "NAS.dom", 443)]
    [InlineData("[fe80::1]:5001", true, "fe80::1", 5001)]
    [InlineData("[fe80::1]", true, "fe80::1", 5001)]
    [InlineData("fe80::1", true, "fe80::1", 5001)]
    [InlineData("https://[fe80::1]", true, "fe80::1", 443)]
    [InlineData("https://[fe80::1]:8443", true, "fe80::1", 8443)]
    public void Parses_direct_addresses(string input, bool https, string host, int port)
    {
        var endpoint = ParseDirect(input);
        Assert.Equal(new DsmEndpoint(https, host, port), endpoint);
    }

    [Fact]
    public void Host_is_canonical_lower_case_and_so_are_the_store_keys()
    {
        // One identity rule for equality, profiles and store keys (was: host kept as typed, keys lower-cased).
        var endpoint = ParseDirect("NAS.Local");
        Assert.Equal("nas.local", endpoint.Host);
        Assert.Equal("nas.local:5001", endpoint.TrustStoreKey);
        Assert.Equal("alex@https://nas.local:5001", endpoint.CredentialStoreKey("alex"));
    }

    [Theory]
    [InlineData("", AddressParseError.Empty)]
    [InlineData("   ", AddressParseError.Empty)]
    [InlineData("ftp://nas.dom", AddressParseError.InvalidScheme)]
    [InlineData("nas.dom:0", AddressParseError.InvalidPort)]
    [InlineData("nas.dom:65536", AddressParseError.InvalidPort)]
    [InlineData("nas.dom:abc", AddressParseError.InvalidPort)]
    [InlineData("nas.dom:", AddressParseError.InvalidPort)]
    [InlineData("nas.dom:-1", AddressParseError.InvalidPort)]
    [InlineData("nas.dom:+5001", AddressParseError.InvalidPort)]
    [InlineData("https://nas.dom:99999", AddressParseError.InvalidPort)]
    [InlineData("https://user:pass@nas.dom", AddressParseError.UserInfoNotAllowed)]
    [InlineData("user@nas.dom", AddressParseError.UserInfoNotAllowed)]
    [InlineData("https://", AddressParseError.InvalidHost)]
    [InlineData("[fe80::1", AddressParseError.InvalidHost)]
    [InlineData("[nas.dom]:5001", AddressParseError.InvalidHost)]
    [InlineData("a b.dom", AddressParseError.InvalidHost)]
    [InlineData("1:2:3", AddressParseError.InvalidHost)]
    public void Rejects_invalid_addresses(string input, AddressParseError expected)
    {
        var result = AddressParser.Parse(input);
        Assert.False(result.IsSuccess);
        Assert.Equal(expected, result.Error);
    }

    [Fact]
    public void Null_input_is_empty()
    {
        Assert.Equal(AddressParseError.Empty, AddressParser.Parse(null).Error);
    }

    [Theory]
    [InlineData("qc:My-NAS-42", "My-NAS-42")]
    [InlineData("QC:My-NAS-42", "My-NAS-42")]
    [InlineData("qc: my-nas ", "my-nas")]
    [InlineData("quickconnect.to/MyNas", "MyNas")]
    [InlineData("https://quickconnect.to/MyNas", "MyNas")]
    public void Parses_quickconnect_targets(string input, string id)
    {
        var result = AddressParser.Parse(input);
        Assert.True(result.IsSuccess);
        Assert.Equal(NasConnectionKind.QuickConnect, result.Target!.Kind);
        Assert.Equal(id, result.Target.QuickConnectId);
        Assert.Null(result.Target.Endpoint);
    }

    [Theory]
    [InlineData("qc:")]
    [InlineData("qc:my.nas")]
    [InlineData("qc:42-NAS")]
    [InlineData("qc:my-nas-")]
    [InlineData("qc:ménas")]
    public void Rejects_invalid_quickconnect_ids(string input)
    {
        Assert.Equal(AddressParseError.InvalidQuickConnectId, AddressParser.Parse(input).Error);
    }

    [Theory]
    [InlineData("My-NAS-42", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData("42-NAS", false)]
    [InlineData("my-nas-", false)]
    [InlineData("my.nas", false)]
    [InlineData("ménas", false)]
    [InlineData("my-nas\n", false)]
    public void Validates_quickconnect_identifiers(string id, bool valid)
    {
        Assert.Equal(valid, QuickConnectIdentifier.IsValid(id));
    }

    [Fact]
    public void Sixty_four_character_id_is_invalid_and_sixty_three_is_valid()
    {
        Assert.False(QuickConnectIdentifier.IsValid(new string('a', 64)));
        Assert.True(QuickConnectIdentifier.IsValid(new string('a', 63)));
    }

    [Fact]
    public void QuickConnect_targets_compare_ids_case_insensitively_and_build_store_keys()
    {
        var a = NasConnectionTarget.QuickConnect("My-NAS");
        var b = NasConnectionTarget.QuickConnect("my-nas");
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal("alex@quickconnect://my-nas", a.CredentialStoreKey("alex"));
        Assert.NotEqual<NasConnectionTarget>(a, NasConnectionTarget.Direct(new DsmEndpoint(true, "my-nas", 5001)));
    }

    [Fact]
    public void Endpoint_formats_ipv6_hosts_with_brackets()
    {
        Assert.Equal("https://[fe80::1]:5001", new DsmEndpoint(true, "fe80::1", 5001).ToString());
    }

    [Theory]
    [InlineData("5001", true, 5001)]
    [InlineData("1", true, 1)]
    [InlineData("65535", true, 65535)]
    [InlineData("", false, 0)]
    [InlineData("abc", false, 0)]
    [InlineData("0", false, 0)]
    [InlineData("65536", false, 0)]
    [InlineData("-1", false, 0)]
    [InlineData(" 5001", false, 0)]
    public void Validates_ports(string text, bool valid, int expected)
    {
        Assert.Equal(valid, AddressParser.TryParsePort(text, out var port));
        Assert.Equal(expected, port);
    }
}
