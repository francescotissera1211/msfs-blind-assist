using System.Runtime.InteropServices;

namespace MSFSBlindAssist.Controls;

/// <summary>
/// Letters typed one after another in a drop-down list choose the item that starts with all of them: "34L" lands on
/// runway 34L. Windows' own drop-down looks at one letter at a time ("3", then nothing for "4" and "L"), so typing a
/// runway chose the first one of its number, 34C before 34L. Active for every <see cref="ComboBoxStyle.DropDownList"/>
/// box of the app; the first letter, and letters no item starts with, stay Windows' (the same letter again goes on to
/// the next item).
/// </summary>
internal sealed class ComboTypeAhead : IMessageFilter
{
    /// <summary>A pause this long starts a new word, as in Windows' lists.</summary>
    internal const int PauseMs = 1000;

    private const int WmChar = 0x0102, WmReflectCommand = 0x2111, CbSetCurSel = 0x014E;
    private const int CbnSelChange = 1, CbnSelEndOk = 9;

    private IntPtr _box;
    private string _typed = "";
    private long _at;

    /// <summary>The item to choose for the letters typed: the chosen one while it still starts with them, else the next
    /// that does, round the end; -1 for none.</summary>
    internal static int Find(IReadOnlyList<string> items, int current, string typed)
    {
        for (int i = 0; i < items.Count; i++)
        {
            int at = (Math.Max(current, 0) + i) % items.Count;
            if (items[at].TrimStart().StartsWith(typed, StringComparison.CurrentCultureIgnoreCase)) return at;
        }
        return -1;
    }

    public bool PreFilterMessage(ref Message m)
    {
        if (m.Msg != WmChar || Control.FromHandle(m.HWnd) is not ComboBox { DropDownStyle: ComboBoxStyle.DropDownList } box)
            return false;
        char typed = (char)m.WParam;
        long now = Environment.TickCount64;
        if (char.IsControl(typed)) { _typed = ""; return false; }
        bool goesOn = _typed.Length > 0 && _box == m.HWnd && now - _at < PauseMs;
        string word = goesOn ? _typed + typed : typed.ToString();
        (_box, _at) = (m.HWnd, now);
        if (goesOn)
        {
            int found = Find(box.Items.Cast<object>().Select(i => box.GetItemText(i) ?? "").ToList(), box.SelectedIndex, word);
            if (found >= 0)
            {
                _typed = word;
                if (found != box.SelectedIndex) Choose(box, found);
                return true;
            }
        }
        _typed = typed.ToString();   // Windows' own way with one letter
        return false;
    }

    /// <summary>Chooses an item as Windows does for a key: both of the box's events, as the pilot chose it.</summary>
    private static void Choose(ComboBox box, int index)
    {
        SendMessage(box.Handle, CbSetCurSel, index, 0);
        SendMessage(box.Handle, WmReflectCommand, CbnSelEndOk << 16, box.Handle);
        SendMessage(box.Handle, WmReflectCommand, CbnSelChange << 16, box.Handle);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
