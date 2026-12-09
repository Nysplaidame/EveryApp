using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class PasteKeyTrackerTests
{
    private const uint VkV = 0x56;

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

        Count(tracker.OnKey(VkV, isUp: false, shouldSwallowIfDown: true));
        for (var i = 0; i < 30; i++)
        {
            Count(tracker.OnKey(VkV, isUp: false, shouldSwallowIfDown: true));
        }

        Count(tracker.OnKey(VkV, isUp: true, shouldSwallowIfDown: false));

        Assert.Equal(1, newPastes);
        Assert.Equal(31, repeatsOrUps);
    }

    [Fact]
    public void Two_presses_give_two_pastes()
    {
        var tracker = new PasteKeyTracker();

        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkV, true, false));
        Assert.Equal(KeyAction.SwallowNewPaste, tracker.OnKey(VkV, false, true));
        Assert.Equal(KeyAction.SwallowRepeatOrUp, tracker.OnKey(VkV, true, false));
    }

    [Fact]
    public void Passed_key_down_passes_its_up()
    {
        var tracker = new PasteKeyTracker();

        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, false, false));
        Assert.Equal(KeyAction.Pass, tracker.OnKey(VkV, true, false));
    }
}
