using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MSFSBlindAssist.Services.Gsx;

/// <summary>
/// Reads a GSX <c>.py</c> profile: which stop functions a stand lists (from the shape of its
/// <c>parkings</c> tables), and through <see cref="GsxPython"/> what they return. Pure text reading,
/// no Python execution, no app dependencies.
/// </summary>
public sealed class GsxPyProfileReader
{
    private readonly string _text;
    private readonly GsxPython _python;
    // Normalized gate key ("66" / "66A") -> its stop functions.
    private readonly Dictionary<string, string[]> _gateToFunc = new(StringComparer.OrdinalIgnoreCase);
    // Group name as the profile writes it ("GATE_E", "E_PARKING", "PARKING", "0") -> stand key, or
    // GroupDefaultKey for the group's None entry -> its stop functions (empty = listed without one).
    private readonly Dictionary<string, Dictionary<string, string[]>> _groups = new(StringComparer.OrdinalIgnoreCase);
    private const string GroupDefaultKey = "None";

    private GsxPyProfileReader(string text)
    {
        _text = CommentLineRegex.Replace(text, string.Empty);
        _python = GsxPython.Parse(text);
        ParseGateMap();
        ParseGroups();
    }

    /// <summary>Loads and parses a profile. Throws only on file I/O errors.</summary>
    public static GsxPyProfileReader Load(string pyPath)
    {
        string text = File.ReadAllText(pyPath);
        return new GsxPyProfileReader(text);
    }

    /// <summary>For tests: build directly from in-memory profile text.</summary>
    public static GsxPyProfileReader FromText(string text) => new(text);

    /// <summary>What one stop function returns for an aircraft; null when it cannot be read.</summary>
    public GsxOffset? Offset(string function, GsxAircraftId aircraft) => _python.Offset(function, aircraft);

    /// <summary>
    /// The stop functions of a gate number + optional suffix, in the order the stand lists them.
    /// Matches a suffix-specific entry first ("66A"), else the bare number ("66").
    /// </summary>
    public IReadOnlyList<string> OffsetFunctions(int number, string? suffix)
    {
        var (full, bare) = StandKeys(number, suffix);
        return _gateToFunc.TryGetValue(full, out var own) || _gateToFunc.TryGetValue(bare, out own) ? own : [];
    }

    /// <summary>
    /// Resolves a stand to its stop functions inside its own group: a profile numbers the
    /// stands of every group from 1 (KATL's GATE_T, GATE_A ...; WSSS's GATE_E and E_PARKING), so
    /// neither the number nor the letter names one stand. A stand its group does not list, or lists
    /// without a function, takes the group's <c>None</c> entry, as GSX does ("valid for all parking
    /// positions in that group, unless the parking position would further override"). A group the
    /// profile does not have shifts nothing. Without a <paramref name="groupName"/> the letter leaves
    /// up to two groups: the only one there is, else the one that lists the number. Without a letter,
    /// or with one the profile has no group for, the groups without a letter are asked for the number
    /// first, then all of them.
    /// </summary>
    public IReadOnlyList<string> OffsetFunctions(string? groupName, string? concourse, int number, string? suffix)
    {
        if (!string.IsNullOrEmpty(groupName) && _groups.Count > 0)
            return _groups.TryGetValue(groupName, out var own) ? FromGroup(own, number, suffix) : [];

        string letter = (concourse ?? string.Empty).Trim().ToUpperInvariant();
        string[] names = letter switch
        {
            "P" => ["GATE_P", "PARKING"],
            "DOCK" => ["DOCK"],
            _ => ["GATE_" + letter, letter + "_PARKING"],
        };
        var present = Present(names);
        bool lettered = letter.Length > 0 && present.Count > 0;
        if (!lettered) present = Present("GATE", "PARKING", "0");
        var chosen = lettered && present.Count == 1
            ? present[0] : present.FirstOrDefault(group => Lists(group, number, suffix));
        if (chosen != null) return FromGroup(chosen, number, suffix);
        return lettered ? [] : OffsetFunctions(number, suffix);
    }

    private List<Dictionary<string, string[]>> Present(params string[] names)
        => names.Where(_groups.ContainsKey).Select(name => _groups[name]).ToList();

    private static (string Full, string Bare) StandKeys(int number, string? suffix)
    {
        string bare = number.ToString(CultureInfo.InvariantCulture);
        return (bare + (suffix ?? string.Empty).Trim().ToUpperInvariant(), bare);
    }

    private static bool Lists(Dictionary<string, string[]> group, int number, string? suffix)
    {
        var (full, bare) = StandKeys(number, suffix);
        return group.ContainsKey(full) || group.ContainsKey(bare);
    }

    private static string[] FromGroup(Dictionary<string, string[]> group, int number, string? suffix)
    {
        var (full, bare) = StandKeys(number, suffix);
        if (!group.TryGetValue(full, out string[]? own) && !group.TryGetValue(bare, out own)) own = [];
        return own.Length > 0 ? own : group.GetValueOrDefault(GroupDefaultKey, []);
    }

    /// <summary>Every gate key with its stop functions, whatever its group: for the sweep probe.</summary>
    public IReadOnlyDictionary<string, string[]> GateMap => _gateToFunc;

    // ---- gate map parsing -------------------------------------------------

