using System.Text;

namespace ClipPress.Core.Models;

/// <summary>
/// Configurable keyboard shortcut persisted in settings.json.
/// Defaults to PrintScreen (VK_SNAPSHOT = 0x2C) for screen capture.
/// </summary>
public sealed class HotkeyBinding : IEquatable<HotkeyBinding>
{
    public const uint VkSnapshot = 0x2C; // PrintScreen / Impr Pant
    public const uint VkS = 0x53;
    public const uint VkH = 0x48;

    public uint VirtualKey { get; set; } = VkSnapshot;
    public bool Control { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }
    public bool Windows { get; set; }

    public static HotkeyBinding DefaultCapture => new()
    {
        VirtualKey = VkSnapshot,
        Control = false,
        Shift = false,
        Alt = false,
        Windows = false
    };

    public static HotkeyBinding DefaultHistory => new()
    {
        VirtualKey = VkH,
        Control = true,
        Shift = true,
        Alt = false,
        Windows = false
    };

    public bool HasAnyModifier => Control || Shift || Alt || Windows;

    public bool IsValid()
    {
        if (VirtualKey == 0 || IsModifierVirtualKey(VirtualKey))
        {
            return false;
        }

        // Special/function keys (PrintScreen, F1..F24, Insert, Pause, ScrollLock) work standalone without modifiers.
        if (IsStandaloneAllowedKey(VirtualKey))
        {
            return true;
        }

        // Regular alphanumeric/typing keys require at least Ctrl, Alt, or Win so normal typing is never blocked.
        return Control || Alt || Windows;
    }

    public string ToDisplayLabel()
    {
        if (VirtualKey == 0)
        {
            return "Sin atajo";
        }

        var sb = new StringBuilder();
        if (Control) sb.Append("Ctrl + ");
        if (Shift) sb.Append("Shift + ");
        if (Alt) sb.Append("Alt + ");
        if (Windows) sb.Append("Win + ");
        sb.Append(FormatVirtualKeyName(VirtualKey));
        return sb.ToString();
    }

    public HotkeyBinding Clone() => new()
    {
        VirtualKey = VirtualKey,
        Control = Control,
        Shift = Shift,
        Alt = Alt,
        Windows = Windows
    };

    public static bool IsModifierVirtualKey(uint vk) =>
        vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static bool IsStandaloneAllowedKey(uint vk) =>
        vk == VkSnapshot            // PrintScreen
        || vk == 0x13               // Pause
        || vk == 0x2D               // Insert
        || vk == 0x91               // Scroll Lock
        || (vk >= 0x70 && vk <= 0x87); // F1..F24

    public static string FormatVirtualKeyName(uint vk)
    {
        if (vk == VkSnapshot) return "Impr Pant";
        if (vk == 0x13) return "Pausa";
        if (vk == 0x2D) return "Insert";
        if (vk == 0x2E) return "Supr";
        if (vk == 0x91) return "Bloq Despl";
        if (vk == 0x20) return "Espacio";
        if (vk >= 0x70 && vk <= 0x87) return $"F{vk - 0x6F}";
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x60 && vk <= 0x69) return $"Num{vk - 0x60}";
        return $"Tecla 0x{vk:X2}";
    }

    public bool Equals(HotkeyBinding? other)
    {
        if (other is null) return false;
        return VirtualKey == other.VirtualKey
            && Control == other.Control
            && Shift == other.Shift
            && Alt == other.Alt
            && Windows == other.Windows;
    }

    public override bool Equals(object? obj) => Equals(obj as HotkeyBinding);

    public override int GetHashCode() =>
        HashCode.Combine(VirtualKey, Control, Shift, Alt, Windows);
}

/// <summary>
/// Persisted ClipPress user preferences (%LocalAppData%\ClipPress\settings.json).
/// </summary>
public sealed class AppSettings
{
    public HotkeyBinding CaptureHotkey { get; set; } = HotkeyBinding.DefaultCapture;
    public HotkeyBinding HistoryHotkey { get; set; } = HotkeyBinding.DefaultHistory;

    /// <summary>
    /// Optional custom root folder where ClipPress saves daily capture folders (yyyy-MM-dd).
    /// Null or empty uses the default (%LocalAppData%\ClipPress\Captures).
    /// </summary>
    public string? CapturesDirectory { get; set; }

    public AppSettings Normalize()
    {
        if (CaptureHotkey is null || !CaptureHotkey.IsValid())
        {
            CaptureHotkey = HotkeyBinding.DefaultCapture;
        }

        if (HistoryHotkey is null || !HistoryHotkey.IsValid())
        {
            HistoryHotkey = HotkeyBinding.DefaultHistory;
        }

        CapturesDirectory = string.IsNullOrWhiteSpace(CapturesDirectory)
            ? null
            : CapturesDirectory.Trim();

        return this;
    }
}
