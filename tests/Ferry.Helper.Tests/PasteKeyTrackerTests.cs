using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class PasteKeyTrackerTests
{
    private const uint VkV = 0x56;
    private const uint VkInsert = 0x2D;

    [Fact]
    public void Holding_the_keys_gives_one_paste()
    {
        var tracker = new PasteKeyTracker();
        var newPastes = 0;
        var repeatsOrUps = 0;

        void Count(KeyAction a)
        {
            if (a == KeyAction.SwallowNewPaste) { newPastes++; }
            else if (a == KeyAction.SwallowRepeatOrUp) { repeatsOrUps++; }
        }

        uint t = 1000;
        Count(tracker.OnKey(VkV, isUp: false, shouldSwallowIfDown: true, t));
        for (var i = 0; i < 30; i++)
        {
            t += 30;
            Count(tracker.OnKey(VkV, isUp: false, shouldSwallowIfDown: true, t));
        }

        Count(tracker.OnKey(VkV, isUp: true, shouldSwallowIfDown: false, t + 30));

        Assert.Equal(1, newPastes);
        Assert.Equal(31, repeatsOrUps);
    }

    [Fact]
    public void Two_presses_give_two_pastes()
    {
        var tracker = new PasteKeyTracker();

        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true, 100));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkV, true, false, 150));
        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true, 200));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkV, true, false, 250));
    }

    [Fact]
    public void Passed_key_down_passes_its_up()
    {
        var tracker = new PasteKeyTracker();

        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, false, false, 100));
        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, true, false, 150));
    }

    [Fact]
    public void Repeats_of_a_passed_down_stay_passed_even_if_they_now_qualify()
    {
        var tracker = new PasteKeyTracker();

        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, false, false, 100));
        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, false, true, 600));
        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, true, false, 650));
    }

    [Fact]
    public void Lost_up_then_plain_v_after_the_gap_passes()
    {
        var tracker = new PasteKeyTracker();
        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true, 1000));

        var later = 1000 + PasteKeyTracker.RepeatGapMs + 1;
        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, false, false, later));
        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, true, false, later + 50));
    }

    [Fact]
    public void Lost_up_then_qualifying_v_after_the_gap_is_a_new_paste()
    {
        var tracker = new PasteKeyTracker();
        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true, 1000));

        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true, 1000 + PasteKeyTracker.RepeatGapMs + 1));
    }

    [Fact]
    public void Time_wrap_around_still_counts_as_a_repeat()
    {
        var tracker = new PasteKeyTracker();
        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true, uint.MaxValue - 100));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkV, false, true, 200));
    }

    [Fact]
    public void Insert_during_a_held_v_does_not_orphan_the_v_up()
    {
        var tracker = new PasteKeyTracker();

        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true, 100));
        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkInsert, false, true, 200));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkInsert, true, false, 250));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkV, false, true, 300));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkV, true, false, 350));
    }
}
