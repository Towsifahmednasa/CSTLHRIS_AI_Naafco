using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Hrms.Platform;

/// <summary>
/// Ids that sort by the moment they were made, for .NET and for SQL Server alike. .NET compares a Guid from its first byte,
/// SQL Server begins with the last six, so a plain version 7 id comes back from the database in no order at all.
/// </summary>
/// <remarks>An id is not a secret: whoever knows one can guess others.</remarks>
public static class SortableId
{
    private const int StepsPerMillisecond = 100;
    private static long _last;

    public static Guid Next()
    {
        long last, step;
        do
        {
            last = Interlocked.Read(ref _last);
            // Never the same step twice in one process, however fast they are made.
            step = Math.Max(last + 1, (DateTime.UtcNow.Ticks - DateTime.UnixEpoch.Ticks) / (TimeSpan.TicksPerMillisecond / StepsPerMillisecond));
        }
        while (Interlocked.CompareExchange(ref _last, step, last) != last);

        var random = RandomNumberGenerator.GetInt32(1 << 19);
        Span<byte> id = stackalloc byte[16];
        BinaryPrimitives.WriteInt64BigEndian(id, step / StepsPerMillisecond << 16);
        BinaryPrimitives.WriteUInt16BigEndian(id[6..], (ushort)(0x7000 | (int)(step % StepsPerMillisecond) << 5 | random >> 14));
        Span<byte> tail = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(tail, step);
        tail[2..].CopyTo(id[10..]);
        BinaryPrimitives.WriteUInt16BigEndian(id[8..], (ushort)(0x8000 | (random & 0x3FFF)));
        return new(id, bigEndian: true);
    }
}
