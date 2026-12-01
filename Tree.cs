// AVL tree implementation with extra data for animations and rendering.
//
// Heights: a missing child has height -1, a leaf has height 0.
// Balance: height(left) - height(right). A valid AVL node has a balance of -1, 0 or +1.
//
// Every mutating operation reports its intermediate states through `Recorder` (when it is set).
// Each report is a Step: a snapshot of the tree, the highlighted nodes, and an explanation.
// Operations are written iteratively with an explicit path of ancestors so that the tree is
// always in a consistent state whenever a step is emitted (rotations are re-attached to their
// parent immediately).
public class Tree<T> where T : IComparable
{
    public class Node(int id, T value)
    {
        public int    Id      = id;
        public T      Value   = value;
        public string Label   = value?.ToString() ?? "null";   // cached text, shared by every snapshot
        public int    Height  = 0;
        public int    Balance = 0;
        public Node?  Right   = null;
        public Node?  Left    = null;

        public void SetValue(T newValue)
        {
            this.Value = newValue;
            this.Label = newValue?.ToString() ?? "null";
        }

        public void UpdateHeight()
        {
            var leftHeight  = this.Left?.Height  ?? -1;
            var rightHeight = this.Right?.Height ?? -1;

            this.Height  = 1 + Math.Max(leftHeight, rightHeight);
            this.Balance = leftHeight - rightHeight;
        }
    }

    public enum Traversal
    {
        InOrder,
        PreOrder,
        PostOrder,
        LevelOrder,
    }

    public Node? Root = null;
    public int   Count { get; private set; }

    /// <summary>When set, every logical step of an operation is reported here.</summary>
    public Action<Step>? Recorder;

    int nextId = 0;   // ids are never reused, so the renderer can track a node across the whole history

    // =========================================================================================
    //  Public operations
    // =========================================================================================

    /// <summary>Insert a value. Returns false if it was already present.</summary>
    public bool Add(T value)
    {
        string v = Fmt(value);

        if (this.Root == null)
        {
            this.Root = new Node(this.nextId, value);
            this.nextId += 1;
            this.Count  += 1;

            this.Emit($"Insert {v}", $"The tree is empty, so {v} becomes the root.", Marks(null, (this.Root, Mark.New)));
            return true;
        }

        var path = new List<Node>();   // ancestors of the node we are looking at
        var cur  = this.Root;

        while (true)
        {
            int cmp   = value.CompareTo(cur.Value);
            var marks = PathMarks(path);

            if (cmp == 0)
            {
                marks[cur.Id] = Mark.Found;
                this.Emit("Duplicate value", $"{v} is already in the tree and this tree does not store duplicates. Nothing changes.", marks);
                return false;
            }

            marks[cur.Id] = Mark.Current;
            path.Add(cur);

            bool   goLeft = cmp < 0;
            var    next   = goLeft ? cur.Left : cur.Right;
            string side   = goLeft ? "left" : "right";

            string text = $"{v} is {(goLeft ? "smaller" : "larger")} than {V(cur)}, so it belongs in the {side} subtree. ";
            text += next == null
                ? $"The {side} child is empty - this is where {v} goes."
                : $"Move down to the {side} child.";
            this.Emit($"Compare {v} with {V(cur)}", text, marks);

            if (next == null)
            {
                var node = new Node(this.nextId, value);
                this.nextId += 1;

                if (goLeft)
                    cur.Left = node;
                else
                    cur.Right = node;

                this.Count += 1;

                var m = PathMarks(path);
                m[node.Id] = Mark.New;
                this.Emit(
                    $"Attach {v}",
                    $"{v} is now the {side} child of {V(cur)}. The heights and balance factors above it may be out of date, "
                    + "so we walk back up towards the root and check every ancestor.", m);
                break;
            }

            cur = next;
        }

        this.Retrace(path);
        return true;
    }

    /// <summary>Delete a value. Returns false if it was not in the tree.</summary>
    public bool Remove(T value)
    {
        var path = new List<Node>();
        var node = this.FindWithSteps(value, path);
        if (node == null)
            return false;

        this.RemoveNode(node, path);
        return true;
    }

