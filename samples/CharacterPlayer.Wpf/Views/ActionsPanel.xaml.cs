using System.Windows;
using System.Windows.Controls;

namespace CharacterPlayer.Wpf.Views;

public partial class ActionsPanel : UserControl
{
    public ActionsPanel() => InitializeComponent();
    void OnSpeakWave(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.SpeakWave();
    void OnDetails(object sender, RoutedEventArgs e) => (Window.GetWindow(this) as MainWindow)?.ShowDetails();
}
