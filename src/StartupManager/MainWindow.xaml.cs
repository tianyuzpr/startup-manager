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
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using StartupManager.Core.Ai;
using StartupManager.Dialogs;
using StartupManager.Localization;
using StartupManager.Models;
using StartupManager.Services;
using StartupManager.Themes;
using StartupManager.ViewModels;

namespace StartupManager;

public partial class MainWindow : Window
{
    private readonly StartupScanner _scanner = new();
    private readonly StartupActionService _actions = new();
    private readonly SnapshotService _snapshots = new();
    private readonly AiSettingsStore _aiSettingsStore = new();
    private readonly AiAdvisor _aiAdvisor = new();
    private readonly DispatcherTimer _toastTimer;
    private AiSettings _aiSettings = new();
    private bool _isRefreshing;
    private string? _pendingSelectId;
    private SnapshotFile? _currentSnapshot;
    private SnapshotDiff? _lastDiff;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel { IsAdmin = AdminService.IsAdministrator() };
        DataContext = ViewModel;

        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 32));
        Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 32));

        _toastTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(4.5)
        };
        _toastTimer.Tick += ToastTimer_Tick;

        DiffButton.IsEnabled = false;
        UpdateThemeButton();
        _aiSettings = _aiSettingsStore.Load();
        UpdateAiPanelVisibility();
    }

    public MainViewModel ViewModel { get; }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        await RefreshAsync(selectFirst: true);
    }

    private async Task RefreshAsync(bool selectFirst = false)
    {
        if (_isRefreshing) return;

        _isRefreshing = true;
        ViewModel.IsBusy = true;
        ViewModel.BusyText = L.T("正在准备扫描…");

        try
        {
            var progress = new Progress<string>(message => ViewModel.BusyText = message);
            var result = await Task.Run(() => _scanner.Scan(progress));

            var snapshotResult = await Task.Run(() => _snapshots.Process(result.Entries));
            _currentSnapshot = snapshotResult.Snapshot;
            _lastDiff = snapshotResult.Diff;
            UpdateDiffBadge();

            ViewModel.SetEntries(result.Entries, result.Warnings);
            ViewModel.IsAdmin = AdminService.IsAdministrator();

            if (!string.IsNullOrWhiteSpace(_pendingSelectId))
            {
                var created = ViewModel.AllEntries.FirstOrDefault(
                    e => string.Equals(e.Id, _pendingSelectId, StringComparison.OrdinalIgnoreCase));
                if (created is not null)
                {
                    ViewModel.SelectedEntry = created;
                    EntriesList.ScrollIntoView(created);
                }

                _pendingSelectId = null;
            }
            else if (selectFirst)
            {
                ViewModel.SelectFirstVisible();
            }
        }
        catch (Exception ex)
        {
            ShowToast(L.F("扫描启动项目失败：{0}", ex.Message), error: true);
        }
        finally
        {
            _isRefreshing = false;
            ViewModel.IsBusy = false;
        }
    }

    private void Diff_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSnapshot is null || _lastDiff is null) return;

        var dialog = new DiffWindow(_currentSnapshot, _lastDiff) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.BaselineApplied)
        {
            _lastDiff = null;
            UpdateDiffBadge();
        }
    }

    private void UpdateDiffBadge()
    {
        if (DiffBadge is null || DiffBadgeText is null || DiffButton is null) return;

        var count = _lastDiff?.ChangeCount ?? 0;
        DiffButton.IsEnabled = _lastDiff is not null;
        DiffBadgeText.Text = count > 99 ? "99+" : count.ToString();
        DiffBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task ExecuteEntryActionAsync(
        ManagedEntry entry,
        string busyText,
        Func<ManagedEntry, string> action)
    {
        if (ViewModel.IsBusy) return;

        ViewModel.IsBusy = true;
        ViewModel.BusyText = busyText;

        try
        {
            var message = await Task.Run(() => action(entry));
            ShowToast(message, error: false);
        }
        catch (NoMatchingProcessException)
        {
            ShowToast(L.T("未找到可匹配进程。"), error: true);
        }
        catch (Exception ex)
        {
            ShowToast(L.F("操作失败：{0}", ex.Message), error: true);
        }
        finally
        {
            ViewModel.IsBusy = false;
        }

        await RefreshAsync();
    }

    private bool EnsureAdminFor(ManagedEntry entry)
    {
        if (ViewModel.IsAdmin || !entry.RequiresAdmin) return true;

        var dialog = new ConfirmDialog(
            L.T("需要管理员权限"),
            L.F("“{0}”属于系统级项目。要执行此操作，需要以管理员身份重新启动{1}。", entry.Name, AppInfo.ProductName),
            confirmText: L.T("以管理员身份重启"),
            danger: false,
            detail: L.T("重新启动后，请再次执行刚才的操作。当前窗口会被关闭。"));

        if (dialog.ShowDialog() == true)
        {
            ElevateAndClose();
        }

        return false;
    }

    private async void RestartEntry_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetActionEntries(sender);
        if (selected.Count == 0 || !EnsureAdminFor(selected)) return;

        if (selected.Count > 1)
        {
            var candidates = selected.Where(item => !item.IsIndeterminate).ToList();
            var skipped = selected.Count - candidates.Count;
            if (candidates.Count == 0)
            {
                ShowToast(L.T("选中项均为状态未知，已跳过。"), error: true);
                return;
            }

            var targets = ConfirmImpact(ImpactOperation.Restart, candidates);
            skipped += candidates.Count - targets.Count;
            if (targets.Count == 0) return;

            await ExecuteBatchAsync(targets, L.T("正在批量重启…"), _actions.Restart, skipped);
            return;
        }

        var entry = selected[0];
        var target = ConfirmImpact(ImpactOperation.Restart, entry);
        if (target is null) return;

        await ExecuteEntryActionAsync(target, L.T("正在重启…"), _actions.Restart);
    }

    private async void PrimaryEntry_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetActionEntries(sender);
        if (selected.Count == 0 || !EnsureAdminFor(selected)) return;

        if (selected.Count > 1)
        {
            var candidates = selected
                .Where(item => item.CanStop && !item.IsIndeterminate)
                .ToList();
            var skipped = selected.Count - candidates.Count;
            if (candidates.Count == 0)
            {
                ShowToast(L.T("没有可停止的选中项（状态未知项已跳过）。"), error: true);
                return;
            }

            var targets = ConfirmImpact(ImpactOperation.Stop, candidates);
            skipped += candidates.Count - targets.Count;
            if (targets.Count == 0) return;

            await ExecuteBatchAsync(targets, L.T("正在批量停止…"), _actions.Terminate, skipped);
            return;
        }

        var entry = selected[0];
        if (entry.CanStop)
        {
            var target = ConfirmImpact(ImpactOperation.Stop, entry);
            if (target is null) return;

            await ExecuteEntryActionAsync(target, L.T("正在停止…"), _actions.Terminate);
        }
        else
        {
            await ExecuteEntryActionAsync(entry, L.T("正在启动…"), _actions.Start);
        }
    }

    private async void ToggleEnabled_Click(object sender, RoutedEventArgs e)
    {
        var entry = GetEntry(sender);
        if (entry is null) return;

        if (!entry.CanToggleEnabled)
        {
            ShowToast(entry.ToggleEnabledToolTip, error: true);
            return;
        }

        var selected = GetActionEntries(sender);
        if (selected.Count > 1)
        {
            var enable = !entry.IsEnabled;
            var operation = enable ? ImpactOperation.Enable : ImpactOperation.Disable;
            var candidates = selected
                .Where(item => item.CanToggleEnabled
                               && !item.IsIndeterminate
                               && item.IsEnabled == entry.IsEnabled)
                .ToList();
            var skipped = selected.Count - candidates.Count;
            if (candidates.Count == 0)
            {
                ShowToast(L.T("没有可执行的选中项。"), error: true);
                return;
            }

            if (!EnsureAdminFor(candidates)) return;

            var targets = ConfirmImpact(operation, candidates);
            skipped += candidates.Count - targets.Count;
            if (targets.Count == 0) return;

            await ExecuteBatchAsync(
                targets,
                enable ? L.T("正在批量启用启动…") : L.T("正在批量禁用启动…"),
                item => _actions.SetEnabled(item, enable),
                skipped);
            return;
        }

        if (!EnsureAdminFor(entry)) return;

        var singleOperation = entry.IsEnabled ? ImpactOperation.Disable : ImpactOperation.Enable;
        var target = ConfirmImpact(singleOperation, entry);
        if (target is null) return;

        var singleEnable = singleOperation == ImpactOperation.Enable;
        await ExecuteEntryActionAsync(
            target,
            singleEnable ? L.T("正在启用启动…") : L.T("正在禁用启动…"),
            item => _actions.SetEnabled(item, singleEnable));
    }

    private async void DeleteEntry_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetActionEntries(sender);
        if (selected.Count == 0) return;

        if (selected.Count > 1)
        {
            var candidates = selected.Where(item => !item.IsIndeterminate).ToList();
            var skipped = selected.Count - candidates.Count;
            if (candidates.Count == 0)
            {
                ShowToast(L.T("选中项均为状态未知，已跳过。"), error: true);
                return;
            }

            if (candidates.Any(item => item.RequiresTypedConfirmation))
            {
                ShowToast(L.T("批量删除包含需要逐项输入服务名或任务名的项目，请逐项确认。"), error: true);
                return;
            }

            if (!EnsureAdminFor(candidates)) return;

            var targets = ConfirmImpact(ImpactOperation.Delete, candidates);
            skipped += candidates.Count - targets.Count;
            if (targets.Count == 0) return;

            await ExecuteBatchAsync(targets, L.T("正在批量删除…"), _actions.Delete, skipped);
            return;
        }

        var entry = selected[0];
        if (!EnsureAdminFor(entry)) return;

        var target = ConfirmImpact(ImpactOperation.Delete, entry);
        if (target is null) return;

        await ExecuteEntryActionAsync(target, L.T("正在删除…"), _actions.Delete);
        ViewModel.SelectedEntry = null;
    }

    private ManagedEntry? ConfirmImpact(ImpactOperation operation, ManagedEntry entry)
        => ConfirmImpact(operation, new[] { entry }).FirstOrDefault();

    private IReadOnlyList<ManagedEntry> ConfirmImpact(
        ImpactOperation operation,
        IReadOnlyList<ManagedEntry> entries)
    {
        var preview = ImpactPreviewService.Build(operation, entries);
        var dialog = new ImpactPreviewDialog(preview) { Owner = this };
        if (dialog.ShowDialog() != true || !dialog.Confirmed)
        {
            return Array.Empty<ManagedEntry>();
        }

        return dialog.SelectedItems
            .Select(item => item.Entry)
            .Where(item => item is not null)
            .Select(item => item!)
            .ToList();
    }

    private async Task ExecuteBatchAsync(
        IReadOnlyList<ManagedEntry> entries,
        string busyText,
        Func<ManagedEntry, string> action,
        int skipped)
    {
        if (entries.Count == 0) return;

        ViewModel.IsBusy = true;
        ViewModel.BusyText = busyText;

        var succeeded = 0;
        var failed = 0;
        foreach (var entry in entries)
        {
            try
            {
                await Task.Run(() => action(entry));
                succeeded++;
            }
            catch
            {
                failed++;
            }
        }

        ViewModel.IsBusy = false;
        await RefreshAsync();
        ShowToast(
            L.F("批量操作完成：成功 {0} 项，失败 {1} 项，跳过 {2} 项。", succeeded, failed, skipped),
            failed > 0 || succeeded == 0);
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e)
    {
        var entry = GetEntry(sender) ?? ViewModel.SelectedEntry;
        if (entry is null) return;

        var path = !string.IsNullOrWhiteSpace(entry.FilePath) && File.Exists(entry.FilePath)
            ? entry.FilePath
            : !string.IsNullOrWhiteSpace(entry.ExecutablePath) && File.Exists(entry.ExecutablePath)
                ? entry.ExecutablePath
                : null;

        if (path is null)
        {
            ShowToast(L.T("找不到可打开的文件位置，可能该项目已经不存在。"), error: true);
            return;
        }

        try
        {
            // Explorer lives in %WINDIR%, not %WINDIR%\System32. Using
            // Environment.SystemDirectory here produces a non-existent
            // C:\Windows\System32\explorer.exe.
            var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var explorerPath = Path.Combine(windowsDirectory, "explorer.exe");

            // Do not inherit the process current directory. If the app was
            // started from a publish folder that has since been deleted, the
            // inherited working directory no longer exists and Process.Start
            // fails before Explorer is launched.
            var workingDirectory = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(workingDirectory) || !Directory.Exists(workingDirectory))
            {
                workingDirectory = windowsDirectory;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = explorerPath,
                Arguments = $"/select,\"{path}\"",
                WorkingDirectory = workingDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            ShowToast(L.F("打开文件位置失败：{0}", ex.Message), error: true);
        }
    }

    private async void AddEntry_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddEntryWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;

        _pendingSelectId = dialog.CreatedId;

        // Make sure the new item is visible regardless of the current filters.
        NavAll.IsChecked = true;
        ViewModel.Category = EntryCategory.All;
        StatusAll.IsChecked = true;
        ViewModel.StatusFilter = EntryStatusFilter.All;

        ShowToast(dialog.CreatedMessage, error: false);
        if (!string.IsNullOrWhiteSpace(dialog.Warning))
        {
            ShowToast($"{dialog.CreatedMessage} {dialog.Warning}", error: true);
        }

        await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_isRefreshing) return;
        await RefreshAsync();
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        AuditLog.Write("EXPORT", "button clicked");
        var dialog = new SaveFileDialog
        {
            Title = L.T("导出启动项为 CSV"),
            Filter = L.T("CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*"),
            FilterIndex = 1,
            DefaultExt = "csv",
            AddExtension = true,
            OverwritePrompt = true,
            CheckPathExists = true,
            FileName = $"StartupItems_{DateTime.Now:yyyyMMdd_HHmmss}.csv"
        };

        var result = dialog.ShowDialog(this);
        AuditLog.Write("EXPORT", $"dialog result={result}");
        if (result != true) return;

        try
        {
            var entries = ViewModel.EntriesView.Cast<ManagedEntry>().ToList();
            var count = CsvExporter.Export(dialog.FileName, entries);
            ShowToast(L.F("已导出 {0} 项到 {1}", count, Path.GetFileName(dialog.FileName)), error: false);
            AuditLog.Write("EXPORT CSV", $"{dialog.FileName} | {count} rows");
        }
        catch (Exception ex)
        {
            AuditLog.Write("EXPORT FAILED", ex.ToString());
            ShowToast(L.F("导出失败：{0}", ex.Message), error: true);
        }
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;

        UpdateThemeButton();
        ViewModel.NotifyLanguageChanged();
        ReloadAiSettings();
        await RefreshAsync();
        ShowToast(L.T("设置已保存。"), error: false);
    }

    private void ReloadAiSettings()
    {
        _aiSettings = _aiSettingsStore.Load();
        UpdateAiPanelVisibility();
        ResetAiSuggestion();
    }

    private void UpdateAiPanelVisibility()
    {
        if (AiPanel is null) return;
        AiPanel.Visibility = _aiSettings.IsReady ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResetAiSuggestion()
    {
        if (AiResultText is null || AiStatusText is null || AiAnalyzeButton is null || AiAnalyzeAllButton is null) return;
        AiResultText.Visibility = Visibility.Collapsed;
        AiResultText.Text = string.Empty;
        AiStatusText.Text = string.Empty;
        AiAnalyzeButton.IsEnabled = true;
        AiAnalyzeAllButton.IsEnabled = true;
    }

    private async void AiAnalyze_Click(object sender, RoutedEventArgs e)
    {
        var entry = ViewModel.SelectedEntry;
        if (entry is null) return;

        if (!_aiSettings.IsReady)
        {
            AiPanel.Visibility = Visibility.Collapsed;
            return;
        }

        var requestId = entry.Id;
        AiAnalyzeButton.IsEnabled = false;
        AiAnalyzeAllButton.IsEnabled = false;
        AiStatusText.Text = L.T("正在请求 AI 建议…");
        AiResultText.Visibility = Visibility.Collapsed;

        try
        {
            var item = new AiStartupItem(
                entry.Id,
                entry.Name,
                entry.KindLabel,
                entry.ScopeLabel,
                entry.CommandLine,
                entry.IsEnabled,
                entry.IsProtected,
                entry.Description);

            var result = await _aiAdvisor.AnalyzeAsync(
                _aiSettings,
                new[] { item },
                L.IsEnglish);

            if (ViewModel.SelectedEntry?.Id != requestId) return;

            if (!result.Success)
            {
                AiStatusText.Text = result.Error ?? L.T("AI 分析失败。");
                return;
            }

            var advice = result.Advice.FirstOrDefault();
            if (advice is null)
            {
                AiStatusText.Text = L.T("AI 没有返回建议。");
                return;
            }

            AiStatusText.Text = L.T("分析完成。");
            AiResultText.Text = L.F(
                "类别：{0}\n建议：{1}\n原因：{2}",
                CategoryLabel(advice.Category),
                ActionLabel(advice.Action),
                advice.Reason);
            AiResultText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            if (ViewModel.SelectedEntry?.Id == requestId)
            {
                AiStatusText.Text = L.F("AI 分析失败：{0}", ex.Message);
            }
        }
        finally
        {
            if (ViewModel.SelectedEntry?.Id == requestId)
            {
                AiAnalyzeButton.IsEnabled = true;
                AiAnalyzeAllButton.IsEnabled = true;
            }
        }
    }

    private async void AiAnalyzeAll_Click(object sender, RoutedEventArgs e)
    {
        var entries = ViewModel.AllEntries
            .Where(entry => !entry.IsProtected)
            .ToList();
        if (entries.Count == 0 || !_aiSettings.IsReady) return;

        AiAnalyzeButton.IsEnabled = false;
        AiAnalyzeAllButton.IsEnabled = false;
        AiStatusText.Text = L.F("正在分析全部启动项（{0} 项）…", entries.Count);
        AiResultText.Visibility = Visibility.Collapsed;

        try
        {
            var items = entries.Select(entry => new AiStartupItem(
                entry.Id,
                entry.Name,
                entry.KindLabel,
                entry.ScopeLabel,
                entry.CommandLine,
                entry.IsEnabled,
                entry.IsProtected,
                entry.Description)).ToList();

            var result = await _aiAdvisor.AnalyzeAsync(_aiSettings, items, L.IsEnglish);
            if (!result.Success)
            {
                AiStatusText.Text = result.Error ?? L.T("AI 分析失败。");
                return;
            }

            var byId = entries.ToDictionary(entry => entry.Id, StringComparer.Ordinal);
            var lines = new List<string>();
            foreach (var advice in result.Advice)
            {
                if (!byId.TryGetValue(advice.Id, out var entry)) continue;
                var reason = string.IsNullOrWhiteSpace(advice.Reason) ? "—" : advice.Reason;
                lines.Add($"{entry.Name} · {CategoryLabel(advice.Category)} · {ActionLabel(advice.Action)} — {reason}");
            }

            AiStatusText.Text = lines.Count == 0
                ? L.T("AI 没有返回建议。")
                : L.F("已分析 {0} 项。", lines.Count);
            AiResultText.Text = string.Join("\n", lines);
            AiResultText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            AiStatusText.Text = L.F("AI 分析失败：{0}", ex.Message);
        }
        finally
        {
            AiAnalyzeButton.IsEnabled = true;
            AiAnalyzeAllButton.IsEnabled = true;
        }
    }

    private static string CategoryLabel(AiAdviceCategory category) => category switch
    {
        AiAdviceCategory.System => L.T("系统或 Windows 自带"),
        AiAdviceCategory.ThirdParty => L.T("第三方软件"),
        AiAdviceCategory.Bloat => L.T("流氓软件"),
        AiAdviceCategory.Other => L.T("其他"),
        _ => L.T("未知")
    };

    private static string ActionLabel(AiAdviceAction action) => action switch
    {
        AiAdviceAction.Keep => L.T("不能关闭"),
        AiAdviceAction.Optional => L.T("性能需要时可关闭"),
        AiAdviceAction.Disable => L.T("建议关闭"),
        AiAdviceAction.Review => L.T("建议人工确认"),
        _ => L.T("建议人工确认")
    };

    private void ToggleTheme_Click(object sender, RoutedEventArgs e)
    {
        ThemeManager.Toggle();
        UpdateThemeButton();
        ShowToast(
            ThemeManager.IsDark ? L.T("已切换到深色模式") : L.T("已切换到浅色模式"),
            error: false);
    }

    private void UpdateThemeButton()
    {
        if (ThemeIconGlyph is null) return;

        ThemeIconGlyph.Text = ThemeManager.IsDark ? "\uE706" : "\uE708";
        var description = ThemeManager.IsDark ? L.T("切换到浅色模式") : L.T("切换到深色模式");
        ThemeToggleButton.ToolTip = description;
        AutomationProperties.SetName(ThemeToggleButton, description);
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;
        ViewModel.Category = tag switch
        {
            "WindowsServices" => EntryCategory.WindowsServices,
            "LoginStartup" => EntryCategory.LoginStartup,
            "ScheduledTasks" => EntryCategory.ScheduledTasks,
            "Disabled" => EntryCategory.Disabled,
            _ => EntryCategory.All
        };
        ViewModel.SelectFirstVisible();
    }

    private void Status_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag }) return;
        ViewModel.StatusFilter = tag switch
        {
            "Running" => EntryStatusFilter.Running,
            "Stopped" => EntryStatusFilter.Stopped,
            "Disabled" => EntryStatusFilter.Disabled,
            _ => EntryStatusFilter.All
        };
        ViewModel.SelectFirstVisible();
    }

    private void Elevate_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ConfirmDialog(
            L.T("以管理员身份重启？"),
            L.F("{0}会关闭当前窗口并请求 Windows 提权。提权后即可管理 Windows 服务、系统启动任务和所有用户启动项。", AppInfo.ProductName),
            confirmText: L.T("重启并提权"),
            danger: false);
        if (dialog.ShowDialog() == true)
        {
            ElevateAndClose();
        }
    }

    private void ElevateAndClose()
    {
        try
        {
            if (AdminService.RelaunchElevated())
            {
                Application.Current.Shutdown();
            }
            else
            {
                ShowToast(L.T("已取消管理员提权。"), error: true);
            }
        }
        catch (Exception ex)
        {
            ShowToast(L.F("提权失败：{0}", ex.Message), error: true);
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (IsInteractiveSource(e.OriginalSource)) return;

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState != MouseButtonState.Pressed) return;

        try
        {
            DragMove();
        }
        catch
        {
            // Ignore drag errors when the window state is changing.
        }
    }

    private bool IsInteractiveSource(object? source)
    {
        var current = source as DependencyObject;
        while (current is not null && !ReferenceEquals(current, HeaderBar))
        {
            if (current is Button or TextBox or ScrollBar or Thumb) return true;
            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            WindowBorder.BorderThickness = new Thickness(0);
            MaximizeGlyph.Text = "\uE923";
        }
        else
        {
            WindowBorder.BorderThickness = new Thickness(1);
            MaximizeGlyph.Text = "\uE922";
        }
    }

    private void EntriesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ResetAiSuggestion();
        if (BatchHint is null || BatchHintText is null) return;

        var count = EntriesList?.SelectedItems.Count ?? 0;
        BatchHint.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (count > 1)
        {
            BatchHintText.Text = L.F(
                "已选择 {0} 项；操作将应用到全部选中项（状态未知项会被跳过）。",
                count);
        }
    }

    private IReadOnlyList<ManagedEntry> GetActionEntries(object sender)
    {
        var selected = EntriesList?.SelectedItems
            .OfType<ManagedEntry>()
            .ToList() ?? new List<ManagedEntry>();
        if (selected.Count > 1) return selected;

        var entry = GetEntry(sender);
        return entry is null ? Array.Empty<ManagedEntry>() : new[] { entry };
    }

    private bool EnsureAdminFor(IReadOnlyList<ManagedEntry> entries)
    {
        var entry = entries.FirstOrDefault(item => !ViewModel.IsAdmin && item.RequiresAdmin);
        return entry is null || EnsureAdminFor(entry);
    }

    private ManagedEntry? GetEntry(object sender)
        => (sender as FrameworkElement)?.DataContext as ManagedEntry ?? ViewModel.SelectedEntry;

    private void ShowToast(string message, bool error)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        ToastText.Text = message;
        ToastIcon.Text = error ? "\uE7BA" : "\uE73E";
        ToastIcon.SetResourceReference(
            TextBlock.ForegroundProperty,
            error ? "ToastErrorIconBrush" : "ToastSuccessIconBrush");
        ToastBorder.SetResourceReference(
            Border.BackgroundProperty,
            error ? "ToastErrorBackgroundBrush" : "ToastBackgroundBrush");

        ToastBorder.Visibility = Visibility.Visible;
        ToastBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));

        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(error ? 8 : 4.5);
        _toastTimer.Start();
    }

    private void ToastTimer_Tick(object? sender, EventArgs e)
    {
        _toastTimer.Stop();
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
        fade.Completed += (_, _) =>
        {
            ToastBorder.Visibility = Visibility.Collapsed;
            ToastBorder.Opacity = 0;
        };
        ToastBorder.BeginAnimation(OpacityProperty, fade);
    }
}
