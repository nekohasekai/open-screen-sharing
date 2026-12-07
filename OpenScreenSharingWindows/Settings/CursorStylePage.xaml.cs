using System.Collections.ObjectModel;
using System.ComponentModel;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Io.Nekohasekai.ScreenSharing.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class CursorPreviewItem
{
    private const double MaximumSize = 28;

    public CursorPreviewItem(PixelBitmap image, double scale)
    {
        Image = image.ToWriteableBitmap();
        var width = image.Width / scale;
        var height = image.Height / scale;
        var factor = Math.Min(1, MaximumSize / Math.Max(width, height));
        Width = width * factor;
        Height = height * factor;
    }

    public ImageSource Image { get; }

    public double Width { get; }

    public double Height { get; }
}

public sealed partial class CursorThemeRow(CursorTheme theme) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public CursorTheme Theme { get; } = theme;

    public bool IsSelected
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            }
        }
    }
}

public sealed partial class CursorStylePage : SettingsPage, INotifyPropertyChanged
{
    private static readonly StandardCursor[] SystemPreviews =
    [
        StandardCursor.Arrow,
        StandardCursor.PointingHand,
        StandardCursor.IBeam,
        StandardCursor.Crosshair,
        StandardCursor.OperationNotAllowed,
        StandardCursor.Resize(ResizeDirections.Left | ResizeDirections.Right),
        StandardCursor.Resize(ResizeDirections.Up | ResizeDirections.Down),
        StandardCursor.Resize(ResizeDirections.UpLeft | ResizeDirections.DownRight),
    ];

    private XamlRoot? _root;
    private (CursorStyle Style, double Scale, CursorTheme? Theme)? _previewSource;

