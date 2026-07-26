using static InputMcp.Input.NativeMethods;

namespace InputMcp.Input;

/// <summary>A parsed key combination such as "ctrl+shift+p", split into held modifiers and one final key.</summary>
internal sealed record KeyChord(IReadOnlyList<ushort> Modifiers, ushort Key, string Display)
{
    private const ushort VK_SHIFT = 0x10;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_MENU = 0x12;
    private const ushort VK_LWIN = 0x5B;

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
    /// Parses "ctrl+shift+p" style input. Single characters are resolved through the active keyboard
    /// layout, so punctuation follows the user's layout rather than a hardcoded US mapping.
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

        foreach (string part in parts)
        {
            if (ModifierNames.TryGetValue(part, out ushort modifier))
            {
                if (!modifiers.Contains(modifier))
                {
                    modifiers.Add(modifier);
                }

                continue;
            }

            if (key is not null)
            {
                throw new ArgumentException(
                    $"\"{chord}\" has more than one non-modifier key. Send them as separate calls.",
                    nameof(chord));
            }

            key = ResolveKey(part, chord);
        }

        if (key is null)
        {
            throw new ArgumentException(
                $"\"{chord}\" is only modifiers — it needs a key to press, for example \"ctrl+s\".",
                nameof(chord));
        }

        return new KeyChord(modifiers, key.Value, Normalize(parts));
    }

    private static ushort ResolveKey(string part, string chord)
    {
        if (NamedKeys.TryGetValue(part, out ushort named))
        {
            return named;
        }

        if (part.Length > 1 && (part[0] is 'f' or 'F') && int.TryParse(part[1..], out int number) && number is >= 1 and <= 24)
        {
            return (ushort)(0x70 + number - 1);
        }

        if (part.Length == 1)
        {
            short scan = VkKeyScan(part[0]);
            if (scan != -1)
            {
                return (ushort)(scan & 0xFF);
            }
        }

        throw new ArgumentException($"Unknown key \"{part}\" in \"{chord}\".", nameof(chord));
    }

    private static string Normalize(string[] parts) =>
        string.Join("+", parts.Select(p => p.ToLowerInvariant()));
}
