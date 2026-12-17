using System.Globalization;
using System.Windows;

namespace EroDriverPro.Setup;


public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        var tr = new CultureInfo("tr-TR");
        CultureInfo.DefaultThreadCurrentCulture = tr;
        CultureInfo.DefaultThreadCurrentUICulture = tr;
        Thread.CurrentThread.CurrentCulture = tr;
        Thread.CurrentThread.CurrentUICulture = tr;

        if (!SystemParameters.ClientAreaAnimation)
        {
            Resources["FastDur"] = new Duration(TimeSpan.Zero);
            Resources["PageDur"] = new Duration(TimeSpan.Zero);
            Resources["SpinTo"] = 0.0;
            Resources["PulseTo"] = 1.0;
            Resources["StripeTo"] = 0.0;
        }
        DispatcherUnhandledException += (_, a) => { ReportCrash(a.Exception); a.Handled = true; Shutdown(1); };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => ReportCrash(a.ExceptionObject as Exception);
        base.OnStartup(e);
    }

    private static void ReportCrash(Exception? ex)
    {
        try
        {
            var path = Path.Combine(Path.GetTempPath(), "ERO-DRIVER-PRO-Kurulum-hata.txt");
            File.WriteAllText(path, $"{DateTime.Now}\n{ex}");
            MessageBox.Show($"Kurulum başlatılamadı.\n\n{ex?.Message}\n\nAyrıntılar: {path}",
                "ERO DRIVER PRO Kurulum", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }
}