    public CursorStylePage()
    {
        InitializeComponent();
        PageHeader.SetTitle(this, L.Tr("Cursor Style"));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public List<CursorPreviewItem> Previews { get; private set; } = [];

    public ObservableCollection<CursorThemeRow> Themes { get; } = [];

    public CursorStyle SelectedStyle => AppSettings.Shared.CursorStyle;

    public bool IsImporting => CursorThemeStore.Shared.IsImporting;

    public Visibility SystemCheckVisibility(CursorStyle style) =>
        style is CursorStyle.SystemCursor ? Visibility.Visible : Visibility.Collapsed;

    public Visibility RemoteCheckVisibility(CursorStyle style) =>
        style is CursorStyle.RemoteCursor ? Visibility.Visible : Visibility.Collapsed;

    protected override void OnAttached()
    {
        AppSettings.Shared.PropertyChanged += OnSettingsChanged;
        CursorThemeStore.Shared.PropertyChanged += OnStoreChanged;
        _root = XamlRoot;
        _root.Changed += OnRootChanged;
        SyncThemes();
        RaiseChanged(nameof(SelectedStyle));
        RaiseChanged(nameof(IsImporting));
        RefreshPreviews();
    }

    protected override void OnDetached()
    {
        AppSettings.Shared.PropertyChanged -= OnSettingsChanged;
        CursorThemeStore.Shared.PropertyChanged -= OnStoreChanged;
        if (_root is not null)
        {
            _root.Changed -= OnRootChanged;
            _root = null;
        }
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppSettings.CursorStyle))
        {
            return;
        }
        RaiseChanged(nameof(SelectedStyle));
        SyncThemes();
        RefreshPreviews();
    }

    private void OnStoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(CursorThemeStore.IsImporting):
                RaiseChanged(nameof(IsImporting));
                break;
            case nameof(CursorThemeStore.Themes):
                SyncThemes();
                RefreshPreviews();
                break;
        }
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => RefreshPreviews();

    private void SyncThemes()
    {
        var selected = AppSettings.Shared.CursorStyle;
        ObservableCollectionSync.Sync(
            Themes,
            CursorThemeStore.Shared.Themes,
            (row, theme) => ReferenceEquals(row.Theme, theme),
            theme => new CursorThemeRow(theme),
            (row, _) => row.IsSelected = selected is CursorStyle.ThemeCursor { Id: var id } && id == row.Theme.Id);
    }

    private async void RefreshPreviews()
    {
        if (_root is not { } root)
        {
            return;
        }
        var style = AppSettings.Shared.CursorStyle;
        var theme = style is CursorStyle.ThemeCursor selected ? CursorThemeStore.Shared.Theme(selected.Id) : null;
        var source = (style, root.RasterizationScale, theme);
        if (_previewSource == source)
        {
            return;
        }
        _previewSource = source;

        IReadOnlyList<(PixelBitmap Image, double Scale)> previews = style switch
        {
            CursorStyle.SystemCursor => SystemPreviews
                .Select(cursor => cursor.SystemShape(source.RasterizationScale))
                .OfType<CursorShape>()
                .Select(shape => (Flattened(shape), shape.Scale))
                .ToList(),
            CursorStyle.ThemeCursor when theme is not null => await theme.LoadPreviewsAsync(source.RasterizationScale),
            _ => [],
        };
        if (_previewSource != source)
        {
            return;
        }
        PreviewLayout.MaximumRowsOrColumns = Math.Max(1, previews.Count);
        Previews = previews.Select(preview => new CursorPreviewItem(preview.Image, preview.Scale)).ToList();
        RaiseChanged(nameof(Previews));
    }

    private static PixelBitmap Flattened(CursorShape shape)
    {
        if (shape.Inversion is not { } inversion)
        {
            return shape.Image;
        }
        var pixels = (byte[])shape.Image.Pixels.Clone();
        for (var p = 0; p < inversion.Pixels.Length; p++)
        {
            if (inversion.Pixels[p] >= 128)
            {
                pixels.AsSpan(p * 4, 3).Fill(96);
                pixels[(p * 4) + 3] = 235;
            }
        }
        return new PixelBitmap(shape.Image.Width, shape.Image.Height, pixels);
    }

    private void RaiseChanged(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private void OnSystemStyleClick(object sender, RoutedEventArgs e) => AppSettings.Shared.CursorStyle = CursorStyle.System;

    private void OnRemoteStyleClick(object sender, RoutedEventArgs e) => AppSettings.Shared.CursorStyle = CursorStyle.Remote;

    private void OnThemeClick(object sender, RoutedEventArgs e) =>
        AppSettings.Shared.CursorStyle = new CursorStyle.ThemeCursor(((CursorTheme)((FrameworkElement)sender).Tag).Id);

    private void OnDeleteThemeClick(object sender, RoutedEventArgs e)
    {
        try
        {
            CursorThemeStore.Shared.Delete((CursorTheme)((FrameworkElement)sender).Tag);
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Delete Failed"), error), XamlRoot);
        }
    }

    private async void OnImportFilesClick(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(ScreenSharingApp.Current.MainWindow!));

        var files = await picker.PickMultipleFilesAsync();
        (string Name, Exception Error)? failure = null;
        foreach (var file in files)
        {
            try
            {
                await CursorThemeStore.Shared.ImportFileAsync(file.Path);
            }
            catch (Exception error)
            {
                failure ??= (file.Name, error);
            }
        }
        if (failure is { } failed)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Import Failed"), failed.Name, failed.Error), XamlRoot);
        }
    }

    private async void OnImportFolderClick(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(ScreenSharingApp.Current.MainWindow!));

        if (await picker.PickSingleFolderAsync() is not { } folder)
        {
            return;
        }
        try
        {
            await CursorThemeStore.Shared.ImportFolderAsync(folder.Path);
        }
        catch (Exception error)
        {
            _ = Dialogs.ShowAlertAsync(AlertState.Failure(L.Tr("Import Failed"), folder.Name, error), XamlRoot);
        }
    }
}
