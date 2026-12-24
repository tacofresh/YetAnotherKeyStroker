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

    /// <summary>Grupos del selector de teclas. El orden es el de la lista.</summary>
    public static readonly string[] GroupOrder =
    {
        "Letters", "Numbers", "Function", "Navigation", "Numpad",
        "Modifiers", "System", "Media", "Browser", "Mouse"
    };

    private static readonly Dictionary<int, string> Known = new()
    {
        [0x08] = "Backspace", [0x09] = "Tab", [0x0C] = "Clear", [0x0D] = "Enter",
        [0x13] = "Pause", [0x14] = "Caps", [0x15] = "Kana", [0x17] = "Junja",
        [0x18] = "Final", [0x19] = "Hanja", [0x1B] = "Esc", [0x20] = "Space",
        [0x21] = "PgUp", [0x22] = "PgDn", [0x23] = "End", [0x24] = "Home",
        [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
        [0x29] = "Select", [0x2A] = "Print", [0x2B] = "Execute",
        [0x2C] = "PrtSc", [0x2D] = "Ins", [0x2E] = "Del", [0x2F] = "Help",
        [0x5B] = "LWin", [0x5C] = "RWin", [0x5D] = "Menu",
        [0x90] = "NumLock", [0x91] = "ScrollLock",
        [0xA0] = "LShift", [0xA1] = "RShift", [0xA2] = "LCtrl", [0xA3] = "RCtrl",
        [0xA4] = "LAlt", [0xA5] = "RAlt",
        [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/",
        [0xC0] = "`", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
        [0xBA] = ";",

        // Multimedia
        [0xA6] = "Browser Back", [0xA7] = "Browser Forward", [0xA8] = "Browser Refresh",
        [0xA9] = "Browser Stop", [0xAA] = "Browser Search", [0xAB] = "Browser Favorites",
        [0xAC] = "Browser Home", [0xAD] = "Mute", [0xAE] = "Vol Down",
        [0xAF] = "Vol Up", [0xB0] = "Media Next", [0xB1] = "Media Prev",
        [0xB2] = "Media Stop", [0xB3] = "Media Play", [0xB4] = "Mail",
        [0xB5] = "Media Select", [0xB6] = "App1", [0xB7] = "App2",
        [0xE5] = "IME Process", [0xE7] = "IME Convert", [0xE8] = "IME NonConvert",

        // Mouse
        [MouseLeft] = "Mouse L", [MouseRight] = "Mouse R", [MouseMiddle] = "Mouse M",
        [MouseX1] = "Mouse 4", [MouseX2] = "Mouse 5",
    };

    /// <summary>Grupo al que pertenece cada VK, para el selector agrupado.</summary>
    private static readonly Dictionary<int, string> GroupOf = new();

    static VirtualKeys()
    {
        for (char c = 'A'; c <= 'Z'; c++)
        {
            Known[c] = c.ToString();
            GroupOf[c] = "Letters";
        }

        for (int i = 0; i <= 9; i++)
        {
            int vk = 0x30 + i;
            Known[vk] = i.ToString();
            GroupOf[vk] = "Numbers";
        }

        for (int i = 1; i <= 24; i++)
        {
            int vk = 0x6F + i;
            Known[vk] = "F" + i;
            GroupOf[vk] = "Function";
        }

        foreach (int vk in new[] { 0x08, 0x09, 0x0D, 0x1B, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E })
            GroupOf[vk] = "Navigation";

        // Numpad
        for (int i = 0; i <= 9; i++)
        {
            int vk = 0x60 + i;
            Known[vk] = "Num" + i;
            GroupOf[vk] = "Numpad";
        }
        Known[0x6A] = "Num*";
        Known[0x6B] = "Num+";
        Known[0x6D] = "Num-";
        Known[0x6E] = "Num.";
        Known[0x6F] = "Num/";
        foreach (int vk in new[] { 0x6A, 0x6B, 0x6D, 0x6E, 0x6F, 0x90 })
            GroupOf[vk] = "Numpad";

        // Modificadores
        foreach (int vk in new[] { 0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C })
            GroupOf[vk] = "Modifiers";

        // Sistema / teclado
        foreach (int vk in new[] { 0x13, 0x14, 0x15, 0x17, 0x18, 0x19, 0x29, 0x2A, 0x2B, 0x2C, 0x2F, 0x91, 0x5D })
            GroupOf[vk] = "System";
        foreach (int vk in new[] { 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE })
            GroupOf[vk] = "System";

        // Multimedia y navegador
        foreach (int vk in new[] { 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7 })
            GroupOf[vk] = "Media";
        foreach (int vk in new[] { 0xA6, 0xA7, 0xA8, 0xA9, 0xAA, 0xAB, 0xAC })
            GroupOf[vk] = "Browser";
        foreach (int vk in new[] { 0xE5, 0xE7, 0xE8, 0x0C })
            GroupOf[vk] = "System";

        foreach (int vk in new[] { MouseLeft, MouseRight, MouseMiddle, MouseX1, MouseX2 })
            GroupOf[vk] = "Mouse";
    }

    public static string GetDisplayName(int virtualKey) =>
        Known.TryGetValue(virtualKey, out var name) ? name : $"VK 0x{virtualKey:X2}";

    /// <summary>Grupo del selector al que pertenece el VK (o "System").</summary>
    public static string GetGroup(int virtualKey) =>
        GroupOf.TryGetValue(virtualKey, out var group) ? group : "System";

    /// <summary>VKs conocidos ordenados por grupo, para el desplegable del panel.</summary>
    public static IReadOnlyList<(string Group, int VirtualKey)> Catalog()
    {
        var list = new List<(string Group, int VirtualKey)>(GroupOf.Count);
        foreach (var group in GroupOrder)
        {
            foreach (var pair in Known)
            {
                if (GroupOf.TryGetValue(pair.Key, out var g) && g == group)
                    list.Add((group, pair.Key));
            }
        }
        return list;
    }

    /// <summary>Devuelve el VK de un nombre ("R", "Space", "F4", "Num5", "VK 0x5D") o -1.</summary>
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

        // "VK 0x5D" / "0x5D"
        var hex = text;
        if (hex.StartsWith("VK ", StringComparison.OrdinalIgnoreCase)) hex = hex[3..].Trim();
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(hex[2..], System.Globalization.NumberStyles.HexNumber, null, out int parsed) &&
            parsed is > 0 and <= 0xFE)
            return parsed;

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
