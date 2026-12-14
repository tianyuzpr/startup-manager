using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using StartupManager.Core.Abstractions;
using StartupManager.Core.Ai;
using StartupManager.Core.Models;
using StartupManager.Core.Services;

namespace StartupManager.Gui.Avalonia;

public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public void Execute(object? parameter) => _execute();

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>One row in the list: the platform item plus its action flags.</summary>
public sealed class ItemRow
{
    public required StartupItem Item { get; init; }

    public bool CanStart { get; init; }

    public bool CanStop { get; init; }

    public bool CanToggle { get; init; }

    public bool CanDelete { get; init; }

    public string Name => Item.IsProtected ? "🔒 " + Item.Name : Item.Name;

    public string SourceLabel => Item.SourceLabel;

    public string ScopeLabel => Item.ScopeLabel;

    public string StateLabel => Item.StateLabel;

    public string EnabledLabel => Item.Enabled ? "启用" : "禁用";

    public string CommandLine => Item.CommandLine;

    public string Details => Item.Details ?? string.Empty;

    public string ProtectionReason => Item.ProtectionReason ?? string.Empty;

    public bool IsProtected => Item.IsProtected;
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private const string AllSources = "全部来源";
    private const string AllStates = "全部";

    private readonly IStartupPlatform _platform;
    private readonly AiSettingsStore _aiSettingsStore = new();
    private readonly AiAdvisor _aiAdvisor = new();
    private AiSettings _aiSettings = new();
    private List<ItemRow> _all = [];
    private string _search = string.Empty;
    private string _sourceFilter = AllSources;
    private string _stateFilter = AllStates;
    private ItemRow? _selected;
    private string _status = "准备就绪";
    private string _busyText = string.Empty;
    private string _aiStatus = string.Empty;
    private string _aiSuggestion = string.Empty;
    private bool _isBusy;
    private bool _isAiBusy;

