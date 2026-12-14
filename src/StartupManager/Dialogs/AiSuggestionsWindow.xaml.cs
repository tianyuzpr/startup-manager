/*
 * Copyright 2026 Xiayue
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */
using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using StartupManager.Core.Ai;
using StartupManager.Localization;
using StartupManager.Models;
using StartupManager.Services;

namespace StartupManager.Dialogs;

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
    private readonly IReadOnlyList<ManagedEntry> _entries;
    private readonly AiSettingsStore _settingsStore = new();
    private readonly AiSuggestionStore _suggestionStore = new();
    private readonly AiAdvisor _advisor = new();
    private readonly AiSettings _settings;
    private readonly StringBuilder _streamText = new();
    private readonly Stopwatch _streamTimer = new();
    private AiSuggestionSnapshot? _snapshot;
    private TimeSpan? _firstTokenAt;
    private long _lastInkTick;
    private bool _cannotDeleteExpanded;
    private bool _isAnalyzing;

    public AiSuggestionsWindow(IReadOnlyList<ManagedEntry> entries)
    {
        InitializeComponent();

        _entries = entries;
        _settings = _settingsStore.Load();
        _snapshot = _suggestionStore.Load();

        TabOptional.IsChecked = true;
        UpdateTabVisibility();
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

        TabCannotDelete.Content = $"{L.T("不能删除")} ({cannotDelete.Count})";
        TabOptional.Content = $"{L.T("可选")} ({optional.Count})";
        TabRemove.Content = $"{L.T("建议删除")} ({remove.Count})";

        CannotDeleteToggle.Content =
            $"{L.T(_cannotDeleteExpanded ? "收起不能删除" : "展开不能删除")} ({cannotDelete.Count})";
        CannotDeleteList.Visibility = _cannotDeleteExpanded ? Visibility.Visible : Visibility.Collapsed;
        GenerateButton.Content = _snapshot is { HasItems: true }
            ? L.T("重新分析")
            : L.T("分析全部启动项");
    }

    private void UpdateSnapshotInfo()
    {
        if (_snapshot is null || !_snapshot.HasItems)
        {
            SnapshotInfoText.Text = L.T("尚未生成 AI 建议。");
            return;
        }

        var provider = AiProviderCatalog.Find(_snapshot.ProviderId)?.DisplayName
                       ?? _snapshot.ProviderId;
        var info = L.F(
            "上次分析：{0} · {1} · {2}",
            _snapshot.GeneratedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            provider,
            _snapshot.Model);
        if (_snapshot.Usage is { } usage && (usage.InputTokens > 0 || usage.OutputTokens > 0))
        {
            info += " · " + L.F(
                "输入 {0} / 输出 {1} tokens",
                usage.InputTokens,
                usage.OutputTokens);
        }

        if (_snapshot.TokensPerSecond > 0)
        {
            info += " · " + L.F("{0:F1} tok/s", _snapshot.TokensPerSecond);
        }

        SnapshotInfoText.Text = info;
    }

    private static AiSuggestionRow ToRow(AiSuggestionItem item)
    {
        var meta = new List<string>();
        if (!string.IsNullOrWhiteSpace(item.Source)) meta.Add(item.Source);
        if (!string.IsNullOrWhiteSpace(item.Scope)) meta.Add(item.Scope);
        meta.Add(item.Enabled ? L.T("已启用") : L.T("已禁用"));
        if (item.IsProtected) meta.Add(L.T("受保护"));
        meta.Add($"{L.T("类别")}：{AiAdviceText.Category(item.Category)}");

        return new AiSuggestionRow
        {
            Name = item.Name,
            ActionLabel = AiAdviceText.Action(item.Action),
            Reason = string.IsNullOrWhiteSpace(item.Reason) ? "—" : item.Reason,
            MetaLine = string.Join(" · ", meta),
            CommandLine = item.CommandLine
        };
    }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (_isAnalyzing) return;
        if (!_settings.IsReady)
        {
            StatusText.Text = L.T("尚未在设置中配置 AI 建议。");
            return;
        }

        _isAnalyzing = true;
        GenerateButton.IsEnabled = false;
        StatusText.Text = L.F("正在分析全部启动项（{0} 项）…", _entries.Count);
        PrepareStream();

        try
        {
            var items = _entries.Select(entry => new AiStartupItem(
                entry.Id,
                entry.Name,
                entry.KindLabel,
                entry.ScopeLabel,
                entry.CommandLine,
                entry.IsEnabled,
                entry.IsProtected,
                entry.Description)).ToList();

            var progress = new Progress<AiStreamUpdate>(OnStreamUpdate);
            var result = await _advisor.AnalyzeStreamingAsync(
                _settings,
                items,
                progress,
                L.IsEnglish);

            _streamTimer.Stop();
            if (!result.Success)
            {
                ShowFinalMetrics(result.Usage);
                StatusText.Text = result.Error ?? L.T("AI 分析失败。");
                return;
            }

            ShowFinalMetrics(result.Usage);

            var snapshot = AiSuggestionComposer.Compose(
                _settings,
                "Windows",
                items,
                result.Advice,
                L.T("受保护的系统服务，不能删除。"),
                L.T("AI 未返回该项目，请重试或人工确认。"));
            FillSnapshotMetrics(snapshot, result.Usage);

            var saved = _suggestionStore.Save(snapshot);
            _snapshot = snapshot;
            RenderSnapshot();
            UpdateSnapshotInfo();
            StatusText.Text = saved
                ? L.F("已分析 {0} 项。", snapshot.Items.Count)
                : L.T("AI 结果保存失败。");
        }
        catch (Exception ex)
        {
            _streamTimer.Stop();
            StatusText.Text = L.F("AI 分析失败：{0}", ex.Message);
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
        _streamTimer.Restart();
        StreamText.Text = string.Empty;
        StreamHeader.Text = L.T("流式输出");
        StreamMetricsText.Text = L.T("等待模型输出…");
        StreamPanel.Visibility = Visibility.Visible;
        StreamBlur.Radius = 0;
    }

    private void OnStreamUpdate(AiStreamUpdate update)
    {
        if (update.BatchCount > 0)
        {
            StreamHeader.Text = L.F("流式输出 · 批次 {0}/{1}", update.BatchIndex + 1, update.BatchCount);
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
        StreamMetricsText.Text = L.F(
            "首字 {0:F2}s · {1:F1} tok/s · 输出 ≈{2} tokens",
            _firstTokenAt.Value.TotalSeconds,
            estimatedTokens / seconds,
            (int)Math.Round(estimatedTokens));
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
            var outputTokens = usage.OutputTokens;
            var speed = outputTokens / seconds;
            StreamMetricsText.Text = L.F(
                "首字 {0:F2}s · {1:F1} tok/s · 开销：输入 {2} / 输出 {3} tokens",
                firstSeconds,
                speed,
                usage.InputTokens,
                usage.OutputTokens);
        }
        else
        {
            var speed = estimatedTokens / seconds;
            StreamMetricsText.Text = L.F(
                "首字 {0:F2}s · {1:F1} tok/s · 输出 ≈{2} tokens",
                firstSeconds,
                speed,
                estimatedTokens);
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

    private void PlayInkAnimation()
    {
        var now = Environment.TickCount64;
        if (_lastInkTick != 0 && now - _lastInkTick < 140) return;
        _lastInkTick = now;

        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        var opacity = new DoubleAnimation(0.28, 0, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        InkBlot.BeginAnimation(UIElement.OpacityProperty, opacity);

        var scale = new DoubleAnimation(0.55, 1.25, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        InkScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        InkScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);

        var blur = new DoubleAnimation(2.4, 0, TimeSpan.FromMilliseconds(420))
        {
            EasingFunction = ease,
            FillBehavior = FillBehavior.Stop
        };
        StreamBlur.BeginAnimation(BlurEffect.RadiusProperty, blur);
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

    private void CannotDeleteToggle_Click(object sender, RoutedEventArgs e)
    {
        _cannotDeleteExpanded = !_cannotDeleteExpanded;
        RenderSnapshot();
    }

    private void AiTab_Checked(object sender, RoutedEventArgs e)
    {
        if (CannotDeletePanel is not null) UpdateTabVisibility();
    }

    private void UpdateTabVisibility()
    {
        var tag = TabCannotDelete.IsChecked == true
            ? "cannot"
            : TabRemove.IsChecked == true ? "remove" : "optional";

        CannotDeletePanel.Visibility = tag == "cannot" ? Visibility.Visible : Visibility.Collapsed;
        OptionalPanel.Visibility = tag == "optional" ? Visibility.Visible : Visibility.Collapsed;
        RemovePanel.Visibility = tag == "remove" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
