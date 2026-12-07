using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Io.Nekohasekai.ScreenSharing.Model;

public enum AddressKind
{
    PrivateNetwork,
    PublicNetwork,
    Tailscale,
}

public sealed record ComputerAddress(string Host, int Port = ComputerAddress.DefaultPort)
{
    public const int DefaultPort = 5900;

    private static readonly string[] BonjourSuffixes =
    [
        "._rfb._tcp.local.",
        "._rfb._tcp.local",
    ];

    public AddressKind Kind => Classify(Host);

    public override string ToString() => Description(DefaultPort);

    public string Description(int defaultPort)
    {
        if (Port == defaultPort)
        {
            return Host;
        }
        return Host.Contains(':') ? $"[{Host}]:{Port}" : $"{Host}:{Port}";
    }

    public string? BonjourServiceName
    {
        get
        {
            foreach (var suffix in BonjourSuffixes)
            {
                if (Host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    return Host[..^suffix.Length];
                }
            }
            return null;
        }
    }

    public bool IsLocal =>
        BonjourServiceName is not null ||
        Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
        Host.EndsWith(".local.", StringComparison.OrdinalIgnoreCase);

    public string ServerKey => $"{NormalizeHost(Host)}:{Port}";

    public bool Matches(ComputerAddress other) =>
        Port == other.Port &&
        string.Equals(NormalizeHost(Host), NormalizeHost(other.Host), StringComparison.Ordinal);

    private static string NormalizeHost(string host)
    {
        var lowered = host.ToLowerInvariant();
        return lowered.EndsWith('.') ? lowered[..^1] : lowered;
    }

    public static string? ParseHost(string text)
    {
        var host = text.Trim();
        if (host.StartsWith('[') && host.EndsWith(']'))
        {
            var inner = host[1..^1];
            return IsIPv6(inner) ? inner : null;
        }
        if (host.Contains(':'))
        {
            return IsIPv6(host) ? host : null;
        }
        return IsHostName(host) ? host : null;
    }

