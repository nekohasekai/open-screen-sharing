using System.Diagnostics;
using Windows.ApplicationModel.DataTransfer;

namespace Io.Nekohasekai.ScreenSharing.App;

public enum AlertRole
{
    Cancel,
    Destructive,
}

public sealed record AlertAction(
    string Label,
    AlertRole? Role = null,
    bool IsDefault = false,
    Action? Perform = null);

public sealed record AlertState(
    string Title,
    string Message = "",
    IReadOnlyList<AlertAction>? Actions = null)
{
    public IReadOnlyList<AlertAction> ResolvedActions =>
        Actions ?? [new AlertAction(L.Tr("OK"), AlertRole.Cancel, IsDefault: true)];

    public static AlertState Failure(string failure, Exception? error) =>
        Failure(failure, error?.Message ?? "");

    public static AlertState Failure(string failure, string item, Exception? error)
    {
        if (error is null)
        {
            return new AlertState(failure, item);
        }
        return Failure(failure, L.Tr("“{0}”: {1}", item, error.Message));
    }

    public static AlertState Failure(
        string failure,
        string errorMessage,
        string? closeLabel = null,
        Action? onClose = null)
    {
        var message = errorMessage.Trim();
        var actions = new List<AlertAction>
        {
            new(closeLabel ?? L.Tr("OK"), AlertRole.Cancel, IsDefault: true, Perform: onClose),
        };
        if (!string.IsNullOrEmpty(message))
        {
            actions.Insert(0, new AlertAction(L.Tr("Copy"), Perform: () =>
            {
                CopyToClipboard($"{failure}\n{message}");
                onClose?.Invoke();
            }));
        }
        return new AlertState(failure, message, actions);
    }

    private static void CopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch (Exception error)
        {
            Trace.TraceWarning($"[clipboard] set text failed: {error.Message}");
        }
    }
}