    /// <summary>Search for a value, reporting each comparison.</summary>
    public bool Search(T value) => this.FindWithSteps(value, new List<Node>()) != null;

    /// <summary>Silent lookup (no steps).</summary>
    public bool Contains(T value)
    {
        var cur = this.Root;
        while (cur != null)
        {
            int cmp = value.CompareTo(cur.Value);
            if (cmp == 0)
                return true;
            cur = cmp < 0 ? cur.Left : cur.Right;
        }
        return false;
    }

    /// <summary>
    /// Change a value. If the new value still fits between the old value's in-order neighbours the node is
    /// edited in place; otherwise the old value is deleted and the new one inserted (which may rebalance).
    /// </summary>
    public bool Modify(T oldValue, T newValue)
    {
        string o = Fmt(oldValue);
        string n = Fmt(newValue);

        var path = new List<Node>();
        var node = this.FindWithSteps(oldValue, path);
        if (node == null)
            return false;

        if (oldValue.CompareTo(newValue) == 0)
        {
            this.Emit("Nothing to change", $"The new value {n} is the same as the old one.", Marks(path, (node, Mark.Found)));
            return false;
        }

        if (this.Contains(newValue))
        {
            this.Emit("Cannot modify", $"{n} is already in the tree, and this tree does not store duplicates.", Marks(path, (node, Mark.Found)));
            return false;
        }

        // In-order neighbours of the node being modified.
        Node? before = null;
        Node? after  = null;
        bool  seen   = false;
        foreach (var x in this.InOrder())
        {
            if (ReferenceEquals(x, node))
            {
                seen = true;
                continue;
            }

            if (!seen)
                before = x;
            else
            {
                after = x;
                break;
            }
        }

        bool fits =
            (before == null || newValue.CompareTo(before.Value) > 0)
            && (after  == null || newValue.CompareTo(after.Value)  < 0);

        string neighbours = $"{(before == null ? "nothing" : V(before))} and {(after == null ? "nothing" : V(after))}";

        if (fits)
        {
            this.Emit(
                "The new value fits in place",
                $"{n} still lies between {neighbours}, the in-order neighbours of {o}. The ordering stays valid, " +
                "so the node can be edited in place - no restructuring is needed.", Marks(path, (node, Mark.Found)));

            node.SetValue(newValue);
            this.Emit($"Changed {o} to {n}", "Only the value changed. Heights and balance factors are untouched.", Marks(path, (node, Mark.Updated)));
            return true;
        }

        this.Emit(
            "The new value does not fit",
            $"{n} does not lie between {neighbours}, so putting it in {o}'s place would break the ordering. " +
            $"Instead we delete {o} and insert {n} where it belongs.", Marks(path, (node, Mark.Doomed)));

        this.RemoveNode(node, path);
        this.Add(newValue);
        return true;
    }

    public void Clear()
    {
        int n = this.Count;
        this.Root  = null;
        this.Count = 0;
        this.Emit("Clear the tree", n == 0 ? "The tree was already empty." : $"All {n} nodes were removed.", new Dictionary<int, Mark>());
    }

