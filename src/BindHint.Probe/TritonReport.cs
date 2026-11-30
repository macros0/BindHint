namespace BindHint.Probe;

public enum PaddleSample
{
    Ignore,
    Disconnected,
    Released,
    Held
}

public static class TritonReport
{
    // Wire format reference: https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/steam/controller_structs.h
    public static PaddleSample Decode(ReadOnlySpan<byte> report)
    {
        if (report.Length >= 2 && report[0] is 0x46 or 0x79 && report[1] == 1)
            return PaddleSample.Disconnected;

        // Report ID, sequence number, then the packed little-endian button bitfield.
        if (report.Length < 46 || report[0] is not (0x42 or 0x45 or 0x47))
            return PaddleSample.Ignore;

        // L4 is bit 17 of the bitfield (left upper paddle).
        return (report[4] & 0x02) != 0 ? PaddleSample.Held : PaddleSample.Released;
    }
}

public sealed class PaddleTracker
{
    public PaddleSample State { get; private set; }

    public bool Observe(PaddleSample sample)
    {
        if (sample == PaddleSample.Ignore)
            return false;

        PaddleSample next = sample == PaddleSample.Disconnected ? PaddleSample.Ignore : sample;
        if (State == next)
            return false;

        State = next;
        return true;
    }
}
