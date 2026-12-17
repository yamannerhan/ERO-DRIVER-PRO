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
    public void Parser_Imports_Ciktisini_Okur()
    {
        var lines = new[] { "[-] Import listing for file : C:\\Windows\\System32\\notepad.exe", "Import from module GDI32.dll :", "\t Function SetMapMode", "Import from module KERNEL32.dll :", "Import from module GDI32.dll :" };
        var m = DependenciesParser.ParseImports(lines);
        Assert.Equal(new[] { "GDI32.dll", "KERNEL32.dll" }, m);
    }

    [Fact]
    public void PeImports_Notepad_Ice_Aktarmalarini_Okur()
    {
        var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        if (!File.Exists(notepad)) return;
        var imp = PeImports.Read(notepad);
        Assert.NotEmpty(imp);
        Assert.Contains(imp, i => i.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(imp, i => i.Delay);   // gecikmeli yüklemeler de okunur (örn. WINSPOOL.DRV)
    }

    [Fact]
    public void Cozumleyici_Sistem_DLLini_Bulur_Olmayani_Bulamaz()
    {
        var r = new DllResolver(null);
        Assert.Equal("System32", r.Resolve("kernel32.dll", Path.GetTempPath(), PeMachine.X64).Strategy);
        Assert.Equal("NOT_FOUND", r.Resolve("kesinlikle-yok-ero-123.dll", Path.GetTempPath(), PeMachine.X64).Strategy);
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

    [Fact, Trait("Category", "Integration")]
    public async Task Dll_Tarayici_Eksik_Bagimliligi_Gercekten_Bulur()
    {
        if (!DllScanner.EngineAvailable) return;
        var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
        var dir = Path.Combine(Path.GetTempPath(), "ero-dll-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var good = Path.Combine(dir, "saglam.exe"); File.Copy(notepad, good);
            var bytes = File.ReadAllBytes(notepad);
            var needle = System.Text.Encoding.ASCII.GetBytes("GDI32.dll\0");
            int hits = 0;
            for (int i = 0; i <= bytes.Length - needle.Length; i++)
            {
                bool m = true;
                for (int j = 0; j < needle.Length && m; j++) m = bytes[i + j] == needle[j];
                if (m) { bytes[i + 3] = (byte)'X'; hits++; }       // "GDIX2.dll": var olmayan bir DLL
            }
            Assert.True(hits > 0, "notepad.exe içinde GDI32.dll içe aktarma adı bulunamadı");
            var bad = Path.Combine(dir, "bozuk.exe"); File.WriteAllBytes(bad, bytes);

            var res = await new DllScanner().ScanAsync(new[] { good, bad }, null, CancellationToken.None);
            var dump = string.Join(" | ", res.Findings.Select(f => $"{f.AffectedApp}:{f.Category}:{f.FileName}")) + " | uyarılar: " + string.Join(";", res.Errors);
            Assert.True(res.Findings.Any(f => Path.GetFileName(f.AffectedApp) == "bozuk.exe" && f.Category == DllCategory.MissingDll && f.FileName.Equals("GDIX2.dll", StringComparison.OrdinalIgnoreCase)), "Eksik DLL bulunamadı. " + dump);
            Assert.True(res.Findings.Any(f => Path.GetFileName(f.AffectedApp) == "saglam.exe" && f.Category == DllCategory.Healthy), "Sağlam dosya sağlam çıkmadı. " + dump);
            Assert.DoesNotContain(res.Findings, f => Path.GetFileName(f.AffectedApp) == "saglam.exe" && f.Category != DllCategory.Healthy);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
