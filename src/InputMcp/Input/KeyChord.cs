using static InputMcp.Input.NativeMethods;

namespace InputMcp.Input;

/// <summary>A parsed key combination such as "ctrl+shift+p", split into held modifiers and one final key.</summary>
internal sealed record KeyChord(IReadOnlyList<ushort> Modifiers, ushort Key, string Display)
{
    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12;
    private const ushort VK_LWIN = 0x5B;

    private static readonly (ushort Key, string Name)[] ModifierDisplayOrder =
    [
        (VK_CONTROL, "ctrl"),
        (VK_SHIFT, "shift"),
        (VK_MENU, "alt"),
        (VK_LWIN, "win"),
    ];

    private static readonly Dictionary<string, ushort> ModifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ctrl"] = VK_CONTROL,
        ["control"] = VK_CONTROL,
        ["shift"] = VK_SHIFT,
        ["alt"] = VK_MENU,
        ["win"] = VK_LWIN,
        ["super"] = VK_LWIN,
        ["cmd"] = VK_LWIN,
        ["meta"] = VK_LWIN,
    };

    private static readonly Dictionary<string, ushort> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = 0x0D,
        ["return"] = 0x0D,
        ["tab"] = 0x09,
        ["esc"] = 0x1B,
        ["escape"] = 0x1B,
        ["space"] = 0x20,
        ["backspace"] = 0x08,
        ["delete"] = 0x2E,
        ["del"] = 0x2E,
        ["insert"] = 0x2D,
        ["up"] = 0x26,
        ["down"] = 0x28,
        ["left"] = 0x25,
        ["right"] = 0x27,
        ["home"] = 0x24,
        ["end"] = 0x23,
        ["pageup"] = 0x21,
        ["pagedown"] = 0x22,
        ["printscreen"] = 0x2C,
        ["capslock"] = 0x14,
        ["numlock"] = 0x90,
        ["menu"] = 0x5D,
        ["apps"] = 0x5D,
    };

    /// <summary>
    /// Parses "ctrl+shift+p" style input. Single characters are resolved through the keyboard layout
    /// of the window that will receive them, so punctuation follows that layout rather than a
    /// hardcoded US mapping, and a character the layout only reaches with a modifier held gains that
    /// modifier.
    /// </summary>
    internal static KeyChord Parse(string chord)
    {
        if (string.IsNullOrWhiteSpace(chord))
        {
            throw new ArgumentException("A key combination is required, for example \"ctrl+s\".", nameof(chord));
        }

        string[] parts = [.. chord.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];
        if (parts.Length == 0)
        {
            throw new ArgumentException($"Could not parse \"{chord}\" as a key combination.", nameof(chord));
        }

        List<ushort> modifiers = [];
        ushort? key = null;
        string keyName = string.Empty;

        foreach (string part in parts)
        {
            if (ModifierNames.TryGetValue(part, out ushort modifier))
            {
                Hold(modifiers, modifier);
                continue;
            }

            if (key is not null)
            {
                throw new ArgumentException(
                    $"\"{chord}\" has more than one non-modifier key. Send them as separate calls.",
                    nameof(chord));
            }

            (ushort resolved, IReadOnlyList<ushort> implied) = ResolveKey(part, chord);
            key = resolved;
            keyName = part.ToLowerInvariant();

            foreach (ushort extra in implied)
            {
                Hold(modifiers, extra);
            }
        }

        if (key is null)
        {
            throw new ArgumentException(
                $"\"{chord}\" is only modifiers — it needs a key to press, for example \"ctrl+s\".",
                nameof(chord));
        }

        return new KeyChord(modifiers, key.Value, Describe(modifiers, keyName));
    }

    private static (ushort Key, IReadOnlyList<ushort> Implied) ResolveKey(string part, string chord)
    {
        if (NamedKeys.TryGetValue(part, out ushort named))
        {
            return (named, []);
        }

        if (part.Length > 1 && (part[0] is 'f' or 'F') && int.TryParse(part[1..], out int number) && number is >= 1 and <= 24)
        {
            return ((ushort)(0x70 + number - 1), []);
        }

        if (part.Length == 1)
        {
            short scan = VkKeyScanEx(part[0], ForegroundKeyboardLayout());
            if (scan != -1)
            {
                return ((ushort)(scan & 0xFF), ImpliedModifiers(part[0], scan));
            }
        }

        throw new ArgumentException($"Unknown key \"{part}\" in \"{chord}\".", nameof(chord));
    }

    /// <summary>
    /// The layout of the window that will receive the keystroke. A thread keeps the layout it started
    /// with unless it pumps input-language changes, and this process never does, so its own layout
    /// goes stale the moment the user switches input language.
    /// </summary>
    private static nint ForegroundKeyboardLayout()
    {
        nint window = GetForegroundWindow();
        if (window == 0)
        {
            return GetKeyboardLayout(0);
        }

        uint thread = GetWindowThreadProcessId(window, 0);
        return GetKeyboardLayout(thread);
    }

    /// <summary>
    /// VkKeyScanEx reports the shift state the layout needs to reach a character in the high byte:
    /// bit 0 shift, bit 1 ctrl, bit 2 alt. Dropping it degrades "?" to "/" and an AltGr character to
    /// its unmodified base key.
    ///
    /// Letters and digits are excluded: for those, chord notation names the key rather than the
    /// character. "ctrl+S" means ctrl+s, and "ctrl+1" has to reach the 1 key even on a layout like
    /// AZERTY where that character itself is shifted.
    /// </summary>
    private static IReadOnlyList<ushort> ImpliedModifiers(char character, short scan)
    {
        if (char.IsLetterOrDigit(character))
        {
            return [];
        }

        int state = (scan >> 8) & 0xFF;
        List<ushort> implied = [];

        if ((state & 1) != 0)
        {
            implied.Add(VK_SHIFT);
        }

        if ((state & 2) != 0)
        {
            implied.Add(VK_CONTROL);
        }

        if ((state & 4) != 0)
        {
            implied.Add(VK_MENU);
        }

        return implied;
    }

    private static void Hold(List<ushort> modifiers, ushort modifier)
    {
        if (modifiers.Contains(modifier))
        {
            return;
        }

        modifiers.Add(modifier);
    }

    /// <summary>Describes what is actually pressed, implied modifiers included, not what was asked for.</summary>
    private static string Describe(List<ushort> modifiers, string key) =>
        string.Join("+", ModifierDisplayOrder
            .Where(entry => modifiers.Contains(entry.Key))
            .Select(entry => entry.Name)
            .Append(key));
}
