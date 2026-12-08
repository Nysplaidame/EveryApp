using System.Diagnostics;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace WinUiProbe;

public partial class App : Application
{
    private Window? _window;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(new Button { Content = "Pause" });
        buttons.Children.Add(new Button { Content = "Cancel" });

        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Copying 1,204 files" });
        panel.Children.Add(new ProgressBar { Value = 40, Maximum = 100 });
        panel.Children.Add(buttons);

        _window = new Window { Title = "Ferry", Content = panel };
        _window.Activated += (_, _) =>
        {
            void OnRendering(object? s, object e)
            {
                CompositionTarget.Rendering -= OnRendering;
                var ms = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
                File.WriteAllText(Environment.GetEnvironmentVariable("PROBE_OUT") ?? Path.Combine(Path.GetTempPath(), "probe-out.txt"), ms.ToString("F0"));
                Environment.Exit(0);
            }
            CompositionTarget.Rendering += OnRendering;
        };
        _window.Activate();
    }
}
