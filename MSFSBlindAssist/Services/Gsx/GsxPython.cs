using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

namespace MSFSBlindAssist.Services.Gsx;

/// <summary>
/// Reads the small part of Python that GSX airport profiles write their stop offsets in (tables, ifs,
/// try, nested functions), so an offset is worked out the way the author wrote it, not matched against
/// known shapes. It is not a Python: there is no import, no file, no network, nothing outside the values
/// given here, and steps, paths and depth are limited, because a profile is a downloaded file.
/// <para>What it cannot know is <see cref="Unknown"/>, not a guess. A condition on it is followed both ways,
/// and an offset counts only when every way gives the same one; otherwise the answer is null: "there is an
/// offset, and it cannot be read" ([DCK-48]). An error the profile itself would raise names no offset.</para>
/// Free of other app code, so tools/GsxOffsetProbe can link it.
/// </summary>
public sealed class GsxPython
{
    private const int MaxSteps = 400_000, MaxPaths = 256;
    private const string SetOffset = "setStopPositionOffset";

    private readonly List<Stmt> _module;
    // Every name and text a top-level function mentions, for what it can reach.
    private readonly Dictionary<string, HashSet<string>> _mentions = new(StringComparer.Ordinal);
    private readonly bool _setsOffset;

    private GsxPython(string text)
    {
        var lines = Lexer.Read(text);
        _module = new Parser(lines, _mentions).Module();
        _setsOffset = lines.Any(line => line.Tokens.Any(t => t.Kind is Kind.Name or Kind.Text && t.Text == SetOffset));
    }

    /// <summary>Never throws: a statement it cannot read is unreadable only where it is used.</summary>
    public static GsxPython Parse(string text) => new(text ?? string.Empty);

    /// <summary>True for a function the file defines at its top level.</summary>
    public bool Defines(string name) => _mentions.ContainsKey(name);

    /// <summary>What a stop function returns for an aircraft; null when it cannot be read.</summary>
    public GsxOffset? Offset(string function, GsxAircraftId aircraft)
        => Single(Paths(aircraft, null, run =>
        {
            var globals = run.Load(_module);
            try { return (GsxOffset?)ToOffset(run.Call(globals.GetValueOrDefault(function, Unknown.Value), [run.Aircraft], null)); }
            catch (PyError) { return GsxOffset.Zero; }   // it names no offset for this aircraft
        }), out _);

    /// <summary>The stand a handler script asks GSX for.</summary>
    public sealed record Stand(string Icao, string Letter, int Number, string Suffix);

    /// <summary>
    /// The offset a handler script gives a stand with <c>gate.setStopPositionOffset</c>, which GSX's manual
    /// says replaces the profile's own stop function. False: it sets none there. True with null: it does,
    /// or may, and the value cannot be read. Every hook that can reach the call is run; they must agree.
    /// </summary>
    public bool TryGetHandlerOffset(Stand stand, GsxAircraftId aircraft, out GsxOffset? offset)
    {
        offset = null;
        if (!_setsOffset) return false;
        var hooks = _mentions.Keys.Where(name => name.StartsWith("on", StringComparison.Ordinal) && Reaches(name, [])).ToList();
        if (hooks.Count == 0) return true;
        var results = hooks.SelectMany(hook => Paths(aircraft, stand, run =>
        {
            var globals = run.Load(_module);
            run.HandlerOffset = null;
            try { run.Call(globals[hook], [Unknown.Value], null); }
            catch (PyError) { }   // what was set before it stands
            return run.HandlerOffset is { } set ? (GsxOffset?)ToOffset(set.Value) : null;
        }, unset: true));
        offset = Single(results, out bool unset);
        return !unset;
    }

    private bool Reaches(string name, HashSet<string> seen)
        => seen.Add(name) && _mentions.TryGetValue(name, out var mentions)
           && (mentions.Contains(SetOffset) || mentions.Any(m => Reaches(m, seen)));

    // The offset all the paths agree on; null for none. unset: they agree that nothing was set.
    private static GsxOffset? Single(IEnumerable<GsxOffset?> paths, out bool unset)
    {
        unset = false;
        try
        {
            bool any = false;
            GsxOffset? first = null;
            foreach (var path in paths)
            {
                if (!any) { first = path; any = true; }
                else if (path != first) return null;
            }
            unset = any && first == null;
            return first;
        }
        catch (Exception ex) when (ex is Unreadable or InsufficientExecutionStackException) { return null; }
    }

    // Runs the file once for every way its unknown conditions can go. A null result is "nothing set".
    private static IEnumerable<GsxOffset?> Paths(GsxAircraftId aircraft, Stand? stand, Func<Run, GsxOffset?> one, bool unset = false)
    {
        var decisions = new List<bool>();
        int steps = 0;
        for (int path = 0; ; path++)
        {
            if (path == MaxPaths) throw new Unreadable("too many paths");
            var run = new Run(aircraft, stand, decisions, steps);
            var result = one(run);
            if (result == null && !unset) throw new Unreadable("no value");
            yield return result;
            steps = run.Steps;
            while (decisions.Count > 0 && decisions[^1]) decisions.RemoveAt(decisions.Count - 1);
            if (decisions.Count == 0) yield break;
            decisions[^1] = true;
        }
    }

    private static GsxOffset ToOffset(object? value)
    {
        switch (value)
        {
            case null: return GsxOffset.Zero;
            case Distance d: return Finite(d.Metres, d.Lateral);
            case PyTuple { Items.Length: 0 }: return GsxOffset.Zero;
            case PyTuple t: return Finite(Metres(t.Items[0]), t.Items.Length > 1 ? Metres(t.Items[1]) : 0);
            default: return Finite(Metres(value), 0);
        }

        static double Metres(object? v) => v switch
        {
            null => 0,
            Distance d => d.Metres,
            _ => AsNumber(v) ?? throw new Unreadable("not a distance"),
        };
        static GsxOffset Finite(double along, double lateral)
            => double.IsFinite(along) && double.IsFinite(lateral) ? new(along, lateral) : throw new Unreadable("not finite");
    }

    // ---- values ------------------------------------------------------------

    /// <summary>A condition, a name or a word of the language that cannot be read here.</summary>
    private sealed class Unreadable(string why) : Exception(why);

    /// <summary>An error Python itself would raise; the profile's own <c>except</c> can catch it.</summary>
    private sealed class PyError(string kind) : Exception(kind);

    private sealed class Unknown { public static readonly Unknown Value = new(); }

    /// <summary>One value profiles write in several ways: it matches a table under any of them, the first first.</summary>
    private sealed record Choice(object[] Ways);

    private sealed record Distance(double Metres, double Lateral);

    private sealed class PyTuple(object?[] items) : IEquatable<PyTuple>
    {
        public object?[] Items { get; } = items;
        public bool Equals(PyTuple? other) => other != null && Items.Select(Key).SequenceEqual(other.Items.Select(Key));
        public override bool Equals(object? obj) => Equals(obj as PyTuple);
        public override int GetHashCode() => Items.Aggregate(Items.Length, (hash, item) => HashCode.Combine(hash, Key(item)));
    }

    private sealed class PyDict
    {
        public Dictionary<object, KeyValuePair<object?, object?>> Map { get; } = new();
        /// <summary>A key that could not be read: what is not found may still be there.</summary>
        public bool Incomplete { get; private set; }

        public void Set(object? key, object? value)
        {
            if (key is Unknown) { Incomplete = true; return; }
            Map[Key(key)] = new(key is Choice c ? c.Ways[0] : key, value);
        }

