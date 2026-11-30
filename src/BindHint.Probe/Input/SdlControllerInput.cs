using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using static BindHint.Input.Sdl3Native;

namespace BindHint.Input;

// Construct, poll, and dispose on the application main thread.
public sealed class SdlControllerInput : IDisposable
{
    private const int ButtonCount = 26;
    private const int RequiredVersion = 3004018;
    private ControllerDevice? selected;
    private nint handle;
    private ControllerButtons available;
    private ControllerButtons? buttons;
    private bool receivedReport;
    private bool disposed;
    private int touchpads;
    private bool hasGyro, hasAccelerometer, gyroEnabled, accelEnabled, motionError, requestedMotion;
    private (Vector3 Value, long At)? gyro, acceleration;
    private string? openError;
    private string? preferredPath;
    private bool selectDevice = true;
    private long retryOpenAt;

    public SdlControllerInput()
    {
        int version = SDL_GetVersion();
        Version = $"{version / 1000000}.{version / 1000 % 1000}.{version % 1000}";
        if (version != RequiredVersion)
            throw new InvalidOperationException($"Требуется SDL 3.4.18. Загружена SDL {Version}.");

        SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS", "1");
        SDL_SetHint("SDL_JOYSTICK_HIDAPI", "1");
        SDL_SetHint("SDL_JOYSTICK_HIDAPI_STEAM", "1");
        SDL_SetHint("SDL_JOYSTICK_HIDAPI_STEAMDECK", "0");
        if (SDL_Init(InitGamepad) == 0)
        {
            string error = LastError();
            SDL_Quit();
            throw new InvalidOperationException($"SDL_Init: {error}");
        }

        Devices = EnumerateDevices();
    }

    public string Version { get; }
    public IReadOnlyList<ControllerDevice> Devices { get; private set; }
    public ControllerState? Current { get; private set; }
    public string? PreferredPath
    {
        get => preferredPath;
        set
        {
            if (string.Equals(preferredPath, value, StringComparison.OrdinalIgnoreCase))
                return;
            preferredPath = value;
            selectDevice = true;
        }
    }
    public bool DevicesChanged { get; private set; }
    public string Status => openError ?? (selected != null ? selected.Description : Devices.Count(device => device.IsTriton) > 1
        ? "Выберите Steam Controller в настройках."
        : "Ожидание Steam Controller. Запускайте BindHint отдельно от Steam.");

    public void Poll(Action<ControllerState?> inputChanged)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        DevicesChanged = false;
        if (selectDevice || (openError != null && Environment.TickCount64 >= retryOpenAt))
        {
            selectDevice = false;
            SelectDevice(inputChanged);
        }
        while (SDL_PollEvent(out var input) != 0)
        {
            if (input.Type is Added or Removed or Remapped)
            {
                if (input.Id == selected?.Id && input.Type is Removed or Remapped)
                    Disconnect(inputChanged);
                Devices = EnumerateDevices();
                DevicesChanged = true;
                SelectDevice(inputChanged);
                continue;
            }

            if (selected?.Id != input.Id)
                continue;

            if (input.Type is AxisMotion or ButtonDown or ButtonUp or UpdateComplete or >= TouchDown and <= TouchUp)
                receivedReport = true;
            if (input.Type is ButtonDown or ButtonUp && input.Button < ButtonCount && buttons is ControllerButtons previous)
            {
                var flag = (ControllerButtons)(1u << input.Button);
                var next = input.Type == ButtonDown ? previous | flag : previous & ~flag;
                if (next != previous)
                {
                    buttons = next;
                    Current = Current! with { Buttons = next };
                    inputChanged(Current);
                }
            }
            else if (input.Type == SensorUpdate && (gyroEnabled || accelEnabled))
            {
                var reading = (new Vector3(input.X, input.Y, input.Z), Environment.TickCount64);
                if (input.Sensor == Gyro && gyroEnabled)
                    gyro = reading;
                else if (input.Sensor == Accelerometer && accelEnabled)
                    acceleration = reading;
            }
        }

        if (handle == 0)
            return;
        if (SDL_GamepadConnected(handle) == 0)
        {
            Disconnect(inputChanged);
            Devices = EnumerateDevices();
            DevicesChanged = true;
            selectDevice = true;
            return;
        }