    private static bool IsIPv6(string text) =>
        text.Contains(':') && NumericAddress.TryParse(text, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetworkV6;

    private static bool IsHostName(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 253)
        {
            return false;
        }
        var labels = text.Split('.');
        var count = labels.Length;
        if (count > 1 && labels[^1].Length == 0)
        {
            count--;
        }
        for (var i = 0; i < count; i++)
        {
            var label = labels[i];
            if (label.Length is 0 or > 63 || label[0] == '-' || label[^1] == '-')
            {
                return false;
            }
            foreach (var ch in label)
            {
                if (!char.IsLetterOrDigit(ch) && ch != '-' && ch != '_')
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static AddressKind Classify(string host)
    {
        var trimmed = host.Trim().ToLowerInvariant();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
        {
            trimmed = trimmed[1..^1];
        }
        trimmed = trimmed.TrimEnd('.');
        if (trimmed.EndsWith(".ts.net", StringComparison.Ordinal) ||
            trimmed.EndsWith(".tailscale.net", StringComparison.Ordinal))
        {
            return AddressKind.Tailscale;
        }

        var percent = trimmed.IndexOf('%');
        var unzoned = percent >= 0 ? trimmed[..percent] : trimmed;
        if (NumericAddress.TryParse(unzoned, out var numeric))
        {
            var bytes = numeric.GetAddressBytes();
            if (numeric.AddressFamily == AddressFamily.InterNetwork && bytes.Length == 4)
            {
                return ClassifyIPv4(bytes);
            }
            if (numeric.AddressFamily == AddressFamily.InterNetworkV6 && bytes.Length == 16)
            {
                var isV4Mapped = true;
                for (var i = 0; i < 10; i++)
                {
                    if (bytes[i] != 0)
                    {
                        isV4Mapped = false;
                        break;
                    }
                }
                if (isV4Mapped && bytes[10] == 0xff && bytes[11] == 0xff)
                {
                    return ClassifyIPv4(bytes.AsSpan(12, 4));
                }
                if (bytes[0] == 0xfd && bytes[1] == 0x7a && bytes[2] == 0x11 &&
                    bytes[3] == 0x5c && bytes[4] == 0xa1 && bytes[5] == 0xe0)
                {
                    return AddressKind.Tailscale;
                }
                var isLoopback = bytes[15] == 1;
                for (var i = 0; isLoopback && i < 15; i++)
                {
                    if (bytes[i] != 0)
                    {
                        isLoopback = false;
                    }
                }
                if (isLoopback ||
                    (bytes[0] == 0xfe && (bytes[1] & 0xc0) == 0x80) ||
                    (bytes[0] & 0xfe) == 0xfc)
                {
                    return AddressKind.PrivateNetwork;
                }
                return AddressKind.PublicNetwork;
            }
        }

        if (trimmed == "localhost" ||
            trimmed.EndsWith("._rfb._tcp.local", StringComparison.Ordinal) ||
            trimmed.EndsWith(".local", StringComparison.Ordinal) ||
            trimmed.EndsWith(".home.arpa", StringComparison.Ordinal) ||
            trimmed.EndsWith(".lan", StringComparison.Ordinal) ||
            trimmed.EndsWith(".internal", StringComparison.Ordinal) ||
            (trimmed.Length > 0 && !trimmed.Contains('.')))
        {
            return AddressKind.PrivateNetwork;
        }
        return AddressKind.PublicNetwork;
    }

    private static AddressKind ClassifyIPv4(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 4)
        {
            return AddressKind.PublicNetwork;
        }
        if (bytes[0] == 100 && (bytes[1] & 0xc0) == 64)
        {
            return AddressKind.Tailscale;
        }
        if (bytes[0] == 10 ||
            (bytes[0] == 172 && (bytes[1] & 0xf0) == 16) ||
            (bytes[0] == 192 && bytes[1] == 168) ||
            bytes[0] == 127 ||
            (bytes[0] == 169 && bytes[1] == 254))
        {
            return AddressKind.PrivateNetwork;
        }
        return AddressKind.PublicNetwork;
    }
}

public static class NumericAddress
{
    public static bool TryParse(string text, out IPAddress address)
    {
        address = IPAddress.None;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }
        var literal = text.Trim();
        if (literal.StartsWith('[') && literal.EndsWith(']') && literal.Contains(':'))
        {
            literal = literal[1..^1];
        }
        if (!literal.Contains(':'))
        {
            Span<byte> v4 = stackalloc byte[4];
            if (!TryParseIPv4(literal, v4))
            {
                return false;
            }
            address = new IPAddress(v4);
            return true;
        }

        var percent = literal.IndexOf('%');
        var ipPart = percent >= 0 ? literal.AsSpan(0, percent) : literal.AsSpan();
        Span<byte> v6 = stackalloc byte[16];
        if (!TryParseIPv6(ipPart, v6))
        {
            return false;
        }
        if (percent < 0)
        {
            address = new IPAddress(v6);
            return true;
        }

        var scopeText = literal[(percent + 1)..];
        if (string.IsNullOrEmpty(scopeText))
        {
            return false;
        }
        if (uint.TryParse(scopeText, NumberStyles.None, CultureInfo.InvariantCulture, out var numericScope))
        {
            address = new IPAddress(v6, numericScope);
            return true;
        }
        try
        {
            var nic = NetworkInterface.GetAllNetworkInterfaces()
                .FirstOrDefault(n => string.Equals(n.Name, scopeText, StringComparison.OrdinalIgnoreCase));
            var ipv6Props = nic?.GetIPProperties().GetIPv6Properties();
            if (ipv6Props is null)
            {
                return false;
            }
            address = new IPAddress(v6, (uint)ipv6Props.Index);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseIPv4(ReadOnlySpan<char> text, Span<byte> destination)
    {
        if (destination.Length < 4)
        {
            return false;
        }
        var partIndex = 0;
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] != '.')
            {
                continue;
            }
            if (partIndex >= 4)
            {
                return false;
            }
            var part = text[start..i];
            if (part.Length is < 1 or > 3 || (part.Length > 1 && part[0] == '0'))
            {
                return false;
            }
            var value = 0;
            foreach (var ch in part)
            {
                if (ch is < '0' or > '9')
                {
                    return false;
                }
                value = (value * 10) + (ch - '0');
            }
            if (value > 255)
            {
                return false;
            }
            destination[partIndex++] = (byte)value;
            start = i + 1;
        }
        return partIndex == 4;
    }

