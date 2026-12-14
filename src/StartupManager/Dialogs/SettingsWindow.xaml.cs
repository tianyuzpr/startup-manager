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
using System.Windows.Input;
using StartupManager.Core.Ai;
using StartupManager.Localization;
using StartupManager.Services;
using StartupManager.Themes;

namespace StartupManager.Dialogs;

public partial class SettingsWindow : Window
{
    private readonly AiSettingsStore _aiSettingsStore = new();
    private readonly List<AiFormatOption> _aiFormats = [];
    private bool _loadingAi;

    public SettingsWindow()
    {
        InitializeComponent();
        LoadCurrentSettings();
        LoadAiSettings();
    }

    private sealed record AiFormatOption(AiApiFormat Format, string Label);

    private void LoadAiSettings()
    {
        _loadingAi = true;
        try
        {
            _aiFormats.Clear();
            _aiFormats.Add(new AiFormatOption(AiApiFormat.OpenAi, "OpenAI"));
            _aiFormats.Add(new AiFormatOption(AiApiFormat.Anthropic, "Anthropic"));
            _aiFormats.Add(new AiFormatOption(AiApiFormat.Custom, L.T("自定义")));

            AiProviderCombo.ItemsSource = AiProviderCatalog.Presets;
            AiFormatCombo.ItemsSource = _aiFormats;
            AiFormatCombo.DisplayMemberPath = nameof(AiFormatOption.Label);

            var settings = _aiSettingsStore.Load();
            var preset = AiProviderCatalog.Presets.FirstOrDefault(
                             p => string.Equals(p.Id, settings.ProviderId, StringComparison.OrdinalIgnoreCase))
                         ?? AiProviderCatalog.Custom;

            AiProviderCombo.SelectedItem = preset;
            AiFormatCombo.SelectedItem = _aiFormats.FirstOrDefault(f => f.Format == settings.Format)
                                         ?? _aiFormats[0];
            AiBaseUrlBox.Text = settings.BaseUrl;
            AiApiKeyBox.Password = settings.ApiKey;
            AiModelsBox.Text = string.Join(Environment.NewLine, settings.Models);
            AiModelBox.Text = settings.Model;
            AiRequestTemplateBox.Text = settings.CustomRequestTemplate;
            AiResponsePathBox.Text = settings.CustomResponsePath;
            AiAuthHeaderBox.Text = settings.CustomAuthHeader;
            AiAuthPrefixBox.Text = settings.CustomAuthPrefix;
            UpdateAiCustomVisibility();
        }
        finally
        {
            _loadingAi = false;
        }
    }

