using System.Globalization;
using System.Resources;

namespace Ferry.App;

/// <summary>User-facing text, kept in Strings.resx.</summary>
internal static class Strings
{
    private static readonly ResourceManager Manager = new("Ferry.App.Strings", typeof(Strings).Assembly);

    public static string ElevatedRefusal => Get(nameof(ElevatedRefusal));

    public static string AppTitle => Get(nameof(AppTitle));

    public static string RefusedBadPath => Get(nameof(RefusedBadPath));

    public static string RefusedSameFolder => Get(nameof(RefusedSameFolder));

    public static string RefusedInsideSource => Get(nameof(RefusedInsideSource));

    public static string ConflictSentence => Get(nameof(ConflictSentence));

    public static string ConflictBothSame => Get(nameof(ConflictBothSame));

    public static string ConflictNewer => Get(nameof(ConflictNewer));

    public static string ConflictOlder => Get(nameof(ConflictOlder));

    public static string ConflictSameAge => Get(nameof(ConflictSameAge));

    public static string ConflictBigger => Get(nameof(ConflictBigger));

    public static string ConflictSmaller => Get(nameof(ConflictSmaller));

    public static string ConflictSameSize => Get(nameof(ConflictSameSize));

    public static string ConflictMinute => Get(nameof(ConflictMinute));

    public static string ConflictMinutes => Get(nameof(ConflictMinutes));

    public static string ConflictHour => Get(nameof(ConflictHour));

    public static string ConflictHours => Get(nameof(ConflictHours));

    public static string ConflictDay => Get(nameof(ConflictDay));

    public static string ConflictDays => Get(nameof(ConflictDays));

    public static string ConflictMonth => Get(nameof(ConflictMonth));

    public static string ConflictMonths => Get(nameof(ConflictMonths));

    public static string ConflictYear => Get(nameof(ConflictYear));

    public static string ConflictYears => Get(nameof(ConflictYears));

    public static string ConflictOthersKeepCopying => Get(nameof(ConflictOthersKeepCopying));

    public static string ConflictOthersKeepMoving => Get(nameof(ConflictOthersKeepMoving));

    public static string TitleCopyingMany => Get(nameof(TitleCopyingMany));

    public static string TitleCopyingOne => Get(nameof(TitleCopyingOne));

    public static string TitleCopyingUncounted => Get(nameof(TitleCopyingUncounted));

    public static string TitleMovingMany => Get(nameof(TitleMovingMany));

    public static string TitleMovingOne => Get(nameof(TitleMovingOne));

    public static string TitleMovingUncounted => Get(nameof(TitleMovingUncounted));

    public static string TitlePausedMany => Get(nameof(TitlePausedMany));

    public static string TitlePausedOne => Get(nameof(TitlePausedOne));

    public static string TitleVerifying => Get(nameof(TitleVerifying));

    public static string TitleFinishedWithProblems => Get(nameof(TitleFinishedWithProblems));

    public static string TitleCancelled => Get(nameof(TitleCancelled));

    public static string TitleFailedCopy => Get(nameof(TitleFailedCopy));

    public static string TitleFailedMove => Get(nameof(TitleFailedMove));

    public static string FromTo => Get(nameof(FromTo));

    public static string Percent => Get(nameof(Percent));

    public static string TimeLeftUnderMinute => Get(nameof(TimeLeftUnderMinute));

    public static string TimeLeftMinutes => Get(nameof(TimeLeftMinutes));

    public static string TimeLeftHours => Get(nameof(TimeLeftHours));

    public static string PausedAt => Get(nameof(PausedAt));

    public static string WaitingForDrive => Get(nameof(WaitingForDrive));

    public static string SizeOf => Get(nameof(SizeOf));

    public static string FileOf => Get(nameof(FileOf));

    public static string SummarySeparator => Get(nameof(SummarySeparator));

    public static string NothingLostWhilePaused => Get(nameof(NothingLostWhilePaused));

    public static string FinishedCopiedMany => Get(nameof(FinishedCopiedMany));

    public static string FinishedCopiedOne => Get(nameof(FinishedCopiedOne));

    public static string FinishedMovedMany => Get(nameof(FinishedMovedMany));

    public static string FinishedMovedOne => Get(nameof(FinishedMovedOne));

    public static string ProblemsSentence => Get(nameof(ProblemsSentence));

    public static string ProblemsSentenceListed => Get(nameof(ProblemsSentenceListed));

    public static string ProblemItem => Get(nameof(ProblemItem));

    public static string ProblemsMore => Get(nameof(ProblemsMore));

    public static string ProblemsAnd => Get(nameof(ProblemsAnd));

    public static string SkippedMany => Get(nameof(SkippedMany));

    public static string SkippedOne => Get(nameof(SkippedOne));

    public static string NotCopied => Get(nameof(NotCopied));

    public static string NotMoved => Get(nameof(NotMoved));

    public static string SmallProblems => Get(nameof(SmallProblems));

    public static string CancelledCopy => Get(nameof(CancelledCopy));

    public static string CancelledMove => Get(nameof(CancelledMove));

    public static string FailedNothingCopied => Get(nameof(FailedNothingCopied));

    public static string FailedUnexpected => Get(nameof(FailedUnexpected));

    public static string ButtonPause => Get(nameof(ButtonPause));

    public static string ButtonResume => Get(nameof(ButtonResume));

    public static string ButtonCancel => Get(nameof(ButtonCancel));

    public static string ButtonSource => Get(nameof(ButtonSource));

    public static string ButtonDestination => Get(nameof(ButtonDestination));

    public static string ButtonOpenDestination => Get(nameof(ButtonOpenDestination));

    public static string ButtonClose => Get(nameof(ButtonClose));

    public static string ConflictWindowTitle => Get(nameof(ConflictWindowTitle));

    public static string ConflictHeading => Get(nameof(ConflictHeading));

    public static string ConflictQuestion => Get(nameof(ConflictQuestion));

    public static string ConflictIncomingHeader => Get(nameof(ConflictIncomingHeader));

    public static string ConflictExistingHeader => Get(nameof(ConflictExistingHeader));

    public static string ConflictFrom => Get(nameof(ConflictFrom));

    public static string ConflictIn => Get(nameof(ConflictIn));

    public static string ConflictSizeLabel => Get(nameof(ConflictSizeLabel));

    public static string ConflictModifiedLabel => Get(nameof(ConflictModifiedLabel));

    public static string ConflictNewerBadge => Get(nameof(ConflictNewerBadge));

    public static string ConflictApplyToAll => Get(nameof(ConflictApplyToAll));

    public static string ConflictMore => Get(nameof(ConflictMore));

    public static string ConflictReplace => Get(nameof(ConflictReplace));

    public static string ConflictSkip => Get(nameof(ConflictSkip));

    public static string ConflictKeepBoth => Get(nameof(ConflictKeepBoth));

    public static string ConflictKeepBothHint => Get(nameof(ConflictKeepBothHint));

    public static string TipPause => Get(nameof(TipPause));

    public static string TipResume => Get(nameof(TipResume));

    public static string TipCancel => Get(nameof(TipCancel));

    public static string TipCancelMove => Get(nameof(TipCancelMove));

    public static string TipSource => Get(nameof(TipSource));

    public static string TipDestination => Get(nameof(TipDestination));

    public static string TipReplace => Get(nameof(TipReplace));

    public static string TipSkip => Get(nameof(TipSkip));

    public static string TipKeepBoth => Get(nameof(TipKeepBoth));

    public static string TipApplyToAll => Get(nameof(TipApplyToAll));

    private static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? throw new InvalidOperationException($"Missing string resource '{name}'.");
}
