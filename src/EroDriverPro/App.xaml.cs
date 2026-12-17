using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using EroDriverPro.Core;

namespace EroDriverPro;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var tr = new CultureInfo("tr-TR");
        CultureInfo.DefaultThreadCurrentCulture = tr;
        CultureInfo.DefaultThreadCurrentUICulture = tr;
        Thread.CurrentThread.CurrentCulture = tr;
        Thread.CurrentThread.CurrentUICulture = tr;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("tr-TR")));

        // Erişilebilirlik: Windows'ta animasyonlar kapalıysa tüm hareketleri durdur.
        if (!SystemParameters.ClientAreaAnimation)
        {
            Resources["FastDur"] = new Duration(TimeSpan.Zero);
            Resources["PageDur"] = new Duration(TimeSpan.Zero);
            Resources["SpinTo"] = 0.0;
            Resources["PulseTo"] = 1.0;
            Resources["StripeTo"] = 0.0;
        }

        DispatcherUnhandledException += (_, a) =>
        {
            Log.Error("Yakalanmayan hata", a.Exception);
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "ERO-DRIVER-PRO-Uygulama-hata.txt"), $"{DateTime.Now}\n{a.Exception}"); } catch { }
            MessageBox.Show("Beklenmeyen bir hata oluştu. Ayrıntılar günlüğe yazıldı:\n%LOCALAPPDATA%\\EroDriverPro\\logs",
                "ERO DRIVER PRO", MessageBoxButton.OK, MessageBoxImage.Warning);
            a.Handled = true;
        };
        Log.Info("Uygulama başlatıldı");
        base.OnStartup(e);
    }
}
