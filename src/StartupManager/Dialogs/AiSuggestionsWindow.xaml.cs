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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
    private AiSuggestionSnapshot? _snapshot;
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
        SnapshotInfoText.Text = L.F(
            "上次分析：{0} · {1} · {2}",
            _snapshot.GeneratedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
            provider,
            _snapshot.Model);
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

            var result = await _advisor.AnalyzeAsync(_settings, items, L.IsEnglish);
            if (!result.Success)
            {
                StatusText.Text = result.Error ?? L.T("AI 分析失败。");
                return;
            }

            var snapshot = AiSuggestionComposer.Compose(
                _settings,
                "Windows",
                items,
                result.Advice,
                L.T("受保护的系统服务，不能删除。"),
                L.T("AI 未返回该项目，请重试或人工确认。"));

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
            StatusText.Text = L.F("AI 分析失败：{0}", ex.Message);
        }
        finally
        {
            _isAnalyzing = false;
            GenerateButton.IsEnabled = true;
        }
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
