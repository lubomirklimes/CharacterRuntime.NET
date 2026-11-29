using System.Windows;
using CharacterPlayer.Wpf.ViewModels;

namespace CharacterPlayer.Wpf.Dialogs;

public partial class CharacterInfoDialog : Window
{
    public CharacterInfoDialog(CharacterViewModel character) { InitializeComponent(); DataContext = character; }
    void OnClose(object sender, RoutedEventArgs e) => Close();
}
