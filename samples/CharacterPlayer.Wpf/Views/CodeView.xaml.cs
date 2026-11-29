using System.Windows;
using System.Windows.Controls;

namespace CharacterPlayer.Wpf.Views;

public partial class CodeView : UserControl
{
    public CodeView() => InitializeComponent();
    void OnCopyGenerated(object sender, RoutedEventArgs e) => Clipboard.SetText(GeneratedCode.Text);
    void OnCopyExample(object sender, RoutedEventArgs e) { if (ExampleCode.Text.Length > 0) Clipboard.SetText(ExampleCode.Text); }
}
