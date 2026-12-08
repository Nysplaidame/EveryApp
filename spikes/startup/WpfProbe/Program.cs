using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace WpfProbe;

// Prints the milliseconds from process start to the first rendered frame, then exits.
internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application { ThemeMode = ThemeMode.System };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(new Button { Content = "Pause", Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 4, 12, 4) });
        buttons.Children.Add(new Button { Content = "Cancel", Padding = new Thickness(12, 4, 12, 4) });

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = "Copying 1,204 files", Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new ProgressBar { Height = 8, Value = 40, Margin = new Thickness(0, 0, 0, 16) });
        panel.Children.Add(buttons);

        var window = new Window { Title = "Ferry", Width = 420, Height = 180, Content = panel };
        window.ContentRendered += (_, _) =>
        {
            var ms = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            Console.Out.Flush();
            File.WriteAllText(Environment.GetEnvironmentVariable("PROBE_OUT") ?? Path.Combine(Path.GetTempPath(), "probe-out.txt"), ms.ToString("F0"));
            app.Shutdown();
        };
        app.Run(window);
    }
}
