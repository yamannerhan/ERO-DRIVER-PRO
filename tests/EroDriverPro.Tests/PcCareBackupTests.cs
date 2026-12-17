using EroDriverPro.Core;
using EroDriverPro.Services;
using EroDriverPro.ViewModels;
using Xunit;

namespace EroDriverPro.Tests;

public class PcCareBackupTests
{
    [Theory]
    [InlineData("HKEY_LOCAL_MACHINE", false)]
    [InlineData("HKLM\\SYSTEM\\CurrentControlSet", false)]
    [InlineData("HKLM\\SAM", false)]
    [InlineData("HKEY_CLASSES_ROOT", false)]
    [InlineData("HKEY_USERS\\.DEFAULT", false)]
    [InlineData("HKCU\\Software\\ErotestAnahtar", true)]
    [InlineData("HKLM\\SOFTWARE\\Firma\\Urun", true)]
    public void Kayit_Defteri_Anahtar_Dogrulama(string key, bool ok) => Assert.Equal(ok, RegistryBackupService.Validate(key).Ok);

    [Fact]
    public void Kayit_Defteri_Genis_Dallar_Uyarilir()
    {
        Assert.True(RegistryBackupService.Validate("HKCU").Wide);
        Assert.True(RegistryBackupService.Validate("HKLM\\SOFTWARE").Wide);
        Assert.False(RegistryBackupService.Validate("HKCU\\Environment").Wide);
    }