        public bool TryGet(object? key, out object? value)
        {
            value = Unknown.Value;
            if (key is Unknown) return Map.Count > 0 || Incomplete;
            foreach (object? way in key is Choice c ? c.Ways : [key])
                if (Map.TryGetValue(Key(way), out var found)) { value = found.Value; return true; }
            return Incomplete;
        }
    }

    private sealed class PyObject { public Dictionary<string, object?> Attributes { get; } = new(StringComparer.Ordinal); }

    private delegate object? Builtin(Run run, object?[] args, Dictionary<string, object?>? named);

    private sealed record Parameter(string Name, Expr? Default, char Kind);

    private sealed record Function(IReadOnlyList<Parameter> Parameters, object?[] Defaults, List<Stmt> Body, HashSet<string> Globals, Frame Outer);

    // 1, 1.0 and True are one key in Python.
    private static object Key(object? value) => value switch
    {
        null => typeof(void),
        bool b => b ? 1.0 : 0.0,
        long l => (double)l,
        Choice c => Key(c.Ways[0]),
        _ => value,
    };

    private static double? AsNumber(object? value) => value switch
    {
        long l => l,
        double d => d,
        bool b => b ? 1 : 0,
        Distance d => d.Metres,
        Choice c => AsNumber(c.Ways[0]),
        _ => null,
    };

    private static object? First(object? value) => value is Choice c ? c.Ways[0] : value;

    // ---- running -----------------------------------------------------------

    private sealed class Frame(Run run, Dictionary<string, object?> locals, Frame? outer, HashSet<string>? globals)
    {
        public Run Run { get; } = run;
        public Dictionary<string, object?> Locals { get; } = locals;
        public object? Result;

        public object? Get(string name)
        {
            for (Frame? f = this; f != null; f = f.Outer)
                if (f.Locals.TryGetValue(name, out object? value)) return value;
            return Run.Builtins.TryGetValue(name, out object? builtin) ? builtin : Unknown.Value;
        }

        public void Set(string name, object? value)
            => (globals?.Contains(name) == true ? Run.Globals : Locals)[name] = value;

        private Frame? Outer { get; } = outer;
    }

    private sealed class Run
    {
        private readonly List<bool> _decisions;
        private int _decision;

        public Run(GsxAircraftId ac, Stand? stand, List<bool> decisions, int steps)
        {
            _decisions = decisions;
            Steps = steps;
            var groups = new List<object>();
            if (!string.IsNullOrEmpty(ac.ArcCode))
            {
                groups.Add(ac.ArcCode);
                if (ac.ArcCode.StartsWith("ARC-", StringComparison.OrdinalIgnoreCase) && ac.ArcCode.Length > 4) groups.Add(ac.ArcCode[4..]);
            }
            if (!string.IsNullOrEmpty(ac.Group) || groups.Count == 0) groups.Add(ac.Group ?? string.Empty);
            Aircraft.Attributes["idMajor"] = (long)ac.IdMajor;
            Aircraft.Attributes["idMinor"] = ac.AlternateIdMinor is { } other ? new Choice([(long)ac.IdMinor, (long)other]) : (long)ac.IdMinor;
            Aircraft.Attributes["icaoTypeDesignator"] = Aircraft.Attributes["icaoType"] = ac.Icao ?? string.Empty;
            Aircraft.Attributes["aircraftGroup"] = new Choice(groups.ToArray());

            Builtins["aircraftData"] = Builtins["aircraft"] = Aircraft;
            Builtins["Distance"] = DistanceType;
            // Two helpers profiles call without defining them; what they do is read from the profiles that do.
            Builtins["HandleAircraftOffsets"] = (Builtin)HandleAircraftOffsets;
            Builtins["ICAOAircraftOffsets"] = (Builtin)IcaoAircraftOffsets;
            foreach (var (name, function) in Functions) Builtins[name] = function;
            if (stand == null) return;

            var gate = new PyObject();
            string name1 = stand.Letter.Length > 0 ? "Gate " + stand.Letter : "Gate ";
            gate.Attributes["number"] = (long)stand.Number;
            // Not published by GSX for a stand of a lettered group; the profiles that read it write the letter there.
            gate.Attributes["suffix"] = stand.Suffix.Length > 0 ? stand.Suffix : stand.Letter;
            gate.Attributes["uiGateName"] = name1 + stand.Number.ToString(CultureInfo.InvariantCulture) + stand.Suffix;
            gate.Attributes[SetOffset] = (Builtin)((_, args, named) =>
            {
                object? along = args.Length > 0 ? args[0] : named?.GetValueOrDefault("offset", Unknown.Value) ?? Unknown.Value;
                object? lateral = args.Length > 1 ? args[1] : named != null && named.TryGetValue("lateral", out object? l) ? l : 0L;
                HandlerOffset = new(along is PyTuple ? along : new PyTuple([along, lateral]));
                return null;
            });
            var airport = new PyObject();
            airport.Attributes["icao"] = stand.Icao.ToUpperInvariant();
            Builtins["getGate"] = (Builtin)((_, _, _) => gate);
            Builtins["getAirport"] = (Builtin)((_, _, _) => airport);
        }

        public int Steps { get; private set; }
        public int Depth;
        public PyObject Aircraft { get; } = new();
        public StrongBox<object?>? HandlerOffset;
        public Dictionary<string, object?> Builtins { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, object?> Globals { get; } = new(StringComparer.Ordinal);

        public void Step()
        {
            if (++Steps > MaxSteps) throw new Unreadable("too long");
        }

        /// <summary>One way of an unknown condition; <see cref="Paths"/> comes back for the other.</summary>
        public bool Decide()
        {
            if (_decision == _decisions.Count) _decisions.Add(false);
            return _decisions[_decision++];
        }

        public Dictionary<string, object?> Load(List<Stmt> module)
        {
            var frame = new Frame(this, Globals, null, null);
            foreach (var statement in module)
            {
                try { statement.Exec(frame); }
                catch (Exception ex) when (ex is PyError or Unreadable)
                {
                    if (Steps > MaxSteps) throw;
                    foreach (string name in statement.Names) Globals[name] = Unknown.Value;
                }
            }
            return Globals;
        }

        public object? Call(object? callee, object?[] args, Dictionary<string, object?>? named)
        {
            Step();
            RuntimeHelpers.EnsureSufficientExecutionStack();
            switch (callee)
            {
                case Builtin builtin: return builtin(this, args, named);
                case Function f:
                    if (Depth > 60) throw new Unreadable("too deep");
                    var frame = new Frame(this, Bind(f, args, named), f.Outer, f.Globals);
                    Depth++;
                    try { return Execute(f.Body, frame) == Flow.Return ? frame.Result : null; }
                    finally { Depth--; }
                case Unknown:
                    // It may call the function it is given, now or later.
                    if (args.Any(a => a is Function)) throw new Unreadable("a function given away");
                    return Unknown.Value;
                default: throw new PyError("TypeError");
            }
        }

        private static Dictionary<string, object?> Bind(Function f, object?[] args, Dictionary<string, object?>? named)
        {
            var locals = new Dictionary<string, object?>(StringComparer.Ordinal);
            int next = 0;
            var left = named == null ? new() : new Dictionary<string, object?>(named, StringComparer.Ordinal);
            for (int i = 0; i < f.Parameters.Count; i++)
            {
                var p = f.Parameters[i];
                if (p.Kind == '*') { locals[p.Name] = new PyTuple(args[next..]); next = args.Length; }
                else if (p.Kind == 'k')
                {
                    var rest = new PyDict();
                    foreach (var (key, value) in left) rest.Set(key, value);
                    left.Clear();
                    locals[p.Name] = rest;
                }
                else if (next < args.Length) locals[p.Name] = args[next++];
                else if (left.Remove(p.Name, out object? value)) locals[p.Name] = value;
                else if (p.Default != null) locals[p.Name] = f.Defaults[i];
                else throw new PyError("TypeError");
            }
            if (next < args.Length || left.Count > 0) throw new PyError("TypeError");
            return locals;
        }
    }

