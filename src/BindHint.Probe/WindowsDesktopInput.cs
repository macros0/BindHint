using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BindHint.Steam;

namespace BindHint.Probe;

[SupportedOSPlatform("windows")]
public sealed class WindowsDesktopInput : IDisposable
{
    private const uint InputSink = 0x100, Remove = 1, RawInputData = 0x10000003;
    private const int Mouse = 0, Keyboard = 1;
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<Native.RawInputHeader>();
    private static readonly uint DeviceSize = (uint)Marshal.SizeOf<Native.RawInputDevice>();
    private static readonly int[] MouseKeys = [0x01, 0x02, 0x04, 0x05, 0x06];
    private readonly byte[] buffer = new byte[HeaderSize + 24];
    private readonly Action<int, bool> receive;
    private (nint Device, int X, int Y)? absolutePosition;
    private long nextMotion;
    public bool Registered { get; private set; }

    public WindowsDesktopInput(nint window, Action<int, bool> receive)
    {
        this.receive = receive;
        Registered = window != 0 && Register(window, InputSink);
    }

    public void Read(nint handle)
    {
        if (!Registered)
            return;
        uint size = (uint)buffer.Length;
        uint read = Native.GetRawInputData(handle, RawInputData, buffer, ref size, HeaderSize);
        if (read == uint.MaxValue || read < HeaderSize + 16)
            return;
        var device = MemoryMarshal.Read<nint>(buffer.AsSpan(8));
        if (device == 0)
            return;
        int type = BinaryPrimitives.ReadInt32LittleEndian(buffer);
        var data = buffer.AsSpan((int)HeaderSize);
        if (type == Keyboard)
        {
            int code = Word(data, 6) switch
            {
                0xa0 or 0xa1 => 0x10,
                0xa2 or 0xa3 => 0x11,
                0xa4 or 0xa5 => 0x12,
                0x5c => 0x5b,
                var key => key
            };
            if (code is > 0 and < 0xff)
                receive(code, (Word(data, 2) & 1) == 0);
        }
        else if (type == Mouse && read >= HeaderSize + 24)
        {
            ReadMouse(device, data);
        }
    }

    private void ReadMouse(nint device, ReadOnlySpan<byte> data)
    {
        int flags = Word(data, 4);
        for (int i = 0; i < MouseKeys.Length; i++)
        {
            int down = 1 << (i * 2);
            if ((flags & down) != 0)
                receive(MouseKeys[i], true);
            if ((flags & (down << 1)) != 0)
                receive(MouseKeys[i], false);
        }
        short delta = BinaryPrimitives.ReadInt16LittleEndian(data[6..]);
        if ((flags & 0x400) != 0 && delta != 0)
            receive(delta > 0 ? DesktopBinding.WheelUp : DesktopBinding.WheelDown, true);
        if ((flags & 0x800) != 0 && delta != 0)
            receive(delta > 0 ? DesktopBinding.WheelRight : DesktopBinding.WheelLeft, true);

        int x = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        int y = BinaryPrimitives.ReadInt32LittleEndian(data[16..]);
        bool moved = (x | y) != 0;
        if ((Word(data, 0) & 1) != 0)
        {
            var current = (device, x, y);
            moved = absolutePosition is { } previous && previous.Device == device && previous != current;
            absolutePosition = current;
        }
        long now = Environment.TickCount64;
        if (moved && now >= nextMotion)
        {
            nextMotion = now + 30;
            receive(DesktopBinding.MouseMove, true);
        }
    }

    private static ushort Word(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);

    private static bool Register(nint window, uint flags) => Native.RegisterRawInputDevices(
        [
            new() { UsagePage = 1, Usage = 6, Flags = flags, Target = window },
            new() { UsagePage = 1, Usage = 2, Flags = flags, Target = window }
        ], 2, DeviceSize);

    public void Dispose()
    {
        if (!Registered)
            return;
        Registered = false;
        Register(0, Remove);
    }
}
