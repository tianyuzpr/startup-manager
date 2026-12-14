using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using StartupManager.Core.Ai;
using StartupManager.Core.Models;

namespace StartupManager.Gui.Avalonia;

public sealed class AiSuggestionRow
{
    public required string Name { get; init; }
    public required string ActionLabel { get; init; }
    public required string Reason { get; init; }
    public required string MetaLine { get; init; }
    public required string CommandLine { get; init; }
}

public partial class AiSuggestionsWindow : Window
{
    private readonly IReadOnlyList<StartupItem> _items;
    private readonly AiSettingsStore _settingsStore = new();
    private readonly AiSuggestionStore _suggestionStore = new();
    private readonly AiAdvisor _advisor = new();
    private readonly AiSettings _settings;
    private readonly StringBuilder _streamText = new();
    private readonly Stopwatch _streamTimer = new();
    private AiSuggestionSnapshot? _snapshot;
    private TimeSpan? _firstTokenAt;
    private long _lastInkTick;
    private int _inkVersion;
    private bool _cannotDeleteExpanded;
    private bool _isAnalyzing;

    public AiSuggestionsWindow() : this(Array.Empty<StartupItem>())
    {
    }

    public AiSuggestionsWindow(IReadOnlyList<StartupItem> items)
    {
        InitializeComponent();

        _items = items;
        _settings = _settingsStore.Load();
        _snapshot = _suggestionStore.Load();

        Tabs.SelectedIndex = 1;
        RenderSnapshot();
        UpdateSnapshotInfo();
    }

    private void RenderSnapshot()
    {
        var items = _snapshot?.Items ?? new List<AiSuggestionItem>();
        var cannotDelete = items
            .Where(item => item.Action == AiAdviceAction.Keep)
            .Select(ToRow)
            .ToList();
        var optional = items
            .Where(item => item.Action is AiAdviceAction.Optional or AiAdviceAction.Review)
            .Select(ToRow)
            .ToList();
        var remove = items
            .Where(item => item.Action == AiAdviceAction.Disable)
            .Select(ToRow)
            .ToList();

        CannotDeleteList.ItemsSource = cannotDelete;
        OptionalList.ItemsSource = optional;
        RemoveList.ItemsSource = remove;

        TabCannotDelete.Header = $"不能删除 ({cannotDelete.Count})";
        TabOptional.Header = $"可选 ({optional.Count})";
        TabRemove.Header = $"建议删除 ({remove.Count})";

        CannotDeleteToggle.Content =
            $"{(_cannotDeleteExpanded ? "收起不能删除" : "展开不能删除")} ({cannotDelete.Count})";
        CannotDeleteList.IsVisible = _cannotDeleteExpanded;
        GenerateButton.Content = _snapshot is { HasItems: true } ? "重新分析" : "分析全部启动项";
    }

    private void UpdateSnapshotInfo()
    {
        if (_snapshot is null || !_snapshot.HasItems)
        {
            SnapshotInfoText.Text = "尚未生成 AI 建议。";
            return;
        }

        var provider = AiProviderCatalog.Find(_snapshot.ProviderId)?.DisplayName ?? _snapshot.ProviderId;
        var info = $"上次分析：{_snapshot.GeneratedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm} · {provider} · {_snapshot.Model}";
        if (_snapshot.Usage is { } usage && (usage.InputTokens > 0 || usage.OutputTokens > 0))
        {
            info += $" · 输入 {usage.InputTokens} / 输出 {usage.OutputTokens} tokens";
        }

        if (_snapshot.TokensPerSecond > 0)
        {
            info += $" · {_snapshot.TokensPerSecond:F1} tok/s";
        }

        SnapshotInfoText.Text = info;
    }