    private enum Flow { Next, Return, Break, Continue }

    private sealed record Stmt(Func<Frame, Flow> Exec, IReadOnlyCollection<string> Names);

    private static Flow Execute(List<Stmt> body, Frame f)
    {
        foreach (var statement in body)
        {
            f.Run.Step();
            var flow = statement.Exec(f);
            if (flow != Flow.Next) return flow;
        }
        return Flow.Next;
    }

    private static bool Truth(object? value, Run run) => value switch
    {
        Unknown => run.Decide(),
        null => false,
        bool b => b,
        long l => l != 0,
        double d => d != 0,
        string s => s.Length > 0,
        PyTuple t => t.Items.Length > 0,
        List<object?> list => list.Count > 0,
        PyDict { Incomplete: false } d => d.Map.Count > 0,
        Choice c => Truth(c.Ways[0], run),
        _ => true,
    };

    // bool, or Unknown.
    private static object Same(object? a, object? b)
    {
        if (a is Unknown || b is Unknown) return Unknown.Value;
        if (a is Choice ways) return ways.Ways.Any(w => Same(w, b) is true);
        if (b is Choice) return Same(b, a);
        return Equals(Key(a), Key(b));
    }

    private static object Contains(object? container, object? item)
    {
        switch (container)
        {
            case PyDict d: return d.TryGet(item, out object? found) ? (item is Unknown || (d.Incomplete && found is Unknown) ? Unknown.Value : true) : false;
            case string s: return item is Unknown ? Unknown.Value : First(item) is string part ? s.Contains(part, StringComparison.Ordinal) : throw new PyError("TypeError");
            case Unknown: return Unknown.Value;
            default:
                bool unknown = false;
                foreach (object? element in Items(container))
                {
                    object same = Same(element, item);
                    if (same is true) return true;
                    unknown |= same is Unknown;
                }
                return unknown ? Unknown.Value : false;
        }
    }

    private static IReadOnlyList<object?> Items(object? value) => value switch
    {
        PyTuple t => t.Items,
        List<object?> list => list.ToArray(),
        PyDict { Incomplete: false } d => d.Map.Values.Select(entry => entry.Key).ToArray(),
        string s => s.Select(c => (object?)c.ToString()).ToArray(),
        Choice c => Items(c.Ways[0]),
        Unknown or PyDict => throw new Unreadable("a loop over something unknown"),
        _ => throw new PyError("TypeError"),
    };

    private static object Compare(string op, object? a, object? b)
    {
        switch (op)
        {
            case "==": return Same(a, b);
            case "!=": return Same(a, b) is bool same ? !same : Unknown.Value;
            case "in": return Contains(b, a);
            case "not in": return Contains(b, a) is bool within ? !within : Unknown.Value;
            case "is": return Same(a, b);
            case "is not": return Same(a, b) is bool identical ? !identical : Unknown.Value;
        }
        if (a is Unknown || b is Unknown) return Unknown.Value;
        int order;
        if (First(a) is string x && First(b) is string y) order = string.CompareOrdinal(x, y);
        else if (AsNumber(a) is { } m && AsNumber(b) is { } n) order = m.CompareTo(n);
        else throw new PyError("TypeError");
        return op switch { "<" => order < 0, ">" => order > 0, "<=" => order <= 0, _ => order >= 0 };
    }

    private static object? Arithmetic(string op, object? a, object? b)
    {
        if (a is Unknown || b is Unknown) return Unknown.Value;
        a = First(a);
        b = First(b);
        if (a is string s) return op == "+" && b is string t ? s + t : op == "%" ? Unknown.Value : throw new PyError("TypeError");
        if (op == "+" && a is PyTuple p && b is PyTuple q) return new PyTuple([.. p.Items, .. q.Items]);
        if (op == "+" && a is List<object?> l && b is List<object?> r) return new List<object?>([.. l, .. r]);
        if (AsNumber(a) is not { } x || AsNumber(b) is not { } y) throw new PyError("TypeError");
        if (op is "/" or "//" or "%" && y == 0) throw new PyError("ZeroDivisionError");
        double result = op switch
        {
            "+" => x + y, "-" => x - y, "*" => x * y, "/" => x / y,
            "//" => Math.Floor(x / y), "%" => x - y * Math.Floor(x / y), "**" => Math.Pow(x, y),
            _ => throw new Unreadable("operator " + op),
        };
        if (a is Distance || b is Distance) return new Distance(result, 0);
        return a is double || b is double || op == "/" ? result : Whole(result);
    }

    private static object Whole(double value) => Math.Abs(value) < 9e15 && Math.Floor(value) == value ? (long)value : value;

    private static object? Index(object? target, object? key)
    {
        switch (First(target))
        {
            case Unknown: return Unknown.Value;
            case PyDict d: return d.TryGet(key, out object? value) ? value : throw new PyError("KeyError");
            case PyTuple or List<object?> or string:
                if (key is Unknown) return Unknown.Value;
                var items = Items(target);
                if (AsNumber(key) is not { } n) throw new PyError("TypeError");
                int i = (int)Math.Clamp(n, -1e6, 1e6);
                if (i < 0) i += items.Count;
                return i >= 0 && i < items.Count ? items[i] : throw new PyError("IndexError");
            default: throw new PyError("TypeError");
        }
    }

    private static object? Slice(object? target, object? from, object? to)
    {
        if (target is Unknown || from is Unknown || to is Unknown) return Unknown.Value;
        var items = Items(target);
        int start = Bound(from, 0), end = Bound(to, items.Count);
        var part = start < end ? items.Skip(start).Take(end - start).ToArray() : [];
        return First(target) switch
        {
            string => string.Concat(part),
            PyTuple => new PyTuple(part),
            _ => new List<object?>(part),
        };

        int Bound(object? value, int none)
        {
            if (value == null) return none;
            double n = AsNumber(value) ?? throw new PyError("TypeError");
            return (int)Math.Clamp(n < 0 ? n + items.Count : n, 0, items.Count);
        }
    }

    // ---- what the profiles call --------------------------------------------

    private static readonly PyObject DistanceType = MakeDistanceType();

    private static PyObject MakeDistanceType()
    {
        var type = new PyObject();
        type.Attributes["()"] = (Builtin)((_, args, _) => args.Length == 0 ? new Distance(0, 0) : Measure(args[0], 1));
        type.Attributes["fromMeters"] = (Builtin)((_, args, _) => args.Length == 1 ? Measure(args[0], 1) : throw new PyError("TypeError"));
        type.Attributes["fromFeet"] = (Builtin)((_, args, _) => args.Length == 1 ? Measure(args[0], 0.3048) : throw new PyError("TypeError"));
        return type;

        static object Measure(object? value, double scale)
        {
            if (value is Unknown || value is PyTuple t && t.Items.Any(i => i is Unknown)) return Unknown.Value;
            if (value is PyTuple { Items.Length: > 1 } pair)
                return new Distance(Of(pair.Items[0]) * scale, Of(pair.Items[1]) * scale);
            return new Distance(Of(value) * scale, 0);
        }
        static double Of(object? v) => AsNumber(v) ?? throw new PyError("TypeError");
    }

