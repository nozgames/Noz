//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A KDL node: an optional type annotation, a name, arguments, properties (in file order; a
//  name given twice is kept twice and Prop returns the last, as KDL says the rightmost wins)
//  and an optional block of children. Children is null for a node without a block and empty for
//  `name {}`. InlineChildren: the block opened and closed on the node's own line, and the writer
//  keeps it there (`f 0 1 2 { t 0.2 0.5 0.8 }`). Line and Column are where the node's first
//  character is (1-based). Comments and blank lines are not kept yet; they would go on the node
//  as leading/trailing trivia.
//

namespace NoZ;

public readonly record struct KdlProperty(string Name, KdlValue Value);

public sealed class KdlNode
{
    public string Name { get; set; } = "";
    public string? Type { get; set; }
    public List<KdlValue> Args { get; } = [];
    public List<KdlProperty> Props { get; } = [];
    public List<KdlNode>? Children { get; set; }
    public bool InlineChildren { get; set; }
    public string File { get; set; } = "";
    public int Line { get; set; }
    public int Column { get; set; }

    public KdlNode() { }

    public KdlNode(string name, params KdlValue[] args)
    {
        Name = name;
        Args.AddRange(args);
    }

    public KdlException Error(string message) => new(File, Line, Column, message);

    // ---- building ----

    public KdlNode AddArg(KdlValue value)
    {
        Args.Add(value);
        return this;
    }

    public KdlNode AddArg(string value) => AddArg(KdlValue.FromString(value));
    public KdlNode AddArg(long value) => AddArg(KdlValue.FromNumber(value));

    public KdlNode SetProp(string name, KdlValue value)
    {
        for (var i = Props.Count - 1; i >= 0; i--)
        {
            if (Props[i].Name != name) continue;
            Props[i] = new KdlProperty(name, value);
            return this;
        }
        Props.Add(new KdlProperty(name, value));
        return this;
    }

    public KdlNode SetProp(string name, string value) => SetProp(name, KdlValue.FromString(value));

    public KdlNode AddChild(KdlNode child)
    {
        (Children ??= []).Add(child);
        return this;
    }

    // ---- reading ----

    public int ArgCount => Args.Count;

    public KdlValue Arg(int index) => index < Args.Count
        ? Args[index]
        : throw Error(Args.Count == 0
            ? $"`{Name}` needs a value after its name"
            : $"`{Name}` has {Args.Count} value{(Args.Count == 1 ? "" : "s")}, value {index + 1} is missing");

    public float GetFloat(int index) => Arg(index).AsFloat();
    public double GetDouble(int index) => Arg(index).AsDouble();
    public int GetInt(int index) => Arg(index).AsInt();
    public long GetLong(int index) => Arg(index).AsLong();
    public bool GetBool(int index) => Arg(index).AsBool();
    public string GetString(int index) => Arg(index).AsString();

    public KdlValue? Prop(string name)
    {
        for (var i = Props.Count - 1; i >= 0; i--)
            if (Props[i].Name == name)
                return Props[i].Value;
        return null;
    }

    public bool HasProp(string name) => Prop(name) != null;

    public float PropFloat(string name, float fallback) => Prop(name)?.AsFloat() ?? fallback;
    public int PropInt(string name, int fallback) => Prop(name)?.AsInt() ?? fallback;
    public bool PropBool(string name, bool fallback) => Prop(name)?.AsBool() ?? fallback;
    public string PropString(string name, string fallback) => Prop(name)?.AsString() ?? fallback;

    public KdlNode? Child(string name)
    {
        if (Children == null) return null;
        foreach (var child in Children)
            if (child.Name == name)
                return child;
        return null;
    }

    public IEnumerable<KdlNode> ChildrenNamed(string name)
    {
        if (Children == null) yield break;
        foreach (var child in Children)
            if (child.Name == name)
                yield return child;
    }

    public override string ToString() => KdlWriter.WriteNode(this);
}
