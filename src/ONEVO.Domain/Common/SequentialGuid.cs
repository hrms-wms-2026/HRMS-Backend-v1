namespace ONEVO.Domain.Common;

/// <summary>
/// Row ids that SQL Server stores in insert order (improvements task 40b, DEC-168).
/// SQL Server sorts <c>uniqueidentifier</c> by bytes 10-15 first, then 8-9, so a time-ordered counter is written
/// there and the other bytes stay random; a new row then lands at the end of a table clustered on its id instead
/// of splitting a random page. Same layout as EF Core's SequentialGuidValueGenerator. Guid.CreateVersion7() puts
/// its time in the first bytes, which SQL Server compares last, so it is not ordered there.
/// The value is partly predictable: never use it for a token, code, challenge or anything else that must be secret.
/// </summary>
public static class SequentialGuid
{
    private static long _counter = DateTime.UtcNow.Ticks;

    public static Guid NewId()
    {
        Span<byte> bytes = stackalloc byte[16];
        Guid.NewGuid().TryWriteBytes(bytes);

        var counter = Interlocked.Increment(ref _counter);
        Span<byte> counterBytes = stackalloc byte[8];
        BitConverter.TryWriteBytes(counterBytes, counter);
        if (!BitConverter.IsLittleEndian)
            counterBytes.Reverse();

        bytes[08] = counterBytes[1];
        bytes[09] = counterBytes[0];
        bytes[10] = counterBytes[7];
        bytes[11] = counterBytes[6];
        bytes[12] = counterBytes[5];
        bytes[13] = counterBytes[4];
        bytes[14] = counterBytes[3];
        bytes[15] = counterBytes[2];
        return new Guid(bytes);
    }
}
