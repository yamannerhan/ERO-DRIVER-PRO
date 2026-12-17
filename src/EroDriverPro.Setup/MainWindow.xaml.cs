using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace EroDriverPro.Setup;

public partial class MainWindow : Window
{
    private readonly bool _uninstall = Environment.GetCommandLineArgs().Skip(1)
        .Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
    private readonly CancellationTokenSource _cts = new();
    private bool _busy;
    private string _launchExe = "";
    private UIElement[] _pages = Array.Empty<UIElement>();

    public MainWindow()
    {
        InitializeComponent();
        _pages = new UIElement[] { PageWelcome, PageOptions, PageProgress, PageDone };
        MouseLeftButtonDown += (_, _) => { try { DragMove(); } catch { } };
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (SystemParameters.ClientAreaAnimation)
            Glow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.BlurRadiusProperty,
                new DoubleAnimation(10, 32, TimeSpan.FromSeconds(1.6)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });

        var existing = Installer.FindExisting();
        DirBox.Text = existing ?? Installer.DefaultDir;
        VersionText.Text = $"Sürüm {Installer.Version}";

        if (_uninstall)
        {
            WelcomeTitle.Text = "ERO DRIVER PRO Kaldırılsın mı?";
            WelcomeBody.Text = "Uygulama dosyaları ve kısayolları kaldırılacak. Ayarlarınız ve günlükleriniz korunur.";
            NextButton.Content = "KALDIR";
        }
        else if (existing is not null)
        {
            WelcomeTitle.Text = "ERO DRIVER PRO Güncellenecek";
            WelcomeBody.Text = "Mevcut kurulum bulundu. Ayarlarınız korunarak güncellenecek.";
        }
        ShowPage(PageWelcome);
    }

    private void ShowPage(UIElement page)
    {
        foreach (var p in _pages) p.Visibility = Visibility.Collapsed;
        page.Visibility = Visibility.Visible;
        var tt = new TranslateTransform();
        page.RenderTransform = tt;
        if (!SystemParameters.ClientAreaAnimation) return;
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(350)));
        tt.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(350)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (_uninstall) _ = RunUninstallAsync(); else ShowPage(PageOptions);
    }

    private void OnBack(object sender, RoutedEventArgs e) => ShowPage(PageWelcome);

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Kurulum klasörünü seçin" };
        if (d.ShowDialog(this) != true) return;
        var name = Path.GetFileName(d.FolderName.TrimEnd('\\'));
        DirBox.Text = name.Equals(Installer.AppName, StringComparison.OrdinalIgnoreCase)
            ? d.FolderName : Path.Combine(d.FolderName, Installer.AppName);
    }

    private void OnInstall(object sender, RoutedEventArgs e) => _ = RunInstallAsync();

    private IProgress<(double Fraction, string Text)> MakeProgress() => new Progress<(double Fraction, string Text)>(v =>
    {
        Ring.Progress = v.Fraction;
        Bar.Value = v.Fraction * 100;
        PercentText.Text = $"%{Math.Round(v.Fraction * 100)}";
        DetailText.Text = v.Text;
    });

    private async Task RunInstallAsync()
    {
        string dir;
        try { dir = Path.GetFullPath(DirBox.Text.Trim()); }
        catch { MessageBox.Show("Geçerli bir klasör yolu girin.", "ERO DRIVER PRO", MessageBoxButton.OK, MessageBoxImage.Warning); return; }

        _busy = true; CloseButton.IsEnabled = false;
        Ring.AlwaysLit = false; Ring.Progress = 0; Bar.Value = 0;
        ProgressTitle.Text = "Kuruluyor...";
        ShowPage(PageProgress);
        try
        {
            await Installer.InstallAsync(new InstallOptions(dir, DesktopCheck.IsChecked == true, StartMenuCheck.IsChecked == true), MakeProgress(), _cts.Token);
            _launchExe = Path.Combine(dir, Installer.ExeName);
            Finish("Kurulum Tamamlandı", "ERO DRIVER PRO bilgisayarınıza başarıyla kuruldu.", ok: true, offerLaunch: true);
        }
        catch (Exception ex)
        {
            Finish("Kurulum Başarısız", ex.Message, ok: false, offerLaunch: false);
        }
        finally { _busy = false; CloseButton.IsEnabled = true; }
    }

    private async Task RunUninstallAsync()
    {
        _busy = true; CloseButton.IsEnabled = false;
        Ring.AlwaysLit = false; Ring.Progress = 0; Bar.Value = 0;
        ProgressTitle.Text = "Kaldırılıyor...";
        ShowPage(PageProgress);
        try
        {
            await Installer.UninstallAsync(MakeProgress());
            Finish("Kaldırma Tamamlandı", "ERO DRIVER PRO kaldırıldı. Ayarlarınız ve günlükleriniz silinmedi.", ok: true, offerLaunch: false);
        }
        catch (Exception ex)
        {
            Finish("Kaldırma Başarısız", ex.Message, ok: false, offerLaunch: false);
        }
        finally { _busy = false; CloseButton.IsEnabled = true; }
    }

    private void Finish(string title, string body, bool ok, bool offerLaunch)
    {
        Ring.AlwaysLit = ok;
        DoneIcon.Text = ok ? "✔" : "⚠";
        DoneIcon.Foreground = (Brush)FindResource(ok ? "GreenBrush" : "RedBrush");
        DoneTitle.Text = title;
        DoneBody.Text = body;
        LaunchCheck.Visibility = offerLaunch ? Visibility.Visible : Visibility.Collapsed;
        ShowPage(PageDone);
    }

    private void OnFinish(object sender, RoutedEventArgs e)
    {
        if (LaunchCheck.Visibility == Visibility.Visible && LaunchCheck.IsChecked == true && File.Exists(_launchExe))
        {
            // explorer üzerinden başlatmak, uygulamayı yönetici değil normal kullanıcı yetkisiyle açar (en az yetki).
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_launchExe}\"") { UseShellExecute = true }); } catch { }
        }
        Application.Current.Shutdown();
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        Application.Current.Shutdown();
    }
}
