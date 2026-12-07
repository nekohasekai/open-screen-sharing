using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class SignInForm : UserControl
{
    public static readonly DependencyProperty AsksForUsernameProperty =
        DependencyProperty.Register(nameof(AsksForUsername), typeof(bool), typeof(SignInForm), new PropertyMetadata(false));

    public static readonly DependencyProperty UsernameProperty =
        DependencyProperty.Register(nameof(Username), typeof(string), typeof(SignInForm), new PropertyMetadata(""));

    public static readonly DependencyProperty PasswordProperty =
        DependencyProperty.Register(nameof(Password), typeof(string), typeof(SignInForm), new PropertyMetadata(""));

    public static readonly DependencyProperty IsSigningInProperty =
        DependencyProperty.Register(nameof(IsSigningIn), typeof(bool), typeof(SignInForm), new PropertyMetadata(false));

    public static readonly DependencyProperty HintProperty =
        DependencyProperty.Register(nameof(Hint), typeof(string), typeof(SignInForm), new PropertyMetadata(""));

    public static readonly DependencyProperty ProblemProperty =
        DependencyProperty.Register(nameof(Problem), typeof(SetupProblem), typeof(SignInForm), new PropertyMetadata(null));

    public static readonly DependencyProperty SavedAccountsProperty =
        DependencyProperty.Register(nameof(SavedAccounts), typeof(List<SavedAccountItem>), typeof(SignInForm), new PropertyMetadata(null));

    public SignInForm()
    {
        InitializeComponent();
    }

    public event Action? Submitted;

    public event Action<SavedAccountItem>? SavedAccountClick;

    public bool AsksForUsername
    {
        get => (bool)GetValue(AsksForUsernameProperty);
        set => SetValue(AsksForUsernameProperty, value);
    }

    public string Username
    {
        get => (string)GetValue(UsernameProperty);
        set => SetValue(UsernameProperty, value);
    }

    public string Password
    {
        get => (string)GetValue(PasswordProperty);
        set => SetValue(PasswordProperty, value);
    }

    public bool IsSigningIn
    {
        get => (bool)GetValue(IsSigningInProperty);
        set => SetValue(IsSigningInProperty, value);
    }

    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public SetupProblem? Problem
    {
        get => (SetupProblem?)GetValue(ProblemProperty);
        set => SetValue(ProblemProperty, value);
    }

    public List<SavedAccountItem>? SavedAccounts
    {
        get => (List<SavedAccountItem>?)GetValue(SavedAccountsProperty);
        set => SetValue(SavedAccountsProperty, value);
    }

    public static Visibility HintVisibility(string? hint, SetupProblem? problem) =>
        !string.IsNullOrEmpty(hint) && problem is null ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility SavedAccountsVisibility(List<SavedAccountItem>? accounts) =>
        accounts is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;

    public void FocusFirstField()
    {
        if (AsksForUsername && Username.Trim().Length == 0)
        {
            UsernameBox.Focus(FocusState.Programmatic);
        }
        else
        {
            PasswordField.Focus(FocusState.Programmatic);
        }
    }

    public void FocusPassword() => PasswordField.Focus(FocusState.Programmatic);

    private void OnUsernameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            PasswordField.Focus(FocusState.Keyboard);
        }
    }

    private void OnPasswordKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Submitted?.Invoke();
        }
    }

    private void OnSavedAccountClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is SavedAccountItem item)
        {
            SavedAccountClick?.Invoke(item);
        }
    }
}
