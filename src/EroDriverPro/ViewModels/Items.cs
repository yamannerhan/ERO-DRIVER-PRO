using EroDriverPro.Core;
using EroDriverPro.Models;

namespace EroDriverPro.ViewModels;

public sealed class NavItem : ObservableObject
{
    private bool _isSelected;
    public NavItem(string key, string title, string icon) { Key = key; Title = title; Icon = icon; }
    public string Key { get; }
    public string Title { get; }
    public string Icon { get; }
    public Action<string>? OnSelected { get; set; }

    public bool IsSelected
    {
        get => _isSelected;
        set { if (Set(ref _isSelected, value) && value) OnSelected?.Invoke(Key); }
    }
}

public sealed class CheckItem : ObservableObject
{
    private ItemState _state; private string _text = "";
    public CheckItem(string text, ItemState state) { _text = text; _state = state; }
    public string Text { get => _text; set => Set(ref _text, value); }
    public ItemState State { get => _state; set => Set(ref _state, value); }
}

public sealed class StageItem : ObservableObject
{
    private ItemState _state = ItemState.Pending; private string _status = "Bekleniyor...";
    public StageItem(string name, string icon) { Name = name; Icon = icon; }
    public string Name { get; }
    public string Icon { get; }
    public ItemState State { get => _state; set => Set(ref _state, value); }
    public string StatusText { get => _status; set => Set(ref _status, value); }
}

public sealed class HwRow : ObservableObject
{
    private string _detail = "—", _detail2 = "", _pctText = "—"; private double _pct = double.NaN;
    public HwRow(string title, string icon) { Title = title; Icon = icon; }
    public string Title { get; }
    public string Icon { get; }
    public string Detail { get => _detail; set => Set(ref _detail, value); }
    public string Detail2 { get => _detail2; set => Set(ref _detail2, value); }
    public double Percent { get => _pct; set => Set(ref _pct, value); }
    public string PercentText { get => _pctText; set => Set(ref _pctText, value); }
}

public sealed class PlaceholderViewModel
{
    public PlaceholderViewModel(string title, string icon, string phase, string description)
    { Title = title; Icon = icon; Phase = phase; Description = description; }
    public string Title { get; }
    public string Icon { get; }
    public string Phase { get; }
    public string Description { get; }
}
