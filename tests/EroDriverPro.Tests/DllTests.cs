using EroDriverPro.Models;
using EroDriverPro.Services;
using Xunit;

namespace EroDriverPro.Tests;

public class DllTests
{
    [Fact]
    public void Parser_Eksik_Modulu_Ve_Yolu_Okur()
    {
        var lines = new[]
        {
            "\u251C app.exe (ROOT) : C:\\a\\app.exe",
            "|  \u251C kernel32.dll (WellKnownDlls) : C:\\Windows\\System32\\kernel32.dll",
            "|  \u251C vcruntime140.dll (NOT_FOUND) : ",
            "gurultu satiri"
        };
        var m = DependenciesParser.Parse(lines);
        Assert.Equal(3, m.Count);
        Assert.Equal("kernel32.dll", m[1].Name);
        Assert.Equal("C:\\Windows\\System32\\kernel32.dll", m[1].Path);
        Assert.Equal("NOT_FOUND", m[2].Strategy);
        Assert.Equal("", m[2].Path);
    }

    [Fact]
    public void PeReader_Gercek_DLL_Mimarisini_Okur()
    {
        Assert.True(PeReader.TryRead(typeof(object).Assembly.Location, out var info));
        Assert.True(info.IsDll);
        Assert.NotEqual(PeMachine.Unknown, info.Machine);
    }

    [Fact]
    public void PeReader_PE_Olmayan_Dosyayi_Reddeder()
    {
        var f = Path.GetTempFileName();
        File.WriteAllText(f, "bu bir exe degil");
        try { Assert.False(PeReader.TryRead(f, out _)); } finally { File.Delete(f); }
    }

    [Fact]
    public void Authenticode_Imzasiz_Dosyayi_Gecersiz_Sayar()
    {
        var f = Path.GetTempFileName();
        File.WriteAllText(f, "imzasiz");
        try { Assert.False(AuthenticodeVerifier.Verify(f).Valid); } finally { File.Delete(f); }
    }

    [Fact]
    public void Authenticode_Microsoft_Imzali_Dosyayi_Dogrular()
    {
        var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
        if (!File.Exists(dotnet)) return;   // yalnızca dotnet kurulu makinelerde
        var r = AuthenticodeVerifier.Verify(dotnet);
        Assert.True(r.Valid, r.Message);
        Assert.True(r.Signer.Contains("Microsoft"), "Imzalayan=[" + r.Signer + "] Mesaj=[" + r.Message + "]");
    }

    [Fact]
    public void Runtime_Kurulu_Paketi_Taniyor()
    {
        var installed = new List<(string, string)> { ("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.38.33135", "14.38.33135") };
        var f = RuntimeService.Evaluate(installed);
        Assert.True(f[0].Installed);
        Assert.False(f[1].Installed);
        Assert.Equal(RuntimeService.Vc2015x86, f[1].DownloadUrl);
    }

    [Fact]
    public async Task EroAi_Manifest_Ve_Hash_Dogrulama()
    {
        var dir = Path.Combine(Path.GetTempPath(), "eroai-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "x.apk"), "icerik");
            var hash = await EroAiService.Sha256Async(Path.Combine(dir, "x.apk"));
            File.WriteAllText(Path.Combine(dir, "manifest.json"),
                "{\"apk\":{\"file\":\"x.apk\",\"sha256\":\"" + hash + "\",\"size\":6,\"signed\":true,\"versionName\":\"1.2.3\",\"versionCode\":3,\"permissions\":[\"A\"]}}");
            var (apk, pc) = EroAiService.LoadManifest(dir);
            Assert.NotNull(apk);
            Assert.Null(pc);
            Assert.Equal("1.2.3", apk!.VersionName);
            Assert.Single(apk.Permissions);
            Assert.Equal(hash, await EroAiService.Sha256Async(Path.Combine(dir, "x.apk")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