    /// <summary>Walk the tree and report each visited node, together with the output so far.</summary>
    public void Traverse(Traversal kind)
    {
        if (this.Root == null)
        {
            this.Emit("Tree is empty", "There is nothing to traverse.", new Dictionary<int, Mark>());
            return;
        }

        var order = new List<Node>();
        void In(Node? n)   { if (n == null) return; In(n.Left);  order.Add(n); In(n.Right); }
        void Pre(Node? n)  { if (n == null) return; order.Add(n); Pre(n.Left); Pre(n.Right); }
        void Post(Node? n) { if (n == null) return; Post(n.Left); Post(n.Right); order.Add(n); }

        string name, how;
        switch (kind)
        {
            case Traversal.InOrder:
                In(this.Root);
                name = "In-order";
                how = "Left subtree, then the node, then the right subtree. For a search tree this visits the values in sorted order.";
                break;
            case Traversal.PreOrder:
                Pre(this.Root);
                name = "Pre-order";
                how = "The node first, then its left subtree, then its right subtree.";
                break;
            case Traversal.PostOrder:
                Post(this.Root);
                name = "Post-order";
                how = "Left subtree, then right subtree, then the node itself.";
                break;
            default:
                var q = new Queue<Node>();
                q.Enqueue(this.Root);
                while (q.Count > 0)
                {
                    var n = q.Dequeue();
                    order.Add(n);
                    if (n.Left  != null) q.Enqueue(n.Left);
                    if (n.Right != null) q.Enqueue(n.Right);
                }
                name = "Level-order";
                how = "Level by level from the top, left to right (breadth-first).";
                break;
        }

        this.Emit($"{name} traversal", how, new Dictionary<int, Mark>());

        for (int i = 0; i < order.Count; ++i)
        {
            var marks = new Dictionary<int, Mark>();
            for (int j = 0; j < i; ++j)
                marks[order[j].Id] = Mark.Visited;
            marks[order[i].Id] = Mark.Current;

            this.Emit($"Visit {V(order[i])}", "Output so far: " + string.Join(", ", order.Take(i + 1).Select(V)), marks);
        }

        var all = new Dictionary<int, Mark>();
        foreach (var n in order)
            all[n.Id] = Mark.Visited;

        this.Emit($"{name} complete", "Result: " + string.Join(", ", order.Select(V)), all);
    }

    // =========================================================================================
    //  Helpers for tests, UI and rendering
    // =========================================================================================

    public IEnumerable<Node> InOrder()
    {
        var stack = new Stack<Node>();
        var cur   = this.Root;
        while (cur != null || stack.Count > 0)
        {
            while (cur != null)
            {
                stack.Push(cur);
                cur = cur.Left;
            }

            cur = stack.Pop();
            yield return cur;
            cur = cur.Right;
        }
    }

    /// <summary>Snapshot of the tree as it is right now (used for every step).</summary>
    public TreeSnapshot Snapshot()
    {
        var list = new List<NodeSnapshot>(this.Count);
        void Walk(Node? n)
        {
            if (n == null)
                return;
            list.Add(new NodeSnapshot(n.Id, n.Label, n.Height, n.Balance, n.Left?.Id ?? -1, n.Right?.Id ?? -1));
            Walk(n.Left);
            Walk(n.Right);
        }
        Walk(this.Root);
        return new TreeSnapshot(this.Root?.Id ?? -1, list);
    }

    /// <summary>Checks the BST ordering, stored heights/balances and the AVL property.</summary>
    public bool Validate(out string error)
    {
        error = "";
        string err = "";

        int Check(Node? n, T? lo, T? hi, bool hasLo, bool hasHi)
        {
            if (n == null)
                return -1;

            if (hasLo && n.Value.CompareTo(lo) <= 0)
                err = $"{V(n)} violates ordering";
            if (hasHi && n.Value.CompareTo(hi) >= 0)
                err = $"{V(n)} violates ordering";

            int l = Check(n.Left,  lo, n.Value, hasLo, true);
            int r = Check(n.Right, n.Value, hi, true, hasHi);

            if (n.Height != 1 + Math.Max(l, r))
                err = $"{V(n)} has a stale height";
            if (n.Balance != l - r)
                err = $"{V(n)} has a stale balance";
            if (Math.Abs(l - r) > 1)
                err = $"{V(n)} is unbalanced";

            return 1 + Math.Max(l, r);
        }

        Check(this.Root, default, default, false, false);
        error = err;
        return err.Length == 0;
    }

    // =========================================================================================
    //  Internals: searching
    // =========================================================================================