    private static bool TryParseIPv6(ReadOnlySpan<char> text, Span<byte> destination)
    {
        if (destination.Length < 16 || text.IsEmpty)
        {
            return false;
        }
        var doubleColon = text.IndexOf("::".AsSpan());
        if (doubleColon >= 0)
        {
            var tailSpan = text[(doubleColon + 2)..];
            if (tailSpan.IndexOf("::".AsSpan()) >= 0)
            {
                return false;
            }
            Span<byte> head = stackalloc byte[16];
            Span<byte> tail = stackalloc byte[16];
            if (!TryParseIPv6Groups(text[..doubleColon], allowsIPv4: false, head, out var headLen) ||
                !TryParseIPv6Groups(tailSpan, allowsIPv4: true, tail, out var tailLen))
            {
                return false;
            }
            var missing = 16 - headLen - tailLen;
            if (missing < 2)
            {
                return false;
            }
            destination[..16].Clear();
            head[..headLen].CopyTo(destination);
            tail[..tailLen].CopyTo(destination[(16 - tailLen)..]);
            return true;
        }

        return TryParseIPv6Groups(text, allowsIPv4: true, destination, out var totalLen) && totalLen == 16;
    }

    private static bool TryParseIPv6Groups(
        ReadOnlySpan<char> text,
        bool allowsIPv4,
        Span<byte> destination,
        out int written)
    {
        written = 0;
        if (text.IsEmpty)
        {
            return true;
        }
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] != ':')
            {
                continue;
            }
            var token = text[start..i];
            var isLast = i == text.Length;
            if (allowsIPv4 && isLast && token.Contains('.'))
            {
                if (written + 4 > destination.Length || !TryParseIPv4(token, destination.Slice(written, 4)))
                {
                    return false;
                }
                written += 4;
            }
            else
            {
                if (token.Length is < 1 or > 4 || written + 2 > destination.Length)
                {
                    return false;
                }
                if (!ushort.TryParse(token, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var word))
                {
                    return false;
                }
                BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(written, 2), word);
                written += 2;
            }
            start = i + 1;
        }
        return true;
    }
}

