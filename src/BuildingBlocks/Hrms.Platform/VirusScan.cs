using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace Hrms.Platform;

/// <summary>Looks for harmful programs in what people upload.</summary>
public interface IVirusScanner
{
    bool IsOn { get; }

    /// <summary>The name of what was found, or null for a clean file. Throws when the scanner gives no clear answer.</summary>
    Task<string?> FindAsync(Stream content, CancellationToken ct);
}

/// <summary>Asks a ClamAV server ("clamd") by its INSTREAM command. Off until "VirusScan:Host" is set.</summary>
public sealed class ClamScanner(IConfiguration configuration) : IVirusScanner
{
    private const int Piece = 64 * 1024;

    private readonly string? _host = configuration["VirusScan:Host"];
    private readonly int _port = configuration.GetValue("VirusScan:Port", 3310);

    public bool IsOn => !string.IsNullOrWhiteSpace(_host);

    public async Task<string?> FindAsync(Stream content, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(5));
        using var client = new TcpClient();
        await client.ConnectAsync(_host!, _port, limit.Token);
        await using var stream = client.GetStream();
        await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), limit.Token);
        // Every piece says first how long it is. A piece of length 0 is the end.
        var buffer = new byte[4 + Piece];
        int read;
        do
        {
            read = await content.ReadAtLeastAsync(buffer.AsMemory(4, Piece), Piece, false, limit.Token);
            BinaryPrimitives.WriteInt32BigEndian(buffer, read);
            await stream.WriteAsync(buffer.AsMemory(0, 4 + read), limit.Token);
        }
        while (read > 0);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var answer = (await reader.ReadToEndAsync(limit.Token)).Trim('\0', ' ', '\n');
        // "stream: OK" or "stream: Name-Of-It FOUND"; anything else, such as a file that is too long for the scanner, is no answer.
        return answer.EndsWith(": OK", StringComparison.Ordinal) ? null
            : answer.EndsWith(" FOUND", StringComparison.Ordinal) ? answer[..^6].Split(": ", 2)[^1]
            : throw new IOException($"The virus scanner answered: {Words.Cut(answer, 200)}");
    }
}