    /// <summary>Descends towards a value, emitting a step per comparison. `path` receives the ancestors of the result.</summary>
    private Node? FindWithSteps(T value, List<Node> path)
    {
        string v   = Fmt(value);
        var    cur = this.Root;

        if (cur == null)
        {
            this.Emit("Tree is empty", $"There is nothing to find: the tree is empty.", new Dictionary<int, Mark>());
            return null;
        }

        while (cur != null)
        {
            int cmp   = value.CompareTo(cur.Value);
            var marks = PathMarks(path);

            if (cmp == 0)
            {
                marks[cur.Id] = Mark.Found;
                this.Emit($"Found {v}", $"{v} equals {V(cur)} - this is the node we were looking for.", marks);
                return cur;
            }

            marks[cur.Id] = Mark.Current;
            path.Add(cur);

            bool   goLeft = cmp < 0;
            string side   = goLeft ? "left" : "right";
            var    next   = goLeft ? cur.Left : cur.Right;

            string text = $"{v} is {(goLeft ? "smaller" : "larger")} than {V(cur)}, so it can only be in the {side} subtree.";
            if (next == null)
                text += $" But there is no {side} child.";
            this.Emit($"Compare {v} with {V(cur)}", text, marks);

            cur = next;
        }

        this.Emit($"{v} not found", $"We ran off the bottom of the tree, so {v} is not stored here.", PathMarks(path));
        return null;
    }

    // =========================================================================================
    //  Internals: deletion
    // =========================================================================================

    /// <summary>Removes a node whose ancestors are `path`, then rebalances.</summary>
    private void RemoveNode(Node node, List<Node> path)
    {
        string v      = V(node);
        var    parent = path.Count > 0 ? path[^1] : null;

        if (node.Left == null && node.Right == null) // no children
        {
            this.Emit($"Remove {v}", $"{v} is a leaf (it has no children), so it can simply be cut off.", Marks(path, (node, Mark.Doomed)));

            Replace(parent, node, null);
            this.Count -= 1;

            if (parent == null)
            {
                this.Emit($"{v} removed", "The tree is now empty.", new Dictionary<int, Mark>());
                return;
            }

            this.Emit($"{v} removed", $"Now we walk back up from {V(parent)} and fix heights and balance factors.", PathMarks(path));
            this.Retrace(path);
        }
        else if (node.Left == null || node.Right == null) // one child
        {
            var    child = (node.Left ?? node.Right)!;
            string side  = node.Left != null ? "left" : "right";

            this.Emit(
                $"Remove {v}",
                $"{v} has only a {side} child, {V(child)}. We splice {v} out and let {V(child)} take its place.",
                Marks(path, (node, Mark.Doomed), (child, Mark.Current)));

            Replace(parent, node, child);
            this.Count -= 1;

            this.Emit(
                $"{v} removed",
                $"{V(child)} now hangs directly below {(parent == null ? "the top of the tree" : V(parent))}." +
                (parent == null ? "" : " Now we walk back up and fix heights and balance factors."),
                Marks(path, (child, Mark.Current)));

            if (path.Count > 0)
                this.Retrace(path);

            return;
        }
        else // two children: replace with the in-order successor
        {
            this.Emit(
                $"{v} has two children",
                $"We cannot just cut {v} out. Instead we replace it with its in-order successor: the smallest value in its right subtree. "
                + "That value is always larger than everything on the left and smaller than everything else on the right.",
                Marks(path, (node, Mark.Doomed)));

            var chain = new List<Node>();    // right child of `node` ... parent of the successor
            var s     = node.Right!;
        
            this.Emit(
                $"Go to the right child {V(s)}",
                "The successor is the leftmost node of the right subtree. Start at the right child.",
                Marks(path, (node, Mark.Doomed), (s, Mark.Current)));

            while (s.Left != null)
            {
                chain.Add(s);
                s = s.Left;
            
                this.Emit(
                    $"Keep going left: {V(s)}",
                    "Going left always leads to smaller values, so keep going until there is no left child.",
                    Marks(path, (node, Mark.Doomed), (s, Mark.Current)));
            }

            this.Emit(
                $"Successor is {V(s)}",
                $"{V(s)} has no left child, so it is the smallest value larger than {v}.",
                Marks(path, (node, Mark.Doomed), (s, Mark.Successor)));

            // Re-link the actual successor node into the removed node's place (so it visibly moves).
            if (chain.Count == 0)
            {
                s.Left = node.Left;                  // s was node.Right
            }
            else
            {
                var sp  = chain[^1];
                sp.Left = s.Right;                  // successor's right child fills the gap
                s.Left  = node.Left;
                s.Right = node.Right;
            }

            s.Height  = node.Height;                 // inherits the old node's (possibly stale) numbers until retraced
            s.Balance = node.Balance;
            Replace(parent, node, s);
            this.Count -= 1;

            var retrace = new List<Node>(path) { s };
            retrace.AddRange(chain);

            this.Emit(
                $"Replace {v} with {V(s)}",
                $"{V(s)} moves up into the place of {v}, which is gone."
                + (chain.Count > 0 ? $" Its old right child moves up to fill the gap it left behind." : "")
                + " Now we walk back up from the lowest changed node and fix heights and balance factors.",
                Marks(path, (s, Mark.Successor)));

            this.Retrace(retrace);
        }
    }