        bool firstReport = receivedReport && !buttons.HasValue;
        if (firstReport)
            buttons = ReadButtons();
        if (receivedReport)
            Current = ReadState();
        if (firstReport)
            inputChanged(Current);
    }

    public void MonitorMotion(bool enabled, bool preserveDeviceSettings = false)
    {
        if (enabled == requestedMotion)
            return;
        requestedMotion = enabled;
        if (!enabled && preserveDeviceSettings)
        {
            // Steam may have enabled its own gyro since we turned the IMU on.
            // An SDL disable would write IMU_MODE_OFF to the same device.
            gyro = acceleration = null;
        }
        else if (handle != 0)
            ConfigureSensors();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        CloseDevice();
        SDL_Quit();
    }

    private void SelectDevice(Action<ControllerState?> inputChanged)
    {
        ControllerDevice[] candidates = Devices.Where(device => device.IsTriton).ToArray();
        var candidate = string.IsNullOrEmpty(PreferredPath)
            ? (candidates.Length == 1 ? candidates[0] : null)
            : candidates.FirstOrDefault(device => device.Path.Equals(PreferredPath, StringComparison.OrdinalIgnoreCase));
        if (candidate == null && selected == null)
            openError = null;
        if (candidate?.Id == selected?.Id)
            return;
        Disconnect(inputChanged);
        if (candidate == null)
            return;

        handle = SDL_OpenGamepad(candidate.Id);
        if (handle == 0)
        {
            openError = $"Не удалось открыть {candidate.Description}. {LastError()}";
            retryOpenAt = Environment.TickCount64 + 1000;
            return;
        }

        selected = candidate;
        for (int i = 0; i < ButtonCount; i++)
            if (SDL_GamepadHasButton(handle, i) != 0)
                available |= (ControllerButtons)(1u << i);
        touchpads = SDL_GetNumGamepadTouchpads(handle);
        hasGyro = SDL_GamepadHasSensor(handle, Gyro) != 0;
        hasAccelerometer = SDL_GamepadHasSensor(handle, Accelerometer) != 0;
        ConfigureSensors();
        Current = ReadState();
        inputChanged(Current);
    }

    private static ControllerDevice[] EnumerateDevices()
    {
        nint ids = SDL_GetGamepads(out int count);
        if (ids == 0)
            return [];
        try
        {
            var result = new ControllerDevice[count];
            var guid = new byte[33];
            for (int index = 0; index < count; index++)
            {
                uint id = unchecked((uint)Marshal.ReadInt32(ids, index * sizeof(uint)));
                SDL_GUIDToString(SDL_GetGamepadGUIDForID(id), guid, guid.Length);
                result[index] = new(id, SDL_GetGamepadVendorForID(id), SDL_GetGamepadProductForID(id),
                    Text(SDL_GetGamepadNameForID(id)), Text(SDL_GetGamepadPathForID(id)), Encoding.ASCII.GetString(guid, 0, 32));
            }
            return result;
        }
        finally
        {
            SDL_free(ids);
        }
    }

    private ControllerButtons ReadButtons()
    {
        var pressed = ControllerButtons.None;
        for (int i = 0; i < ButtonCount; i++)
            if (SDL_GetGamepadButton(handle, i) != 0)
                pressed |= (ControllerButtons)(1u << i);
        return pressed;
    }

    private ControllerState ReadState()
    {
        var gyroValue = requestedMotion ? Fresh(gyro) : null;
        var accelValue = requestedMotion ? Fresh(acceleration) : null;
        MotionStatus status = !hasGyro && !hasAccelerometer ? MotionStatus.Unsupported : !requestedMotion ? MotionStatus.Off :
            motionError ? MotionStatus.Error : gyroValue.HasValue || accelValue.HasValue ? MotionStatus.Available : MotionStatus.Waiting;
        return new(selected!, buttons, available, new(Axis(0), Axis(1)), new(Axis(2), Axis(3)),
            Math.Clamp(Axis(4), 0, 1), Math.Clamp(Axis(5), 0, 1), Touch(0), Touch(1), status, gyroValue, accelValue);
    }

    private float Axis(int axis)
    {
        short value = SDL_GetGamepadAxis(handle, axis);
        return value / (value < 0 ? 32768f : 32767f);
    }

    private TouchReading? Touch(int pad) => pad < touchpads &&
        SDL_GetGamepadTouchpadFinger(handle, pad, 0, out byte down, out float x, out float y, out float pressure) != 0
            ? new(down != 0, new(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1)), Math.Clamp(pressure, 0, 1)) : null;

    private static Vector3? Fresh((Vector3 Value, long At)? reading) =>
        reading is { } sample && Environment.TickCount64 - sample.At < 500 ? sample.Value : null;

    private void ConfigureSensors()
    {
        byte enabled = requestedMotion ? (byte)1 : (byte)0;
        motionError = false;
        if (hasGyro && gyroEnabled != requestedMotion)
        {
            if (SDL_SetGamepadSensorEnabled(handle, Gyro, enabled) != 0)
                gyroEnabled = requestedMotion;
            else
                motionError = true;
        }
        if (hasAccelerometer && accelEnabled != requestedMotion)
        {
            if (SDL_SetGamepadSensorEnabled(handle, Accelerometer, enabled) != 0)
                accelEnabled = requestedMotion;
            else
                motionError = true;
        }
        gyro = acceleration = null;
    }

    private void Disconnect(Action<ControllerState?> inputChanged)
    {
        bool hadDevice = selected != null;
        CloseDevice();
        if (hadDevice)
            inputChanged(null);
    }

    private void CloseDevice()
    {
        if (handle != 0)
            SDL_CloseGamepad(handle);
        handle = 0;
        selected = null;
        Current = null;
        buttons = null;
        receivedReport = gyroEnabled = accelEnabled = false;
        available = ControllerButtons.None;
        gyro = acceleration = null;
        openError = null;
    }

    private static string LastError() => Text(SDL_GetError());
    private static string Text(nint pointer) => Marshal.PtrToStringUTF8(pointer) ?? "";
}
