using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Session;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public static class SessionWindowManager
{
    private static readonly List<SessionWindow> Windows = [];

    public static void OpenSession(SessionLaunchRequest request)
    {
        var route = SessionRoute.FromRequest(request);
        var existing = Windows.FirstOrDefault(w => w.Controller.ComputerID == route.ComputerID);
        if (existing is not null)
        {
            if (!existing.Controller.Phase.IsTerminal)
            {
                existing.BringToFront();
                return;
            }
            existing.Close();
        }

        var window = new SessionWindow(new SessionController(route));
        Windows.Add(window);
        window.Closed += (_, _) => Windows.Remove(window);
        window.BringToFront();
    }

    public static void CloseAll()
    {
        foreach (var window in Windows.ToArray())
        {
            window.Close();
        }
    }
}
