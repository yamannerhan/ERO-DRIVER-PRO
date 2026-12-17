using System.ComponentModel;
using System.Text;
using System.Windows.Data;
using EroDriverPro.Core;
using EroDriverPro.Models;
using EroDriverPro.Services;
using Microsoft.Win32;

namespace EroDriverPro.ViewModels;

public sealed class DriverCenterViewModel : ObservableObject
{
    private readonly AppState _state;
    private readonly DriverService _service;
    private ICollectionView? _view;
    private bool _loading;
    private double _progress;
    private string _search = "", _summary = "Henüz taranmadı";
    private int _filter;
    private int _loadedOnce;

    public DriverCenterViewModel(AppState state, DriverService service)
    {
        _state = state; _service = service;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        ExportCommand = new RelayCommand(_ => Export(), _ => _state.Drivers is { Count: > 0 });
        _state.Changed += () => System.Windows.Application.Current.Dispatcher.Invoke(Bind);
        Bind();
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand ExportCommand { get; }

    public ICollectionView? Drivers { get => _view; private set => Set(ref _view, value); }
    public bool IsLoading { get => _loading; private set => Set(ref _loading, value); }
    public double Progress { get => _progress; private set { Set(ref _progress, value); Raise(nameof(PercentText)); } }
    public string PercentText => $"%{Math.Round(_progress * 100)}";
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public string Search { get => _search; set { if (Set(ref _search, value)) _view?.Refresh(); } }
    public int FilterIndex { get => _filter; set { if (Set(ref _filter, value)) _view?.Refresh(); } }

    /// <summary>Sayfa ilk açıldığında liste boşsa otomatik tarar.</summary>
    public async Task EnsureLoadedAsync()
    {
        if (_state.Drivers is null && !IsLoading && Interlocked.Exchange(ref _loadedOnce, 1) == 0)
            await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true; Progress = 0;
        try
        {
            var progress = new Progress<double>(v => Progress = v);
            var data = await _service.ReadAsync(v => ((IProgress<double>)progress).Report(v), CancellationToken.None);
            _state.Drivers = data.Drivers;
        }
        catch (Exception ex)
        {
            Log.Error("Sürücü listesi okunamadı", ex);
            Summary = "Sürücü listesi okunamadı. Ayrıntılar günlükte.";
        }
        finally { IsLoading = false; }
    }

    private void Bind()
    {
        var list = _state.Drivers;
        if (list is null) return;
        var view = CollectionViewSource.GetDefaultView(list.ToList());
        view.Filter = o => o is DriverInfo d && Matches(d);
        Drivers = view;
        int ok = list.Count(d => d.Status == DriverStatus.Ok);
        int missing = list.Count(d => d.Status == DriverStatus.Missing);
        int failed = list.Count(d => d.Status == DriverStatus.Failed);
        int unsigned = list.Count(d => !string.IsNullOrEmpty(d.Version) && !d.IsSigned);
        Summary = $"{list.Count} aygıt  •  {ok} sorunsuz  •  {missing} sürücüsü yok  •  {failed} hatalı  •  {unsigned} imzasız";
        ExportCommand.RaiseCanExecuteChanged();
    }

    private bool Matches(DriverInfo d)
    {
        bool filterOk = _filter switch
        {
            1 => d.Status is DriverStatus.Missing or DriverStatus.Failed,
            2 => !d.IsMicrosoft,
            3 => !string.IsNullOrEmpty(d.Version) && !d.IsSigned,
            _ => true
        };
        if (!filterOk) return false;
        if (string.IsNullOrWhiteSpace(_search)) return true;
        var q = _search.Trim();
        return d.DeviceName.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || d.DeviceClass.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || d.MakerText.Contains(q, StringComparison.CurrentCultureIgnoreCase)
            || d.Version.Contains(q, StringComparison.CurrentCultureIgnoreCase);
    }

    private void Export()
    {
        if (_state.Drivers is not { Count: > 0 } list) return;
        var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"ERO-DRIVER-PRO-suruculer-{DateTime.Now:yyyyMMdd-HHmm}.csv" };
        if (dlg.ShowDialog() != true) return;
        var sb = new StringBuilder("Aygıt;Sınıf;Üretici/Sağlayıcı;Sürüm;Tarih;İmza;Durum;INF;Aygıt Kimliği\n");
        foreach (var d in list)
            sb.AppendLine(string.Join(';', new[] { d.DeviceName, d.DeviceClass, d.MakerText, d.Version, d.DateText, d.SignedText, d.StatusText, d.InfName, d.DeviceId }
                .Select(x => "\"" + x.Replace("\"", "\"\"") + "\"")));
        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
    }
}