    // =========================================================================================
    //  Internals: rebalancing
    // =========================================================================================

    /// <summary>Walks from the changed node up to the root, updating heights and rotating where needed.</summary>
    private void Retrace(List<Node> path)
    {
        for (int i = path.Count - 1; i >= 0; --i)
        {
            var node   = path[i];
            var parent = i > 0 ? path[i - 1] : null;
            var above  = path.GetRange(0, i);

            int oldHeight = node.Height;
            int lh = node.Left?.Height  ?? -1;
            int rh = node.Right?.Height ?? -1;
            node.UpdateHeight();

            string text = $"height = 1 + max({lh}, {rh}) = {node.Height}.  balance = {lh} - {rh} = {Signed(node.Balance)}. ";
            text += Math.Abs(node.Balance) > 1
                ? "That is outside the allowed range of -1 to +1: this node is unbalanced!"
                : "That is inside the allowed range of -1 to +1, so no rotation is needed.";
            this.Emit($"Update {V(node)}", text, Marks(above, (node, Mark.Updated)));

            var top = node;
            if (Math.Abs(node.Balance) > 1)
                top = this.Rebalance(node, parent, above);

            // If this subtree is as tall as it was before the operation, nothing above can change.
            if (i > 0 && top.Height == oldHeight)
            {
                this.Emit(
                    "Nothing more to fix",
                    $"The subtree rooted at {V(top)} has the same height as before ({oldHeight}), " +
                    "so none of its ancestors are affected. We can stop early.",
                    Marks(above, (top, Mark.Updated)));
                return;
            }
        }

        this.Emit("Done", "We reached the root. Every node is balanced again.", new Dictionary<int, Mark>());
    }

