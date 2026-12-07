using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Io.Nekohasekai.ScreenSharing.App;

public sealed class DialogQueue
{
    private const double InlineButtonLabelWidth = 136;

    private static readonly SemaphoreSlim Transition = new(1, 1);
    private static readonly List<DialogEntry> Suspended = [];
    private static readonly ConditionalWeakTable<ContentDialog, DialogEntry> Entries = new();
    private static DialogEntry? _active;
    private static int _pendingCount;

    private int _openCount;

    public bool IsOpen => _openCount > 0;

    public static DialogQueue? For(ContentDialog dialog) =>
        Entries.TryGetValue(dialog, out var entry) ? entry.Owner : null;

    public static bool IsSuspended(ContentDialog dialog) =>
        Entries.TryGetValue(dialog, out var entry) && entry.IsSuspended;

    public static void Close(ContentDialog dialog)
    {
        if (!Entries.TryGetValue(dialog, out var entry))
        {
            dialog.Hide();
            return;
        }
        entry.IsCloseRequested = true;
        if (entry.IsSuspended)
        {
            if (Suspended.Remove(entry))
            {
                entry.ResumeRequested!.TrySetResult();
            }
        }
        else if (entry.ShowTask is not null)
        {
            dialog.Hide();
        }
    }

    public static void TrackRootSize(ContentDialog dialog, Action<Windows.Foundation.Size> update)
    {
        XamlRoot? attachedRoot = null;

        void Update()
        {
            if (dialog.XamlRoot is { Size.Height: > 0 } root)
            {
                update(root.Size);
            }
        }

        void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Update();

        void Detach()
        {
            if (attachedRoot is not null)
            {
                attachedRoot.Changed -= OnRootChanged;
                attachedRoot = null;
            }
        }

        dialog.Loaded += (_, _) =>
        {
            Detach();
            attachedRoot = dialog.XamlRoot;
            if (attachedRoot is not null)
            {
                attachedRoot.Changed += OnRootChanged;
            }
            Update();
        };
        dialog.Unloaded += (_, _) => Detach();
    }

    public async Task<ContentDialogResult> ShowAsync(
        ContentDialog dialog,
        XamlRoot? xamlRoot,
        Action<ContentDialogResult>? closed = null)
    {
        if (xamlRoot is null)
        {
            (dialog as IDisposable)?.Dispose();
            closed?.Invoke(ContentDialogResult.None);
            return ContentDialogResult.None;
        }

        var entry = new DialogEntry(this, dialog, xamlRoot);
        Entries.AddOrUpdate(dialog, entry);
        dialog.XamlRoot = xamlRoot;
        dialog.FlowDirection = AppLanguage.FlowDirection;
        if (AppTheme.Style("DefaultContentDialogStyle") is { } defaultStyle && dialog.Style is null)
        {
            dialog.Style = defaultStyle;
        }

        using var accentFix = new PrimaryAccentFix(dialog);

        void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            if (entry.IsResuming)
            {
                entry.IsResuming = false;
                RestoreFocus(entry);
            }
            entry.Opened.TrySetResult();
        }

        void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
        {
            if (entry.SuspendCompleted is { } suspendCompleted)
            {
                if (args.Cancel)
                {
                    suspendCompleted.TrySetResult(false);
                }
                return;
            }
            if (!args.Cancel)
            {
                entry.IsClosing = true;
            }
        }

        void OnClosed(ContentDialog sender, ContentDialogClosedEventArgs args)
        {
            if (!entry.IsSuspended)
            {
                entry.IsClosing = true;
            }
        }

