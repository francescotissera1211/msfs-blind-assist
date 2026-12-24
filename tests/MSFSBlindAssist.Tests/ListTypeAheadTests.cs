using System.Globalization;
using System.Windows.Forms;
using MSFSBlindAssist.Controls;
using MSFSBlindAssist.Forms;
using MSFSBlindAssist.Forms.BBS757;

namespace MSFSBlindAssist.Tests;

/// <summary>Letters typed in a drop-down box or a list choose the item that starts with all of them (OEJN, 24 December 2026:
/// "34L" typed in the Landing Exit Planner's runway box chose 34C).</summary>
public class ListTypeAheadTests
{
    private static readonly string[] Runways = { "16C", "16L", "16R", "34C", "34L", "34R" };

    /// <summary>One filter with its own clock, typing into controls of a form that is never shown.</summary>
    private sealed class Typist
    {
        private readonly ListTypeAhead _filter;
        private long _now = 1000;

        public Typist() => _filter = new ListTypeAhead(() => _now);

        public void Wait(long ms) => _now += ms;

        /// <summary>Whether each letter was taken by the filter; one that was not goes on to Windows in the app.</summary>
        public bool[] Type(Control control, string letters) => letters.Select(c =>
        {
            _now += 200;
            var m = Message.Create(control.Handle, 0x0102, c, 0);
            return _filter.PreFilterMessage(ref m);
        }).ToArray();
    }