    // Matches a single gate->function entry within a parkings dict body:
    //   66 : (Terminal1AN, customOffsetA54A58A62A66, )
    //   "66A" : (Terminal1AN, customOffsetA54586266A, )
    //   22  : (AutoGateNames(Intl),Gate_22),
    // Captures the key (number or "numSuffix") and the whole tuple body, because the first
    // element can itself be a call with commas.
    private static readonly Regex GateEntryRegex = new(
        """^\s*(?:"(?<k>\d+[A-Za-z]*)"|'(?<k>\d+[A-Za-z]*)'|(?<k>\d+))\s*:\s*\((?<body>.*?)\)\s*,?\s*$""",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // A line that is only a comment. A "#" further along may stand inside a name ("Gate #A").
    private static readonly Regex CommentLineRegex = new(
        @"^[ \t]*#.*$", RegexOptions.Compiled | RegexOptions.Multiline);

    // The header of one group inside parkings: "GATE_A : {", "PARKING : {", or the simulator's number
    // for it ("14 : {" is GATE_C, see GroupName).
    private static readonly Regex GroupHeaderRegex = new(
        @"^\s*(?<name>GATE_[A-Z]{1,2}|GATE|PARKING|DOCK|[NSEW]{1,2}_PARKING|\d{1,2})\s*:\s*\{",
        RegexOptions.Compiled | RegexOptions.Multiline);

    private static readonly Regex GroupDefaultRegex = new(
        @"^\s*None\s*:\s*\((?<body>.*?)\)\s*,?\s*$",
        RegexOptions.Compiled | RegexOptions.Multiline);

    // The simulator's parking names 1 to 11; 12 to 37 are GATE_A to GATE_Z. 0 keeps its number: a stand without a name.
    private static readonly string[] NumberedGroups =
        ["0", "PARKING", "N_PARKING", "NE_PARKING", "E_PARKING", "SE_PARKING", "S_PARKING", "SW_PARKING", "W_PARKING", "NW_PARKING", "GATE", "DOCK"];

    private static string GroupName(string written)
    {
        if (!int.TryParse(written, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return written;
        if (number < NumberedGroups.Length) return NumberedGroups[number];
        return number <= 37 ? "GATE_" + (char)('A' + number - 12) : written;
    }

    private void ParseGroups()
    {
        var headers = GroupHeaderRegex.Matches(_text);
        for (int i = 0; i < headers.Count; i++)
        {
            int start = headers[i].Index + headers[i].Length;
            int end = i + 1 < headers.Count ? headers[i + 1].Index : _text.Length;
            string region = _text.Substring(start, end - start);
            // A key written twice, group or stand, keeps its last value, as in Python.
            var group = _groups[GroupName(headers[i].Groups["name"].Value)] = new(StringComparer.OrdinalIgnoreCase);

            foreach (Match m in GateEntryRegex.Matches(region))
                group[NormalizeGateKey(m.Groups["k"].Value)] = FunctionsOf(m.Groups["body"].Value);

            Match none = GroupDefaultRegex.Match(region);
            if (none.Success) group[GroupDefaultKey] = FunctionsOf(none.Groups["body"].Value);
        }
    }

    private void ParseGateMap()
    {
        // Only scan inside the parkings = { ... } region(s). Some profiles define more
        // than one (rare) — process every match line in the file; the regex is anchored
        // to the gate-entry shape so non-gate lines are ignored.
        foreach (Match m in GateEntryRegex.Matches(_text))
        {
            string key = m.Groups["k"].Value;
            string body = m.Groups["body"].Value;
            string[] functions = FunctionsOf(body);
            if (functions.Length == 0)
                continue; // name-only entry (no offset func) -> base 0; skip.

            string norm = NormalizeGateKey(key);
            // First definition wins; later duplicates (commented-out re-adds rarely slip in) ignored.
            if (!_gateToFunc.ContainsKey(norm))
                _gateToFunc[norm] = functions;
        }
    }

    private static string NormalizeGateKey(string key)
    {
        // Split leading digits from the suffix, uppercase the suffix.
        int i = 0;
        while (i < key.Length && char.IsDigit(key[i])) i++;
        string num = key.Substring(0, i);
        string suf = key.Substring(i).ToUpperInvariant();
        return num + suf;
    }

    // A gate entry tuple is (categoryName, stopFunction, ...). The first element is the category (often
    // itself a bare name, or a call) and never a function; every later one that is a function counts:
    //   "Terminal1AN, customOffsetA54A58A62A66, "          -> [customOffsetA54A58A62A66]
    //   "AutoGateNames(Intl), Gate_22"                     -> [Gate_22]
    //   "TermC, offset_gatecGeneral, offset_heavyc02, "    -> both (EDDL, see GsxPyOffsetEvaluator)
    //   "ManualGateNames(GA_32,\"Satena\"), "              -> none (-> base 0)
    private string[] FunctionsOf(string body)
        => SplitTopLevel(body).Skip(1).Select(p => p.Trim()).Where(p => IsBareIdentifier(p) && _python.Defines(p)).ToArray();

    private static bool IsBareIdentifier(string s)
    {
        if (s.Length == 0) return false;
        if (s.IndexOf('(') >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\'') >= 0)
            return false;
        if (!(char.IsLetter(s[0]) || s[0] == '_')) return false;
        foreach (char c in s)
            if (!(char.IsLetterOrDigit(c) || c == '_'))
                return false;
        // Exclude Python literals that aren't functions.
        return s is not ("None" or "True" or "False");
    }

    private static List<string> SplitTopLevel(string s)
    {
        var result = new List<string>();
        int depth = 0;
        bool inStr = false;
        char strCh = '\0';
        int start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (inStr)
            {
                if (c == strCh) inStr = false;
                continue;
            }
            switch (c)
            {
                case '"':
                case '\'':
                    inStr = true; strCh = c; break;
                case '(':
                case '[':
                case '{':
                    depth++; break;
                case ')':
                case ']':
                case '}':
                    if (depth > 0) depth--; break;
                case ',':
                    if (depth == 0)
                    {
                        result.Add(s.Substring(start, i - start));
                        start = i + 1;
                    }
                    break;
            }
        }
        if (start <= s.Length)
            result.Add(s.Substring(start));
        return result;
    }
}
