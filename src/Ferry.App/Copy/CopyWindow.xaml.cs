using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ferry.App.Conflicts;

namespace Ferry.App.Copy;

/// <summary>
/// The small copy window for one pasted job. Esc cancels while the job runs (and closes once it has ended); closing it while the job runs
/// cancels the job and closes when the engine has stopped. A clean finish closes it 4 seconds later. It owns the file-exists prompt, shown
/// whenever a question is waiting.
/// </summary>
public partial class CopyWindow : Window
{
    private static readonly TimeSpan AutoCloseAfter = TimeSpan.FromSeconds(4);
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly CopyJobViewModel _job;
    private readonly ConflictPromptViewModel _prompt;
    private ConflictWindow? _promptWindow;
    private DispatcherTimer? _autoClose;
    private bool _jobRunning;
    private bool _closeWhenDone;

    public CopyWindow(CopyJobViewModel job, ConflictPromptViewModel prompt)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(prompt);
        _job = job;
        _prompt = prompt;
        InitializeComponent();
        DataContext = job;

        Label(PauseButton, "", Strings.ButtonPause, Strings.TipPause);
        Label(ResumeButton, "", Strings.ButtonResume, Strings.TipResume);
        Label(CancelButton, null, Strings.ButtonCancel, Strings.TipCancel);
        Label(SourceButton, "", Strings.ButtonSource, Strings.TipSource);
        Label(DestinationButton, "", Strings.ButtonDestination, Strings.TipDestination);
        Label(OpenDestinationButton, null, Strings.ButtonOpenDestination, Strings.TipDestination);
        Label(CloseButton, null, Strings.ButtonClose, null);
        AutomationProperties.SetName(JobBar, Strings.AppTitle);

        _prompt.PropertyChanged += OnPromptChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
    }

    /// <summary>The engine is running the job: closing the window now means cancel.</summary>
    public void JobStarted() => _jobRunning = true;

    /// <summary>The engine has stopped and the helper has been told. Close now, in 4 seconds (clean finish) or leave it to the person.</summary>
    public void JobEnded()
    {
        _jobRunning = false;
        ClosePrompt();
        if (_closeWhenDone)
        {
            Close();
            return;
        }

        if (_job.AutoClose)
        {
            _autoClose = new DispatcherTimer(AutoCloseAfter, DispatcherPriority.Normal, (_, _) => Close(), Dispatcher);
            _autoClose.Start();
            return;
        }

        CloseButton.Focus();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        if (_job.IsActive)
        {
            _job.CancelCommand.Execute(null); // no confirmation this round
        }
        else
        {
            Close();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_jobRunning)
        {
            _autoClose?.Stop();
            ClosePrompt();
            return;
        }

        // Never leave the engine running without a window: stop it, and close once it has.
        e.Cancel = true;
        _closeWhenDone = true;
        _job.CancelCommand.Execute(null);
    }

    private void OnPromptChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_prompt.HasPrompt && _promptWindow is null && IsLoaded)
        {
            _promptWindow = new ConflictWindow(_prompt, _job.Title) { Owner = this };
            _promptWindow.Show();
        }
        else if (!_prompt.HasPrompt)
        {
            ClosePrompt();
        }
    }

    private void ClosePrompt()
    {
        var window = _promptWindow;
        _promptWindow = null;
        window?.CloseForGood();
    }

    private static void Label(Button button, string? glyph, string text, string? tip)
    {
        AutomationProperties.SetName(button, text);
        if (tip is not null)
        {
            button.ToolTip = tip;
        }

        if (glyph is null)
        {
            button.Content = text;
            return;
        }

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = glyph, FontFamily = IconFont, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        button.Content = panel;
    }
}