public sealed record ConnectionTarget(
    string Host,
    int? Port = null,
    RemoteProtocol? RemoteProtocol = null,
    string? Username = null,
    string? Password = null)
{
    public static ConnectionTarget? Parse(string text)
    {
        var trimmed = text.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }
        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            var link = RemoteLink.Parse(trimmed);
            return link is null
                ? null
                : new ConnectionTarget(link.Address.Host, link.Address.Port, link.RemoteProtocol, link.Username, link.Password);
        }

        var rest = trimmed;
        string? username = null;
        var at = rest.LastIndexOf('@');
        if (at >= 0)
        {
            var name = rest[..at];
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }
            username = name;
            rest = rest[(at + 1)..];
        }

        var endpoint = ParseEndpoint(rest);
        return endpoint is null
            ? null
            : new ConnectionTarget(endpoint.Value.Host, endpoint.Value.Port, Username: username);
    }

    public static (string Host, int? Port)? ParseEndpoint(string text)
    {
        var portSeparator = text.StartsWith('[')
            ? (text.IndexOf("]:", StringComparison.Ordinal) is var closing and >= 0 ? closing + 1 : -1)
            : (text.Count(ch => ch == ':') == 1 ? text.IndexOf(':') : -1);
        if (portSeparator < 0)
        {
            return ComputerAddress.ParseHost(text) is { } host ? (host, null) : null;
        }
        if (ComputerAddress.ParseHost(text[..portSeparator]) is not { } hostWithPort ||
            !int.TryParse(text.AsSpan(portSeparator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65535)
        {
            return null;
        }
        return (hostWithPort, port);
    }
}

public sealed record RemoteLink(
    ComputerAddress Address,
    RemoteProtocol RemoteProtocol,
    string? Username = null,
    string? Password = null)
{
    public static RemoteLink? Parse(string text)
    {
        var separator = text.IndexOf("://", StringComparison.Ordinal);
        if (separator <= 0)
        {
            return null;
        }
        var remoteProtocol = CamelCaseEnum.Parse<RemoteProtocol>(text[..separator].ToLowerInvariant());
        if (remoteProtocol is null)
        {
            return null;
        }

        var remainder = text[(separator + 3)..];
        if (remoteProtocol == RemoteProtocol.Rdp && ParseRdpAttributes(remainder) is { } attributes)
        {
            return FromRdpAttributes(attributes);
        }

        var authorityEnd = remainder.IndexOfAny(['/', '?', '#']);
        var authority = authorityEnd >= 0 ? remainder[..authorityEnd] : remainder;
        if (string.IsNullOrEmpty(authority))
        {
            return null;
        }

        string? username = null;
        string? password = null;
        var at = authority.LastIndexOf('@');
        var hostPart = at >= 0 ? authority[(at + 1)..] : authority;
        if (at >= 0)
        {
            var userInfo = authority[..at];
            var colon = userInfo.IndexOf(':');
            var rawUser = colon >= 0 ? userInfo[..colon] : userInfo;
            var decodedUser = PercentDecode(rawUser);
            if (decodedUser is null)
            {
                return null;
            }
            if (decodedUser.Length > 0)
            {
                username = decodedUser;
            }
            if (colon >= 0)
            {
                var decodedPass = PercentDecode(userInfo[(colon + 1)..]);
                if (decodedPass is null)
                {
                    return null;
                }
                if (decodedPass.Length > 0 || username is not null)
                {
                    password = decodedPass;
                }
            }
        }

        if (PercentDecode(hostPart) is not { } decodedHost ||
            ConnectionTarget.ParseEndpoint(decodedHost) is not { } endpoint)
        {
            return null;
        }
        return new RemoteLink(
            new ComputerAddress(endpoint.Host, endpoint.Port ?? remoteProtocol.Value.DefaultPort()),
            remoteProtocol.Value,
            username,
            password);
    }

    public static RemoteLink? ParseRdpFile(string contents)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in contents.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split(':', 3);
            if (fields.Length == 3)
            {
                attributes[fields[0].Trim().ToLowerInvariant()] = fields[2].Trim();
            }
        }
        return FromRdpAttributes(attributes);
    }

    private static RemoteLink? FromRdpAttributes(Dictionary<string, string> attributes)
    {
        if (!attributes.TryGetValue("full address", out var fullAddress) ||
            ConnectionTarget.ParseEndpoint(fullAddress) is not { } endpoint)
        {
            return null;
        }
        string? username = null;
        if (attributes.TryGetValue("username", out var user) && user.Length > 0)
        {
            attributes.TryGetValue("domain", out var domain);
            username = user.Contains('\\') || string.IsNullOrEmpty(domain) ? user : $"{domain}\\{user}";
        }
        return new RemoteLink(
            new ComputerAddress(endpoint.Host, endpoint.Port ?? RemoteProtocol.Rdp.DefaultPort()),
            RemoteProtocol.Rdp,
            username);
    }

    private static Dictionary<string, string>? ParseRdpAttributes(string query)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            if (equals < 0)
            {
                return null;
            }
            var colon = pair.IndexOf(':', equals);
            if (colon < 0 || colon - equals != 2)
            {
                return null;
            }
            var key = PercentDecode(pair[..equals]);
            var value = PercentDecode(pair[(colon + 1)..]);
            if (key is null || value is null)
            {
                return null;
            }
            attributes[key.ToLowerInvariant()] = value;
        }
        return attributes.ContainsKey("full address") ? attributes : null;
    }

    private static string? PercentDecode(string text)
    {
        if (!text.Contains('%'))
        {
            return text;
        }
        var bytes = new List<byte>(text.Length);
        Span<byte> utf8 = stackalloc byte[4];
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '%')
            {
                if (i + 2 >= text.Length ||
                    !byte.TryParse(text.AsSpan(i + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var b))
                {
                    return null;
                }
                bytes.Add(b);
                i += 2;
            }
            else if (ch < 0x80)
            {
                bytes.Add((byte)ch);
            }
            else
            {
                var charCount = char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                var count = Encoding.UTF8.GetBytes(text.AsSpan(i, charCount), utf8);
                for (var j = 0; j < count; j++)
                {
                    bytes.Add(utf8[j]);
                }
                i += charCount - 1;
            }
        }
        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes.ToArray());
        }
        catch
        {
            return null;
        }
    }
}
