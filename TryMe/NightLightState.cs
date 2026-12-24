namespace TryMe;

/// <summary>
/// The "Night light" switch as Windows keeps it: a small binary record (Bond) in the registry.
/// There is no public API. The record holds a time and an inner record; two bytes at the start of
/// the inner one mean "on". Everything that is not understood is copied as it was, and a record of
/// another shape is refused, so Windows never gets something it did not write itself.
/// </summary>
public static class NightLightState
{
    static ReadOnlySpan<byte> Head => [0x43, 0x42, 0x01, 0x00, 0x0A, 0x02, 0x01, 0x00, 0x2A, 0x06];
    static ReadOnlySpan<byte> Middle => [0x2A, 0x2B, 0x0E];
    static ReadOnlySpan<byte> Inner => [0x43, 0x42, 0x01, 0x00];
    static ReadOnlySpan<byte> OnMark => [0x10, 0x00];

    /// <summary>Whether Night light is on; null when the record has another shape.</summary>
    public static bool? IsOn(byte[] data) => Find(data, out int inner, out _, out _) ? data.AsSpan(inner + Inner.Length).StartsWith(OnMark) : null;

    /// <summary>When the switch was last changed (Unix seconds); null when the record has another shape.</summary>
    public static long? Time(byte[] data) => Find(data, out _, out _, out long time) ? time : null;

    /// <summary>The same record with the switch on or off and a new time; null when it has another shape.</summary>
    public static byte[]? With(byte[] data, bool on, long unixSeconds)
    {
        if (!Find(data, out int inner, out int length, out _)) return null;
        ReadOnlySpan<byte> body = data.AsSpan(inner + Inner.Length, length - Inner.Length);
        if (body.StartsWith(OnMark)) body = body[OnMark.Length..];
        var result = new List<byte>(data.Length + 4);
        result.AddRange(Head);
        for (ulong v = (ulong)unixSeconds; ; v >>= 7)
        {
            result.Add((byte)(v >= 0x80 ? v & 0x7F | 0x80 : v));
            if (v < 0x80) break;
        }
        result.AddRange(Middle);
        result.Add((byte)(Inner.Length + (on ? OnMark.Length : 0) + body.Length));
        result.AddRange(Inner);
        if (on) result.AddRange(OnMark);
        result.AddRange(body);
        result.AddRange(data.AsSpan(inner + length));
        return result.ToArray();
    }

    static bool Find(byte[] data, out int inner, out int length, out long time)
    {
        (inner, length, time) = (0, 0, 0);
        ReadOnlySpan<byte> d = data;
        if (!d.StartsWith(Head)) return false;
        int p = Head.Length, shift = 0;
        while (true) // the time, seven bits per byte
        {
            if (p >= d.Length || shift > 56) return false;
            time |= (long)(d[p] & 0x7F) << shift;
            shift += 7;
            if (d[p++] < 0x80) break;
        }
        if (!d[p..].StartsWith(Middle)) return false;
        p += Middle.Length;
        if (p >= d.Length) return false;
        length = d[p++];
        // One length byte only, with room for the two extra bytes: a longer record is not this one.
        if (length < Inner.Length || length > 0x7D || p + length > d.Length || !d[p..].StartsWith(Inner)) return false;
        inner = p;
        return true;
    }
}
