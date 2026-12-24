//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

internal struct DrawCommand : IComparable<DrawCommand>
{
    public long SortKey;
    // Render targets have an explicit submission order, independent of the
    // material/layer key. A four-bit signed key could only order seven passes.
    public byte PassOrder;
    public int IndexOffset;
    public int IndexCount;
    public ushort BatchState;
    public int InstanceCount;
    public int FirstInstance;

    public static readonly Comparison<DrawCommand> Comparison = Compare;

    private static int Compare(DrawCommand a, DrawCommand b)
    {
        var pass = a.PassOrder.CompareTo(b.PassOrder);
        return pass != 0 ? pass : a.SortKey.CompareTo(b.SortKey);
    }

    readonly int IComparable<DrawCommand>.CompareTo(DrawCommand x) => Compare(this, x);
}
