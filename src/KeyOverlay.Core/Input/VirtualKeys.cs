namespace KeyOverlay.Core.Input;

/// <summary>
/// Nombres legibles y parser de Virtual-Keys de Windows.
/// Los botones de mouse usan los VK estándar (0x01..0x06) para no necesitar un
/// canal aparte: el hook de mouse emite los mismos <see cref="InputEvent"/>.
/// </summary>
public static class VirtualKeys
{
    // Botones de mouse (VK_* de user32)
    public const int MouseLeft = 0x01;
    public const int MouseRight = 0x02;
    public const int MouseMiddle = 0x04;
    public const int MouseX1 = 0x05;
    public const int MouseX2 = 0x06;

    public const int Shift = 0x10;
    public const int Control = 0x11;
    public const int Alt = 0x12;
    public const int LShift = 0xA0;
    public const int RShift = 0xA1;
    public const int LControl = 0xA2;
    public const int RControl = 0xA3;
    public const int LAlt = 0xA4;
    public const int RAlt = 0xA5;
    public const int LWin = 0x5B;
    public const int RWin = 0x5C;

    private static readonly Dictionary<int, string> Known = new()
    {
        [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause",
        [0x14] = "Caps", [0x1B] = "Esc", [0x20] = "Space", [0x21] = "PgUp",
        [0x22] = "PgDn", [0x23] = "End", [0x24] = "Home", [0x25] = "Left",
        [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x2C] = "PrtSc",
        [0x2D] = "Ins", [0x2E] = "Del", [0x5B] = "LWin", [0x5C] = "RWin",
        [0x90] = "NumLock", [0x91] = "ScrollLock",
        [0xA0] = "LShift", [0xA1] = "RShift", [0xA2] = "LCtrl", [0xA3] = "RCtrl",
        [0xA4] = "LAlt", [0xA5] = "RAlt",
        [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/",
        [0xC0] = "`", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
        [0xBA] = ";",

        // Mouse
        [MouseLeft] = "Mouse L", [MouseRight] = "Mouse R", [MouseMiddle] = "Mouse M",
        [MouseX1] = "Mouse 4", [MouseX2] = "Mouse 5",
    };

    static VirtualKeys()
    {
        for (int i = 0; i <= 9; i++) Known[0x30 + i] = i.ToString();
        for (char c = 'A'; c <= 'Z'; c++) Known[c] = c.ToString();
        for (int i = 1; i <= 24; i++) Known[0x6F + i] = "F" + i;          // F1..F24
        for (int i = 0; i <= 9; i++) Known[0x60 + i] = "Num" + i;         // Numpad 0-9
        Known[0x6A] = "Num*"; Known[0x6B] = "Num+"; Known[0x6D] = "Num-";
        Known[0x6E] = "Num."; Known[0x6F] = "Num/";
    }

    public static string GetDisplayName(int virtualKey) =>
        Known.TryGetValue(virtualKey, out var name) ? name : $"VK 0x{virtualKey:X2}";

    /// <summary>Devuelve el VK de un nombre ("R", "Space", "F4", "Num5") o -1.</summary>
    public static int Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return -1;
        text = text.Trim();

        if (text.Length == 1)
        {
            char c = char.ToUpperInvariant(text[0]);
            if (c is >= 'A' and <= 'Z') return c;
            if (c is >= '0' and <= '9') return c;
        }

        foreach (var pair in Known)
        {
            if (string.Equals(pair.Value, text, StringComparison.OrdinalIgnoreCase))
                return pair.Key;
        }

        if (text.Equals("Ctrl", StringComparison.OrdinalIgnoreCase)) return Control;
        if (text.Equals("Control", StringComparison.OrdinalIgnoreCase)) return Control;
        if (text.Equals("Esc", StringComparison.OrdinalIgnoreCase)) return 0x1B;
        if (text.Equals("Escape", StringComparison.OrdinalIgnoreCase)) return 0x1B;
        if (text.Equals("Return", StringComparison.OrdinalIgnoreCase)) return 0x0D;
        return -1;
    }

    public static bool IsMouseButton(int virtualKey) => virtualKey is >= 0x01 and <= 0x06;

    public static bool IsModifier(int virtualKey) => virtualKey is
        Shift or Control or Alt or LShift or RShift or LControl or RControl or LAlt or RAlt or LWin or RWin;
}
