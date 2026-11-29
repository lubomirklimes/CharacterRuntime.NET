using System.Windows.Controls;
using System.Windows.Input;
using CharacterPlayer.Wpf.ViewModels;

namespace CharacterPlayer.Wpf.Views;

public partial class CharactersPanel : UserControl
{
    public CharactersPanel() => InitializeComponent();
    MainViewModel? Main => DataContext as MainViewModel;
    void OnAnimationDoubleClick(object sender, MouseButtonEventArgs e) { if (Main?.Selected?.SelectedAnimation is { } a) Main.Actions.Play(a.Name, false); }
    void OnStateDoubleClick(object sender, MouseButtonEventArgs e) { if (Main?.Selected?.SelectedState is { } s) Main.Actions.PlayState(s.Name, false); }
}