    // (sub, fallback) = specificTables[idMajor]: sub.get(idMinor), else sub.get(fallback); a type not in it: table.get(idMajor, 0)
    private static object? HandleAircraftOffsets(Run run, object?[] args, Dictionary<string, object?>? named)
    {
        if (args.Length != 3 || args[1] is not PyDict specific || args[2] is not PyDict general) return Unknown.Value;
        if (!specific.TryGet(run.Aircraft.Attributes["idMajor"], out object? entry))
            return general.TryGet(run.Aircraft.Attributes["idMajor"], out object? value) ? value : 0L;
        if (entry is not PyTuple { Items: [PyDict sub, var fallback] }) return Unknown.Value;
        return sub.TryGet(run.Aircraft.Attributes["idMinor"], out object? own) && own != null ? own
            : sub.TryGet(fallback, out object? other) ? other : null;
    }

    // TableIcao.get(icao, aircraftValues.get(idMajor, TableGroup.get(group, 0)))
    private static object? IcaoAircraftOffsets(Run run, object?[] args, Dictionary<string, object?>? named)
    {
        if (args.Length != 4 || args[1] is not PyDict major || args[2] is not PyDict icao || args[3] is not PyDict group) return Unknown.Value;
        return icao.TryGet(run.Aircraft.Attributes["icaoTypeDesignator"], out object? value)
            || major.TryGet(run.Aircraft.Attributes["idMajor"], out value)
            || group.TryGet(run.Aircraft.Attributes["aircraftGroup"], out value) ? value : 0L;
    }

    private static readonly Dictionary<string, Builtin> Functions = new(StringComparer.Ordinal)
    {
        ["print"] = (_, _, _) => null,
        ["len"] = (_, args, _) => One(args) is Unknown ? Unknown.Value : (long)Items(args[0]).Count,
        ["str"] = (_, args, _) => args.Length == 0 ? string.Empty : Text(args[0]),
        ["int"] = (_, args, _) => One(args) switch
        {
            Unknown => Unknown.Value,
            string s => long.TryParse(s.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long n) ? n : throw new PyError("ValueError"),
            var v => AsNumber(v) is { } n ? Whole(Math.Truncate(n)) : throw new PyError("TypeError"),
        },
        ["float"] = (_, args, _) => One(args) switch
        {
            Unknown => Unknown.Value,
            string s => double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : throw new PyError("ValueError"),
            var v => AsNumber(v) is { } n ? n : throw new PyError("TypeError"),
        },
        ["bool"] = (run, args, _) => One(args) is Unknown ? Unknown.Value : Truth(args[0], run),
        ["abs"] = (_, args, _) => One(args) is Unknown ? Unknown.Value : AsNumber(args[0]) is { } n ? args[0] is double ? Math.Abs(n) : Whole(Math.Abs(n)) : throw new PyError("TypeError"),
        ["round"] = (_, args, _) =>
        {
            if (args.Any(a => a is Unknown)) return Unknown.Value;
            if (args.Length == 0 || AsNumber(args[0]) is not { } n) throw new PyError("TypeError");
            int digits = args.Length > 1 && AsNumber(args[1]) is { } d ? (int)Math.Clamp(d, 0, 15) : 0;
            double rounded = Math.Round(n, digits, MidpointRounding.ToEven);
            return args.Length > 1 ? rounded : Whole(rounded);
        },
        ["min"] = (_, args, _) => Extreme(args, -1),
        ["max"] = (_, args, _) => Extreme(args, 1),
        ["any"] = (_, args, _) => Combine(One(args), true),
        ["all"] = (_, args, _) => Combine(One(args), false),
        ["dict"] = (_, args, named) =>
        {
            var result = new PyDict();
            if (args.Length > 0) Update(result, args[0]);
            foreach (var (key, value) in named ?? new()) result.Set(key, value);
            return result;
        },
        ["tuple"] = (_, args, _) => new PyTuple(args.Length == 0 ? [] : Items(args[0]).ToArray()),
        ["list"] = (_, args, _) => new List<object?>(args.Length == 0 ? [] : Items(args[0])),
        ["set"] = (_, args, _) => new List<object?>(args.Length == 0 ? [] : Items(args[0])),
        ["range"] = (_, args, _) =>
        {
            var n = args.Select(a => a is Unknown ? throw new Unreadable("range") : AsNumber(a) ?? throw new PyError("TypeError")).ToArray();
            if (n.Length is 0 or > 3) throw new PyError("TypeError");
            double from = n.Length == 1 ? 0 : n[0], to = n.Length == 1 ? n[0] : n[1], step = n.Length == 3 ? n[2] : 1;
            if (step == 0) throw new PyError("ValueError");
            if (Math.Abs((to - from) / step) > 10_000) throw new Unreadable("range");
            var result = new List<object?>();
            for (double v = from; step > 0 ? v < to : v > to; v += step) result.Add((long)v);
            return result;
        },
        ["getattr"] = (run, args, _) =>
        {
            if (args.Length < 2) throw new PyError("TypeError");
            if (First(args[1]) is not string name) return Unknown.Value;
            return args[0] == null && args.Length > 2 ? args[2] : Attribute(args[0], name);
        },
        ["hasattr"] = (_, args, _) => args is [PyObject o, string name] && o.Attributes.ContainsKey(name) ? true : Unknown.Value,
        ["isinstance"] = (_, _, _) => Unknown.Value,
    };

    private static object? One(object?[] args) => args.Length > 0 ? args[0] : throw new PyError("TypeError");

    private static object Text(object? value) => value switch
    {
        null => "None",
        string s => s,
        bool b => b ? "True" : "False",
        long l => l.ToString(CultureInfo.InvariantCulture),
        Choice c => Text(c.Ways[0]),
        _ => Unknown.Value,
    };

    private static object? Extreme(object?[] args, int sign)
    {
        var items = args.Length == 1 ? Items(args[0]) : args;
        if (items.Any(i => i is Unknown)) return Unknown.Value;
        if (items.Count == 0) throw new PyError("ValueError");
        return items.Aggregate((best, item) => Compare(sign > 0 ? ">" : "<", item, best) is true ? item : best);
    }

    // any (stop on true) and all (stop on false)
    private static object Combine(object? items, bool stop)
    {
        if (items is Unknown) return Unknown.Value;
        bool unknown = false;
        foreach (object? item in Items(items))
        {
            if (item is Unknown) unknown = true;
            else if (Truth(item, null!) == stop) return stop;
        }
        return unknown ? Unknown.Value : !stop;
    }

    private static void Update(PyDict target, object? source)
    {
        if (source is not PyDict other) throw new Unreadable("update");
        foreach (var entry in other.Map.Values) target.Set(entry.Key, entry.Value);
        if (other.Incomplete) target.Set(Unknown.Value, null);
    }

    private static object? Attribute(object? target, string name)
    {
        switch (target)
        {
            case Unknown: return Unknown.Value;
            case PyObject o: return o.Attributes.TryGetValue(name, out object? value) ? value : Unknown.Value;
            case Distance d: return name is "meters" or "metres" ? d.Metres : Unknown.Value;
            case PyDict dict: return DictMethod(dict, name);
            case List<object?> list: return ListMethod(list, name);
            case string or Choice: return TextMethod(target, name);
            default: throw new PyError("AttributeError");
        }
    }

