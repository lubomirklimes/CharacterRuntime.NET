using System.Windows.Controls;
using CharacterPlayer.Wpf.ViewModels;

namespace CharacterPlayer.Wpf.Views;

public partial class RequestsView : UserControl
{
    public RequestsView()
    {
        InitializeComponent();
        ClearFinishedCommand = new(() => (DataContext as MainViewModel)?.Requests.ClearFinished());
    }
    public RelayCommand ClearFinishedCommand { get; }
}
