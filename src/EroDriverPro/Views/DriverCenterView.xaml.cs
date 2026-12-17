using System.Windows;
using System.Windows.Controls;
using EroDriverPro.ViewModels;

namespace EroDriverPro.Views;

public partial class DriverCenterView : UserControl
{
    public DriverCenterView() => InitializeComponent();

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (DataContext is DriverCenterViewModel vm && sender is RadioButton rb && int.TryParse(rb.Tag as string, out var i))
            vm.FilterIndex = i;
    }
}
