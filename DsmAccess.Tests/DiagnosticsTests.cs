using DsmAccess.Core.Networking;

namespace DsmAccess.Tests;

public class DiagnosticsTests
{
    [Fact]
    public void Chain_lists_distinct_messages_from_outer_to_inner()
    {
        var inner = new InvalidOperationException("The remote certificate is invalid.");
        var middle = new HttpRequestException("The SSL connection could not be established.", inner);
        var outer = new DsmException(DsmErrorKind.Network, "The SSL connection could not be established.", middle);

        Assert.Equal("The SSL connection could not be established. > The remote certificate is invalid.", DsmException.Chain(outer));
    }

    [Fact]
    public void Chain_of_a_single_exception_is_its_message()
    {
        Assert.Equal("boom", DsmException.Chain(new InvalidOperationException("boom")));
    }
}
