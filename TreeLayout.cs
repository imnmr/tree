using System.Numerics;

/// <summary>
/// Where every node of a snapshot sits in world space.
/// x = in-order position (so values read left to right in sorted order and nothing can ever overlap),
/// y = depth. Because x only depends on the in-order rank, a rotation changes very few positions,
/// which makes the animations easy to follow.
/// </summary>
public class TreeLayout
{
    public const float HSpacing = 64f;
    public const float VSpacing = 96f;

    public readonly Dictionary<int, Vector2> Pos    = new();
    public readonly Dictionary<int, int>     Parent = new();   // child id -> parent id
    public Vector2 Min;
    public Vector2 Max;

    public static TreeLayout Compute(TreeSnapshot snap)
    {
        var layout = new TreeLayout();
        if (snap.Root < 0)
            return layout;

        int column = 0;

        void Walk(int id, int depth, int parent)
        {
            if (id < 0 || !snap.TryGet(id, out var n))
                return;

            if (parent >= 0)
                layout.Parent[id] = parent;

            Walk(n.Left, depth + 1, id);

            layout.Pos[id] = new Vector2(column * HSpacing, depth * VSpacing);
            column += 1;

            Walk(n.Right, depth + 1, id);
        }

        Walk(snap.Root, 0, -1);

        layout.Min = new Vector2(float.MaxValue);
        layout.Max = new Vector2(float.MinValue);
        foreach (var p in layout.Pos.Values)
        {
            layout.Min = Vector2.Min(layout.Min, p);
            layout.Max = Vector2.Max(layout.Max, p);
        }

        return layout;
    }
}
