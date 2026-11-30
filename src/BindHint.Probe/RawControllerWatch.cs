using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BindHint.Steam;

namespace BindHint.Probe;

[SupportedOSPlatform("windows")]
internal sealed class RawControllerWatch(SteamProfileSource? steam, Action<ControllerSnapshot>? receive = null)
{
    private const ushort ValveVendor = 0x28DE;
    private const ushort ControllerUsagePage = 0xFF00;
    private const ushort ControllerUsage = 1;
    private const uint Hid = 2;
    private const uint InputMessage = 0x00FF;
    private const uint DeviceChangeMessage = 0x00FE;
    private const uint TimerMessage = 0x0113;
    private const uint DeviceInfo = 0x2000000B;
    private const uint InputData = 0x10000003;
    private const uint InputSink = 0x0100;
    private const uint DeviceNotify = 0x2000;
    private static readonly int HeaderSize = Marshal.SizeOf<Native.RawInputHeader>();

    private readonly Dictionary<nint, Controller> controllers = [];
    private readonly Stopwatch elapsed = new();
    private byte[] inputBuffer = [];
    private TimeSpan? duration;
    private CancellationToken cancellation;
    private TimeSpan profileCheckDue;
    private SteamProfile? profile;
    private ControllerSnapshot? lastSnapshot;
    private Exception? callbackError;
    private int hidReports;
    private int stateReports;

    public static int ListDevices()
    {
        var devices = GetControllers();
        foreach (var entry in devices)
            Console.WriteLine(Describe(entry.Handle, entry.Info));

        if (devices.Count > 0)
            return 0;

        Console.WriteLine("No Steam Controller (2026) Raw Input collection found in this session.");
        return 2;
    }

    public int Run(TimeSpan? timeLimit, CancellationToken stop = default)
    {
        duration = timeLimit;
        cancellation = stop;
        var procedure = new Native.WindowProcedure(WindowProc);
        string className = $"BindHintProbe{Environment.ProcessId}";
        nint instance = Native.GetModuleHandle(null);
        var windowClass = new Native.WindowClass
        {
            Procedure = procedure,
            Instance = instance,
            ClassName = className
        };

        if (Native.RegisterClass(ref windowClass) == 0)
            throw NativeError("RegisterClass");

        nint window = 0;
        try
        {
            // A message-only window can receive background input without showing UI or taking focus.
            window = Native.CreateWindowEx(0, className, "", 0, 0, 0, 0, 0, -3, 0, instance, 0);
            if (window == 0)
                throw NativeError("CreateWindowEx");

            var registration = new Native.RawInputDevice
            {
                UsagePage = ControllerUsagePage,
                Usage = ControllerUsage,
                Flags = InputSink | DeviceNotify,
                Target = window
            };
            if (!Native.RegisterRawInputDevices(ref registration, 1, (uint)Marshal.SizeOf<Native.RawInputDevice>()))
                throw NativeError("RegisterRawInputDevices");

            foreach (var entry in GetControllers())
                AddController(entry.Handle, entry.Info);

            if (receive == null && duration.HasValue)
                Console.WriteLine($"Listening for {duration.Value.TotalSeconds:0} s. Keep the game focused and hold/release L4.");
            elapsed.Start();
            RefreshProfile();
            if (Native.SetTimer(window, 1, 250, 0) == 0)
                throw NativeError("SetTimer");

            int result;
            while ((result = Native.GetMessage(out var message, 0, 0, 0)) > 0)
                Native.DispatchMessage(ref message);
            if (result < 0)
                throw NativeError("GetMessage");
            if (callbackError != null)
                throw new Win32Exception($"Raw Input callback failed: {callbackError.Message}");
        }
        finally
        {
            if (window != 0)
                Native.DestroyWindow(window);
            Native.UnregisterClass(className, instance);
            GC.KeepAlive(procedure);
        }

        if (receive != null)
            return 0;

        Console.WriteLine($"HID reports: {hidReports}; decoded state reports: {stateReports}");
        if (stateReports != 0)
            return 0;

        Console.WriteLine("No supported button state received. The active layer is unknown.");
        return 2;
    }

    private nint WindowProc(nint window, uint message, nuint wParam, nint lParam)
    {
        try
        {
            switch (message)
            {
                case InputMessage:
                    ReadReports(lParam);
                    break;
                case DeviceChangeMessage when wParam == 1 && TryGetControllerInfo(lParam, out var info):
                    AddController(lParam, info);
                    break;
                case DeviceChangeMessage when wParam == 2 && controllers.Remove(lParam):
                    Print(lParam, "Disconnected. Active layer unknown.");
                    PublishSnapshot();
                    break;
                case TimerMessage:
                    if (cancellation.IsCancellationRequested || elapsed.Elapsed >= duration)
                        Native.PostQuitMessage(0);
                    else
                    {
                        ExpireSilentControllers();
                        if (elapsed.Elapsed >= profileCheckDue)
                            RefreshProfile();
                    }
                    break;
            }
        }
        catch (Exception error)
        {
            callbackError = error;
            Native.PostQuitMessage(1);
        }

        return Native.DefWindowProc(window, message, wParam, lParam);
    }

