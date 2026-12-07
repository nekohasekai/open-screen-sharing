using System.ComponentModel;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Model;
using Windows.Foundation;
using GoLibsharing = Io.Nekohasekai.Libsharing.Libsharing;

namespace Io.Nekohasekai.ScreenSharing.Session;

public sealed class CursorTheme
{
    private const int PreviewCount = 8;

    private static readonly string[] PreviewRoles =
    [
        "default", "pointer", "text", "grab", "not-allowed", "wait", "crosshair", "move", "ew-resize", "zoom-in",
    ];

    internal sealed record Manifest(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("cursors")] Dictionary<string, Frame[]> Cursors);

    internal sealed record Frame(
        [property: JsonPropertyName("file")] string File,
        [property: JsonPropertyName("scale")] double Scale,
        [property: JsonPropertyName("hotspotX")] double HotspotX,
        [property: JsonPropertyName("hotspotY")] double HotspotY);

    private readonly Dictionary<string, Frame[]> _cursors;
    private readonly Dictionary<string, Task<PixelBitmap?>> _images = new(StringComparer.Ordinal);

    public CursorTheme(string directoryPath)
    {
        var manifest = JsonSerializer.Deserialize(
                           File.ReadAllBytes(Path.Combine(directoryPath, "theme.json")),
                           CursorThemeJsonContext.Default.Manifest)
                       ?? throw new InvalidDataException("Invalid cursor theme manifest.");
        Id = Path.GetFileName(directoryPath);
        Name = manifest.Name;
        DirectoryPath = directoryPath;
        _cursors = manifest.Cursors.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.Where(frame => frame.Scale > 0).OrderBy(frame => frame.Scale).ToArray(),
            StringComparer.Ordinal);
    }

    public string Id { get; }

    public string Name { get; }

    public string DirectoryPath { get; }

    public CursorShape? GetCursor(StandardCursor cursor, double scale)
    {
        string[] roles = cursor.Kind switch
        {
            StandardCursorKind.Arrow => [],
            StandardCursorKind.ContextualMenu => ["context-menu"],
            StandardCursorKind.PointingHand => ["pointer"],
            StandardCursorKind.OpenHand => ["grab", "pointer"],
            StandardCursorKind.ClosedHand => ["grabbing", "grab", "pointer"],
            StandardCursorKind.DragLink => ["alias"],
            StandardCursorKind.DragCopy => ["copy"],
            StandardCursorKind.OperationNotAllowed => ["not-allowed"],
            StandardCursorKind.IBeam => ["text"],
            StandardCursorKind.VerticalIBeam => ["vertical-text", "text"],
            StandardCursorKind.Crosshair => ["crosshair"],
            StandardCursorKind.ZoomIn => ["zoom-in"],
            StandardCursorKind.ZoomOut => ["zoom-out"],
            StandardCursorKind.Resize => cursor.Directions switch
            {
                ResizeDirections.Left | ResizeDirections.Right => ["ew-resize", "col-resize"],
                ResizeDirections.Up | ResizeDirections.Down => ["ns-resize", "row-resize"],
                ResizeDirections.UpLeft | ResizeDirections.DownRight => ["nwse-resize"],
                ResizeDirections.UpRight | ResizeDirections.DownLeft => ["nesw-resize"],
                ResizeDirections.Left => ["w-resize", "ew-resize", "col-resize"],
                ResizeDirections.Right => ["e-resize", "ew-resize", "col-resize"],
                ResizeDirections.Up => ["n-resize", "ns-resize", "row-resize"],
                ResizeDirections.Down => ["s-resize", "ns-resize", "row-resize"],
                ResizeDirections.UpLeft => ["nw-resize", "nwse-resize"],
                ResizeDirections.DownRight => ["se-resize", "nwse-resize"],
                ResizeDirections.UpRight => ["ne-resize", "nesw-resize"],
                ResizeDirections.DownLeft => ["sw-resize", "nesw-resize"],
                _ => ["move", "all-scroll"],
            },
            _ => [],
        };
        var frame = roles.Append("default").Select(role => FrameFor(role, scale)).OfType<Frame>().FirstOrDefault();
        if (frame is null || Image(frame) is not { IsCompletedSuccessfully: true, Result: { } image })
        {
            return null;
        }
        return new CursorShape(image, new Point(frame.HotspotX / frame.Scale, frame.HotspotY / frame.Scale), cursor, Scale: frame.Scale);
    }

    public async Task<IReadOnlyList<(PixelBitmap Image, double Scale)>> LoadPreviewsAsync(double scale)
    {
        var previews = new List<(PixelBitmap Image, double Scale)>(PreviewCount);
        foreach (var role in PreviewRoles)
        {
            if (previews.Count == PreviewCount)
            {
                break;
            }
            if (FrameFor(role, scale) is { } frame && await Image(frame) is { } image)
            {
                previews.Add((image, frame.Scale));
            }
        }
        return previews;
    }

    private Frame? FrameFor(string role, double scale) =>
        _cursors.TryGetValue(role, out var frames) && frames.Length > 0
            ? frames.FirstOrDefault(frame => frame.Scale >= scale) ?? frames[^1]
            : null;

    private Task<PixelBitmap?> Image(Frame frame)
    {
        if (!_images.TryGetValue(frame.File, out var image))
        {
            image = DecodeAsync(Path.Combine(DirectoryPath, frame.File));
            _images[frame.File] = image;
        }
        return image;
    }

    private static async Task<PixelBitmap?> DecodeAsync(string path)
    {
        var image = await Task.Run(() =>
        {
            try
            {
                return PixelBitmap.Decode(File.ReadAllBytes(path));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
        CursorThemeStore.Shared.NotifyFrameDecoded();
        return image;
    }
}

public sealed class CursorThemeStore : INotifyPropertyChanged
{
    private IReadOnlyList<CursorTheme> _themes = [];
    private int _activeImports;
    private int _reloadVersion;

    private CursorThemeStore()
    {
        _ = ReloadAsync();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event Action? FrameDecoded;

    public static CursorThemeStore Shared { get; } = new();

    private static string DirectoryPath
    {
        get
        {
            var directory = Path.Combine(AppDirectory.Data, "CursorThemes");
            Directory.CreateDirectory(directory);
            return directory;
        }
    }

    public IReadOnlyList<CursorTheme> Themes => _themes;

    public bool IsImporting => _activeImports > 0;

    public CursorTheme? Theme(string id) => _themes.FirstOrDefault(theme => theme.Id == id);

    public Task ImportFileAsync(string filePath) =>
        Path.GetExtension(filePath).ToLowerInvariant() is ".inf" or ".crs" && Path.GetDirectoryName(filePath) is { Length: > 0 } folder
            ? ImportFolderAsync(folder)
            : ImportAsync(() => ImportArchive(filePath));

    public Task ImportFolderAsync(string folderPath) =>
        ImportAsync(() =>
        {
            var temporary = Path.Combine(AppDirectory.CursorThemeImports, Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temporary);
                var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folderPath));
                var archive = Path.Combine(temporary, $"{(string.IsNullOrWhiteSpace(name) ? "theme" : name)}.zip");
                ZipFile.CreateFromDirectory(folderPath, archive, CompressionLevel.NoCompression, includeBaseDirectory: true);
                ImportArchive(archive);
            }
            finally
            {
                AppDirectory.DeleteQuietly(temporary);
            }
        });

    public void Delete(CursorTheme theme)
    {
        try
        {
            if (Directory.Exists(theme.DirectoryPath))
            {
                Directory.Delete(theme.DirectoryPath, recursive: true);
            }
        }
        finally
        {
            _ = ReloadAsync();
        }
    }

    internal void NotifyFrameDecoded() => FrameDecoded?.Invoke();

    private static void ImportArchive(string sourcePath)
    {
        var themes = DirectoryPath;
        var staging = Path.Combine(themes, $".import-{Guid.NewGuid():N}");
        try
        {
            GoLibsharing.ImportCursorTheme(sourcePath, staging);
            foreach (var produced in Directory.EnumerateDirectories(staging))
            {
                Directory.Move(produced, Path.Combine(themes, Guid.NewGuid().ToString("D").ToUpperInvariant()));
            }
        }
        finally
        {
            AppDirectory.DeleteQuietly(staging);
        }
    }

    private async Task ImportAsync(Action import)
    {
        if (++_activeImports == 1)
        {
            Notify(nameof(IsImporting));
        }
        try
        {
            await Task.Run(import);
        }
        finally
        {
            if (--_activeImports == 0)
            {
                Notify(nameof(IsImporting));
            }
            _ = ReloadAsync();
        }
    }

    private async Task ReloadAsync()
    {
        var version = ++_reloadVersion;
        var existing = _themes.ToDictionary(theme => theme.Id, StringComparer.Ordinal);
        List<CursorTheme> themes;
        try
        {
            themes = await Task.Run(() => LoadThemes(existing));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return;
        }
        if (version != _reloadVersion)
        {
            return;
        }
        _themes = themes;
        if (AppSettings.Shared.CursorStyle is CursorStyle.ThemeCursor selected && Theme(selected.Id) is null)
        {
            AppSettings.Shared.CursorStyle = CursorStyle.System;
        }
        Notify(nameof(Themes));
    }

    private static List<CursorTheme> LoadThemes(Dictionary<string, CursorTheme> existing)
    {
        var themes = new List<CursorTheme>();
        foreach (var directory in Directory.EnumerateDirectories(DirectoryPath))
        {
            var id = Path.GetFileName(directory);
            if (id.StartsWith('.'))
            {
                continue;
            }
            if (existing.TryGetValue(id, out var theme))
            {
                themes.Add(theme);
                continue;
            }
            try
            {
                themes.Add(new CursorTheme(directory));
            }
            catch (Exception)
            {
            }
        }
        themes.Sort((a, b) => Formatting.CompareNatural(a.Name, b.Name));
        return themes;
    }

    private void Notify(string propertyName) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(CursorTheme.Manifest))]
internal sealed partial class CursorThemeJsonContext : JsonSerializerContext;
