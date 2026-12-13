using System.Globalization;
using Io.Nekohasekai.ScreenSharing.App;

namespace Io.Nekohasekai.ScreenSharing.Model;

public sealed record DeviceAppearance(DeviceAppearance.DeviceKind Kind, DeviceAppearance.RGB? Color)
{
    public enum DeviceKind
    {
        Generic,
        Laptop,
        IMac,
        MacMini,
        MacStudio,
        MacPro,
    }

    public readonly record struct RGB(double Red, double Green, double Blue)
    {
        public byte R => (byte)Math.Clamp((int)Math.Round(Red * 255.0), 0, 255);
        public byte G => (byte)Math.Clamp((int)Math.Round(Green * 255.0), 0, 255);
        public byte B => (byte)Math.Clamp((int)Math.Round(Blue * 255.0), 0, 255);
    }

    private static readonly Dictionary<string, DeviceKind> AppleSiliconKinds = BuildAppleSiliconKinds();

    private static readonly Dictionary<string, RGB> NamedColors = new(StringComparer.Ordinal)
    {
        ["silver"] = new(0.62, 0.63, 0.65),
        ["spacegray"] = new(0.40, 0.41, 0.43),
        ["spacegrey"] = new(0.40, 0.41, 0.43),
        ["spaceblack"] = new(0.22, 0.22, 0.23),
        ["black"] = new(0.22, 0.22, 0.23),
        ["midnight"] = new(0.18, 0.22, 0.31),
        ["starlight"] = new(0.78, 0.72, 0.62),
        ["gold"] = new(0.82, 0.68, 0.48),
        ["rosegold"] = new(0.85, 0.63, 0.58),
        ["skyblue"] = new(0.52, 0.67, 0.80),
        ["blue"] = new(0.27, 0.45, 0.68),
        ["green"] = new(0.33, 0.56, 0.43),
        ["pink"] = new(0.86, 0.47, 0.53),
        ["purple"] = new(0.52, 0.44, 0.70),
        ["orange"] = new(0.89, 0.50, 0.27),
        ["yellow"] = new(0.86, 0.69, 0.24),
    };

    public DeviceAppearance(string model, string enclosureColor = "")
        : this(ClassifyKind(model), ParseColor(enclosureColor))
    {
    }

    public string Glyph =>
        Kind switch
        {
            DeviceKind.Laptop => AppIcons.Laptop,
            DeviceKind.MacMini or DeviceKind.MacStudio or DeviceKind.MacPro => AppIcons.DesktopTower,
            _ => AppIcons.Desktop,
        };

    private static Dictionary<string, DeviceKind> BuildAppleSiliconKinds()
    {
        var table = new Dictionary<string, DeviceKind>(StringComparer.Ordinal);
        void Add(DeviceKind kind, params string[] identifiers)
        {
            foreach (var id in identifiers)
            {
                table[id] = kind;
            }
        }

        Add(DeviceKind.MacStudio, "13,1", "13,2", "14,13", "14,14", "15,14", "16,9");
        Add(DeviceKind.MacMini, "14,3", "14,12", "16,10", "16,11");
        Add(DeviceKind.MacPro, "14,8");
        Add(DeviceKind.IMac, "15,4", "15,5", "16,2", "16,3");
        Add(
            DeviceKind.Laptop,
            "14,2", "14,5", "14,6", "14,7", "14,9", "14,10", "14,15",
            "15,3", "15,6", "15,7", "15,8", "15,9", "15,10", "15,11", "15,12", "15,13",
            "16,1", "16,5", "16,6", "16,7", "16,8", "16,12", "16,13", "17,2");
        return table;
    }

    private static DeviceKind ClassifyKind(string model)
    {
        var trimmed = model.Trim();
        if (trimmed.StartsWith("MacBook", StringComparison.Ordinal))
        {
            return DeviceKind.Laptop;
        }
        if (trimmed.StartsWith("iMac", StringComparison.Ordinal))
        {
            return DeviceKind.IMac;
        }
        if (trimmed.StartsWith("Macmini", StringComparison.Ordinal))
        {
            return DeviceKind.MacMini;
        }
        if (trimmed.StartsWith("MacPro", StringComparison.Ordinal))
        {
            return DeviceKind.MacPro;
        }
        if (trimmed.StartsWith("Mac", StringComparison.Ordinal) && trimmed.Length > 3 && char.IsAsciiDigit(trimmed[3]))
        {
            return AppleSiliconKinds.TryGetValue(trimmed[3..], out var kind) ? kind : DeviceKind.Generic;
        }
        return DeviceKind.Generic;
    }

    private static RGB? ParseColor(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        Span<char> letters = stackalloc char[Math.Min(trimmed.Length, 64)];
        var count = 0;
        foreach (var ch in trimmed)
        {
            if (char.IsLetter(ch) && count < letters.Length)
            {
                letters[count++] = char.ToLowerInvariant(ch);
            }
        }
        if (count > 0 && NamedColors.TryGetValue(new string(letters[..count]), out var named))
        {
            return named;
        }

        if (trimmed.StartsWith('#') && trimmed.Length == 7 &&
            uint.TryParse(trimmed.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hex))
        {
            return new RGB(
                ((hex >> 16) & 0xFF) / 255.0,
                ((hex >> 8) & 0xFF) / 255.0,
                (hex & 0xFF) / 255.0);
        }

        var parts = trimmed.Split(',');
        if (parts.Length == 3 &&
            double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var r) &&
            double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var g) &&
            double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b) &&
            r is >= 0 and <= 255 && g is >= 0 and <= 255 && b is >= 0 and <= 255)
        {
            return new RGB(r / 255.0, g / 255.0, b / 255.0);
        }
        return null;
    }
}
