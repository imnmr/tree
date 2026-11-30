// Data model for the step-by-step visualisation.
//
// Every operation on the tree is recorded as a list of Steps. A Step is a complete, immutable
// snapshot of the tree plus "marks" (which node is highlighted and why) and a human-readable
// explanation. Because every step holds the whole tree, stepping forward/backward is just moving
// an index - no undo logic is needed, and the renderer animates between any two steps by node Id.

/// <summary>Why a node is highlighted in a step. The renderer maps each one to a colour.</summary>
public enum Mark
{
    None,
    Path,        // ancestor we walked through
    Current,     // node being examined right now
    Found,       // search target / "this is the node"
    New,         // node that was just inserted
    Doomed,      // node that is about to be removed
    Successor,   // in-order successor used to replace a deleted node
    Unbalanced,  // node whose balance factor left the -1..+1 range
    Rotate,      // node taking part in a rotation
    Updated,     // node whose height/balance was just recalculated
    Visited,     // already visited by a traversal
}

public readonly record struct NodeSnapshot(int Id, string Label, int Height, int Balance, int Left, int Right);

public class TreeSnapshot
{
    public int Root { get; }
    public IReadOnlyList<NodeSnapshot> Nodes { get; }
    public int Count => this.Nodes.Count;

    // Built lazily: thousands of snapshots are kept in memory but only the displayed one is ever queried.
    Dictionary<int, NodeSnapshot>? byIdCache;
    Dictionary<int, NodeSnapshot> byId
    {
        get
        {
            if (this.byIdCache == null)
            {
                this.byIdCache = new Dictionary<int, NodeSnapshot>(this.Nodes.Count);
                foreach (var n in this.Nodes)
                    this.byIdCache[n.Id] = n;
            }
            return this.byIdCache;
        }
    }

    public TreeSnapshot(int root, IReadOnlyList<NodeSnapshot> nodes)
    {
        this.Root  = root;
        this.Nodes = nodes;
    }

    public bool TryGet(int id, out NodeSnapshot node) => this.byId.TryGetValue(id, out node);

    /// <summary>Real height computed from the links (the Height stored in nodes can be intentionally
    /// stale in the middle of an operation, which is part of what is being visualised).</summary>
    public int TrueHeight()
    {
        int Walk(int id) => id < 0 || !this.byId.TryGetValue(id, out var n) ? -1 : 1 + Math.Max(Walk(n.Left), Walk(n.Right));
        return Walk(this.Root);
    }
}

public class Step(TreeSnapshot tree, string title, string detail, IReadOnlyDictionary<int, Mark> marks)
{
    public TreeSnapshot Tree   = tree;
    public string       Title  = title;
    public string       Detail = detail;
    public IReadOnlyDictionary<int, Mark> Marks = marks;

    public int          OpId;           // which Operation this step belongs to
}

public class Operation(int id, string name)
{
    public int    Id    = id;
    public string Name  = name;
    public int    First;                // index of the first step in Timeline.Steps
    public int    Count;
    public int    Last => this.First + this.Count - 1;
}

/// <summary>
/// The recorded history of everything the user did, plus the "playhead" (Index).
/// The live tree always sits at the END of the timeline; the playhead only decides what is shown.
/// </summary>
public class Timeline
{
    /// <summary>
    /// Each step is a full snapshot, so memory grows with (steps x tree size). The oldest operations are
    /// dropped once either limit is exceeded (the newest operation is always kept).
    /// </summary>
    public const int  MaxSteps         = 20000;
    public const long MaxSnapshotNodes = 2_500_000;   // roughly 100 MB

    public Tree<int>       Tree       { get; } = new();
    public List<Step>      Steps      { get; } = new();
    public List<Operation> Operations { get; } = new();
    public int             Index      { get; private set; }

    int nextOpId = 1;

    public Timeline() => this.ResetHistory();

    // ----- queries --------------------------------------------------------------------------

    public Step      Current                => this.Steps[this.Index];
    public bool      AtStart                => this.Index == 0;
    public bool      AtEnd                  => this.Index == this.Steps.Count - 1;
    public int       CurrentOperationIndex  => this.OperationIndexOf(this.Index);
    public Operation CurrentOperation       => this.Operations[this.CurrentOperationIndex];
    public bool      IsFirstStepOfOperation => this.Index == this.CurrentOperation.First;
    public bool      IsLastStepOfOperation  => this.Index == this.CurrentOperation.Last;