    public MainViewModel(IStartupPlatform platform)
    {
        _platform = platform;
        _aiSettings = _aiSettingsStore.Load();

        RefreshCommand = new RelayCommand(() => _ = RefreshAsync());
        ToggleCommand = new RelayCommand(() => _ = RunAsync(r => _platform.SetEnabledAsync(r.Item, !r.Item.Enabled)), IsSelectedReady);
        StartCommand = new RelayCommand(() => _ = RunAsync(r => _platform.StartAsync(r.Item)), () => Selected?.CanStart == true && !IsBusy);
        StopCommand = new RelayCommand(() => _ = RunAsync(r => _platform.StopAsync(r.Item)), () => Selected?.CanStop == true && !IsBusy);
        DeleteCommand = new RelayCommand(() => _ = RunAsync(r => _platform.DeleteAsync(r.Item)), () => Selected?.CanDelete == true && !IsBusy);
        AnalyzeCommand = new RelayCommand(
            () => _ = AnalyzeAsync(),
            () => Selected is not null && _aiSettings.IsReady && !IsBusy && !IsAiBusy);
        AnalyzeAllCommand = new RelayCommand(
            () => _ = AnalyzeAllAsync(),
            () => _all.Count > 0 && _aiSettings.IsReady && !IsBusy && !IsAiBusy);
        SettingsCommand = new RelayCommand(() => SettingsRequested?.Invoke(this, EventArgs.Empty));
        ToggleThemeCommand = new RelayCommand(() => ThemeRequested?.Invoke(this, EventArgs.Empty));

        Filtered = new ObservableCollection<ItemRow>();
        Sources = new ObservableCollection<string> { AllSources };
        States = new ObservableCollection<string> { AllStates, "运行中", "未运行", "状态未知" };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler? ThemeRequested;

    public event EventHandler? SettingsRequested;

    public ObservableCollection<ItemRow> Filtered { get; }

    public ObservableCollection<string> Sources { get; }

    public ObservableCollection<string> States { get; }

    public ICommand RefreshCommand { get; }

    public ICommand ToggleCommand { get; }

    public ICommand StartCommand { get; }

    public ICommand StopCommand { get; }

    public ICommand DeleteCommand { get; }

    public ICommand AnalyzeCommand { get; }

    public ICommand AnalyzeAllCommand { get; }

    public ICommand SettingsCommand { get; }

    public ICommand ToggleThemeCommand { get; }

    public string PlatformName => _platform.DisplayName;

    public string PlatformKind => _platform.Platform.ToString();

    public string OsDescription => PlatformDetector.Describe();

    public string HeaderSummary => $"{Filtered.Count} / {_all.Count} 项 · {PlatformName}";

    public string Search
    {
        get => _search;
        set { if (Set(ref _search, value)) ApplyFilter(); }
    }

    public string SourceFilter
    {
        get => _sourceFilter;
        set { if (Set(ref _sourceFilter, value)) ApplyFilter(); }
    }

    public string StateFilter
    {
        get => _stateFilter;
        set { if (Set(ref _stateFilter, value)) ApplyFilter(); }
    }

    public ItemRow? Selected
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            Raise(nameof(SelectedCommandLine));
            Raise(nameof(SelectedDetails));
            Raise(nameof(SelectedProtection));
            Raise(nameof(SelectedName));
            Raise(nameof(SelectedSource));
            Raise(nameof(SelectedScope));
            Raise(nameof(SelectedState));
            Raise(nameof(SelectedEnabled));
            Raise(nameof(HasSelection));
            Raise(nameof(HasProtection));
            Raise(nameof(ToggleLabel));
            ResetAiSuggestion();
            RaiseCommands();
        }
    }

    public bool HasSelection => _selected is not null;

    public bool HasProtection => !string.IsNullOrEmpty(_selected?.ProtectionReason);

    public string SelectedName => _selected?.Name ?? string.Empty;

    public string SelectedSource => _selected?.SourceLabel ?? string.Empty;

    public string SelectedScope => _selected?.ScopeLabel ?? string.Empty;

    public string SelectedState => _selected?.StateLabel ?? string.Empty;

    public string SelectedEnabled => _selected?.EnabledLabel ?? string.Empty;

    public string SelectedCommandLine => _selected?.CommandLine ?? string.Empty;

    public string SelectedDetails => _selected?.Details ?? string.Empty;

    public string SelectedProtection => _selected?.ProtectionReason ?? string.Empty;

    public bool IsAiAvailable => _aiSettings.IsReady;

    public bool IsAiBusy
    {
        get => _isAiBusy;
        private set
        {
            if (!Set(ref _isAiBusy, value)) return;
            Raise(nameof(IsIdle));
            RaiseCommands();
        }
    }

    public string AiStatus
    {
        get => _aiStatus;
        private set => Set(ref _aiStatus, value);
    }

    public string AiSuggestion
    {
        get => _aiSuggestion;
        private set
        {
            if (!Set(ref _aiSuggestion, value)) return;
            Raise(nameof(HasAiSuggestion));
        }
    }

    public bool HasAiSuggestion => !string.IsNullOrWhiteSpace(_aiSuggestion);

    public string ToggleLabel => _selected is null ? "启用/禁用" : (_selected.Item.Enabled ? "禁用" : "启用");

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string BusyText
    {
        get => _busyText;
        private set => Set(ref _busyText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            Raise(nameof(IsIdle));
            RaiseCommands();
        }
    }

    public bool IsIdle => !_isBusy;

    /// <summary>Used by the headless self test to prove the list rendered.</summary>
    public int VisibleCount => Filtered.Count;

    public async Task RefreshAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        Status = "正在扫描…";

        try
        {
            var items = await _platform.ScanAsync().ConfigureAwait(true);

            _all = items.Select(item => new ItemRow
            {
                Item = item,
                CanStart = _platform.CanStart(item),
                CanStop = _platform.CanStop(item),
                CanToggle = _platform.CanToggle(item),
                CanDelete = _platform.CanDelete(item)
            }).ToList();

            RefreshSourceList();
            ApplyFilter();
            Status = $"扫描完成：{_all.Count} 项";
        }
        catch (Exception ex)
        {
            Status = $"扫描失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ReloadAiSettings()
    {
        _aiSettings = _aiSettingsStore.Load();
        ResetAiSuggestion();
        Raise(nameof(IsAiAvailable));
        RaiseCommands();
    }

    private void ResetAiSuggestion()
    {
        AiStatus = string.Empty;
        AiSuggestion = string.Empty;
    }

    private async Task AnalyzeAsync()
    {
        var row = Selected;
        if (row is null || !_aiSettings.IsReady || IsAiBusy) return;

        var requestId = row.Item.Id;
        IsAiBusy = true;
        AiStatus = "正在请求 AI 建议…";
        AiSuggestion = string.Empty;

        try
        {
            var item = new AiStartupItem(
                row.Item.Id,
                row.Item.Name,
                row.Item.SourceLabel,
                row.Item.ScopeLabel,
                row.Item.CommandLine,
                row.Item.Enabled,
                row.Item.IsProtected,
                row.Item.Details);

            var result = await _aiAdvisor.AnalyzeAsync(_aiSettings, new[] { item }).ConfigureAwait(true);
            if (Selected?.Item.Id != requestId) return;

            if (!result.Success)
            {
                AiStatus = result.Error ?? "AI 分析失败。";
                return;
            }

            var advice = result.Advice.FirstOrDefault();
            if (advice is null)
            {
                AiStatus = "AI 没有返回建议。";
                return;
            }

            AiStatus = "分析完成。";
            AiSuggestion = $"类别：{CategoryLabel(advice.Category)}\n建议：{ActionLabel(advice.Action)}\n原因：{advice.Reason}";
        }
        catch (Exception ex)
        {
            if (Selected?.Item.Id == requestId)
            {
                AiStatus = $"AI 分析失败：{ex.Message}";
            }
        }
        finally
        {
            IsAiBusy = false;
        }
    }

    private async Task AnalyzeAllAsync()
    {
        if (!_aiSettings.IsReady || IsAiBusy) return;

        var items = _all
            .Where(row => !row.Item.IsProtected)
            .Select(row => new AiStartupItem(
                row.Item.Id,
                row.Item.Name,
                row.Item.SourceLabel,
                row.Item.ScopeLabel,
                row.Item.CommandLine,
                row.Item.Enabled,
                row.Item.IsProtected,
                row.Item.Details))
            .ToList();
        if (items.Count == 0) return;

        IsAiBusy = true;
        AiStatus = $"正在分析全部启动项（{items.Count} 项）…";
        AiSuggestion = string.Empty;

        try
        {
            var result = await _aiAdvisor.AnalyzeAsync(_aiSettings, items).ConfigureAwait(true);
            if (!result.Success)
            {
                AiStatus = result.Error ?? "AI 分析失败。";
                return;
            }

            var byId = _all.ToDictionary(row => row.Item.Id, StringComparer.Ordinal);
            var lines = new List<string>();
            foreach (var advice in result.Advice)
            {
                if (!byId.TryGetValue(advice.Id, out var row)) continue;
                var reason = string.IsNullOrWhiteSpace(advice.Reason) ? "—" : advice.Reason;
                lines.Add($"{row.Item.Name} · {CategoryLabel(advice.Category)} · {ActionLabel(advice.Action)} — {reason}");
            }

            AiStatus = lines.Count == 0 ? "AI 没有返回建议。" : $"已分析 {lines.Count} 项。";
            AiSuggestion = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            AiStatus = $"AI 分析失败：{ex.Message}";
        }
        finally
        {
            IsAiBusy = false;
        }
    }

    private static string CategoryLabel(AiAdviceCategory category) => category switch
    {
        AiAdviceCategory.System => "系统或 Windows 自带",
        AiAdviceCategory.ThirdParty => "第三方软件",
        AiAdviceCategory.Bloat => "流氓软件",
        AiAdviceCategory.Other => "其他",
        _ => "未知"
    };

    private static string ActionLabel(AiAdviceAction action) => action switch
    {
        AiAdviceAction.Keep => "不能关闭",
        AiAdviceAction.Optional => "性能需要时可关闭",
        AiAdviceAction.Disable => "建议关闭",
        AiAdviceAction.Review => "建议人工确认",
        _ => "建议人工确认"
    };

    private bool IsSelectedReady() => Selected?.CanToggle == true && !IsBusy;

    private async Task RunAsync(Func<ItemRow, Task<OperationResult>> action)
    {
        var row = Selected;
        if (row is null || IsBusy) return;

        IsBusy = true;
        BusyText = "正在执行…";

        try
        {
            var result = await action(row).ConfigureAwait(true);
            Status = result.Message;
        }
        catch (Exception ex)
        {
            Status = $"操作失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
            BusyText = string.Empty;
        }

        await RefreshAsync().ConfigureAwait(true);
    }

    private void RefreshSourceList()
    {
        var labels = _all.Select(r => r.SourceLabel)
            .Distinct()
            .OrderBy(l => l, StringComparer.CurrentCulture)
            .ToList();

        Sources.Clear();
        Sources.Add(AllSources);
        foreach (var label in labels) Sources.Add(label);

        if (!Sources.Contains(_sourceFilter))
        {
            _sourceFilter = AllSources;
            Raise(nameof(SourceFilter));
        }
    }

    private void ApplyFilter()
    {
        var query = _all.AsEnumerable();

        if (!string.IsNullOrWhiteSpace(_search))
        {
            var needle = _search.Trim();
            query = query.Where(r =>
                r.Item.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || r.Item.CommandLine.Contains(needle, StringComparison.OrdinalIgnoreCase)
                || (r.Item.Details?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (!string.Equals(_sourceFilter, AllSources, StringComparison.Ordinal))
        {
            query = query.Where(r => string.Equals(r.SourceLabel, _sourceFilter, StringComparison.Ordinal));
        }

        if (!string.Equals(_stateFilter, AllStates, StringComparison.Ordinal))
        {
            query = query.Where(r => string.Equals(r.StateLabel, _stateFilter, StringComparison.Ordinal));
        }

        var keep = Selected?.Item.Id;
        Filtered.Clear();
        foreach (var row in query) Filtered.Add(row);

        Selected = keep is null
            ? Filtered.FirstOrDefault()
            : Filtered.FirstOrDefault(r => r.Item.Id == keep) ?? Filtered.FirstOrDefault();

        Raise(nameof(HeaderSummary));
        Raise(nameof(VisibleCount));
        Raise(nameof(HasItems));
    }

    public bool HasItems => Filtered.Count > 0;

    private void RaiseCommands()
    {
        (ToggleCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (StartCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (StopCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (DeleteCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (AnalyzeCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (AnalyzeAllCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (SettingsCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
