using Avalonia;
using Avalonia.Controls;

namespace StartupManager.Gui.Avalonia;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();

        _viewModel = new MainViewModel(PlatformFactory.Create());
        _viewModel.ThemeRequested += (_, _) =>
        {
            if (Application.Current is { } app) Palette.Apply(app, !Palette.IsDark);
        };
        _viewModel.SettingsRequested += async (_, _) =>
        {
            var dialog = new AiSettingsWindow();
            await dialog.ShowDialog(this);
            _viewModel.ReloadAiSettings();
        };
        _viewModel.SuggestionsRequested += async (_, _) =>
        {
            var dialog = new AiSuggestionsWindow(_viewModel.AllItems);
            await dialog.ShowDialog(this);
        };

        DataContext = _viewModel;
        Title = $"启航 · 启动项管理器 · {_viewModel.PlatformName}";

        Opened += async (_, _) => await _viewModel.RefreshAsync();
    }

    public MainViewModel ViewModel => _viewModel;
}
