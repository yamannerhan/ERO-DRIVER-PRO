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
            Resources["StripeTo"] = 0.0;
        }
        base.OnStartup(e);
    }
}