    [Fact]
    public async Task Kayit_Defteri_Disa_Aktar_Dogrula_Listele()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ero-reg-" + Guid.NewGuid().ToString("N"));
        try
        {
            var meta = await RegistryBackupService.ExportAsync("HKEY_CURRENT_USER\\Environment", dir, _ => { }, CancellationToken.None);
            Assert.True(RegistryBackupService.ValidateFile(meta.File).Ok);
            Assert.Equal(meta.Sha256, RegistryBackupService.Sha(meta.File));
            var rows = RegistryBackupService.List(dir);
            Assert.Single(rows);
            Assert.Equal("Geçerli", rows[0].Valid);
            File.AppendAllText(meta.File, "bozuldu");
            Assert.Equal("BOZUK / değiştirilmiş", RegistryBackupService.List(dir)[0].Valid);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Parola_DPAPI_Gidis_Donus()
    {
        var p = SecretStore.Protect("gizli-parola-123");
        Assert.DoesNotContain("gizli", p);
        Assert.Equal("gizli-parola-123", SecretStore.Unprotect(p));
        Assert.Null(SecretStore.Unprotect("bozuk-veri"));
    }

    [Fact]
    public void Restic_Anlik_Goruntu_JSON_Ayristirma()
    {
        var json = "[{\"time\":\"2026-12-17T10:00:00.123+03:00\",\"paths\":[\"C:\\\\Users\\\\a\"],\"hostname\":\"PC1\",\"id\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"short_id\":\"aaaaaaaa\",\"tags\":[\"ero-driver-pro\"]},{\"time\":\"2026-12-18T10:00:00+03:00\",\"paths\":[],\"hostname\":\"PC1\",\"id\":\"bbbbbbbb\",\"short_id\":\"bbbbbbbb\"}]";
        var s = ResticService.ParseSnapshots(json);
        Assert.Equal(2, s.Count);
        Assert.Equal("bbbbbbbb", s[0].ShortId);   // en yeni önce
        Assert.Equal("ero-driver-pro", s[1].Tags);
    }

    [Fact]
    public void Anlik_Goruntu_Yolu_Windows_Yoluna_Cevrilir()
    {
        Assert.Equal("C:\\Users\\a\\b.txt", BackupContext.SnapshotPathToWindows("/C/Users/a/b.txt"));
        Assert.Equal("D:\\", BackupContext.SnapshotPathToWindows("/D"));
    }

    [Fact]
    public void Hedef_Yoksa_Baska_Hedefe_Gecmez_Hata_Verir()
    {
        char? free = Enumerable.Range('D', 'Z' - 'D').Select(i => (char)i).FirstOrDefault(c => !Directory.Exists(c + ":\\"));
        if (free is null or '\0') return;
        var r = DestinationCheck.Check(free + ":\\Yedek", 0);
        Assert.False(r.Ok);
        Assert.Contains("otomatik olarak değiştirilmedi", r.Message);
    }

    [Fact]
    public void Temizleyici_Eski_Dosyayi_Siler_Yeniyi_Korur_Reparse_Atlar()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ero-clean-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var old1 = Path.Combine(dir, "eski1.tmp"); var old2 = Path.Combine(dir, "eski2.tmp"); var fresh = Path.Combine(dir, "yeni.tmp");
            foreach (var f in new[] { old1, old2, fresh }) File.WriteAllText(f, "x");
            File.SetLastWriteTime(old1, DateTime.Now.AddDays(-3)); File.SetLastWriteTime(old2, DateTime.Now.AddDays(-3));
            var cat = new CleanCategory { Key = "usertemp", Title = "Deneme", Description = "", DefaultSelected = true };
            cat.Roots.Add(dir);
            CleanerService.Scan(cat, CancellationToken.None);
            Assert.Equal(2, cat.Files.Count);
            var r = CleanerService.Clean(new[] { cat }, _ => { }, _ => { }, CancellationToken.None);
            Assert.Equal(2, r.Deleted);
            Assert.False(File.Exists(old1)); Assert.True(File.Exists(fresh));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Baslangic_Komutundan_Exe_Yolu_Cikarilir()
    {
        Assert.Equal("C:\\Program Files\\A\\a.exe", StartupService.ExtractExe("\"C:\\Program Files\\A\\a.exe\" --sessiz"));
        Assert.Equal("C:\\x\\b.exe", StartupService.ExtractExe("C:\\x\\b.exe /arg"));
    }

    [Fact]
    public void Saglik_Ve_Baslangic_Okuma_Hata_Vermez()
    {
        Assert.NotEmpty(HealthService.Read(new HardwareInfoService()));
        _ = StartupService.Enumerate();
        var (infs, problems, _) = DriverBackupService.Verify(Path.Combine(Path.GetTempPath(), "yok-" + Guid.NewGuid().ToString("N")));
        Assert.Equal(0, infs); Assert.Equal(0, problems);
    }

    [Fact, Trait("Category", "Integration")]
    public async Task Restic_Uctan_Uca_Yedek_Dogrulama_Geri_Yukleme()
    {
        if (!ResticService.Available) return;
        var root = Path.Combine(Path.GetTempPath(), "ero-restic-" + Guid.NewGuid().ToString("N"));
        var repo = Path.Combine(root, "repo"); var src = Path.Combine(root, "kaynak"); var outDir = Path.Combine(root, "geri");
        Directory.CreateDirectory(Path.Combine(src, "alt"));
        File.WriteAllText(Path.Combine(src, "a.txt"), "merhaba dunya");
        File.WriteAllBytes(Path.Combine(src, "alt", "b.bin"), Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray());
        var rs = new ResticService(); const string pw = "test-parola-123"; var ct = CancellationToken.None;
        try
        {
            Assert.False(await rs.RepoExistsAsync(repo, pw, ct));
            await rs.InitAsync(repo, pw, _ => { }, ct);
            Assert.True(await rs.RepoExistsAsync(repo, pw, ct));
            Assert.False(await rs.RepoExistsAsync(repo, "yanlis-parola", ct));       // yanlış parola reddedilir

            var (rc1, sum1) = await rs.BackupAsync(repo, pw, new[] { src }, _ => { }, _ => { }, ct);
            Assert.Equal(0, rc1); Assert.NotNull(sum1); Assert.True(sum1!.FilesNew >= 2);

            File.WriteAllText(Path.Combine(src, "a.txt"), "merhaba dunya - degisti");
            var (rc2, sum2) = await rs.BackupAsync(repo, pw, new[] { src }, _ => { }, _ => { }, ct);
            Assert.Equal(0, rc2); Assert.Equal(0, sum2!.FilesNew); Assert.True(sum2.FilesChanged >= 1);   // artımlı

            var snaps = await rs.SnapshotsAsync(repo, pw, ct);
            Assert.Equal(2, snaps.Count);
            Assert.Equal(0, await rs.CheckAsync(repo, pw, true, _ => { }, ct));
            var ls = await rs.LsAsync(repo, pw, snaps[1].Id, null, true, 1000, ct);       // ilk sürüm
            Assert.Contains(ls, e => e.Name == "a.txt");
            Assert.NotEmpty(await rs.FindAsync(repo, pw, "b.bin", ct));

            Assert.Equal(0, await rs.RestoreAsync(repo, pw, snaps[1].Id, outDir, null, "never", _ => { }, _ => { }, ct));
            var restored = Directory.GetFiles(outDir, "a.txt", SearchOption.AllDirectories).Single();
            Assert.Equal("merhaba dunya", File.ReadAllText(restored));                     // eski sürüm geri geldi
            var bin = Directory.GetFiles(outDir, "b.bin", SearchOption.AllDirectories).Single();
            Assert.Equal(RegistryBackupService.Sha(Path.Combine(src, "alt", "b.bin")), RegistryBackupService.Sha(bin));

            Assert.Equal(0, await rs.ForgetAsync(repo, pw, 1, _ => { }, ct));
            Assert.Single(await rs.SnapshotsAsync(repo, pw, ct));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
