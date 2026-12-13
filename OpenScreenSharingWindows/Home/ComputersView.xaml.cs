using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Discovery;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Io.Nekohasekai.ScreenSharing.SessionUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class ComputersView : UserControl, INotifyPropertyChanged
{
    private const double SideMargin = 20;
    private const double MinCardWidth = 220;
    private const double MaxCardWidth = 360;
    private const double CardSpacing = 20;
    private const double RowSpacing = 24;
    private const double GridPadding = 12;
    private const double CardLabelSpacing = 8;

    private ComputerItem? _selected;
    private ComputerItem? _menuItem;
    private double _labelHeight;
    private bool _isApplyingSelection;
    private bool _hasFocusedInitially;

    public ComputersView()
    {
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Connections"));
        const string marker = "\uFFFC";
        var emptyMessage = L.Tr("Click {0} to add a connection.", marker).Split(marker);
        EmptyMessagePrefix.Text = emptyMessage[0];
        EmptyMessageSuffix.Text = emptyMessage.Length > 1 ? emptyMessage[1] : "";
        AutomationProperties.SetName(EmptyMessageBlock, L.Tr("Click {0} to add a connection.", "+"));
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? NewConnectionRequested;

    public event EventHandler<Computer>? EditRequested;

    public ObservableCollection<ComputerItem> Items { get; } = [];

    public DialogQueue Dialogs { get; set; } = null!;

    public bool IsEmpty => Items.Count == 0;

    public bool IsGridLayout => AppSettings.Shared.ComputerLayout == ComputerLayout.Grid;

    public bool IsListLayout => !IsGridLayout;

    public bool ShowsGrid => !IsEmpty && IsGridLayout;

    public bool ShowsList => !IsEmpty && IsListLayout;

    public string LayoutGlyph => IsGridLayout ? AppIcons.Grid : AppIcons.List;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ComputerStore.Shared.ComputersChanged += OnComputersChanged;
        AvailabilityMonitor.Shared.Changed += OnAvailabilityChanged;
        AppSettings.Shared.PropertyChanged += OnSettingsChanged;
        SyncItems();
        if (!_hasFocusedInitially)
        {
            _hasFocusedInitially = true;
            FocusActiveCollection();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ComputerStore.Shared.ComputersChanged -= OnComputersChanged;
        AvailabilityMonitor.Shared.Changed -= OnAvailabilityChanged;
        AppSettings.Shared.PropertyChanged -= OnSettingsChanged;
    }

    private void OnComputersChanged(object? sender, IReadOnlyList<Computer> computers) => SyncItems();

    private void OnAvailabilityChanged(object? sender, EventArgs e)
    {
        foreach (var item in Items)
        {
            item.RefreshAvailability();
        }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.ComputerOrder):
                SyncItems();
                break;
            case nameof(AppSettings.ComputerLayout):
                OnPropertyChanged(string.Empty);
                UpdateGridLayout();
                ApplySelection(_selected);
                FocusActiveCollection();
                break;
        }
    }

    private void SyncItems()
    {
        ObservableCollectionSync.Sync(
            Items,
            ComputerStore.Shared.OrderedComputers,
            (item, computer) => item.Id == computer.Id,
            computer => new ComputerItem(computer),
            (item, computer) => item.Update(computer));
        for (var i = 0; i < Items.Count; i++)
        {
            Items[i].IsFirst = i == 0;
        }

        if (_selected is not null && !Items.Contains(_selected))
        {
            _selected = null;
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ShowsGrid));
        OnPropertyChanged(nameof(ShowsList));
        UpdateGridLayout();
    }

    private void OnLabelProbeSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _labelHeight = e.NewSize.Height;
        UpdateGridLayout();
    }

    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e) => UpdateGridLayout();

    private void OnCardsPanelLoaded(object sender, RoutedEventArgs e) => UpdateGridLayout();

    private void UpdateGridLayout()
    {
        if (CardsGrid.ItemsPanelRoot is not ItemsWrapGrid panel || ContentRoot.ActualWidth <= 0)
        {
            return;
        }

        var count = Items.Count;
        var labelHeight = _labelHeight + CardLabelSpacing;
        var width = ContentRoot.ActualWidth - (SideMargin * 2);
        var height = ContentRoot.ActualHeight - (GridPadding * 2);
        if (width <= 0)
        {
            return;
        }
        var maxColumns = Math.Max(1, (int)((width + CardSpacing) / (MinCardWidth + CardSpacing)));
        var minColumns = Math.Clamp((int)Math.Ceiling((width + CardSpacing) / (MaxCardWidth + CardSpacing)), 1, Math.Max(1, Math.Min(count, maxColumns)));

        var columns = 0;
        double? fixedWidth = null;
        for (var candidate = minColumns; candidate <= Math.Max(1, Math.Min(count, maxColumns)); candidate++)
        {
            var rows = (count + candidate - 1) / candidate;
            var candidateWidth = (width - (CardSpacing * (candidate - 1))) / candidate;
            var candidateHeight = (candidateWidth / ComputerCard.AspectRatio) + labelHeight;
            if ((rows * candidateHeight) + (RowSpacing * (rows - 1)) <= height)
            {
                columns = candidate;
                break;
            }
        }
        if (columns == 0)
        {
            var heightLimitedWidth = Math.Floor((height - labelHeight) * ComputerCard.AspectRatio);
            if (count <= maxColumns && heightLimitedWidth >= MinCardWidth)
            {
                columns = count;
                fixedWidth = heightLimitedWidth;
            }
            else
            {
                columns = maxColumns;
            }
        }

        var cardWidth = Math.Clamp(fixedWidth ?? Math.Floor((width - (CardSpacing * (columns - 1))) / columns), 1, MaxCardWidth);

        var itemWidth = cardWidth + CardSpacing - 0.01;
        var itemHeight = Math.Round(cardWidth / ComputerCard.AspectRatio) + labelHeight + RowSpacing;
        if (panel.MaximumRowsOrColumns != columns)
        {
            panel.MaximumRowsOrColumns = columns;
        }
        if (Math.Abs(panel.ItemWidth - itemWidth) > 0.001 || double.IsNaN(panel.ItemWidth))
        {
            panel.ItemWidth = itemWidth;
        }
        if (Math.Abs(panel.ItemHeight - itemHeight) > 0.001 || double.IsNaN(panel.ItemHeight))
        {
            panel.ItemHeight = itemHeight;
        }
    }

    private ListViewBase ActiveCollection => IsGridLayout ? CardsGrid : RowsList;

    private ComputerItem[] SelectedItems => ActiveCollection.SelectedItems.OfType<ComputerItem>().ToArray();

    private ComputerItem? SingleSelection => SelectedItems is [var item] ? item : null;

    private void FocusActiveCollection()
    {
        if (!IsEmpty)
        {
            ActiveCollection.Focus(FocusState.Programmatic);
        }
    }

    private void OnCollectionSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isApplyingSelection)
        {
            return;
        }
        var collection = (ListViewBase)sender;
        _selected = collection.SelectedItem as ComputerItem;
        _isApplyingSelection = true;
        (ReferenceEquals(collection, CardsGrid) ? RowsList : (ListViewBase)CardsGrid).SelectedItem = _selected;
        _isApplyingSelection = false;
    }

    private void ApplySelection(ComputerItem? item)
    {
        _selected = item;
        _isApplyingSelection = true;
        CardsGrid.SelectedItem = item;
        RowsList.SelectedItem = item;
        _isApplyingSelection = false;
        if (item is not null)
        {
            ActiveCollection.ScrollIntoView(item);
        }
    }

    private static ComputerItem? ItemFrom(object? source) =>
        (source as DependencyObject).AncestorsAndSelf()
            .OfType<FrameworkElement>()
            .Select(element => element.DataContext)
            .OfType<ComputerItem>()
            .FirstOrDefault();

    private static (SelectorItem Container, ComputerItem Item)? ContainerAndItemFrom(ListViewBase collection, object? source)
    {
        foreach (var current in (source as DependencyObject).AncestorsAndSelf().TakeWhile(element => !ReferenceEquals(element, collection)))
        {
            if (current is SelectorItem container && collection.ItemFromContainer(container) is ComputerItem item)
            {
                return (container, item);
            }
        }
        return null;
    }

    private void OnCollectionTapped(object sender, TappedRoutedEventArgs e)
    {
        if (ItemFrom(e.OriginalSource) is null && !(e.OriginalSource as DependencyObject).AncestorsAndSelf().OfType<ScrollBar>().Any())
        {
            ApplySelection(null);
            ((ListViewBase)sender).Focus(FocusState.Pointer);
        }
    }

    private void OnCollectionDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (ItemFrom(e.OriginalSource) is not { } item)
        {
            return;
        }
        var selection = SelectedItems;
        foreach (var opened in selection.Contains(item) ? selection : [item])
        {
            SessionWindowManager.OpenSession(new SessionLaunchRequest(opened.Computer));
        }
        e.Handled = true;
    }

    private void OnCollectionContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        var collection = (ListViewBase)sender;
        var hasPointer = args.TryGetPosition(collection, out _);
        ComputerItem? item;
        SelectorItem? container;

        if (ContainerAndItemFrom(collection, args.OriginalSource) is { } hit)
        {
            (container, item) = hit;
            if (collection.SelectedItems.Count > 1 && collection.SelectedItems.Contains(item))
            {
                args.Handled = true;
                return;
            }
        }
        else if (!hasPointer && SingleSelection is { } selected)
        {
            item = selected;
            container = collection.ContainerFromItem(item) as SelectorItem;
        }
        else
        {
            return;
        }

        ApplySelection(item);
        _menuItem = item;
        if (container is not null && args.TryGetPosition(container, out var point))
        {
            ComputerMenu.ShowAt(container, new FlyoutShowOptions { Position = point });
        }
        else
        {
            ComputerMenu.ShowAt(container ?? (FrameworkElement)collection, new FlyoutShowOptions
            {
                Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                ShowMode = FlyoutShowMode.Standard,
            });
        }
        args.Handled = true;
    }

    private void OnCollectionPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var collection = (ListViewBase)sender;
        var noModifiers = EventModifiers.Current.IsEmpty;

        switch (e.Key)
        {
            case VirtualKey.Enter when noModifiers && SelectedItems is { Length: > 0 } selection:
                foreach (var item in selection)
                {
                    SessionWindowManager.OpenSession(new SessionLaunchRequest(item.Computer));
                }
                e.Handled = true;
                break;
            case VirtualKey.Delete when noModifiers && SingleSelection is { } selected:
                PromptDelete(selected.Computer);
                e.Handled = true;
                break;
            case VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down
                when noModifiers && collection.SelectedItem is null && Items.Count > 0:
                ApplySelection(Items[0]);
                (collection.ContainerFromItem(Items[0]) as Control)?.Focus(FocusState.Keyboard);
                e.Handled = true;
                break;
        }
    }

    private void OnDragItemsCompleted(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        AppSettings.Shared.ComputerOrder = Items.Select(item => item.Id).ToArray();
    }

    private void OnNewConnectionClick(object sender, RoutedEventArgs e) =>
        NewConnectionRequested?.Invoke(this, EventArgs.Empty);

    private void OnIconsLayoutClick(object sender, RoutedEventArgs e) =>
        AppSettings.Shared.ComputerLayout = ComputerLayout.Grid;

    private void OnListLayoutClick(object sender, RoutedEventArgs e) =>
        AppSettings.Shared.ComputerLayout = ComputerLayout.List;

    private void OnConnectMenuClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item)
        {
            SessionWindowManager.OpenSession(new SessionLaunchRequest(item.Computer));
        }
    }

    private void OnEditMenuClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item)
        {
            EditRequested?.Invoke(this, item.Computer);
        }
    }

    private void OnDeleteMenuClick(object sender, RoutedEventArgs e)
    {
        if (_menuItem is { } item)
        {
            PromptDelete(item.Computer);
        }
    }

    private void PromptDelete(Computer computer)
    {
        var alert = new AlertState(
            L.Tr("Delete “{0}”?", computer.DisplayName),
            Actions:
            [
                new AlertAction(L.Tr("Delete"), AlertRole.Destructive, Perform: () => DeleteComputer(computer)),
                new AlertAction(L.Tr("Cancel"), AlertRole.Cancel, IsDefault: true),
            ]);
        _ = Dialogs.ShowAlertAsync(alert, XamlRoot);
    }

    private void DeleteComputer(Computer computer)
    {
        try
        {
            ComputerStore.Shared.Delete(computer.Id);
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Delete Failed"), error), XamlRoot);
        }
    }

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