        dialog.Opened += OnOpened;
        dialog.Closing += OnClosing;
        dialog.Closed += OnClosed;
        _openCount++;
        _pendingCount++;
        var isPending = true;
        var activated = false;
        var disposed = false;
        try
        {
            while (!entry.IsCloseRequested)
            {
                await Transition.WaitAsync();
                DialogEntry? blocking = null;
                try
                {
                    if (_active is { } current)
                    {
                        if (!current.IsClosing)
                        {
                            await current.Opened.Task;
                        }
                        if (ReferenceEquals(_active, current))
                        {
                            if (current.IsClosing ||
                                current.ShowTask is { IsCompleted: true } ||
                                !await TrySuspendActiveAsync(current))
                            {
                                blocking = current;
                            }
                        }
                        else if (_active is not null)
                        {
                            blocking = _active;
                        }
                    }

                    if (blocking is null && !entry.IsCloseRequested)
                    {
                        _pendingCount--;
                        isPending = false;
                        activated = true;
                        _active = entry;
                        try
                        {
                            entry.ShowTask = dialog.ShowAsync().AsTask();
                        }
                        catch
                        {
                            entry.IsClosing = true;
                            entry.ShowTask = Task.FromResult(ContentDialogResult.None);
                        }
                        break;
                    }
                }
                finally
                {
                    Transition.Release();
                }

                if (blocking is not null)
                {
                    await blocking.Completion.Task;
                }
            }

            var result = ContentDialogResult.None;
            while (activated)
            {
                try
                {
                    result = await entry.ShowTask!;
                }
                catch when (entry.IsResuming)
                {
                    result = ContentDialogResult.None;
                }
                finally
                {
                    entry.Opened.TrySetResult();
                }

                if (!entry.IsSuspended)
                {
                    break;
                }
                if (result != ContentDialogResult.None || entry.IsClosing)
                {
                    entry.IsSuspended = false;
                    entry.SavedFocus = null;
                    entry.SuspendCompleted?.TrySetResult(false);
                    entry.SuspendCompleted = null;
                    entry.ResumeRequested = null;
                    break;
                }

                entry.SuspendCompleted?.TrySetResult(true);
                await entry.ResumeRequested!.Task;

                entry.IsSuspended = false;
                entry.SuspendCompleted = null;
                entry.ResumeRequested = null;
                if (entry.IsCloseRequested)
                {
                    entry.SavedFocus = null;
                    entry.ResumeStarted?.TrySetResult();
                    result = ContentDialogResult.None;
                    break;
                }
                entry.IsResuming = true;
                entry.Opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _active = entry;
                try
                {
                    entry.ShowTask = dialog.ShowAsync().AsTask();
                }
                catch
                {
                    entry.Opened.TrySetResult();
                    entry.ResumeStarted?.TrySetResult();
                    result = ContentDialogResult.None;
                    break;
                }
                entry.ResumeStarted?.TrySetResult();
            }

            if (isPending)
            {
                _pendingCount--;
                isPending = false;
            }
            closed?.Invoke(result);
            disposed = true;
            (dialog as IDisposable)?.Dispose();
            await FinishAsync(entry);
            activated = false;
            entry.Completion.TrySetResult(result);
            return result;
        }
        finally
        {
            dialog.Opened -= OnOpened;
            dialog.Closing -= OnClosing;
            dialog.Closed -= OnClosed;
            entry.IsSuspended = false;
            entry.Opened.TrySetResult();
            entry.SuspendCompleted?.TrySetResult(false);
            entry.ResumeStarted?.TrySetResult();
            Entries.Remove(dialog);
            _openCount--;
            if (!disposed)
            {
                (dialog as IDisposable)?.Dispose();
            }
            if (isPending)
            {
                _pendingCount--;
                await FinishAsync(null);
            }
            else if (activated)
            {
                await FinishAsync(entry);
            }
            entry.Completion.TrySetResult(ContentDialogResult.None);
        }
    }

    public async Task ShowAlertAsync(AlertState alert, XamlRoot? xamlRoot, Action? afterDismiss = null)
    {
        try
        {
            var actions = alert.ResolvedActions;
            var close = actions.FirstOrDefault(a => a.Role == AlertRole.Cancel);
            var options = actions.Where(a => !ReferenceEquals(a, close)).ToList();
            var stacksOptions = options.Count > 2 ||
                                (options.Count == 2 && close is not null && options.Any(a => LabelWidth(a.Label) > InlineButtonLabelWidth));

            var dialog = new ContentDialog
            {
                Title = alert.Title,
            };

            ScrollViewer? message = null;
            if (!string.IsNullOrWhiteSpace(alert.Message))
            {
                message = new ScrollViewer
                {
                    Content = new TextBlock
                    {
                        Text = alert.Message,
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                    },
                };
            }

            AlertAction? chosen = null;
            AlertAction? primary = null;
            AlertAction? secondary = null;
            Button? defaultButton = null;
            var stackedHeight = 0.0;
            if (stacksOptions)
            {
                var content = new StackPanel { Spacing = 16 };
                if (message is not null)
                {
                    content.Children.Add(message);
                }
                var buttons = new StackPanel { Spacing = 8 };
                foreach (var option in close is null ? options : [.. options, close])
                {
                    var button = new Button
                    {
                        Content = option.Label,
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                    };
                    if (option.Role == AlertRole.Destructive)
                    {
                        button.Style = AppTheme.Style("DestructiveButtonStyle");
                    }
                    else if (option.IsDefault)
                    {
                        button.Style = AppTheme.Style("AccentButtonStyle");
                    }
                    if (option.IsDefault)
                    {
                        defaultButton = button;
                    }
                    button.Click += (_, _) =>
                    {
                        chosen = option;
                        Close(dialog);
                    };
                    buttons.Children.Add(button);
                }
                content.Children.Add(buttons);
                dialog.Content = content;
                stackedHeight = buttons.Children.Count * 40 + 16;
            }
            else
            {
                dialog.Content = message;
                primary = options.ElementAtOrDefault(0);
                secondary = options.ElementAtOrDefault(1);
                if (primary is not null)
                {
                    dialog.PrimaryButtonText = primary.Label;
                    if (primary.Role == AlertRole.Destructive)
                    {
                        dialog.PrimaryButtonStyle = AppTheme.Style("DestructiveButtonStyle");
                    }
                }
                if (secondary is not null)
                {
                    dialog.SecondaryButtonText = secondary.Label;
                    if (secondary.Role == AlertRole.Destructive)
                    {
                        dialog.SecondaryButtonStyle = AppTheme.Style("DestructiveButtonStyle");
                    }
                }
                if (close is not null)
                {
                    dialog.CloseButtonText = close.Label;
                }
                dialog.DefaultButton =
                    primary is { IsDefault: true, Role: not AlertRole.Destructive } ? ContentDialogButton.Primary
                    : secondary is { IsDefault: true, Role: not AlertRole.Destructive } ? ContentDialogButton.Secondary
                    : close is { IsDefault: true } ? ContentDialogButton.Close
                    : ContentDialogButton.None;
            }
            if (dialog.Content is null)
            {
                dialog.Resources["ContentDialogMinHeight"] = 0.0;
                dialog.Resources["ContentDialogTitleMargin"] = new Thickness(0);
            }
            if (message is not null)
            {
                TrackRootSize(dialog, size => message.MaxHeight = Math.Clamp(size.Height - 220 - stackedHeight, 80, 400));
            }
            dialog.Opened += (_, _) =>
            {
                var name = dialog.DefaultButton switch
                {
                    ContentDialogButton.Primary => "PrimaryButton",
                    ContentDialogButton.Secondary => "SecondaryButton",
                    ContentDialogButton.Close => "CloseButton",
                    _ => null,
                };
                var target = defaultButton ?? (name is null ? null : FindDescendant(dialog, name));
                target?.Focus(FocusState.Programmatic);
            };

            if (close is null)
            {
                dialog.Closing += (sender, args) =>
                {
                    if (args.Result == ContentDialogResult.None && chosen is null && !IsSuspended(sender))
                    {
                        args.Cancel = true;
                    }
                };
            }

            await ShowAsync(dialog, xamlRoot, result =>
            {
                var action = chosen ?? result switch
                {
                    ContentDialogResult.Primary => primary,
                    ContentDialogResult.Secondary => secondary,
                    _ => close,
                };
                action?.Perform?.Invoke();
            });
        }
        finally
        {
            afterDismiss?.Invoke();
        }
    }

    private static Control? FindDescendant(DependencyObject root, string name)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is Control control && control.Name == name)
            {
                return control;
            }
            if (FindDescendant(child, name) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    private static double LabelWidth(string label)
    {
        var text = new TextBlock { Text = label };
        text.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return text.DesiredSize.Width;
    }

    private static async Task<bool> TrySuspendActiveAsync(DialogEntry current)
    {
        current.SavedFocus = FocusManager.GetFocusedElement(current.XamlRoot) as DependencyObject;
        current.IsSuspended = true;
        var suspendCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        current.SuspendCompleted = suspendCompleted;
        current.ResumeRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            current.Dialog.Hide();
        }
        catch
        {
            current.IsSuspended = false;
            current.SavedFocus = null;
            current.SuspendCompleted = null;
            current.ResumeRequested = null;
            return false;
        }

        if (await suspendCompleted.Task)
        {
            _active = null;
            if (current.IsCloseRequested)
            {
                current.ResumeRequested.TrySetResult();
            }
            else
            {
                Suspended.Add(current);
            }
            return true;
        }

        current.IsSuspended = false;
        current.SavedFocus = null;
        current.SuspendCompleted = null;
        current.ResumeRequested = null;
        return false;
    }

    private static async Task FinishAsync(DialogEntry? entry)
    {
        await Transition.WaitAsync();
        try
        {
            if (entry is not null && ReferenceEquals(_active, entry))
            {
                _active = null;
            }
            if (_active is null && _pendingCount == 0 && Suspended.Count > 0)
            {
                var previous = Suspended[^1];
                Suspended.RemoveAt(Suspended.Count - 1);
                previous.ResumeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                previous.ResumeRequested!.TrySetResult();
                await previous.ResumeStarted.Task;
                await previous.Opened.Task;
            }
        }
        finally
        {
            Transition.Release();
        }
    }

    private static void RestoreFocus(DialogEntry entry)
    {
        if (entry.SavedFocus is not { } saved)
        {
            return;
        }
        entry.SavedFocus = null;
        if (saved is Control { IsLoaded: true, IsEnabled: true } control)
        {
            control.Focus(FocusState.Programmatic);
        }
        else if (saved is FrameworkElement { IsLoaded: true } element)
        {
            _ = FocusManager.TryFocusAsync(element, FocusState.Programmatic);
        }
    }

    private sealed class DialogEntry(DialogQueue owner, ContentDialog dialog, XamlRoot xamlRoot)
    {
        public DialogQueue Owner { get; } = owner;
        public ContentDialog Dialog { get; } = dialog;
        public XamlRoot XamlRoot { get; } = xamlRoot;
        public TaskCompletionSource<ContentDialogResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Opened { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<ContentDialogResult>? ShowTask { get; set; }
        public TaskCompletionSource<bool>? SuspendCompleted { get; set; }
        public TaskCompletionSource? ResumeRequested { get; set; }
        public TaskCompletionSource? ResumeStarted { get; set; }
        public bool IsClosing { get; set; }
        public bool IsSuspended { get; set; }
        public bool IsResuming { get; set; }
        public bool IsCloseRequested { get; set; }
        public DependencyObject? SavedFocus { get; set; }
    }

    private sealed class PrimaryAccentFix : IDisposable
    {
        private readonly ContentDialog _dialog;
        private readonly Style? _accentStyle;
        private readonly bool _hasCustomPrimaryStyle;
        private readonly long _enabledToken;
        private readonly long _defaultButtonToken;

        public PrimaryAccentFix(ContentDialog dialog)
        {
            _dialog = dialog;
            _accentStyle = AppTheme.Style("AccentButtonStyle");
            _hasCustomPrimaryStyle = dialog.PrimaryButtonStyle is not null && !ReferenceEquals(dialog.PrimaryButtonStyle, _accentStyle);
            _enabledToken = dialog.RegisterPropertyChangedCallback(ContentDialog.IsPrimaryButtonEnabledProperty, OnPropertyChanged);
            _defaultButtonToken = dialog.RegisterPropertyChangedCallback(ContentDialog.DefaultButtonProperty, OnPropertyChanged);
            dialog.Opened += OnOpened;
            Sync();
        }

        private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args) => Sync();

        private void OnPropertyChanged(DependencyObject sender, DependencyProperty dp) => Sync();

        private void Sync()
        {
            if (_hasCustomPrimaryStyle || _accentStyle is null)
            {
                return;
            }
            if (_dialog.DefaultButton == ContentDialogButton.Primary)
            {
                if (!ReferenceEquals(_dialog.PrimaryButtonStyle, _accentStyle))
                {
                    _dialog.PrimaryButtonStyle = _accentStyle;
                }
            }
            else if (ReferenceEquals(_dialog.PrimaryButtonStyle, _accentStyle))
            {
                _dialog.PrimaryButtonStyle = null;
            }
        }

        public void Dispose()
        {
            _dialog.Opened -= OnOpened;
            _dialog.UnregisterPropertyChangedCallback(ContentDialog.IsPrimaryButtonEnabledProperty, _enabledToken);
            _dialog.UnregisterPropertyChangedCallback(ContentDialog.DefaultButtonProperty, _defaultButtonToken);
        }
    }
}
