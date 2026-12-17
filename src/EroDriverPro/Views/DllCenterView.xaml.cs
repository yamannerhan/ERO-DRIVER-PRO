using System.Windows;
using System.Windows.Controls;
using EroDriverPro.ViewModels;

namespace EroDriverPro.Views;

public partial class DllCenterView : UserControl
{
    public DllCenterView() => InitializeComponent();

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (DataContext is DllCenterViewModel vm && sender is RadioButton rb && int.TryParse(rb.Tag as string, out var i))
            vm.FilterIndex = i;
    }

    private void OnLogChanged(object sender, TextChangedEventArgs e) => LogBox.ScrollToEnd();
}