    private static Builtin DictMethod(PyDict d, string name) => name switch
    {
        "get" => (_, args, _) => d.TryGet(One(args), out object? value) ? value : args.Length > 1 ? args[1] : null,
        "keys" => (_, _, _) => new List<object?>(Items(d)),
        "values" => (_, _, _) => d.Incomplete ? Unknown.Value : d.Map.Values.Select(entry => entry.Value).ToList(),
        "items" => (_, _, _) => d.Incomplete ? Unknown.Value : d.Map.Values.Select(entry => (object?)new PyTuple([entry.Key, entry.Value])).ToList(),
        "copy" => (_, _, _) => { var copy = new PyDict(); Update(copy, d); return copy; },
        "update" => (_, args, _) => { Update(d, One(args)); return null; },
        _ => throw new Unreadable("dict." + name),
    };

    private static Builtin ListMethod(List<object?> list, string name) => name switch
    {
        "append" or "add" => (_, args, _) => { list.Add(One(args)); return null; },
        "extend" or "update" => (_, args, _) => { list.AddRange(Items(One(args))); return null; },
        _ => throw new Unreadable("list." + name),
    };

    private static object? TextMethod(object? target, string name)
    {
        if (target is Choice c)
        {
            if (name is not ("upper" or "lower" or "strip")) return TextMethod(c.Ways[0], name);
            return (Builtin)((run, args, named) => new Choice(c.Ways.Select(way => run.Call(TextMethod(way, name), args, named)!).ToArray()));
        }
        if (target is not string s) throw new PyError("AttributeError");
        return name switch
        {
            "upper" => (Builtin)((_, _, _) => s.ToUpperInvariant()),
            "lower" => (Builtin)((_, _, _) => s.ToLowerInvariant()),
            "strip" => (Builtin)((_, args, _) => args.Length == 0 ? s.Trim() : args[0] is string set ? s.Trim(set.ToCharArray()) : Unknown.Value),
            "lstrip" => (Builtin)((_, args, _) => args.Length == 0 ? s.TrimStart() : args[0] is string set ? s.TrimStart(set.ToCharArray()) : Unknown.Value),
            "rstrip" => (Builtin)((_, args, _) => args.Length == 0 ? s.TrimEnd() : args[0] is string set ? s.TrimEnd(set.ToCharArray()) : Unknown.Value),
            "isdigit" => (Builtin)((_, _, _) => s.Length > 0 && s.All(char.IsDigit)),
            "isalpha" => (Builtin)((_, _, _) => s.Length > 0 && s.All(char.IsLetter)),
            "isalnum" => (Builtin)((_, _, _) => s.Length > 0 && s.All(char.IsLetterOrDigit)),
            "startswith" => (Builtin)((_, args, _) => Affix(One(args), part => s.StartsWith(part, StringComparison.Ordinal))),
            "endswith" => (Builtin)((_, args, _) => Affix(One(args), part => s.EndsWith(part, StringComparison.Ordinal))),
            "replace" => (Builtin)((_, args, _) => args is [string { Length: > 0 } from, string to] ? s.Replace(from, to, StringComparison.Ordinal) : Unknown.Value),
            "split" => (Builtin)((_, args, _) => args.Length == 0
                ? s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList<object?>()
                : args is [string { Length: > 0 } by] ? s.Split(by).ToList<object?>() : Unknown.Value),
            "join" => (Builtin)((_, args, _) =>
            {
                if (One(args) is Unknown) return Unknown.Value;
                var parts = Items(args[0]);
                return parts.Any(p => p is Unknown) ? Unknown.Value
                    : parts.All(p => p is string) ? string.Join(s, parts) : throw new PyError("TypeError");
            }),
            _ => Unknown.Value,
        };

        static object Affix(object? parts, Func<string, bool> test) => parts switch
        {
            string part => test(part),
            PyTuple { Items: var items } when items.All(i => i is string) => items.Any(i => test((string)i!)),
            _ => Unknown.Value,
        };
    }

    // ---- lines and tokens --------------------------------------------------

    private enum Kind { Name, Number, Text, Operator, End }

    private readonly record struct Token(Kind Kind, string Text, object? Value = null);

    /// <summary>One logical line: brackets and triple quotes already joined, comments gone.</summary>
    private sealed record Line(int Indent, List<Token> Tokens);

    private static class Lexer
    {
        private static readonly string[] Operators =
            ["**=", "//=", "...", "**", "//", "==", "!=", "<=", ">=", "+=", "-=", "*=", "/=", "%=", "->", ":=", "<<", ">>"];

        public static List<Line> Read(string text)
        {
            var lines = new List<Line>();
            int i = text.StartsWith('\uFEFF') ? 1 : 0;
            while (i < text.Length)
            {
                int indent = 0;
                for (; i < text.Length && text[i] is ' ' or '\t' or '\f'; i++)
                    indent = text[i] == '\t' ? (indent / 8 + 1) * 8 : indent + 1;
                var tokens = new List<Token>();
                int depth = 0;
                while (i < text.Length)
                {
                    char c = text[i];
                    if (c is '\n' or '\r')
                    {
                        i++;
                        if (depth == 0) break;
                    }
                    else if (c == '#') { while (i < text.Length && text[i] is not ('\n' or '\r')) i++; }
                    else if (char.IsWhiteSpace(c)) i++;
                    else if (c == '\\')
                    {
                        i++;
                        if (i < text.Length && text[i] == '\r') i++;
                        if (i < text.Length && text[i] == '\n') i++;
                    }
                    else
                    {
                        var token = Next(text, ref i);
                        if (token.Kind == Kind.Operator && token.Text is "(" or "[" or "{") depth++;
                        if (token.Kind == Kind.Operator && token.Text is ")" or "]" or "}") depth = Math.Max(0, depth - 1);
                        tokens.Add(token);
                    }
                }
                if (tokens.Count > 0) lines.Add(new(indent, tokens));
            }
            return lines;
        }