    private void ReadReports(nint input)
    {
        uint byteCount = 0;
        uint headerSize = (uint)HeaderSize;
        if (Native.GetRawInputData(input, InputData, null, ref byteCount, headerSize) == uint.MaxValue ||
            byteCount < headerSize + 8)
            return;

        if (inputBuffer.Length < byteCount)
            inputBuffer = new byte[byteCount];
        uint copied = Native.GetRawInputData(input, InputData, inputBuffer, ref byteCount, headerSize);
        if (copied == uint.MaxValue || copied < headerSize + 8)
            return;

        var header = MemoryMarshal.Read<Native.RawInputHeader>(inputBuffer);
        if (header.Type != Hid || !controllers.TryGetValue(header.Device, out var controller))
            return;

        uint reportSize = BitConverter.ToUInt32(inputBuffer, HeaderSize);
        uint reportCount = BitConverter.ToUInt32(inputBuffer, HeaderSize + 4);
        int offset = HeaderSize + 8;
        if (reportSize == 0 || reportCount > (copied - offset) / reportSize)
            return;

        for (int index = 0; index < reportCount; index++, offset += (int)reportSize)
        {
            hidReports++;
            PaddleSample sample = TritonReport.Decode(inputBuffer.AsSpan(offset, (int)reportSize));
            if (sample is PaddleSample.Held or PaddleSample.Released)
            {
                controller.LastReport = elapsed.Elapsed;
                stateReports++;
            }

            if (controller.Tracker.Observe(sample))
            {
                PrintState(header.Device, controller.Tracker.State);
                PublishSnapshot();
            }
        }
    }

    private void ExpireSilentControllers()
    {
        foreach (var (handle, controller) in controllers)
        {
            if (elapsed.Elapsed - controller.LastReport >= TimeSpan.FromSeconds(2) &&
                controller.Tracker.Observe(PaddleSample.Disconnected))
            {
                PrintState(handle, controller.Tracker.State);
                PublishSnapshot();
            }
        }
    }

    private void AddController(nint handle, Native.HidDeviceInfo info)
    {
        if (controllers.TryAdd(handle, new Controller()))
            Print(handle, $"HID collection {info.Vendor:X4}:{info.Product:X4}. Waiting for a button state.");
    }

    private void RefreshProfile()
    {
        profileCheckDue = elapsed.Elapsed + TimeSpan.FromSeconds(1);
        SteamProfile current = steam?.Read(SteamInstallation.ForegroundPid()) ?? new(null, "Steam installation not found.");
        if (current == profile)
            return;

        profile = current;
        if (receive != null)
        {
            PublishSnapshot();
            return;
        }

        Console.WriteLine(ProfilePreview.DescribeProfile(current));
        foreach (var (handle, controller) in controllers)
        {
            if (controller.Tracker.State != PaddleSample.Ignore)
                PrintState(handle, controller.Tracker.State);
        }
    }

    private void PrintState(nint handle, PaddleSample state)
    {
        if (receive != null)
            return;

        if (state == PaddleSample.Ignore)
        {
            Print(handle, "Active layer unknown.");
            return;
        }

        bool held = state == PaddleSample.Held;
        string paddle = held ? "L4 held    " : "L4 released";
        string hints = ProfilePreview.DescribeBindings(profile?.Layout?.View(held));
        Print(handle, $"{paddle} | {hints}");
    }

    private void PublishSnapshot()
    {
        if (receive == null || profile == null)
            return;

        var active = controllers.Values.Select(controller => controller.Tracker.State)
            .Where(state => state != PaddleSample.Ignore).Take(2).ToArray();
        var snapshot = new ControllerSnapshot(profile, active.Length == 1 ? active[0] == PaddleSample.Held : null,
            active.Length > 1);
        if (snapshot == lastSnapshot)
            return;

        lastSnapshot = snapshot;
        receive(snapshot);
    }

    private void Print(nint handle, string message)
    {
        if (receive == null)
            Console.WriteLine($"[{elapsed.Elapsed.TotalSeconds,6:F2}s] device {handle:X}: {message}");
    }

    private static string Describe(nint handle, Native.HidDeviceInfo info) =>
        $"device {handle:X}: {info.Vendor:X4}:{info.Product:X4} usage {info.UsagePage:X4}:{info.Usage:X4}";

    private static List<(nint Handle, Native.HidDeviceInfo Info)> GetControllers()
    {
        uint entrySize = (uint)Marshal.SizeOf<Native.RawDeviceEntry>();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint count = 0;
            if (Native.GetRawInputDeviceList(null, ref count, entrySize) == uint.MaxValue)
                throw NativeError("GetRawInputDeviceList");
            if (count == 0)
                return [];

            var entries = new Native.RawDeviceEntry[count];
            uint read = Native.GetRawInputDeviceList(entries, ref count, entrySize);
            if (read == uint.MaxValue)
            {
                if (Marshal.GetLastWin32Error() == 122) // Device list grew between calls.
                    continue;
                throw NativeError("GetRawInputDeviceList");
            }

            var result = new List<(nint, Native.HidDeviceInfo)>();
            foreach (var entry in entries.AsSpan(0, (int)read))
            {
                if (entry.Type == Hid && TryGetControllerInfo(entry.Device, out var info))
                    result.Add((entry.Device, info));
            }
            return result;
        }

        throw new Win32Exception("The Raw Input device list kept changing.");
    }

    private static bool TryGetControllerInfo(nint device, out Native.HidDeviceInfo info)
    {
        uint size = (uint)Marshal.SizeOf<Native.HidDeviceInfo>();
        info = new Native.HidDeviceInfo { Size = size };
        return Native.GetRawInputDeviceInfo(device, DeviceInfo, ref info, ref size) != uint.MaxValue &&
            info.Type == Hid && info.Vendor == ValveVendor && info.Product is 0x1302 or 0x1304 &&
            info.UsagePage == ControllerUsagePage && info.Usage == ControllerUsage;
    }

    private static Win32Exception NativeError(string function)
    {
        int code = Marshal.GetLastWin32Error();
        return new Win32Exception(code, $"{function}: {new Win32Exception(code).Message} ({code})");
    }

    private sealed class Controller
    {
        public PaddleTracker Tracker { get; } = new();
        public TimeSpan LastReport { get; set; }
    }
}
