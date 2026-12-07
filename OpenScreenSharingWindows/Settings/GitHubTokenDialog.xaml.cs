using Io.Nekohasekai.ScreenSharing.App;
using Io.Nekohasekai.ScreenSharing.Update;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Settings;

public sealed partial class GitHubTokenDialog : ContentDialog, IDisposable
{
    private CancellationTokenSource? _validation;
    private bool _hasOpened;

    public GitHubTokenDialog()
    {
        InitializeComponent();
        TokenBox.Text = UpdateManager.Shared.GitHubToken;
        if (!string.IsNullOrEmpty(UpdateManager.Shared.GitHubToken))
        {
            DeleteButton.Visibility = Visibility.Visible;
        }
    }

    private string TrimmedToken => TokenBox.Text.Trim();

    private void OnOpened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        if (!_hasOpened)
        {
            _hasOpened = true;
            TokenBox.Focus(FocusState.Programmatic);
        }
    }

    public void Dispose()
    {
        _validation?.Cancel();
        _validation = null;
    }

    private void Save()
    {
        UpdateManager.Shared.GitHubToken = TrimmedToken;
        DialogQueue.Close(this);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e) => Save();

    private void OnTokenKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }
        e.Handled = true;
        Save();
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        UpdateManager.Shared.GitHubToken = "";
        DialogQueue.Close(this);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogQueue.Close(this);

    private void OnTokenChanged(object sender, TextChangedEventArgs e)
    {
        var stripped = TokenBox.Text.ReplaceLineEndings("");
        if (stripped != TokenBox.Text)
        {
            TokenBox.Text = stripped;
            TokenBox.SelectionStart = stripped.Length;
            return;
        }
        _ = ValidateAsync(TrimmedToken);
    }

    private async Task ValidateAsync(string token)
    {
        _validation?.Cancel();
        _validation = null;
        UsableIcon.Visibility = Visibility.Collapsed;
        if (token.Length == 0)
        {
            return;
        }
        using var validation = new CancellationTokenSource();
        _validation = validation;
        try
        {
            await Task.Delay(500, validation.Token);
            _ = await UpdateChecker.CheckAsync(UpdateManager.Shared.Track, token, validation.Token);
        }
        catch
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_validation, validation))
            {
                _validation = null;
            }
        }
        if (!validation.IsCancellationRequested)
        {
            UsableIcon.Visibility = Visibility.Visible;
        }
    }
}
