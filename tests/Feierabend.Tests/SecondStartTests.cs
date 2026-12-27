using System.IO.Pipes;

namespace Feierabend.Tests;

public class SecondStartTests
{
    [Theory]
    [InlineData("1.1.0", "1.2.0", true)]
    [InlineData("1.9.0", "1.10.0", true)]
    [InlineData("1.2.0", "1.2.0", false)]
    [InlineData("1.2.0", "1.1.0", false)]
    public async Task Only_a_newer_version_makes_the_running_one_quit(string running, string started, bool quits)
    {
        var stop = TestContext.Current.CancellationToken;
        var name = $"Feierabend.Test.{Guid.NewGuid():N}";
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await Task.WhenAll(server.WaitForConnectionAsync(stop), client.ConnectAsync(stop));

        var ask = Program.Ask(client, Version.Parse(started), stop);
        Assert.Equal(quits, await Program.Answer(server, Version.Parse(running), stop));
        await server.DisposeAsync(); // as the app does after each second start
        Assert.Equal(quits, await ask);
    }
}
