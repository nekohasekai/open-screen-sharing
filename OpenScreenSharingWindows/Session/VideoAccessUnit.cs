namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed record VideoAccessUnit(
    byte[] Data,
    bool IsSync,
    double PresentationTime,
    int Band,
    int Bands,
    long FrameID,
    bool FrameEnd,
    int ChangedBands,
    bool Discontinuity,
    double Arrival,
    double? Composed);
