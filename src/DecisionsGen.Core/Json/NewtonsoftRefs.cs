namespace DecisionsGen.Core.Json;

/// <summary>
/// Handles Newtonsoft's PreserveReferencesHandling.Objects format, which Decisions uses for form
/// surfaces: every object gets "$id", and a repeat of the same object is written as {"$ref":"n"}.
/// </summary>
public static class NewtonsoftRefs
{
    private static bool IsRef(object? v) => v is JObj o && o.Count == 1 && o.ContainsKey("$ref");

    /// <summary>Replaces {"$ref":"n"} stubs with the object whose "$id" is n, so shared objects become one instance again.</summary>
    public static void Resolve(object root)
    {
        var byId = new Dictionary<string, JObj>();
        var all = new List<object>();
        var stack = new Stack<object>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var x = stack.Pop();
            all.Add(x);
            IEnumerable<object?> children;
            if (x is JObj o)
            {
                if (o.ContainsKey("$id")) byId[o.Str("$id")!] = o;
                children = o.Select(e => e.Value);
            }
            else children = (List<object?>)x;
            foreach (var c in children) if (c is JObj or List<object?>) stack.Push(c);
        }
        JObj Target(object? stub) => byId[((JObj)stub!).Str("$ref")!];
        foreach (var x in all)
        {
            if (x is JObj o) { foreach (var k in o.Keys.ToList()) if (IsRef(o[k])) o[k] = Target(o[k]); }
            else { var l = (List<object?>)x; for (int i = 0; i < l.Count; i++) if (IsRef(l[i])) l[i] = Target(l[i]); }
        }
    }

    /// <summary>
    /// Deep copy of an object graph. Objects in <paramref name="shared"/> (the form font, the flow itself, other steps)
    /// are not copied: the copy points at the same instance. Objects reached twice inside the copied part stay shared
    /// in the copy, and cycles (a flow step's wrappedStep points back at the step) are handled.
    /// </summary>
    public static JObj Copy(JObj x, ISet<object> shared) =>
        (JObj)Copy(x, shared, new Dictionary<object, object>(ReferenceEqualityComparer.Instance))!;

    private static object? Copy(object? x, ISet<object> shared, Dictionary<object, object> done)
    {
        switch (x)
        {
            case JObj o:
                if (shared.Contains(o)) return o;
                if (done.TryGetValue(o, out var existing)) return existing;
                var n = new JObj();
                done[o] = n;
                foreach (var (k, v) in o) n[k] = Copy(v, shared, done);
                return n;
            case List<object?> l:
                return l.Select(v => Copy(v, shared, done)).ToList();
            default:
                return x;
        }
    }

    public static HashSet<object> NewSharedSet() => new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Builds the tree Newtonsoft would write: "$id" numbered in serialization order and placed first,
    /// then "$type", then the other keys; a second visit to the same object becomes {"$ref":"n"}.
    /// Only objects that carry "$id" take part. Value wrappers Newtonsoft writes without one
    /// ({"$valuetype":…}, {"$type":"System.Byte[]","$value":…}) are written as they are.
    /// </summary>
    public static object? ToNewtonsoft(object? root)
    {
        var seen = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        int next = 0;
        return Emit(root, seen, ref next);
    }

    private static object? Emit(object? x, Dictionary<object, int> seen, ref int next)
    {
        switch (x)
        {
            case JObj w when !w.ContainsKey("$id"):
                var plain = new JObj();
                foreach (var (k, v) in w) plain[k] = Emit(v, seen, ref next);
                return plain;
            case JObj d:
                if (seen.TryGetValue(d, out var id)) return new JObj { ["$ref"] = id.ToString() };
                id = ++next;
                seen[d] = id;
                var o = new JObj { ["$id"] = id.ToString() };
                if (d.ContainsKey("$type")) o["$type"] = d["$type"];
                foreach (var (k, v) in d)
                    if (k is not ("$id" or "$type" or "$ref")) o[k] = Emit(v, seen, ref next);
                return o;
            case List<object?> l:
                var a = new List<object?>(l.Count);
                foreach (var v in l) a.Add(Emit(v, seen, ref next));
                return a;
            default:
                return x;
        }
    }
}
