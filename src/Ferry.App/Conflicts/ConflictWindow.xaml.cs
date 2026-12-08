using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;

namespace Ferry.App.Conflicts;

/// <summary>
/// The file-exists prompt, owned by the copy window and shown while a question is waiting. Enter and Esc both mean Skip, the safe choice;
/// closing it with the title-bar button also skips. The copy window closes it for good when no question is left.
/// </summary>
public partial class ConflictWindow : Window
{
    private readonly ConflictPromptViewModel _prompt;
    private bool _allowClose;
    private ConflictPrompt? _focusedFor;

    public ConflictWindow(ConflictPromptViewModel prompt, string jobTitle)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        _prompt = prompt;
        InitializeComponent();
        DataContext = prompt;

        Title = Copy.ProgressText.Format(Strings.ConflictWindowTitle, jobTitle);
        Heading.Text = Strings.ConflictHeading;
        IncomingHeader.Text = Strings.ConflictIncomingHeader;
        ExistingHeader.Text = Strings.ConflictExistingHeader;
        IncomingBadgeText.Text = Strings.ConflictNewerBadge;
        ExistingBadgeText.Text = Strings.ConflictNewerBadge;
        IncomingSizeLabel.Text = Strings.ConflictSizeLabel;
        ExistingSizeLabel.Text = Strings.ConflictSizeLabel;
        IncomingDateLabel.Text = Strings.ConflictModifiedLabel;
        ExistingDateLabel.Text = Strings.ConflictModifiedLabel;
        ApplyToAllText.Text = Strings.ConflictApplyToAll;
        ApplyToAllBox.ToolTip = Strings.TipApplyToAll;
        AutomationProperties.SetName(ApplyToAllBox, Strings.ConflictApplyToAll);
        SetLabel(ReplaceButton, Strings.ConflictReplace, Strings.TipReplace);
        SetLabel(SkipButton, Strings.ConflictSkip, Strings.TipSkip);
        SetLabel(KeepBothButton, Strings.ConflictKeepBoth, Strings.TipKeepBoth);

        Loaded += (_, _) => SkipButton.Focus();
        _prompt.PropertyChanged += OnPromptChanged;
        Closing += OnClosing;
    }

    /// <summary>Closes the prompt without answering (no question is left, or the job has ended).</summary>
    public void CloseForGood()
    {
        _allowClose = true;
        _prompt.PropertyChanged -= OnPromptChanged;
        Close();
    }

    private void OnPromptChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ConflictPromptViewModel.ApplyToAll))
        {
            return; // ticking the box must not move focus away from it
        }

        if (_prompt.HasPrompt && IsLoaded && !ReferenceEquals(_prompt.Prompt, _focusedFor))
        {
            _focusedFor = _prompt.Prompt;
            SkipButton.Focus(); // each new question starts on the safe choice
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        _prompt.SkipCommand.Execute(null);
    }

    private static void SetLabel(System.Windows.Controls.Button button, string text, string tip)
    {
        button.Content = text;
        button.ToolTip = tip;
        AutomationProperties.SetName(button, text);
    }
}
