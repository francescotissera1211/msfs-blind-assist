using System.Windows.Forms;
using MSFSBlindAssist.Controls;

namespace MSFSBlindAssist.Tests;

/// <summary>Letters typed in a drop-down list choose the item that starts with all of them (OEJN, 24 December 2026: "34L"
/// typed in the Landing Exit Planner's runway box chose 34C).</summary>
public class ComboTypeAheadTests
{
    private static readonly string[] Runways = { "16C", "16L", "16R", "34C", "34L", "34R" };

    [Theory]
    [InlineData(3, "34", 3)]    // the chosen one still fits
    [InlineData(3, "34L", 4)]
    [InlineData(4, "34C", 3)]   // round the end
    [InlineData(-1, "34r", 5)]  // nothing chosen yet, a small letter
    [InlineData(0, "35", -1)]
    public void The_item_that_starts_with_all_the_letters_is_chosen(int current, string typed, int expected) =>
        Assert.Equal(expected, ComboTypeAhead.Find(Runways, current, typed));

    // Live 2026-12-24: "34R" typed in the A350 MFD's open runway list ended on RETURN, and Enter left the page.
    [Fact]
    public void A_display_list_takes_a_typed_word_too()
    {
        using var list = new MSFSBlindAssist.Forms.DisplayListBox();
        list.SetLines(new[] { "RWY, combo box, expanded", "16L 4850M, button", "34L 4250M, button", "34R 4850M, button", "RETURN, button" });
        list.SelectedIndex = 2;                       // Windows' own way with the 3
        Assert.False(list.TypeAhead('3', 1000));
        Assert.True(list.TypeAhead('4', 1200));
        Assert.Equal(2, list.SelectedIndex);
        Assert.True(list.TypeAhead('r', 1400));
        Assert.Equal(3, list.SelectedIndex);
        Assert.False(list.TypeAhead('r', 3000));      // a pause: a new word, Windows' first letter again
        Assert.False(list.TypeAhead('x', 3100));      // no row starts so
        Assert.Equal(3, list.SelectedIndex);
    }

    [Fact]
    public void An_empty_list_has_none() => Assert.Equal(-1, ComboTypeAhead.Find(Array.Empty<string>(), -1, "3"));

    [Fact]
    public void Typing_a_runway_chooses_it_and_raises_both_events()
    {
        int index = -1, changed = 0, committed = 0;
        var thread = new Thread(() =>
        {
            using var form = new Form();
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            box.Items.AddRange(Runways);
            form.Controls.Add(box);
            _ = form.Handle;
            _ = box.Handle;
            box.SelectedIndex = 3;   // as Windows leaves it after "3"
            box.SelectedIndexChanged += (_, _) => changed++;
            box.SelectionChangeCommitted += (_, _) => committed++;
            var filter = new ComboTypeAhead();
            var handled = "34L".Select(c =>
            {
                var m = Message.Create(box.Handle, 0x0102, c, 0);
                return filter.PreFilterMessage(ref m);
            }).ToList();
            index = handled.SequenceEqual(new[] { false, true, true }) ? box.SelectedIndex : -2;
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(20000));
        Assert.Equal((4, 1, 1), (index, changed, committed));
    }
}
