using System.IO.Pipes;
using Ferry.App.Intake;

namespace Ferry.App.Tests;

public class HandleInheritanceTests
{
    [Fact]
    public void Clearing_makes_an_inheritable_pipe_end_non_inheritable()
    {
        using var server = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        using var client = new AnonymousPipeClientStream(PipeDirection.In, server.GetClientHandleAsString());
        nint handle = client.SafePipeHandle.DangerousGetHandle();
        Assert.True(HandleInheritance.IsInheritable(handle));

        Assert.True(HandleInheritance.TryClear(handle));

        Assert.False(HandleInheritance.IsInheritable(handle));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("99999999999999999999")]
    public void A_handle_that_is_not_a_usable_number_is_refused(string text)
    {
        Assert.False(HandleInheritance.TryClear(text));
    }
}
