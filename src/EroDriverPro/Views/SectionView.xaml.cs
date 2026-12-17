using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using EroDriverPro.ViewModels;

namespace EroDriverPro.Views;

public partial class SectionView : UserControl
{
    public SectionView() => InitializeComponent();

    private void OnLogChanged(object sender, TextChangedEventArgs e) => LogBox.ScrollToEnd();

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb && pb.DataContext is InputItem it) it.Text = pb.Password;
    }

    private void OnAutoColumn(object? sender, DataGridAutoGeneratingColumnEventArgs e)
    {
        if (e.PropertyDescriptor is not PropertyDescriptor pd) return;
        if (!pd.IsBrowsable) { e.Cancel = true; return; }
        e.Column.Header = string.IsNullOrEmpty(pd.DisplayName) ? e.PropertyName : pd.DisplayName;
        if (e.Column is DataGridTextColumn tc)
        {
            tc.ElementStyle = new Style(typeof(TextBlock)) { Setters = { new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis) } };
            tc.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
        }
    }
}