    private static void OnForm(Control control, Action<Typist> test)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form();
                form.Controls.Add(control);
                _ = form.Handle;
                _ = control.Handle;
                test(new Typist());
            }
            catch (Exception ex) { failed = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(20000));
        if (failed != null) throw new Xunit.Sdk.XunitException(failed.ToString());
    }

    private static T With<T>(T control, params string[] items) where T : ListControl
    {
        if (control is ComboBox box) box.Items.AddRange(items);
        else ((ListBox)(object)control).Items.AddRange(items);
        return control;
    }

    [Theory]
    [InlineData(3, "34", 3)]    // the chosen one still fits
    [InlineData(3, "34L", 4)]
    [InlineData(4, "34C", 3)]   // round the end
    [InlineData(-1, "34r", 5)]  // nothing chosen yet, a small letter
    [InlineData(0, "35", -1)]
    public void The_item_that_starts_with_all_the_letters_is_chosen(int current, string typed, int expected) =>
        Assert.Equal(expected, ListTypeAhead.Find(Runways, current, typed));

    [Fact]
    public void An_empty_list_has_none() => Assert.Equal(-1, ListTypeAhead.Find(Array.Empty<string>(), -1, "3"));

    // By the PC's own rules a small i is no capital I under a Turkish Windows, and "ils" found no "ILS".
    [Fact]
    public void Letters_match_the_same_under_every_Windows_language()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Equal(1, ListTypeAhead.Find(new[] { "RNAV 34L", "ILS 34L" }, 0, "il"));
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    // Windows says that the pilot chose it (SelectionChangeCommitted) at each letter in a closed box, and in an open one only
    // when Enter closes it (measured 2026-12-24).
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void Typing_a_runway_in_a_box_raises_the_events_Windows_raises(bool open, int commits)
    {
        var box = With(new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }, Runways);
        OnForm(box, typist =>
        {
            box.SelectedIndex = 3;   // as Windows leaves it after "3"
            box.DroppedDown = open;
            Assert.Equal(open, box.DroppedDown);
            int changed = 0, committed = 0;
            box.SelectedIndexChanged += (_, _) => changed++;
            box.SelectionChangeCommitted += (_, _) => committed++;
            Assert.Equal(new[] { false, true, true }, typist.Type(box, "34L"));
            Assert.Equal((4, 1, commits), (box.SelectedIndex, changed, committed));
        });
    }

    // The teleport and destination runway lists begin every row with "Runway": the space is part of the word.
    [Theory]
    [InlineData("", "34L")]
    [InlineData("Runway ", "runway 34l")]
    public void Typing_a_runway_in_a_list_chooses_it_and_says_so_once(string start, string typed)
    {
        var list = With(new ListBox(), Runways.Select(r => start + r).ToArray());
        OnForm(list, typist =>
        {
            list.SelectedIndex = 3;
            int changed = 0;
            list.SelectedIndexChanged += (_, _) => changed++;
            Assert.Equal(typed.Select((_, i) => i > 0), typist.Type(list, typed));
            Assert.Equal((4, 1), (list.SelectedIndex, changed));
        });
    }

    // Live 2026-12-24: "34R" typed in the A350 MFD's open runway list ended on RETURN, and Enter left the page.
    [Fact]
    public void A_display_list_takes_a_typed_word_until_a_pause()
    {
        var list = new DisplayListBox();
        list.SetLines(new[] { "RWY, combo box, expanded", "16L 4850M, button", "34L 4250M, button", "34R 4850M, button", "RETURN, button" });
        OnForm(list, typist =>
        {
            list.SelectedIndex = 2;
            Assert.Equal(new[] { false, true, true }, typist.Type(list, "34r"));
            Assert.Equal(3, list.SelectedIndex);
            typist.Wait(ListTypeAhead.PauseMs);
            Assert.Equal(new[] { false, false }, typist.Type(list, "rx"));   // a new word, then a letter no row goes on with
            Assert.Equal(3, list.SelectedIndex);
        });
    }

    [Fact]
    public void A_word_begun_in_one_list_does_not_go_on_in_another()
    {
        var first = With(new ListBox(), Runways);
        var second = With(new ListBox(), Runways);
        first.Controls.Add(second);
        OnForm(first, typist =>
        {
            typist.Type(first, "3");
            Assert.Equal(new[] { false }, typist.Type(second, "4"));
        });
    }

    // The radio panels, the GSX menu, the MCDU and CDU lists; and a letter in a checked list changes the row's check mark.
    public static TheoryData<string> LeftAlone => new() { "suppressed", "one letter", "first letter", "checked", "edit box" };

    [Theory]
    [MemberData(nameof(LeftAlone))]
    public void A_control_whose_letters_mean_something_else_keeps_every_one(string which)
    {
        ListControl control = which switch
        {
            "suppressed" => new DisplayListBox { SuppressTypeAhead = true },
            "one letter" => new DisplayListBox { TakesTypedWords = false },
            "first letter" => new FirstLetterListBox(),
            "checked" => new CheckedListBox { CheckOnClick = true },
            _ => new ComboBox { DropDownStyle = ComboBoxStyle.DropDown },
        };
        With(control, Runways);
        OnForm(control, typist => Assert.Equal(new[] { false, false, false }, typist.Type(control, "34L")));
    }

    // A letter taken by the filter never reaches the box's OnKeyPress, which is what refuses it while it is locked.
    [Fact]
    public void A_locked_757_settings_box_refuses_every_letter_itself()
    {
        var box = With(new Bbs757LockableComboBox(), Runways);
        OnForm(box, typist =>
        {
            box.SelectedIndex = 3;
            box.Locked = true;
            Assert.Equal(new[] { false, false, false }, typist.Type(box, "34L"));
            Assert.Equal(3, box.SelectedIndex);
            box.Locked = false;
            typist.Wait(ListTypeAhead.PauseMs);
            Assert.Equal(new[] { false, true, true }, typist.Type(box, "34L"));
            Assert.Equal(4, box.SelectedIndex);
        });
    }

    /// <summary>An MCDU or CDU screen built as a plain ListBox would take typed words.</summary>
    [Fact]
    public void No_flight_computer_window_builds_a_plain_list()
    {
        var plain = Directory.GetFiles(Path.Combine(ClaudeContextBudgetTests.RepoRoot(), "MSFSBlindAssist", "Forms"), "*.cs", SearchOption.AllDirectories)
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), "(?i)(?<!d)cdu|fmcform"))
            .ToList();
        Assert.True(plain.Count >= 10, "the windows moved: " + plain.Count);
        Assert.Empty(plain.Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"new (System\.Windows\.Forms\.)?ListBox\b")).Select(Path.GetFileName));
    }
}
