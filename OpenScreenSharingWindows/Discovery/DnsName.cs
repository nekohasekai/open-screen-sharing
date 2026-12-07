using System.Text;

namespace Io.Nekohasekai.ScreenSharing.Discovery;

internal static class DnsName
{
    public static string Join(IEnumerable<string> labels) =>
        string.Join('.', labels.Select(label => label.Replace("\\", "\\\\").Replace(".", "\\.")));

    public static List<string> Split(string name)
    {
        var labels = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (c == '\\' && i + 1 < name.Length)
            {
                current.Append(name[++i]);
            }
            else if (c == '.')
            {
                labels.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        if (current.Length > 0)
        {
            labels.Add(current.ToString());
        }
        return labels;
    }

    public static string? Instance(string fullName, string serviceType)
    {
        var suffix = "." + serviceType;
        if (!fullName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) || fullName.Length == suffix.Length)
        {
            return null;
        }
        var labels = Split(fullName[..^suffix.Length]);
        return labels.Count == 1 ? labels[0] : null;
    }

    public static string Service(string instance, string serviceType) => Join([instance]) + "." + serviceType;
}