    /// <summary>Fixes an unbalanced node with one or two rotations. Returns the new root of that subtree.</summary>
    private Node Rebalance(Node node, Node? parent, List<Node> above)
    {
        bool leftHeavy = node.Balance > 0;
        var  child     = (leftHeavy ? node.Left : node.Right)!;
        bool zigzag    = leftHeavy ? child.Balance < 0 : child.Balance > 0;

        string heavy = leftHeavy ? "left" : "right";
        string dir   = leftHeavy ? "right" : "left";    // rotation applied to `node`
        string opp   = leftHeavy ? "left" : "right";    // first rotation of a zig-zag, applied to `child`
        string kind  = (leftHeavy ? "Left" : "Right") + "-" + (leftHeavy != zigzag ? "Left" : "Right");

        var m = Marks(above, (node, Mark.Unbalanced), (child, Mark.Rotate));
        if (zigzag)
        {
            var grand = (leftHeavy ? child.Right : child.Left)!;
            m[grand.Id] = Mark.Rotate;
        }

        string why =
            $"{V(node)} has balance {Signed(node.Balance)}: its {heavy} subtree is two levels taller than the other side. "
            + $"Its {heavy} child {V(child)} has balance {Signed(child.Balance)}, so this is the {kind} case. ";
        string fix = zigzag
            ? $"The extra height is on the inside, so a single rotation would not help. First rotate {opp} around {V(child)}, then rotate {dir} around {V(node)}."
            : $"One {dir} rotation around {V(node)} fixes it."
                + (child.Balance == 0 ? " (A balance of 0 on the child can only happen after a deletion; a single rotation still works.)" : "");
        this.Emit($"{V(node)} is unbalanced ({kind} case)", why + fix, m);

        Node top;
        if (zigzag)
        {
            var g = leftHeavy ? RotateLeft(child, node) : RotateRight(child, node);   // re-attaches under `node`
            node.UpdateHeight();
            this.Emit(
                $"Rotate {opp} around {V(child)}",
                $"{V(g)} moves up above {V(child)}. The zig-zag has become a straight line: the simple {(leftHeavy ? "Left-Left" : "Right-Right")} case.",
                Marks(above, (node, Mark.Unbalanced), (g, Mark.Rotate), (child, Mark.Rotate)));

            top = leftHeavy ? RotateRight(node, parent) : RotateLeft(node, parent);
            this.Emit(
                $"Rotate {dir} around {V(node)}",
                $"{V(top)} moves up to the top of this subtree, with {V(child)} and {V(node)} as its children. "
                + $"Balance of {V(top)} is now {Signed(top.Balance)}, balance of {V(node)} is {Signed(node.Balance)}, balance of {V(child)} is {Signed(child.Balance)}.",
                Marks(above, (top, Mark.Rotate), (node, Mark.Rotate), (child, Mark.Rotate)));
        }
        else
        {
            top = leftHeavy ? RotateRight(node, parent) : RotateLeft(node, parent);
            string inner = leftHeavy ? "right" : "left";
            this.Emit(
                $"Rotate {dir} around {V(node)}",
                $"{V(top)} moves up and {V(node)} becomes its {dir} child. "
                + $"{V(top)}'s old {inner} subtree is handed over to {V(node)}. "
                + $"Balance of {V(top)} is now {Signed(top.Balance)}, balance of {V(node)} is {Signed(node.Balance)}.",
                Marks(above, (top, Mark.Rotate), (node, Mark.Rotate)));
        }

        return top;
    }

    private Node RotateRight(Node node, Node? parent)
    {
        var pivot   = node.Left!;
        node.Left   = pivot.Right;
        pivot.Right = node;

        this.Replace(parent, node, pivot);
        node.UpdateHeight();
        pivot.UpdateHeight();
        return pivot;
    }

    private Node RotateLeft(Node node, Node? parent)
    {
        var pivot  = node.Right!;
        node.Right = pivot.Left;
        pivot.Left = node;

        this.Replace(parent, node, pivot);
        node.UpdateHeight();
        pivot.UpdateHeight();
        return pivot;
    }

    /// <summary>Makes `parent` (or the root, when null) point to `replacement` instead of `old`.</summary>
    private void Replace(Node? parent, Node old, Node? replacement)
    {
        if (parent == null)
            this.Root = replacement;
        else if (parent.Left == old)
            parent.Left = replacement;
        else
            parent.Right = replacement;
    }

    // =========================================================================================
    //  Internals: step emission
    // =========================================================================================

    private void Emit(string title, string detail, Dictionary<int, Mark> marks)
    {
        this.Recorder?.Invoke(new Step(this.Snapshot(), title, detail, marks));
    }

    private static string Fmt(T value)  => value?.ToString() ?? "null";
    private static string V(Node n)     => Fmt(n.Value);
    private static string Signed(int b) => b > 0 ? $"+{b}" : b.ToString();

    private static Dictionary<int, Mark> PathMarks(IEnumerable<Node> path)
    {
        var d = new Dictionary<int, Mark>();
        foreach (var n in path)
            d[n.Id] = Mark.Path;
        return d;
    }

    private static Dictionary<int, Mark> Marks(IEnumerable<Node>? path, params (Node Node, Mark Mark)[] marks)
    {
        var d = path == null ? new Dictionary<int, Mark>() : PathMarks(path);
        foreach (var (n, m) in marks)
            d[n.Id] = m;
        return d;
    }
}
