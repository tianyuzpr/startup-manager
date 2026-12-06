using System;
using System.IO;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace StartupManager.Gui.Avalonia;

/// <summary>
/// Headless render used by CI. Boots the real Avalonia window, waits for the
/// scan to finish, saves the frame to PNG and exits non-zero on failure so a
/// broken GUI turns the build red instead of passing silently.
/// </summary>
internal static class SelfTest
{
    public static void Run(Program.Options options)
    {
        var exitCode = 1;
        Exception? failure = null;
        var done = new ManualResetEventSlim(false);

        var thread = new Thread(() =>
        {
            try
            {
                var builder = AppBuilder.Configure<App>()
                    .UsePlatformDetect()
                            .LogToTrace();

                builder.SetupWithLifetime(new ClassicDesktopStyleApplicationLifetime
                {
                    ShutdownMode = ShutdownMode.OnExplicitShutdown
                });

                if (Application.Current is { } app) Palette.Apply(app, options.Dark);

                var window = new MainWindow();
                window.Show();

                DispatcherTimer.RunOnce(() =>
                {
                    try
                    {
                        var width = Math.Max(1, (int)window.Bounds.Width);
                        var height = Math.Max(1, (int)window.Bounds.Height);

                        var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
                        bitmap.Render(window);

                        var directory = Path.GetDirectoryName(options.OutputPath);
                        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                        bitmap.Save(options.OutputPath);

                        var size = new FileInfo(options.OutputPath).Length;
                        Console.WriteLine(
                            $"SELFTEST_OK {options.OutputPath} {width}x{height} items={window.ViewModel.VisibleCount} bytes={size}");

                        exitCode = size > 0 ? 0 : 1;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"SELFTEST_FAIL {ex}");
                        exitCode = 1;
                    }
                    finally
                    {
                        done.Set();
                        Dispatcher.UIThread.InvokeShutdown();
                    }
                }, TimeSpan.FromSeconds(5));

                Dispatcher.UIThread.MainLoop(default);
            }
            catch (Exception ex)
            {
                failure = ex;
                done.Set();
            }
        })
        {
            IsBackground = true
        };

        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        if (!done.Wait(TimeSpan.FromSeconds(60)))
        {
            Console.WriteLine("SELFTEST_FAIL timed out waiting for the window to render");
            Environment.Exit(1);
        }

        if (failure is not null)
        {
            Console.WriteLine($"SELFTEST_FAIL {failure}");
            Environment.Exit(1);
        }

        Environment.Exit(exitCode);
    }
}
