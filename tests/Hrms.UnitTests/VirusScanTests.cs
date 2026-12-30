using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Hrms.Platform;
using Microsoft.Extensions.Configuration;

namespace Hrms.UnitTests;

public class VirusScanTests
{
    /// <summary>Speaks like a ClamAV server: reads the pieces, then gives the answer.</summary>
    private static async Task<(string Command, byte[] Content)> Serve(TcpListener listener, string answer)
    {
        using var client = await listener.AcceptTcpClientAsync();
        await using var stream = client.GetStream();
        var command = new byte[10];
        await stream.ReadExactlyAsync(command);
        using var content = new MemoryStream();
        for (var size = new byte[4]; ;)
        {
            await stream.ReadExactlyAsync(size);
            var length = BinaryPrimitives.ReadInt32BigEndian(size);
            if (length == 0)
                break;
            var piece = new byte[length];
            await stream.ReadExactlyAsync(piece);
            content.Write(piece);
        }
        await stream.WriteAsync(Encoding.ASCII.GetBytes(answer + "\0"));
        return (Encoding.ASCII.GetString(command), content.ToArray());
    }

    [Theory]
    [InlineData("stream: OK", null)]
    [InlineData("stream: Eicar-Test-Signature FOUND", "Eicar-Test-Signature")]
    [InlineData("INSTREAM size limit exceeded. ERROR", "!")]
    public async Task The_whole_file_reaches_the_scanner_and_only_a_clear_answer_counts(string answer, string? expected)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var settings = new Dictionary<string, string?> { ["VirusScan:Host"] = "127.0.0.1", ["VirusScan:Port"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString() };
        var scanner = new ClamScanner(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        var file = Enumerable.Range(0, 200_000).Select(i => (byte)i).ToArray();
        var server = Serve(listener, answer);
        if (expected == "!")
            await Assert.ThrowsAsync<IOException>(() => scanner.FindAsync(new MemoryStream(file), default));
        else
            Assert.Equal(expected, await scanner.FindAsync(new MemoryStream(file), default));
        var (command, content) = await server;
        Assert.Equal("zINSTREAM\0", command);
        Assert.Equal(file, content);
    }
}
