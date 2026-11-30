using System.Globalization;

namespace BindHint.Steam;

public sealed class DesktopBinding
{
    public const int MouseMove = 256, WheelUp = 257, WheelDown = 258, WheelLeft = 259, WheelRight = 260;

    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5b];
    private readonly int[] keys;

    private DesktopBinding(int[] keys) => this.keys = keys;

    public static DesktopBinding Pointer { get; } = new([MouseMove]);
    public bool Contains(int code) => Array.IndexOf(keys, code) >= 0;
    public static bool IsModifier(int code) => Array.IndexOf(Modifiers, code) >= 0;

    public bool MatchesPress(int code, IReadOnlySet<int> down)
    {
        if (!Contains(code))
            return false;
        if (keys.Length == 1 && code == MouseMove)
            return true;
        if (IsModifier(code) && keys.Any(key => !IsModifier(key)))
            return false;

        return keys.All(key => key >= MouseMove ? key == code : down.Contains(key)) &&
            Modifiers.All(modifier => Contains(modifier) == down.Contains(modifier));
    }

    public bool IsHeld(IReadOnlySet<int> down) => keys.All(key => key < MouseMove && down.Contains(key)) &&
        Modifiers.All(modifier => Contains(modifier) == down.Contains(modifier));

    internal static DesktopBinding? From(IEnumerable<string> commands)
    {
        var codes = commands.Select(CodeFor).Distinct().ToArray();
        return codes.Length > 0 && !codes.Contains(0) ? new(codes) : null;
    }

    private static int CodeFor(string command)
    {
        if (command.Split(' ', 2, StringSplitOptions.TrimEntries) is not [var type, var value])
            return 0;
        return type switch
        {
            "key_press" => KeyboardCode(value),
            "mouse_button" => value switch { "LEFT" => 0x01, "RIGHT" => 0x02, "MIDDLE" => 0x04, "BUTTON_4" => 0x05, "BUTTON_5" => 0x06, _ => 0 },
            "mouse_wheel" => value switch { "SCROLL_UP" => WheelUp, "SCROLL_DOWN" => WheelDown,
                "SCROLL_LEFT" => WheelLeft, "SCROLL_RIGHT" => WheelRight, _ => 0 },
            _ => 0
        };
    }

    private static int KeyboardCode(string name)
    {
        if (name.Length == 1 && name[0] is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            return name[0];
        if (name.StartsWith('F') && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int function)
            && function is >= 1 and <= 24)
            return 0x6f + function;
        return name switch
        {
            "BACKSPACE" => 0x08, "TAB" => 0x09, "ENTER" or "RETURN" => 0x0d,
            "LEFT_SHIFT" or "RIGHT_SHIFT" => 0x10, "LEFT_CONTROL" or "RIGHT_CONTROL" => 0x11,
            "LEFT_ALT" or "RIGHT_ALT" => 0x12, "LEFT_WINDOWS" or "RIGHT_WINDOWS" => 0x5b,
            "PAUSE" => 0x13, "CAPS_LOCK" => 0x14, "ESCAPE" or "ESC" => 0x1b, "SPACE" => 0x20,
            "PAGE_UP" => 0x21, "PAGE_DOWN" => 0x22, "END" => 0x23, "HOME" => 0x24,
            "LEFT_ARROW" => 0x25, "UP_ARROW" => 0x26, "RIGHT_ARROW" => 0x27, "DOWN_ARROW" => 0x28,
            "INSERT" => 0x2d, "DELETE" => 0x2e, "SEMICOLON" => 0xba, "EQUALS" => 0xbb, "COMMA" => 0xbc,
            "DASH" or "MINUS" => 0xbd, "PERIOD" => 0xbe, "SLASH" => 0xbf, "TILDE" or "GRAVE" => 0xc0,
            "LEFT_BRACKET" => 0xdb, "BACKSLASH" => 0xdc, "RIGHT_BRACKET" => 0xdd, "APOSTROPHE" => 0xde,
            _ => 0
        };
    }
}
