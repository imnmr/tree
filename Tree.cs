// AVL tree implementation with extra data for animations and rendering.
public class Tree<T> where T : IComparable
{
    public class Node(int id, T value)
    {
        public int   Id      = id;

        public T     Value   = value;
        public int   Height  = 0;
        public int   Balance = 0;
        public Node? Right   = null;
        public Node? Left    = null;

        public void Add(Node node)
        {
            ref Node? refNode = ref this.Left;
            if (node.Value.CompareTo(this.Value) > 0)
                refNode = ref this.Right;

            if (refNode != null)
                refNode.Add(node);
            else
                refNode = node;

            var leftHeight  = node.Left?.Height  ?? -1;
            var rightHeight = node.Right?.Height ?? -1;

            this.Height  = 1 + Math.Max(leftHeight, rightHeight);
            this.Balance = leftHeight - rightHeight;
        }
    }

    public Node? Root = null;

    public void Add(Node node)
    {
        if (this.Root == null)
            this.Root = node;
        else
            this.Root.Add(node);
    }

    public void Add(T value)
    {
        this.Add(new Node(value));
    }
}