        private static Token Next(string text, ref int i)
        {
            int start = i;
            char c = text[i];
            if (char.IsLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                string word = text[start..i];
                if (i < text.Length && text[i] is '"' or '\'' && word.Length <= 2 && word.All(ch => "rRbBuUfF".Contains(ch)))
                    return Quoted(text, ref i, raw: word.Contains('r', StringComparison.OrdinalIgnoreCase),
                        formatted: word.Contains('f', StringComparison.OrdinalIgnoreCase));
                return new(Kind.Name, word);
            }
            if (c is '"' or '\'') return Quoted(text, ref i, raw: false, formatted: false);
            if (char.IsAsciiDigit(c) || c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
            {
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] is '.' or '_'
                       || text[i] is '+' or '-' && text[i - 1] is 'e' or 'E')) i++;
                string digits = text[start..i].Replace("_", string.Empty);
                if (long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long whole)) return new(Kind.Number, digits, whole);
                if (double.TryParse(digits, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out double number))
                    return new(Kind.Number, digits, number);
                return new(Kind.Number, digits, Unknown.Value);
            }
            foreach (string op in Operators)
                if (string.CompareOrdinal(text, i, op, 0, op.Length) == 0) { i += op.Length; return new(Kind.Operator, op); }
            i++;
            return new(Kind.Operator, c.ToString());
        }

        private static Token Quoted(string text, ref int i, bool raw, bool formatted)
        {
            char quote = text[i];
            bool triple = i + 2 < text.Length && text[i + 1] == quote && text[i + 2] == quote;
            i += triple ? 3 : 1;
            var value = new StringBuilder();
            for (; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    char next = text[++i];
                    if (raw) value.Append(c).Append(next);
                    else if (next is not ('\n' or '\r')) value.Append(next switch { 'n' => '\n', 't' => '\t', _ => next });
                }
                else if (c == quote && (!triple || i + 2 < text.Length && text[i + 1] == quote && text[i + 2] == quote)) { i += triple ? 3 : 1; break; }
                else if (!triple && c is '\n' or '\r') break;   // not closed: Python would refuse the file
                else value.Append(c);
            }
            string read = value.ToString();
            return new(Kind.Text, read, formatted && read.Contains('{') ? Unknown.Value : read);
        }
    }

    // ---- parsing -----------------------------------------------------------

    /// <summary><c>Assign</c> is null for what cannot stand left of an equals sign.</summary>
    private sealed record Expr(Func<Frame, object?> Eval, Action<Frame, object?>? Assign = null, string[]? Names = null);

    private sealed class Parser(List<Line> lines, Dictionary<string, HashSet<string>> mentions)
    {
        private int _line;
        private List<Token> _tokens = [];
        private int _at;
        private HashSet<string> _globals = new(StringComparer.Ordinal);

        private Token Now => _at < _tokens.Count ? _tokens[_at] : new(Kind.End, string.Empty);
        private bool Is(string text) => Now.Kind is Kind.Operator or Kind.Name && Now.Text == text;
        private bool Take(string text) { if (!Is(text)) return false; _at++; return true; }
        private void Need(string text) { if (!Take(text)) throw new Unreadable("expected " + text); }
        private string Name() => Now.Kind == Kind.Name ? _tokens[_at++].Text : throw new Unreadable("expected a name");

        public List<Stmt> Module()
        {
            var body = new List<Stmt>();
            while (_line < lines.Count)
            {
                int start = _line;
                var statement = Statement();
                body.AddRange(statement);
                int def = lines[start].Tokens.FindIndex(t => t.Kind == Kind.Name && t.Text == "def");
                if (def is 0 or 1 && lines[start].Tokens.Count > def + 1)
                    mentions[lines[start].Tokens[def + 1].Text] = lines.Skip(start).Take(_line - start).SelectMany(l => l.Tokens)
                        .Skip(def + 2).Where(t => t.Kind is Kind.Name or Kind.Text).Select(t => t.Text).ToHashSet(StringComparer.Ordinal);
            }
            return body;
        }

        // One statement and its block. What cannot be read becomes a statement that says so when it runs.
        private List<Stmt> Statement()
        {
            int start = _line;
            var line = lines[_line++];
            _tokens = line.Tokens;
            _at = 0;
            try
            {
                RuntimeHelpers.EnsureSufficientExecutionStack();
                var statement = Compound(line.Indent);
                return statement != null ? [statement] : Simple();
            }
            catch (Exception ex) when (ex is Unreadable or InsufficientExecutionStackException)
            {
                _line = start + 1;
                while (_line < lines.Count && lines[_line].Indent > line.Indent) _line++;
                int equals = line.Tokens.FindIndex(t => t.Kind == Kind.Operator && t.Text.EndsWith('='));
                var names = line.Tokens.Take(equals < 0 ? 2 : equals).Where(t => t.Kind == Kind.Name).Select(t => t.Text).ToHashSet();
                return [new(_ => throw new Unreadable(ex.Message), names)];
            }
        }

        private List<Stmt> Block(int indent)
        {
            Need(":");
            if (Now.Kind != Kind.End) return Simple();
            var body = new List<Stmt>();
            while (_line < lines.Count && lines[_line].Indent > indent) body.AddRange(Statement());
            return body.Count > 0 ? body : throw new Unreadable("an empty block");
        }

        private bool Continues(int indent, string word)
        {
            if (_line >= lines.Count || lines[_line].Indent != indent || lines[_line].Tokens[0] is not { Kind: Kind.Name } first || first.Text != word) return false;
            _tokens = lines[_line++].Tokens;
            _at = 1;
            return true;
        }

        private static string[] NamesOf(params List<Stmt>?[] blocks)
            => blocks.Where(b => b != null).SelectMany(b => b!).SelectMany(s => s.Names).Distinct().ToArray();

        private Stmt? Compound(int indent)
        {
            if (Take("if"))
            {
                var test = Expression();
                var yes = Block(indent);
                List<Stmt> no = [];
                if (_line < lines.Count && lines[_line].Indent == indent && lines[_line].Tokens[0] is { Kind: Kind.Name, Text: "elif" })
                {
                    // An elif is an if of its own in the else.
                    lines[_line].Tokens[0] = new(Kind.Name, "if");
                    no = Statement();
                }
                else if (Continues(indent, "else")) no = Block(indent);
                return new(f => Execute(Truth(test.Eval(f), f.Run) ? yes : no, f), NamesOf(yes, no));
            }
            if (Take("for"))
            {
                var target = Targets("in");
                Need("in");
                var items = ExpressionList();
                var body = Block(indent);
                var after = Continues(indent, "else") ? Block(indent) : [];
                return new(f =>
                {
                    foreach (object? item in Items(items.Eval(f)))
                    {
                        f.Run.Step();
                        target.Assign!(f, item);
                        var flow = Execute(body, f);
                        if (flow == Flow.Break) return Flow.Next;
                        if (flow == Flow.Return) return flow;
                    }
                    return Execute(after, f);
                }, [.. target.Names!, .. NamesOf(body, after)]);
            }
            if (Take("while"))
            {
                var test = Expression();
                var body = Block(indent);
                return new(f =>
                {
                    while (Truth(test.Eval(f), f.Run))
                    {
                        f.Run.Step();
                        var flow = Execute(body, f);
                        if (flow == Flow.Break) break;
                        if (flow == Flow.Return) return flow;
                    }
                    return Flow.Next;
                }, NamesOf(body));
            }
            if (Take("try")) return Try(indent);
            if (Take("def")) return Def(indent);
            if (Take("@"))
            {
                Expression();   // a decorator tells GSX how to count the offset, not what it is
                return new(_ => Flow.Next, []);
            }
            if (Is("class") || Is("with") || Is("async")) throw new Unreadable(Now.Text);
            return null;
        }

        private Stmt Try(int indent)
        {
            var body = Block(indent);
            var handlers = new List<(HashSet<string>? Kinds, string? Name, List<Stmt> Body)>();
            while (Continues(indent, "except"))
            {
                HashSet<string>? kinds = null;
                string? name = null;
                if (!Is(":"))
                {
                    kinds = [];
                    for (; !Is(":") && !Is("as"); _at++)
                    {
                        if (Now.Kind == Kind.End) throw new Unreadable("except");
                        if (Now.Kind == Kind.Name) kinds.Add(Now.Text);
                    }
                    if (Take("as")) name = Name();
                }
                handlers.Add((kinds, name, Block(indent)));
            }
            var otherwise = Continues(indent, "else") ? Block(indent) : [];
            var last = Continues(indent, "finally") ? Block(indent) : [];
            return new(f =>
            {
                Flow flow;
                try
                {
                    flow = Execute(body, f);
                    if (flow == Flow.Next) flow = Execute(otherwise, f);
                }
                catch (PyError error)
                {
                    var handler = handlers.FirstOrDefault(h => h.Kinds == null || h.Kinds.Contains("Exception") || h.Kinds.Contains("BaseException")
                        || h.Kinds.Contains(error.Message) || h.Kinds.Contains("LookupError") && error.Message is "KeyError" or "IndexError");
                    if (handler.Body == null) { Execute(last, f); throw; }
                    if (handler.Name != null) f.Set(handler.Name, Unknown.Value);
                    flow = Execute(handler.Body, f);
                }
                var end = Execute(last, f);
                return end == Flow.Next ? flow : end;
            }, [.. NamesOf([body, otherwise, last, .. handlers.Select(h => h.Body)]), .. handlers.Where(h => h.Name != null).Select(h => h.Name!)]);
        }

        private Stmt Def(int indent)
        {
            string name = Name();
            Need("(");
            var parameters = new List<Parameter>();
            while (!Take(")"))
            {
                char kind = Take("**") ? 'k' : Take("*") ? '*' : ' ';
                string parameter = Name();
                if (Take(":")) Expression();
                parameters.Add(new(parameter, Take("=") ? Expression() : null, kind));
                if (!Is(")")) Need(",");
            }
            if (Take("->")) Expression();
            var outer = _globals;
            var globals = _globals = new(StringComparer.Ordinal);
            List<Stmt> body;
            try { body = Block(indent); }
            finally { _globals = outer; }
            return new(f =>
            {
                f.Set(name, new Function(parameters, parameters.Select(p => p.Default?.Eval(f)).ToArray(), body, globals, f));
                return Flow.Next;
            }, [name]);
        }

        private List<Stmt> Simple()
        {
            var statements = new List<Stmt>();
            while (Now.Kind != Kind.End)
            {
                statements.Add(Small());
                if (Now.Kind != Kind.End) Need(";");
            }
            return statements;
        }

        private Stmt Small()
        {
            if (Take("return"))
            {
                var value = Now.Kind == Kind.End || Is(";") ? null : ExpressionList();
                return new(f => { f.Result = value?.Eval(f); return Flow.Return; }, []);
            }
            if (Take("pass")) return new(_ => Flow.Next, []);
            if (Take("break")) return new(_ => Flow.Break, []);
            if (Take("continue")) return new(_ => Flow.Continue, []);
            if (Take("global") || Take("nonlocal"))
            {
                do _globals.Add(Name()); while (Take(","));
                return new(_ => Flow.Next, []);
            }
            if (Take("raise"))
            {
                string kind = Now.Kind == Kind.Name ? Now.Text : "Exception";
                if (Now.Kind != Kind.End) ExpressionList();
                if (Take("from")) Expression();
                return new(_ => throw new PyError(kind), []);
            }
            if (Is("import") || Is("from"))
            {
                bool from = Is("from");
                var names = new HashSet<string>();
                bool named = !from;
                for (_at++; Now.Kind != Kind.End && !Is(";"); _at++)
                {
                    if (from && Is("import")) named = true;
                    else if (named && Now.Kind == Kind.Name) names.Add(Now.Text);
                }
                return new(f => { foreach (string name in names) f.Set(name, Unknown.Value); return Flow.Next; }, names);
            }

            var first = ExpressionList();
            if (Now.Kind == Kind.Operator && Now.Text is "+=" or "-=" or "*=" or "/=" or "//=" or "%=" or "**=")
            {
                string op = _tokens[_at++].Text[..^1];
                var by = ExpressionList();
                if (first.Assign == null) throw new Unreadable("assignment");
                return new(f => { first.Assign(f, Arithmetic(op, first.Eval(f), by.Eval(f))); return Flow.Next; }, first.Names ?? []);
            }
            if (Take(":")) Expression();   // an annotation
            if (!Is("=")) return new(f => { first.Eval(f); return Flow.Next; }, []);
            var targets = new List<Expr>();
            while (Take("="))
            {
                if (first.Assign == null) throw new Unreadable("assignment");
                targets.Add(first);
                first = ExpressionList();
            }
            return new(f =>
            {
                object? value = first.Eval(f);
                foreach (var target in targets) target.Assign!(f, value);
                return Flow.Next;
            }, targets.SelectMany(t => t.Names ?? []).ToArray());
        }

        // The names of a for, up to its "in".
        private Expr Targets(string end)
        {
            var items = new List<Expr>();
            bool tuple = false;
            do
            {
                if (Is(end)) break;
                items.Add(Postfix());
                tuple |= Is(",");
            } while (Take(","));
            var target = items.Count == 1 && !tuple ? items[0] : Tuple(items);
            return target.Assign != null && target.Names != null ? target : throw new Unreadable("for");
        }

        private Expr ExpressionList()
        {
            var first = Expression();
            if (!Is(",")) return first;
            var items = new List<Expr> { first };
            while (Take(","))
            {
                if (Now.Kind == Kind.End || Is("=") || Is(")") || Is(";") || Is(":")) break;
                items.Add(Expression());
            }
            return Tuple(items);
        }

        private static Expr Tuple(List<Expr> items)
        {
            bool assignable = items.Count > 0 && items.All(i => i.Assign != null);
            return new(f => new PyTuple(items.Select(i => i.Eval(f)).ToArray()),
                !assignable ? null : (f, value) =>
                {
                    if (value is Unknown) { foreach (var item in items) item.Assign!(f, Unknown.Value); return; }
                    var values = Items(value);
                    if (values.Count != items.Count) throw new PyError("ValueError");
                    for (int i = 0; i < items.Count; i++) items[i].Assign!(f, values[i]);
                },
                assignable ? items.SelectMany(i => i.Names ?? []).ToArray() : null);
        }

        private Expr Expression()
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            if (Is("lambda") || Is("yield") || Is("await")) throw new Unreadable(Now.Text);
            var value = Or();
            if (!Take("if")) return value;
            var test = Or();
            Need("else");
            var other = Expression();
            return new(f => Truth(test.Eval(f), f.Run) ? value.Eval(f) : other.Eval(f));
        }

        private Expr Or()
        {
            var left = And();
            while (Take("or")) left = Either(left, And(), true);
            return left;
        }

        private Expr And()
        {
            var left = Not();
            while (Take("and")) left = Either(left, Not(), false);
            return left;
        }

        // or (stops at a true left side) and and (at a false one)
        private static Expr Either(Expr left, Expr right, bool stop) => new(f =>
        {
            object? a = left.Eval(f);
            if (a is not Unknown) return Truth(a, f.Run) == stop ? a : right.Eval(f);
            object? b;
            try { b = right.Eval(f); }
            catch (PyError) { return Unknown.Value; }   // the left side may be what guards it
            return b is bool known && known == stop ? b : Unknown.Value;
        });

        private Expr Not()
        {
            if (!Take("not")) return Comparison();
            var value = Not();
            return new(f => value.Eval(f) is var v && v is Unknown ? v : !Truth(v, f.Run));
        }

        private Expr Comparison()
        {
            var first = Sum();
            var chain = new List<(string Op, Expr Right)>();
            while (true)
            {
                string? op = Now.Kind switch
                {
                    Kind.Operator when Now.Text is "==" or "!=" or "<" or ">" or "<=" or ">=" => Now.Text,
                    Kind.Name when Now.Text is "in" or "is" or "not" => Now.Text,
                    _ => null,
                };
                if (op == null) break;
                _at++;
                if (op == "not") { Need("in"); op = "not in"; }
                else if (op == "is" && Take("not")) op = "is not";
                chain.Add((op, Sum()));
            }
            if (chain.Count == 0) return first;
            return new(f =>
            {
                f.Run.Step();
                object? left = first.Eval(f);
                object result = true;
                foreach (var (op, expression) in chain)
                {
                    object? right = expression.Eval(f);
                    object one = Compare(op, left, right);
                    if (one is false) return false;
                    if (one is Unknown) result = one;
                    left = right;
                }
                return result;
            });
        }

        private Expr Sum() => Binary(Product, "+", "-");
        private Expr Product() => Binary(Unary, "*", "/", "//", "%");

        private Expr Binary(Func<Expr> operand, params string[] operators)
        {
            var left = operand();
            while (Now.Kind == Kind.Operator && operators.Contains(Now.Text))
            {
                string op = _tokens[_at++].Text;
                var (a, b) = (left, operand());
                left = new(f => Arithmetic(op, a.Eval(f), b.Eval(f)));
            }
            return left;
        }

        private Expr Unary()
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            bool minus = Is("-");
            if (Take("-") || Take("+"))
            {
                var value = Unary();
                return new(f => Arithmetic(minus ? "-" : "+", value.Eval(f) is Distance ? new Distance(0, 0) : 0L, value.Eval(f)));
            }
            var power = Postfix();
            if (!Take("**")) return power;
            var by = Unary();
            return new(f => Arithmetic("**", power.Eval(f), by.Eval(f)));
        }

        private Expr Postfix()
        {
            var value = Atom();
            while (true)
            {
                var target = value;
                if (Take("."))
                {
                    string name = Name();
                    value = new(f => Attribute(target.Eval(f), name),
                        (f, v) =>
                        {
                            switch (target.Eval(f))
                            {
                                case PyObject o when o != DistanceType: o.Attributes[name] = v; break;
                                case Unknown: break;
                                default: throw new PyError("AttributeError");
                            }
                        });
                }
                else if (Take("[")) value = Subscript(target);
                else if (Take("(")) value = Call(target);
                else return value;
            }
        }

        private Expr Subscript(Expr target)
        {
            var from = Is(":") ? null : ExpressionList();
            if (Take(":"))
            {
                var to = Is("]") ? null : Expression();
                Need("]");
                return new(f => Slice(target.Eval(f), from?.Eval(f), to?.Eval(f)));
            }
            Need("]");
            return new(f => Index(target.Eval(f), from!.Eval(f)), (f, value) =>
            {
                if (target.Eval(f) is PyDict d) d.Set(from!.Eval(f), value);
                else throw new Unreadable("assignment");
            }, target.Names);
        }

        private Expr Call(Expr target)
        {
            var args = new List<(Expr Value, string? Name, bool Spread)>();
            while (!Take(")"))
            {
                if (Take("**")) throw new Unreadable("**");
                bool spread = Take("*");
                string? name = null;
                if (Now.Kind == Kind.Name && _at + 1 < _tokens.Count && _tokens[_at + 1] is { Kind: Kind.Operator, Text: "=" }) { name = Name(); Need("="); }
                var value = Expression();
                if (Is("for")) value = Comprehension(value, null);
                args.Add((value, name, spread));
                if (!Is(")")) Need(",");
            }
            return new(f =>
            {
                object? callee = target.Eval(f);
                var values = new List<object?>();
                Dictionary<string, object?>? named = null;
                foreach (var (value, name, spread) in args)
                {
                    object? v = value.Eval(f);
                    if (name != null) (named ??= new(StringComparer.Ordinal))[name] = v;
                    else if (spread) values.AddRange(Items(v));
                    else values.Add(v);
                }
                if (callee == DistanceType) callee = DistanceType.Attributes["()"];
                return f.Run.Call(callee, values.ToArray(), named);
            });
        }

        // "x for a in b if c", eager: a list, or with a second value a dict.
        private Expr Comprehension(Expr value, Expr? second)
        {
            var steps = new List<(Expr? Target, Expr Value)>();
            while (true)
            {
                if (Take("for"))
                {
                    var target = Targets("in");
                    Need("in");
                    steps.Add((target, Or()));
                }
                else if (steps.Count > 0 && Take("if")) steps.Add((null, Or()));
                else break;
            }
            return new(f =>
            {
                var inner = new Frame(f.Run, new(StringComparer.Ordinal), f, null);
                var list = new List<object?>();
                var dict = new PyDict();
                bool known = Each(0);
                return !known ? Unknown.Value : second == null ? list : dict;

                bool Each(int step)
                {
                    if (step == steps.Count)
                    {
                        if (second == null) list.Add(value.Eval(inner));
                        else dict.Set(value.Eval(inner), second.Eval(inner));
                        return true;
                    }
                    var (target, over) = steps[step];
                    object? v = over.Eval(inner);
                    if (v is Unknown) return false;
                    if (target == null) return !Truth(v, f.Run) || Each(step + 1);
                    foreach (object? item in Items(v))
                    {
                        f.Run.Step();
                        target.Assign!(inner, item);
                        if (!Each(step + 1)) return false;
                    }
                    return true;
                }
            });
        }

        private Expr Atom()
        {
            var token = Now;
            _at++;
            switch (token.Kind)
            {
                case Kind.Number: return new(_ => token.Value);
                case Kind.Text:
                    object? text = token.Value;
                    for (; Now.Kind == Kind.Text; _at++) text = text is string a && Now.Value is string b ? a + b : Unknown.Value;
                    return new(_ => text);
                case Kind.Name:
                    switch (token.Text)
                    {
                        case "None": return new(_ => null);
                        case "True": return new(_ => true);
                        case "False": return new(_ => false);
                        case "if" or "else" or "for" or "in" or "and" or "or" or "not" or "is" or "import" or "def" or "class" or "with" or "assert" or "del":
                            throw new Unreadable(token.Text);
                    }
                    return new(f => f.Get(token.Text), (f, value) => f.Set(token.Text, value), [token.Text]);
                case Kind.Operator when token.Text == "(":
                    if (Take(")")) return Tuple([]);
                    var inner = ExpressionListIn(")", out bool tuple, out _);
                    return tuple ? Tuple(inner) : inner[0];
                case Kind.Operator when token.Text == "[":
                    if (Take("]")) return new(_ => new List<object?>());
                    var items = ExpressionListIn("]", out _, out bool comprehension);
                    return comprehension ? items[0] : new(f => items.Select(i => i.Eval(f)).ToList());
                case Kind.Operator when token.Text == "{": return Braces();
                default: throw new Unreadable("unexpected " + token.Text);
            }
        }

        private List<Expr> ExpressionListIn(string end, out bool comma, out bool comprehension)
        {
            comma = comprehension = false;
            var items = new List<Expr> { Expression() };
            if (Is("for")) { comprehension = true; items[0] = Comprehension(items[0], null); }
            while (Take(","))
            {
                comma = true;
                if (Is(end)) break;
                items.Add(Expression());
            }
            Need(end);
            return items;
        }

        private Expr Braces()
        {
            if (Take("}")) return new(_ => new PyDict());
            var key = Expression();
            if (!Take(":"))
            {
                // A set, kept as a list: only membership is asked of it.
                if (Is("for")) { var all = Comprehension(key, null); Need("}"); return all; }
                var members = new List<Expr> { key };
                while (Take(",") && !Is("}")) members.Add(Expression());
                Need("}");
                return new(f => members.Select(m => m.Eval(f)).ToList());
            }
            var value = Expression();
            if (Is("for")) { var all = Comprehension(key, value); Need("}"); return all; }
            var entries = new List<(Expr Key, Expr Value)> { (key, value) };
            while (Take(",") && !Is("}"))
            {
                key = Expression();
                Need(":");
                entries.Add((key, Expression()));
            }
            Need("}");
            return new(f =>
            {
                var dict = new PyDict();
                foreach (var (k, v) in entries) dict.Set(k.Eval(f), v.Eval(f));
                return dict;
            });
        }
    }
}