    private void AiProviderCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_loadingAi || AiProviderCombo.SelectedItem is not AiProviderPreset preset) return;

        AiFormatCombo.SelectedItem = _aiFormats.FirstOrDefault(f => f.Format == preset.Format)
                                     ?? _aiFormats[0];
        AiBaseUrlBox.Text = preset.BaseUrl;
        AiModelsBox.Text = string.Join(Environment.NewLine, preset.Models);
        AiModelBox.Text = preset.Models.FirstOrDefault() ?? string.Empty;
        UpdateAiCustomVisibility();
    }

    private void AiFormatCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_loadingAi) UpdateAiCustomVisibility();
    }

    private void UpdateAiCustomVisibility()
    {
        var format = (AiFormatCombo.SelectedItem as AiFormatOption)?.Format ?? AiApiFormat.OpenAi;
        var isCustom = format == AiApiFormat.Custom;
        AiCustomPanel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;

        if (!isCustom) return;

        if (string.IsNullOrWhiteSpace(AiRequestTemplateBox.Text))
        {
            AiRequestTemplateBox.Text = AiSettings.DefaultCustomRequestTemplate;
        }

        if (string.IsNullOrWhiteSpace(AiResponsePathBox.Text))
        {
            AiResponsePathBox.Text = "choices[0].message.content";
        }

        if (string.IsNullOrWhiteSpace(AiAuthHeaderBox.Text))
        {
            AiAuthHeaderBox.Text = "Authorization";
        }

        if (string.IsNullOrWhiteSpace(AiAuthPrefixBox.Text))
        {
            AiAuthPrefixBox.Text = "Bearer ";
        }
    }

    private void LoadCurrentSettings()
    {
        if (LocalizationManager.CurrentLanguage == AppLanguage.ChineseSimplified)
        {
            LanguageChinese.IsChecked = true;
        }
        else
        {
            LanguageEnglish.IsChecked = true;
        }

        if (ThemeManager.Current == StartupManager.Themes.ThemeMode.Dark)
        {
            ThemeDark.IsChecked = true;
        }
        else if (ThemeManager.Current == StartupManager.Themes.ThemeMode.System)
        {
            ThemeSystem.IsChecked = true;
        }
        else
        {
            ThemeLight.IsChecked = true;
        }

        RefuseDeleteCheck.IsChecked = SystemServiceProtection.RefuseDeletingSystemServices;
        ProtectedServicesBox.Text = string.Join(
            Environment.NewLine,
            SystemServiceProtection.ProtectedServices);
    }

    private void DangerHeader_Click(object sender, RoutedEventArgs e)
    {
        var expanded = DangerContent.Visibility != Visibility.Visible;
        if (expanded)
        {
            var confirm = new ConfirmDialog(
                L.T("打开危险模式"),
                L.T("危险模式中的设置会降低系统安全性，只有在明确了解后果时才建议修改。是否继续？"),
                confirmText: L.T("继续"),
                danger: true)
            {
                Owner = this
            };

            if (confirm.ShowDialog() != true)
            {
                return;
            }
        }

        DangerContent.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        DangerChevron.Text = expanded ? "\uE70E" : "\uE70D";
    }

    private void RestoreDefaults_Click(object sender, RoutedEventArgs e)
    {
        ProtectedServicesBox.Text = string.Join(
            Environment.NewLine,
            SystemServiceProtection.DefaultServiceList);
        RefuseDeleteCheck.IsChecked = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var language = LanguageEnglish.IsChecked == true
                ? AppLanguage.EnglishUnitedKingdom
                : AppLanguage.ChineseSimplified;

            var theme = ThemeDark.IsChecked == true
                ? StartupManager.Themes.ThemeMode.Dark
                : ThemeSystem.IsChecked == true
                    ? StartupManager.Themes.ThemeMode.System
                    : StartupManager.Themes.ThemeMode.Light;

            var services = ProtectedServicesBox.Text
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            SystemServiceProtection.Save(services, RefuseDeleteCheck.IsChecked == true);
            LocalizationManager.SetLanguage(language);
            ThemeManager.Apply(theme);

            var provider = AiProviderCombo.SelectedItem as AiProviderPreset ?? AiProviderCatalog.Custom;
            var format = (AiFormatCombo.SelectedItem as AiFormatOption)?.Format ?? AiApiFormat.OpenAi;
            var models = AiModelsBox.Text
                .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

            var aiSettings = new AiSettings
            {
                ProviderId = provider.Id,
                Format = format,
                BaseUrl = AiBaseUrlBox.Text.Trim(),
                ApiKey = AiApiKeyBox.Password.Trim(),
                Model = AiModelBox.Text.Trim(),
                Models = models,
                CustomRequestTemplate = AiRequestTemplateBox.Text,
                CustomResponsePath = AiResponsePathBox.Text.Trim(),
                CustomAuthHeader = AiAuthHeaderBox.Text.Trim(),
                CustomAuthPrefix = AiAuthPrefixBox.Text
            };

            if (!_aiSettingsStore.Save(aiSettings))
            {
                throw new InvalidOperationException("AI 建议设置保存失败。");
            }

            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = L.F("设置保存失败：{0}", ex.Message);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
