using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Io.Nekohasekai.ScreenSharing.SessionUI;

public sealed partial class ToolbarCommandRow(SessionCommand command, ToolbarLayout layout, bool offered) : INotifyPropertyChanged
{
    private bool _offered = offered;
    private bool _inMore;

    public event PropertyChangedEventHandler? PropertyChanged;

    public SessionCommand Command { get; } = command;

    public string Title => Command.Title();

    public string Glyph => Command.Glyph();

    public string AddTitle => L.Tr("Add {0} to Toolbar", Title);

    public double ContentOpacity => _offered ? 1 : 0.4;

    public string AvailabilityDescription => _offered ? "" : L.Tr("Not Available");

    public Visibility InMoreVisibility => _inMore ? Visibility.Visible : Visibility.Collapsed;

    public void Update(bool offered, bool inMore)
    {
        if (_inMore != inMore)
        {
            _inMore = inMore;
            Notify(nameof(InMoreVisibility));
        }
        if (_offered != offered)
        {
            _offered = offered;
            Notify(nameof(ContentOpacity));
            Notify(nameof(AvailabilityDescription));
        }
    }

    public void Remove() => layout.Remove(Command);

    private void Notify(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed partial class ToolbarCategoryGroup(SessionCommandCategory category, List<ToolbarCommandRow> rows)
{
    public SessionCommandCategory Category { get; } = category;

    public string Title => Category.Title();

    public List<ToolbarCommandRow> Rows { get; } = rows;
}

public sealed partial class CustomizeToolbarDialog : ContentDialog, IDisposable
{
    private readonly SessionController _controller;
    private readonly int? _slots;
    private int _dragOrigin = -1;

    public CustomizeToolbarDialog(SessionController controller, int? slots)
    {
        _controller = controller;
        _slots = slots;
        Layout = ToolbarLayout.ForPlatform(controller.Info.Platform);
        InitializeComponent();
        DialogQueue.TrackRootSize(this, size =>
        {
            ContentPanel.Width = Math.Clamp(size.Width - 96, 272, 420);
            ContentScroll.MaxHeight = Math.Clamp(size.Height - 200, 160, 560);
        });
        Rebuild();
        Opened += OnFirstOpened;
    }

    public ToolbarLayout Layout { get; }

    public ObservableCollection<ToolbarCommandRow> Shown { get; } = [];

    public ObservableCollection<ToolbarCategoryGroup> Categories { get; } = [];

    public void Dispose()
    {
        Opened -= OnFirstOpened;
        Layout.PropertyChanged -= OnLayoutChanged;
        _controller.PropertyChanged -= OnControllerChanged;
    }

    private void OnFirstOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        Opened -= OnFirstOpened;
        Layout.PropertyChanged += OnLayoutChanged;
        _controller.PropertyChanged += OnControllerChanged;
        Rebuild();
    }

    private void OnLayoutChanged(object? sender, PropertyChangedEventArgs e) => Rebuild();

    private void OnControllerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (SessionCommands.AffectsCommands(e.PropertyName))
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        var overflow = Layout.Plan(command => command.IsAvailable(_controller), _slots).Overflow;
        if (!Shown.Select(row => row.Command).SequenceEqual(Layout.Bar))
        {
            Shown.Clear();
            foreach (var command in Layout.Bar)
            {
                Shown.Add(new ToolbarCommandRow(command, Layout, command.IsOffered(_controller)));
            }
        }
        foreach (var row in Shown)
        {
            row.Update(offered: row.Command.IsOffered(_controller), inMore: overflow.Contains(row.Command));
        }
        ShownCard.Visibility = Shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var platform = _controller.Info.Platform;
        var others = Enum.GetValues<SessionCommandCategory>()
            .Select(category => (Category: category, Commands: category.Commands()
                .Where(command => !Layout.Bar.Contains(command) && command.AppliesTo(platform))
                .ToArray()))
            .Where(group => group.Commands.Length > 0)
            .ToArray();
        var unchanged = Categories.Count == others.Length &&
                        Categories.Zip(others).All(pair =>
                            pair.First.Category == pair.Second.Category &&
                            pair.First.Rows.Select(row => row.Command).SequenceEqual(pair.Second.Commands));
        if (!unchanged)
        {
            Categories.Clear();
            foreach (var (category, commands) in others)
            {
                Categories.Add(new ToolbarCategoryGroup(
                    category,
                    commands.Select(command => new ToolbarCommandRow(command, Layout, command.IsOffered(_controller))).ToList()));
            }
            return;
        }
        foreach (var row in Categories.SelectMany(group => group.Rows))
        {
            row.Update(offered: row.Command.IsOffered(_controller), inMore: false);
        }
    }

    private void OnOtherRowClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ToolbarCommandRow row)
        {
            Layout.Add(row.Command);
        }
    }

    private void OnShownDragStarting(object sender, DragItemsStartingEventArgs e) =>
        _dragOrigin = e.Items.FirstOrDefault() is ToolbarCommandRow row ? Shown.IndexOf(row) : -1;

    private void OnShownDragCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        var origin = _dragOrigin;
        _dragOrigin = -1;
        if (origin < 0 || args.Items.FirstOrDefault() is not ToolbarCommandRow row)
        {
            return;
        }
        var destination = Shown.IndexOf(row);
        if (destination >= 0 && destination != origin)
        {
            Layout.Move(origin, destination);
        }
    }

    private async void OnResetClick(object sender, ItemClickEventArgs e)
    {
        if (Layout.IsDefault)
        {
            Layout.Reset();
            return;
        }
        if (DialogQueue.For(this) is not { } queue)
        {
            return;
        }
        await queue.ShowAlertAsync(
            new AlertState(
                Title: L.Tr("Reset Toolbar?"),
                Actions:
                [
                    new AlertAction(L.Tr("Reset Toolbar"), AlertRole.Destructive, Perform: Layout.Reset),
                    new AlertAction(L.Tr("Cancel"), AlertRole.Cancel, IsDefault: true),
                ]),
            XamlRoot);
    }
}
