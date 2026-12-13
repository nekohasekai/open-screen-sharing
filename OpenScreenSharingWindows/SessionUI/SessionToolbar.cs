using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public interface ISessionToolbarActions
{
    void OpenCustomizeToolbar();
    void ExitFullScreen();
}

internal static class SessionCommandMenus
{
    public static FlyoutBase? CreateFlyout(SessionCommand command, SessionController controller) =>
        command switch
        {
            SessionCommand.Displays => CreateMenu(items => AddDisplayItems(items, controller, inOwnMenu: true)),
            SessionCommand.Quality => CreateMenu(items => AddQualityItems(items, controller, inOwnMenu: true)),
            SessionCommand.Resolution => ResolutionPanel.CreateFlyout(controller),
            SessionCommand.QuickInput => CreateMenu(items => AddQuickInputItems(items, controller)),
            SessionCommand.Clipboard => CreateMenu(items => AddClipboardItems(items, controller)),
            _ => null,
        };

    public static MenuFlyout CreateMoreMenu(SessionController controller, ISessionToolbarActions actions) =>
        CreateMenu(items =>
        {
            foreach (var category in Enum.GetValues<SessionCommandCategory>())
            {
                var offered = category.Commands().Where(command => command.IsOffered(controller)).ToArray();
                if (offered.Length == 0)
                {
                    continue;
                }
                var submenu = new MenuFlyoutSubItem
                {
                    Text = category.Title(),
                    Icon = AppIcons.Create(category.Glyph()),
                };
                int? section = null;
                foreach (var command in offered)
                {
                    var next = MenuSection(command);
                    if (section is { } previous && previous != next)
                    {
                        submenu.Items.Add(new MenuFlyoutSeparator());
                    }
                    section = next;
                    AddMenuItems(submenu.Items, command, controller);
                }
                items.Add(submenu);
            }

            items.Add(new MenuFlyoutSeparator());
            var customize = new MenuFlyoutItem
            {
                Text = L.Tr("Customize Toolbar…"),
                Icon = AppIcons.Create(AppIcons.Options),
            };
            customize.Click += (_, _) => actions.OpenCustomizeToolbar();
            items.Add(customize);
        });

