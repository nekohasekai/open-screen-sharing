namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record AudioFormat(long FormatID, int SampleRate, int Channels, int FramesPerPacket, byte[] MagicCookie)
{
    public const long LinearPcm = 0x6c70636d;

    public bool Equals(AudioFormat? other) =>
        other is not null
        && FormatID == other.FormatID
        && SampleRate == other.SampleRate
        && Channels == other.Channels
        && FramesPerPacket == other.FramesPerPacket
        && MagicCookie.AsSpan().SequenceEqual(other.MagicCookie);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(FormatID);
        hash.Add(SampleRate);
        hash.Add(Channels);
        hash.Add(FramesPerPacket);
        hash.AddBytes(MagicCookie);
        return hash.ToHashCode();
    }
}

public sealed record AudioAccessUnit(byte[] Data, long Timestamp, int Lost);