    private static AiSuggestionRow ToRow(AiSuggestionItem item)
    {
        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.Source)) meta.Add(item.Source);
        if (!string.IsNullOrWhiteSpace(item.Scope)) meta.Add(item.Scope);
        meta.Add(item.Enabled ? "已启用" : "已禁用");
        if (item.IsProtected) meta.Add("受保护");
        meta.Add($"类别：{CategoryLabel(item.Category)}");

        return new AiSuggestionRow
        {
            Name = item.Name,
            ActionLabel = ActionLabel(item.Action),
            Reason = string.IsNullOrWhiteSpace(item.Reason) ? "—" : item.Reason,
            MetaLine = string.Join(" · ", meta),
            CommandLine = item.CommandLine
        };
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

    private async void Generate_Click(object? sender, RoutedEventArgs e)
    {
        if (_isAnalyzing) return;
        if (!_settings.IsReady)
        {
            StatusText.Text = "尚未在设置中配置 AI 建议。";
            return;
        }

        _isAnalyzing = true;
        GenerateButton.IsEnabled = false;
        StatusText.Text = $"正在分析全部启动项（{_items.Count} 项）…";
        PrepareStream();

        try
        {
            var items = _items.Select(item => new AiStartupItem(
                item.Id,
                item.Name,
                item.SourceLabel,
                item.ScopeLabel,
                item.CommandLine,
                item.Enabled,
                item.IsProtected,
                item.Details)).ToList();

            var progress = new Progress<AiStreamUpdate>(OnStreamUpdate);
            var result = await _advisor
                .AnalyzeStreamingAsync(_settings, items, progress)
                .ConfigureAwait(true);

            _streamTimer.Stop();
            if (!result.Success)
            {
                ShowFinalMetrics(result.Usage);
                StatusText.Text = result.Error ?? "AI 分析失败。";
                return;
            }

            ShowFinalMetrics(result.Usage);

            var snapshot = AiSuggestionComposer.Compose(
                _settings,
                "Windows",
                items,
                result.Advice,
                "受保护的系统服务，不能删除。",
                "AI 未返回该项目，请重试或人工确认。");
            FillSnapshotMetrics(snapshot, result.Usage);

            var saved = _suggestionStore.Save(snapshot);
            _snapshot = snapshot;
            RenderSnapshot();
            UpdateSnapshotInfo();
            StatusText.Text = saved
                ? $"已分析 {snapshot.Items.Count} 项。"
                : "AI 结果保存失败。";
        }
        catch (Exception ex)
        {
            _streamTimer.Stop();
            StatusText.Text = $"AI 分析失败：{ex.Message}";
        }
        finally
        {
            _isAnalyzing = false;
            GenerateButton.IsEnabled = true;
        }
    }

    private void PrepareStream()
    {
        _streamText.Clear();
        _firstTokenAt = null;
        _lastInkTick = 0;
        _inkVersion++;
        _streamTimer.Restart();
        StreamText.Text = string.Empty;
        StreamHeader.Text = "流式输出";
        StreamMetricsText.Text = "等待模型输出…";
        StreamPanel.IsVisible = true;
        StreamText.Opacity = 1;
        InkBlot.Opacity = 0;
    }

    private void OnStreamUpdate(AiStreamUpdate update)
    {
        if (update.BatchCount > 0)
        {
            StreamHeader.Text = $"流式输出 · 批次 {update.BatchIndex + 1}/{update.BatchCount}";
        }

        if (string.IsNullOrEmpty(update.Delta)) return;

        _streamText.Append(update.Delta);
        var fullText = _streamText.ToString();
        StreamText.Text = fullText.Length > 7000
            ? "…" + fullText[^7000..]
            : fullText;
        StreamScroll.ScrollToEnd();

        _firstTokenAt ??= _streamTimer.Elapsed;
        PlayInkAnimation();
        var elapsed = _streamTimer.Elapsed - _firstTokenAt.Value;
        var seconds = Math.Max(0.001, elapsed.TotalSeconds);
        var estimatedTokens = EstimateTokens(fullText);
        StreamMetricsText.Text =
            $"首字 {_firstTokenAt.Value.TotalSeconds:F2}s · {estimatedTokens / seconds:F1} tok/s · 输出 ≈{(int)Math.Round(estimatedTokens)} tokens";
    }

    private void ShowFinalMetrics(AiTokenUsage? usage)
    {
        var first = _firstTokenAt ?? TimeSpan.Zero;
        var firstSeconds = _firstTokenAt?.TotalSeconds ?? _streamTimer.Elapsed.TotalSeconds;
        var elapsed = _streamTimer.Elapsed - first;
        var seconds = Math.Max(0.001, elapsed.TotalSeconds);
        var estimatedTokens = (int)Math.Round(EstimateTokens(_streamText.ToString()));

        if (usage is not null)
        {
            StreamMetricsText.Text =
                $"首字 {firstSeconds:F2}s · {usage.OutputTokens / seconds:F1} tok/s · 开销：输入 {usage.InputTokens} / 输出 {usage.OutputTokens} tokens";
        }
        else
        {
            StreamMetricsText.Text =
                $"首字 {firstSeconds:F2}s · {estimatedTokens / seconds:F1} tok/s · 输出 ≈{estimatedTokens} tokens";
        }
    }

    private void FillSnapshotMetrics(AiSuggestionSnapshot snapshot, AiTokenUsage? usage)
    {
        var first = _firstTokenAt ?? TimeSpan.Zero;
        var elapsed = _streamTimer.Elapsed - first;
        var seconds = Math.Max(0.001, elapsed.TotalSeconds);
        var output = usage?.OutputTokens ?? (int)Math.Round(EstimateTokens(_streamText.ToString()));

        snapshot.Usage = usage;
        snapshot.TokensPerSecond = output / seconds;
        snapshot.FirstTokenSeconds = _firstTokenAt?.TotalSeconds ?? 0;
        snapshot.ElapsedSeconds = _streamTimer.Elapsed.TotalSeconds;
    }

    private async void PlayInkAnimation()
    {
        var now = Environment.TickCount64;
        if (_lastInkTick != 0 && now - _lastInkTick < 140) return;
        _lastInkTick = now;
        var version = ++_inkVersion;

        try
        {
            InkBlot.Opacity = 0.30;
            StreamText.Opacity = 0.55;
            await Task.Delay(110);
            if (version != _inkVersion) return;
            InkBlot.Opacity = 0;
            StreamText.Opacity = 1;
        }
        catch
        {
            // Animation is decorative; never disturb the request.
        }
    }

    private static double EstimateTokens(string text)
    {
        var tokens = 0d;
        foreach (var ch in text)
        {
            tokens += ch >= 0x2E80 ? 1d : 0.25d;
        }

        return tokens;
    }

    private void CannotDeleteToggle_Click(object? sender, RoutedEventArgs e)
    {
        _cannotDeleteExpanded = !_cannotDeleteExpanded;
        RenderSnapshot();
    }

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
}