    public int OperationIndexOf(int stepIndex)
    {
        int lo = 0;
        int hi = this.Operations.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (this.Operations[mid].First <= stepIndex)
                lo = mid;
            else
                hi = mid - 1;
        }
        return lo;
    }

    // ----- recording ------------------------------------------------------------------------

    /// <summary>Forget the history but keep the tree as it is now.</summary>
    public void ResetHistory()
    {
        this.Steps.Clear();
        this.Operations.Clear();

        var op = new Operation(this.nextOpId, "Start") { First = 0, Count = 1 };
        this.nextOpId += 1;

        var detail = this.Tree.Count == 0
            ? "The tree is empty. Type a value on the left and press Insert to begin."
            : $"The tree currently holds {this.Tree.Count} values.";

        this.Steps.Add(new Step(this.Tree.Snapshot(), "Start", detail, new Dictionary<int, Mark>()) { OpId = op.Id });
        this.Operations.Add(op);
        this.Index = 0;
    }

    /// <summary>Run an operation and record every intermediate step it reports.</summary>
    public void Run(string name, Action<Tree<int>> action) => this.Record(name, action, silent: false);

    /// <summary>Run an operation but only record its final result (for big bulk changes).</summary>
    public void RunBulk(string name, Action<Tree<int>> action) => this.Record(name, action, silent: true);

    void Record(string name, Action<Tree<int>> action, bool silent)
    {
        var op = new Operation(this.nextOpId, name) { First = this.Steps.Count };
        this.nextOpId += 1;

        if (silent)
        {
            this.Tree.Recorder = null;
            action(this.Tree);
            this.Steps.Add(new Step(
                this.Tree.Snapshot(), name,
                $"Done. The tree now holds {this.Tree.Count} values. (Bulk operations only record their result, not every step.)",
                new Dictionary<int, Mark>()) { OpId = op.Id });
        }
        else
        {
            this.Tree.Recorder = s =>
            {
                s.OpId = op.Id;
                this.Steps.Add(s);
            };

            try
            {
                action(this.Tree);
            }
            finally
            {
                this.Tree.Recorder = null;
            }

            if (this.Steps.Count == op.First)
                this.Steps.Add(new Step(this.Tree.Snapshot(), name, "Nothing happened.", new Dictionary<int, Mark>()) { OpId = op.Id });
        }

        op.Count = this.Steps.Count - op.First;
        this.Operations.Add(op);
        this.Trim();
        this.Index = op.First;   // start watching the new operation from its first step
    }

    void Trim()
    {
        long nodes = 0;
        foreach (var st in this.Steps)
            nodes += st.Tree.Count;

        int dropSteps = 0;
        int dropOps   = 0;
        while ((this.Steps.Count - dropSteps > MaxSteps || nodes > MaxSnapshotNodes) && dropOps < this.Operations.Count - 1)
        {
            var op = this.Operations[dropOps];
            dropOps += 1;

            for (int i = op.First; i <= op.Last; ++i)
                nodes -= this.Steps[i].Tree.Count;
            dropSteps += op.Count;
        }

        if (dropOps == 0)
            return;

        this.Steps.RemoveRange(0, dropSteps);
        this.Operations.RemoveRange(0, dropOps);
        foreach (var o in this.Operations)
            o.First -= dropSteps;
    }

    // ----- navigation -----------------------------------------------------------------------

    public void Seek(int index) => this.Index = Math.Clamp(index, 0, this.Steps.Count - 1);

    public bool StepForward()
    {
        if (this.AtEnd)
            return false;

        this.Index += 1;
        return true;
    }

    public bool StepBack()
    {
        if (this.AtStart)
            return false;

        this.Index -= 1;
        return true;
    }

    public void JumpToOperation(int opIndex)
        => this.Index = this.Operations[Math.Clamp(opIndex, 0, this.Operations.Count - 1)].First;

    /// <summary>Like "previous track": go to the start of this operation, or of the previous one if already there.</summary>
    public void GoToOperationStart()
    {
        int oi = this.CurrentOperationIndex;
        if (this.Index > this.Operations[oi].First)
            this.Index = this.Operations[oi].First;
        else if (oi > 0)
            this.Index = this.Operations[oi - 1].First;
    }

    /// <summary>Go to the result of this operation, or of the next one if already there.</summary>
    public void GoToOperationEnd()
    {
        int oi = this.CurrentOperationIndex;
        if (this.Index < this.Operations[oi].Last)
            this.Index = this.Operations[oi].Last;
        else if (oi < this.Operations.Count - 1)
            this.Index = this.Operations[oi + 1].Last;
    }
}
