using System.Diagnostics;
using Io.Nekohasekai.ScreenSharing.Interop;
using Io.Nekohasekai.ScreenSharing.Model;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Io.Nekohasekai.ScreenSharing.App;

public abstract record LaunchActivation
{
    public const string ConnectArgument = "--connect";

    private LaunchActivation()
    {
    }

    public sealed record Connect(Guid ComputerId) : LaunchActivation;

    public sealed record OpenLink(RemoteLink Link) : LaunchActivation;

    public static LaunchActivation? From(AppActivationArguments arguments) =>
        arguments.Data switch
        {
            ILaunchActivatedEventArgs launch => FromCommandLine(launch.Arguments),
            IProtocolActivatedEventArgs protocol => FromArguments([protocol.Uri.OriginalString]),
            IFileActivatedEventArgs file when file.Files.Count > 0 => FromArguments([file.Files[0].Path]),
            _ => null,
        };

    private static unsafe LaunchActivation? FromCommandLine(string commandLine)
    {
        var argv = Win32.CommandLineToArgvW(commandLine, out var count);
        if (argv is null)
        {
            return null;
        }
        try
        {
            var arguments = new string[count];
            for (var index = 0; index < count; index++)
            {
                arguments[index] = new string(argv[index]);
            }
            var skipsExecutable = count > 0 && arguments[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            return FromArguments(skipsExecutable ? arguments[1..] : arguments);
        }
        finally
        {
            Win32.LocalFree(argv);
        }
    }

    private static LaunchActivation? FromArguments(IReadOnlyList<string> args)
    {
        for (var index = 0; index < args.Count; index++)
        {
            var argument = args[index];
            if (string.Equals(argument, ConnectArgument, StringComparison.OrdinalIgnoreCase) &&
                index + 1 < args.Count &&
                Guid.TryParse(args[index + 1], out var id))
            {
                return new Connect(id);
            }
            if (argument.EndsWith(".rdp", StringComparison.OrdinalIgnoreCase) && File.Exists(argument))
            {
                string contents;
                try
                {
                    contents = File.ReadAllText(argument);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    Trace.TraceWarning($"[app] read {argument}: {error.Message}");
                    return null;
                }
                return RemoteLink.ParseRdpFile(contents) is { } fileLink ? new OpenLink(fileLink) : null;
            }
            if (RemoteLink.Parse(argument) is { } link)
            {
                return new OpenLink(link);
            }
        }
        return null;
    }
}
