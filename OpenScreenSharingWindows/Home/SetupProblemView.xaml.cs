using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Io.Nekohasekai.ScreenSharing.Home;

public sealed partial class SetupProblemView : UserControl
{
    public static readonly DependencyProperty ProblemProperty =
        DependencyProperty.Register(nameof(Problem), typeof(SetupProblem), typeof(SetupProblemView), new PropertyMetadata(null));

    public SetupProblemView()
    {
        InitializeComponent();
    }

    public SetupProblem? Problem
    {
        get => (SetupProblem?)GetValue(ProblemProperty);
        set => SetValue(ProblemProperty, value);
    }
}
