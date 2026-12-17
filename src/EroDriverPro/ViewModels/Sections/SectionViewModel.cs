using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Input;
using EroDriverPro.Core;
using EroDriverPro.Models;

namespace EroDriverPro.ViewModels;

public sealed class InputItem : ObservableObject
{
    private string _text = "";
    public InputItem(string label, string text = "", bool secret = false, string hint = "") { Label = label; _text = text; IsSecret = secret; Hint = hint; }
    public string Label { get; }
    public bool IsSecret { get; }
    public string Hint { get; }
    public string Text { get => _text; set => Set(ref _text, value); }
}

public sealed class ChoiceItem : ObservableObject
{
    private bool _checked;
    public ChoiceItem(string text, string detail = "", bool isChecked = false, object? tag = null) { Text = text; Detail = detail; _checked = isChecked; Tag = tag; }
    public string Text { get; }
    public string Detail { get; }
    public object? Tag { get; }
    public bool IsChecked { get => _checked; set => Set(ref _checked, value); }
}

/// <summary>Ortak bölüm modeli: eylemler, girdiler, seçim listesi, durum satırları, tablo, günlük ve gerçek ilerleme.</summary>
public abstract class SectionViewModel : ObservableObject
{
    private bool _busy, _current;
    private double _progress;
    private string _busyText = "", _message = "", _log = "", _choicesTitle = "";
    private IEnumerable? _rows;
    private object? _selected;
    protected CancellationTokenSource? Cts;

    protected SectionViewModel(string title, string subtitle)
    {
        Title = title; Subtitle = subtitle;
        CancelCommand = new RelayCommand(_ => Cts?.Cancel(), _ => IsBusy);
        Choices.CollectionChanged += (_, _) => { Raise(nameof(HasChoices)); Raise(nameof(HasLeft)); };
        Status.CollectionChanged += (_, _) => { Raise(nameof(HasStatus)); Raise(nameof(HasLeft)); };
        Inputs.CollectionChanged += (_, _) => Raise(nameof(HasInputs));
    }

    public string Title { get; }
    public string Subtitle { get; }
    public ObservableCollection<ActionItem> Actions { get; } = new();
    public ObservableCollection<InputItem> Inputs { get; } = new();
    public ObservableCollection<ChoiceItem> Choices { get; } = new();
    public ObservableCollection<CheckItem> Status { get; } = new();
    public RelayCommand CancelCommand { get; }

    public bool HasChoices => Choices.Count > 0;
    public bool HasStatus => Status.Count > 0;
    public bool HasLeft => HasChoices || HasStatus;
    public bool HasInputs => Inputs.Count > 0;
    public bool HasRows => _rows is not null;
    public string ChoicesTitle { get => _choicesTitle; protected set => Set(ref _choicesTitle, value); }
    public IEnumerable? Rows { get => _rows; protected set { _rows = value; Raise(); Raise(nameof(HasRows)); } }
    public object? SelectedRow { get => _selected; set => Set(ref _selected, value); }
    public bool IsCurrent { get => _current; set => Set(ref _current, value); }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) CommandManager.InvalidateRequerySuggested(); } }
    public double Progress { get => _progress; protected set => Set(ref _progress, value); }
    public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
    public string Message { get => _message; protected set => Set(ref _message, value); }
    public string LogText { get => _log; private set => Set(ref _log, value); }

    public virtual Task OnShownAsync() => Task.CompletedTask;

    protected static void UI(Action a)
    {
        var d = Application.Current?.Dispatcher;
        if (d is null || d.CheckAccess()) a(); else d.BeginInvoke(a);
    }

    public void Append(string line) => UI(() =>
    {
        var s = _log.Length > 40000 ? _log[^25000..] : _log;
        LogText = s + line + Environment.NewLine;
    });

    protected void SetProgress(double v) => UI(() => Progress = Math.Clamp(v, 0, 1));
    protected void SetMessage(string m) => UI(() => Message = m);

    protected RelayCommand Cmd(Func<Task> f, Func<bool>? can = null) => new(_ => { _ = f(); }, _ => !IsBusy && (can?.Invoke() ?? true));

    protected ActionItem Act(string text, Func<Task> f, bool primary = false) => new(text, Cmd(f), primary);

    protected async Task<bool> RunBusy(string text, Func<CancellationToken, Task> work, string? area = null)
    {
        if (IsBusy) return false;
        Cts = new CancellationTokenSource();
        BusyText = text; Progress = 0; IsBusy = true; Message = text + "...";
        try
        {
            await work(Cts.Token);
            if (area is not null) OpHistory.Add(area, text, "Başarılı", Message);
            return true;
        }
        catch (OperationCanceledException) { Message = text + " iptal edildi."; Append(Message); if (area is not null) OpHistory.Add(area, text, "İptal", ""); return false; }
        catch (Exception ex)
        {
            Log.Error(text, ex); Message = text + " başarısız: " + ex.Message; Append(Message);
            if (area is not null) OpHistory.Add(area, text, "Başarısız", ex.Message);
            return false;
        }
        finally { IsBusy = false; Cts?.Dispose(); Cts = null; }
    }

    protected static bool Confirm(string text, string title = "ERO DRIVER PRO")
        => MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    protected static void Info(string text, string title = "ERO DRIVER PRO")
        => MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);
}

/// <summary>Sekmeli üst sayfa (PC Bakımı, Yedekleme).</summary>
public sealed class TabbedPageViewModel : ObservableObject
{
    private SectionViewModel _current;
    public TabbedPageViewModel(string title, string icon, string subtitle, params SectionViewModel[] sections)
    {
        Title = title; Icon = icon; Subtitle = subtitle; Sections = sections;
        SelectCommand = new RelayCommand(p => { if (p is SectionViewModel s) Select(s); });
        _current = sections[0];
        Select(sections[0]);
    }
    public string Title { get; }
    public string Icon { get; }
    public string Subtitle { get; }
    public IReadOnlyList<SectionViewModel> Sections { get; }
    public RelayCommand SelectCommand { get; }
    public SectionViewModel Current { get => _current; private set => Set(ref _current, value); }

    private void Select(SectionViewModel s)
    {
        foreach (var x in Sections) x.IsCurrent = x == s;
        Current = s;
        _ = s.OnShownAsync();
    }
}