    private static MenuFlyout CreateMenu(Action<IList<MenuFlyoutItemBase>> populate)
    {
        var menu = new MenuFlyout();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            populate(menu.Items);
        };
        return menu;
    }

    private static int MenuSection(SessionCommand command) =>
        command switch
        {
            SessionCommand.Displays or SessionCommand.QuickInput => 1,
            SessionCommand.Quality or SessionCommand.MissionControl or SessionCommand.AppWindows or
                SessionCommand.ShowDesktop or SessionCommand.Launchpad => 2,
            SessionCommand.Resolution or SessionCommand.Hdr => 3,
            _ => 0,
        };

    private static void AddMenuItems(IList<MenuFlyoutItemBase> items, SessionCommand command, SessionController controller)
    {
        var first = items.Count;
        switch (command)
        {
            case SessionCommand.Displays:
                AddDisplayItems(items, controller, inOwnMenu: false);
                break;
            case SessionCommand.Quality:
                AddQualityItems(items, controller, inOwnMenu: false);
                break;
            case SessionCommand.Clipboard:
                AddClipboardItems(items, controller);
                break;
            case SessionCommand.Resolution or SessionCommand.QuickInput:
                var submenu = new MenuFlyoutSubItem
                {
                    Text = command.Title(),
                    Icon = AppIcons.Create(command.Glyph()),
                };
                if (command == SessionCommand.Resolution)
                {
                    AddResolutionItems(submenu.Items, controller);
                }
                else
                {
                    AddQuickInputItems(submenu.Items, controller);
                }
                items.Add(submenu);
                break;
            default:
                MenuFlyoutItem item = command.IsToggle()
                    ? new ToggleMenuFlyoutItem { IsChecked = command.IsSelected(controller) }
                    : new MenuFlyoutItem();
                item.Text = command.Title(controller);
                item.Icon = AppIcons.Create(command.Glyph(controller));
                item.Click += (_, _) => command.Perform(controller);
                items.Add(item);
                break;
        }
        if (!command.IsEnabled(controller))
        {
            foreach (var added in items.Skip(first).OfType<Control>())
            {
                added.IsEnabled = false;
            }
        }
    }

    private static void AddDisplayItems(IList<MenuFlyoutItemBase> items, SessionController controller, bool inOwnMenu)
    {
        foreach (var display in controller.Displays)
        {
            var selection = new DisplaySelection.SingleDisplay(display.Id);
            var item = new ToggleMenuFlyoutItem
            {
                Text = display.Name,
                IsChecked = Equals(controller.DisplaySelection, selection),
            };
            item.Click += (_, _) => controller.SelectDisplay(selection);
            items.Add(item);
        }
        var all = new ToggleMenuFlyoutItem
        {
            Text = inOwnMenu ? L.Tr("All") : L.Tr("All Displays"),
            IsChecked = Equals(controller.DisplaySelection, DisplaySelection.All),
        };
        all.Click += (_, _) => controller.SelectDisplay(DisplaySelection.All);
        items.Add(all);
    }

    private static void AddQualityItems(IList<MenuFlyoutItemBase> items, SessionController controller, bool inOwnMenu)
    {
        foreach (var quality in Enum.GetValues<SessionQuality>())
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = !inOwnMenu ? quality.Title() : quality == SessionQuality.Full ? L.Tr("Full") : L.Tr("Adaptive"),
                IsChecked = controller.Quality == quality,
            };
            item.Click += (_, _) => controller.SetQuality(quality);
            items.Add(item);
        }
    }

    private static void AddResolutionItems(IList<MenuFlyoutItemBase> items, SessionController controller)
    {
        foreach (var scale in VirtualDisplayMode.ResolutionScales)
        {
            var item = new ToggleMenuFlyoutItem
            {
                Text = SessionCommands.ResolutionScaleTitle(scale),
                IsChecked = Math.Abs(controller.ResolutionScale - scale) < 0.01,
            };
            item.Click += (_, _) => controller.SetResolutionScale(scale);
            items.Add(item);
        }
    }

    private static void AddClipboardItems(IList<MenuFlyoutItemBase> items, SessionController controller)
    {
        var sync = new ToggleMenuFlyoutItem
        {
            Text = L.Tr("Sync Clipboard"),
            Icon = AppIcons.Create(AppIcons.ArrowSync),
            IsChecked = controller.ClipboardSharing,
        };
        sync.Click += (_, _) => controller.SetClipboardSharing(!controller.ClipboardSharing);
        items.Add(sync);
        items.Add(new MenuFlyoutSeparator());

        var receive = new MenuFlyoutItem
        {
            Text = L.Tr("Receive Clipboard"),
            Icon = AppIcons.Create(AppIcons.ArrowDownload),
            IsEnabled = controller.CanReceiveClipboard(),
        };
        receive.Click += (_, _) => controller.GetClipboardFromRemote();
        items.Add(receive);

        var send = new MenuFlyoutItem
        {
            Text = L.Tr("Send Clipboard"),
            Icon = AppIcons.Create(AppIcons.ArrowUpload),
            IsEnabled = controller.CanSendClipboard(),
        };
        send.Click += (_, _) => controller.SendClipboardToRemote();
        items.Add(send);
    }

    private static void AddQuickInputItems(IList<MenuFlyoutItemBase> items, SessionController controller)
    {
        var target = controller.MappingTarget;
        var applicable = QuickInputs.Shared.Inputs.Where(input => input.StepsFor(target).Count > 0).ToArray();
        foreach (var input in applicable)
        {
            var item = new MenuFlyoutItem { Text = input.Name };
            item.Click += (_, _) => controller.Perform(input);
            items.Add(item);
        }
        if (applicable.Length > 0)
        {
            items.Add(new MenuFlyoutSeparator());
        }

        var edit = new MenuFlyoutItem { Text = L.Tr("Edit…") };
        edit.Click += (_, _) => ScreenSharingApp.Current.ShowMainWindow().SelectSettingsTab();
        items.Add(edit);
    }
}

public sealed partial class SessionCommandItem(
    SessionCommand command,
    SessionController controller,
    Windows.Foundation.Size itemSize,
    bool floating)
    : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public SessionCommand Command { get; } = command;

    public FlyoutBase? Flyout { get; } = SessionCommandMenus.CreateFlyout(command, controller);

    public double ItemWidth { get; } = itemSize.Width;

    public double ItemHeight { get; } = itemSize.Height;

    public double IconSize { get; } = floating ? ToolbarLayout.FloatingIconSize : 16;

    public CornerRadius ItemCornerRadius { get; } = new(floating ? ToolbarLayout.FloatingItemCornerRadius : 4);

    public string Title => Command.Title(controller);

    public string ToolTip => Command.Title();

    public string Glyph => Command.Glyph(controller);

    public bool ShowsSelection => Command.IsToggle() || Command == SessionCommand.Clipboard;

    public bool IsEnabled => Command.IsEnabled(controller);

    public bool IsSelected => ShowsSelection && Command.IsSelected(controller);

    public void Invoke(object sender, RoutedEventArgs e)
    {
        if (Flyout is not null)
        {
            Flyout.ShowAt((FrameworkElement)sender);
        }
        else
        {
            Command.Perform(controller);
        }
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
