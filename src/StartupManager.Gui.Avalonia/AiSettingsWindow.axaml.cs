using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using StartupManager.Core.Ai;

namespace StartupManager.Gui.Avalonia;

public partial class AiSettingsWindow : Window
{
    private readonly AiSettingsStore _settingsStore = new();
    private readonly List<AiProviderPreset> _presets = AiProviderCatalog.Presets.ToList();
    private readonly List<AiFormatOption> _formats =
    [
        new(AiApiFormat.OpenAi, "OpenAI"),
        new(AiApiFormat.Anthropic, "Anthropic"),
        new(AiApiFormat.Custom, "自定义")
    ];

    private bool _loading;

    public AiSettingsWindow()
    {
        InitializeComponent();
        ProviderBox.ItemsSource = _presets.Select(p => p.DisplayName).ToList();
        FormatBox.ItemsSource = _formats.Select(f => f.Label).ToList();
        LoadSettings();
    }

    private sealed record AiFormatOption(AiApiFormat Format, string Label);

    private void LoadSettings()
    {
        _loading = true;
        try
        {
            var settings = _settingsStore.Load();
            var providerIndex = _presets.FindIndex(
                p => string.Equals(p.Id, settings.ProviderId, StringComparison.OrdinalIgnoreCase));
            ProviderBox.SelectedIndex = providerIndex >= 0 ? providerIndex : _presets.Count - 1;
            FormatBox.SelectedIndex = Math.Max(0, _formats.FindIndex(f => f.Format == settings.Format));

            BaseUrlBox.Text = settings.BaseUrl;
            ApiKeyBox.Text = settings.ApiKey;
            ModelsBox.Text = string.Join(Environment.NewLine, settings.Models);
            ModelBox.Text = settings.Model;
            RequestTemplateBox.Text = settings.CustomRequestTemplate;
            ResponsePathBox.Text = settings.CustomResponsePath;
            AuthHeaderBox.Text = settings.CustomAuthHeader;
            AuthPrefixBox.Text = settings.CustomAuthPrefix;
            UpdateCustomVisibility();
        }
        finally
        {
            _loading = false;
        }
    }

    private void ProviderBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loading || ProviderBox.SelectedIndex < 0 || ProviderBox.SelectedIndex >= _presets.Count) return;

        var preset = _presets[ProviderBox.SelectedIndex];
        var formatIndex = _formats.FindIndex(f => f.Format == preset.Format);
        FormatBox.SelectedIndex = formatIndex >= 0 ? formatIndex : 0;
        BaseUrlBox.Text = preset.BaseUrl;
        ModelsBox.Text = string.Join(Environment.NewLine, preset.Models);
        ModelBox.Text = preset.Models.FirstOrDefault() ?? string.Empty;
        UpdateCustomVisibility();
    }

    private void FormatBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_loading) UpdateCustomVisibility();
    }

    private void UpdateCustomVisibility()
    {
        var format = FormatBox.SelectedIndex >= 0 && FormatBox.SelectedIndex < _formats.Count
            ? _formats[FormatBox.SelectedIndex].Format
            : AiApiFormat.OpenAi;
        var isCustom = format == AiApiFormat.Custom;
        CustomPanel.IsVisible = isCustom;

        if (!isCustom) return;

        if (string.IsNullOrWhiteSpace(RequestTemplateBox.Text))
        {
            RequestTemplateBox.Text = AiSettings.DefaultCustomRequestTemplate;
        }

        if (string.IsNullOrWhiteSpace(ResponsePathBox.Text))
        {
            ResponsePathBox.Text = "choices[0].message.content";
        }

        if (string.IsNullOrWhiteSpace(AuthHeaderBox.Text))
        {
            AuthHeaderBox.Text = "Authorization";
        }

        if (string.IsNullOrWhiteSpace(AuthPrefixBox.Text))
        {
            AuthPrefixBox.Text = "Bearer ";
        }
    }

    private void Save_Click(object? sender, RoutedEventArgs e)
    {
        var provider = ProviderBox.SelectedIndex >= 0 && ProviderBox.SelectedIndex < _presets.Count
            ? _presets[ProviderBox.SelectedIndex]
            : AiProviderCatalog.Custom;
        var format = FormatBox.SelectedIndex >= 0 && FormatBox.SelectedIndex < _formats.Count
            ? _formats[FormatBox.SelectedIndex].Format
            : AiApiFormat.OpenAi;

        var models = (ModelsBox.Text ?? string.Empty)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var settings = new AiSettings
        {
            ProviderId = provider.Id,
            Format = format,
            BaseUrl = (BaseUrlBox.Text ?? string.Empty).Trim(),
            ApiKey = (ApiKeyBox.Text ?? string.Empty).Trim(),
            Model = (ModelBox.Text ?? string.Empty).Trim(),
            Models = models,
            CustomRequestTemplate = RequestTemplateBox.Text ?? string.Empty,
            CustomResponsePath = (ResponsePathBox.Text ?? string.Empty).Trim(),
            CustomAuthHeader = (AuthHeaderBox.Text ?? string.Empty).Trim(),
            CustomAuthPrefix = AuthPrefixBox.Text ?? string.Empty
        };

        if (!_settingsStore.Save(settings))
        {
            ErrorText.Text = "AI 设置保存失败。";
            return;
        }

        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
