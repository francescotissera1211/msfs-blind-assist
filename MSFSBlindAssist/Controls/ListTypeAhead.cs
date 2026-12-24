using System.Runtime.InteropServices;

namespace MSFSBlindAssist.Controls;

/// <summary>A drop-down box or list that says whether <see cref="ListTypeAhead"/> may look for a typed word in it.</summary>
internal interface ITypedWordTarget
{
    /// <summary>False: every letter goes to the control as Windows sends it.</summary>
    bool TakesTypedWords { get; }
}

/// <summary>
/// Letters typed one after another in a drop-down box or a list choose the item that starts with all of them: "34L" lands
/// on runway 34L. Windows' own look at one letter at a time ("3", then nothing for "4" and "L"), so typing a runway chose
/// the first one of its number, 34C before 34L. Active for every <see cref="ComboBoxStyle.DropDownList"/> box and every
/// single-choice <see cref="ListBox"/> of the app; the first letter, and letters no item starts with, stay Windows' (the
/// same letter again goes on to the next item).
/// <para>
/// A letter taken here never reaches the control's KeyPress, so a control whose letters mean something else says so with
/// <see cref="ITypedWordTarget"/>: the MCDU and CDU lists (<see cref="FirstLetterListBox"/>), the radio panels and the GSX
/// menu (<see cref="Forms.DisplayListBox.SuppressTypeAhead"/>), a locked 757 settings box. A <see cref="CheckedListBox"/> is
/// left alone: Windows changes the check mark of the row a letter goes to.
/// </para>
/// </summary>
internal sealed class ListTypeAhead : IMessageFilter
{
    /// <summary>A pause this long starts a new word, as in Windows' lists.</summary>
    internal const int PauseMs = 1000;

    private const int WmChar = 0x0102, WmReflectCommand = 0x2111, CbSetCurSel = 0x014E;
    private const int CbnSelChange = 1, CbnSelEndOk = 9;

    private readonly Func<long> _clock;
    private IntPtr _control;
    private string _typed = "";
    private long _at;

    public ListTypeAhead() : this(() => Environment.TickCount64) { }

    /// <summary>For the tests: a clock in milliseconds.</summary>
    internal ListTypeAhead(Func<long> clock) => _clock = clock;

    /// <summary>The item to choose for the letters typed: the chosen one while it still starts with them, else the next
    /// that does, round the end; -1 for none.</summary>
    internal static int Find(IReadOnlyList<string> items, int current, string typed)
    {
        for (int i = 0; i < items.Count; i++)
        {
            int at = (Math.Max(current, 0) + i) % items.Count;
            if (items[at].TrimStart().StartsWith(typed, StringComparison.OrdinalIgnoreCase)) return at;
        }
        return -1;
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WmChar || Control.FromHandle(m.HWnd) is not ListControl control || !TakesWords(control)) return false;
        char typed = (char)m.WParam;
        long now = _clock();
        if (char.IsControl(typed)) { _typed = ""; return false; }
        bool goesOn = _typed.Length > 0 && _control == m.HWnd && now - _at < PauseMs;
        (_control, _at) = (m.HWnd, now);
        if (goesOn)
        {
            int found = Find(Texts(control), control.SelectedIndex, _typed + typed);
            if (found >= 0)
            {
                _typed += typed;
                if (found != control.SelectedIndex) Choose(control, found);
                return true;
            }
        }
        _typed = typed.ToString();   // Windows' own way with one letter
        return false;
    }

    private static bool TakesWords(ListControl control) =>
        control is not ITypedWordTarget { TakesTypedWords: false }
        && control is ComboBox { DropDownStyle: ComboBoxStyle.DropDownList }
            or ListBox { SelectionMode: SelectionMode.One } and not CheckedListBox;

    private static List<string> Texts(ListControl control) =>
        (control is ComboBox box ? box.Items.Cast<object>() : ((ListBox)control).Items.Cast<object>())
        .Select(item => control.GetItemText(item) ?? "").ToList();

    /// <summary>Chooses an item as Windows does for a letter. A list, and a box whose list is open, say only that the choice
    /// moved; a closed box also says that the pilot chose it (an open one says that when Enter closes it).</summary>
    private static void Choose(ListControl control, int index)
    {
        if (control is not ComboBox box)
        {
            control.SelectedIndex = index;
            return;
        }
        SendMessage(box.Handle, CbSetCurSel, index, 0);
        if (!box.DroppedDown) SendMessage(box.Handle, WmReflectCommand, CbnSelEndOk << 16, box.Handle);
        SendMessage(box.Handle, WmReflectCommand, CbnSelChange << 16, box.Handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}

/// <summary>A list that keeps Windows' own way with letters, one at a time: the MCDU and CDU screens, the A380's
/// checklist (its selection follows the cockpit's own cursor) and the GSX choices (which take no letter at all).</summary>
internal sealed class FirstLetterListBox : ListBox, ITypedWordTarget
{
    bool ITypedWordTarget.TakesTypedWords => false;
}
