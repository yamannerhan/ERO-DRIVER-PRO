using EroDriverPro.Licensing;
using EroDriverPro.Models;
using Xunit;

namespace EroDriverPro.Tests;

public class LicensingTests
{
    [Fact]
    public void Varsayilan_Sinirsiz_ve_Gizli()
    {
        var p = LicensePolicy.Load(_ => null);
        Assert.Equal(LicenseMode.Unlimited, p.Mode);
        Assert.False(p.UiVisible);
        Assert.False(p.ValidationRequired);
    }

    [Fact]
    public void Ortam_Degiskeni_Politikayi_Degistirir()
    {
        var env = new Dictionary<string, string> { ["LICENSE_MODE"] = "REMOTE", ["LICENSE_UI_VISIBLE"] = "true" };
        var p = LicensePolicy.Load(k => env.GetValueOrDefault(k));
        Assert.Equal(LicenseMode.Remote, p.Mode);
        Assert.True(p.UiVisible);
    }

    [Fact]
    public void Sinirsiz_Modda_Tum_Ozellikler_Acik()
    {
        var svc = new EntitlementService(LicensePolicy.Default);
        Assert.True(svc.IsEnabled(Features.DriverCenter));
        Assert.True(svc.IsEnabled(Features.Gaming));
    }
}

public class ScanResultTests
{
    [Fact]
    public void Saglik_Yuzdesi_Sorunsuz_Aygit_Oranidir()
    {
        var problems = new List<DeviceProblem> { new("A", 28, ProblemKind.Missing), new("B", 10, ProblemKind.Failed) };
        var r = new ScanResult(DateTime.Now, TimeSpan.Zero, 0, 100, problems, 0, 0, 0);
        Assert.Equal(98, r.HealthPercent);
        Assert.Equal(1, r.Missing);
        Assert.Equal(1, r.Failed);
    }
}
