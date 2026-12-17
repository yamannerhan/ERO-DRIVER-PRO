using System.Windows.Controls;

namespace EroDriverPro.Views;

public partial class EroAiView : UserControl
{
    public EroAiView() => InitializeComponent();
    private void OnLogChanged(object sender, TextChangedEventArgs e) => LogBox.ScrollToEnd();
}
