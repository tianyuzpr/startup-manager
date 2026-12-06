using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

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

        DataContext = _viewModel;
        Title = $"启航 · 启动项管理器 · {_viewModel.PlatformName}";

        Opened += async (_, _) => await _viewModel.RefreshAsync();
    }

    public MainViewModel ViewModel => _viewModel;

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
