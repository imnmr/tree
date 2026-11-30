using System.Numerics;
using Raylib_cs;

public static class Theme
{
    public static readonly Color Background = new(17, 20, 29, 255);
    public static readonly Color Grid       = new(255, 255, 255, 16);
    public static readonly Color Text       = new(236, 240, 250, 255);
    public static readonly Color TextDim    = new(140, 150, 175, 255);
    public static readonly Color Edge       = new(96, 108, 138, 255);
    public static readonly Color EdgeHi     = new(170, 200, 255, 255);

    static Vector4 Rgb(int r, int g, int b) => new(r, g, b, 255);

    /// <summary>Fill colour (0-255 per channel) used for each kind of highlight.</summary>
    public static Vector4 Fill(Mark m) => m switch
    {
        Mark.Path       => Rgb( 58,  98, 168),
        Mark.Current    => Rgb(245, 200,  66),
        Mark.Found      => Rgb( 84, 200, 120),
        Mark.New        => Rgb( 84, 200, 120),
        Mark.Doomed     => Rgb(226,  84,  84),
        Mark.Successor  => Rgb(176, 112, 236),
        Mark.Unbalanced => Rgb(232,  76,  76),
        Mark.Rotate     => Rgb(246, 148,  56),
        Mark.Updated    => Rgb( 62, 190, 222),
        Mark.Visited    => Rgb( 96, 150, 112),
        _               => Rgb( 62,  72,  98),
    };

    public static readonly (Mark Mark, string Label)[] Legend =
    {
        (Mark.None,       "Normal node"),
        (Mark.Path,       "On the path"),
        (Mark.Current,    "Being compared"),
        (Mark.Found,      "Found / new node"),
        (Mark.Updated,    "Height & balance recalculated"),
        (Mark.Unbalanced, "Unbalanced"),
        (Mark.Rotate,     "Rotating"),
        (Mark.Doomed,     "To be removed"),
        (Mark.Successor,  "In-order successor"),
        (Mark.Visited,    "Visited (traversal)"),
    };

    public static Color ToColor(Vector4 c, float alpha = 1f)
        => new((int)Math.Clamp(c.X, 0, 255), (int)Math.Clamp(c.Y, 0, 255), (int)Math.Clamp(c.Z, 0, 255), (int)Math.Clamp(c.W * alpha, 0, 255));

    public static Color TextOn(Vector4 fill, float alpha = 1f)
    {
        float lum = 0.299f * fill.X + 0.587f * fill.Y + 0.114f * fill.Z;
        return lum > 140 ? new Color(22, 26, 38, (int)(255 * alpha)) : new Color(246, 248, 255, (int)(255 * alpha));
    }
}

/// <summary>
/// Draws a Timeline step and animates between steps.
///
/// Instead of interpolating between two fixed snapshots, every node/edge simply eases toward the
/// target given by the current step (exponential smoothing). That makes the animation robust:
/// you can step forward, backward, scrub or jump at any moment and it never glitches, because it
/// always continues from wherever things currently are.
/// </summary>
public sealed class TreeView
{
    public const float Radius = 24f;

    sealed class NodeVis
    {
        public Vector2 Pos, Target;
        public float   Alpha, AlphaTarget = 1, Scale = 0.2f, ScaleTarget = 1;
        public Vector4 Fill, FillTarget;
        public Mark    Mark;
        public string  Label = "";
        public int     Height, Balance;
    }

    sealed class EdgeVis { public float Alpha, AlphaTarget = 1; public bool Highlight; }

    readonly Dictionary<int, NodeVis>         nodes = new();
    readonly Dictionary<(int, int), EdgeVis>  edges = new();   // (parent id, child id)

    Camera2D cam = new() { Zoom = 1f };
    Step?       step;
    TreeLayout? layout;

    // ----- settings & state the UI reads/writes ------------------------------------------------
    public Font      Font;
    public Rectangle Canvas;                 // area of the window that is NOT covered by panels
    public bool      AutoFit        = true;  // camera follows the tree until the user pans/zooms
    public bool      Animate        = true;
    public float     Speed          = 1f;
    public bool      ShowHeights    = true;
    public bool      ShowBalances   = true;
    public int       SelectedId     = -1;
    public int       HoverId        = -1;
    public string    Caption        = "";
    public string    SubCaption     = "";

    // ----- one-shot input events, consumed by the App each frame -------------------------------
    public int  ClickedId      = -1;         // node left-clicked this frame
    public bool ClickedEmpty;                // left-click on empty canvas
    public int  RightClickedId = -1;         // node right-clicked this frame

    bool    dragging;
    float   dragDistance;
    int     dragButton;

    // =========================================================================================
    //  Step changes
    // =========================================================================================

    public void SetStep(Step newStep)
    {
        this.step   = newStep;
        this.layout = TreeLayout.Compute(newStep.Tree);

        var live = new HashSet<int>();
        foreach (var n in newStep.Tree.Nodes)
        {
            live.Add(n.Id);
            var target = this.layout.Pos[n.Id];
            var mark   = newStep.Marks.TryGetValue(n.Id, out var m) ? m : Mark.None;

            if (!this.nodes.TryGetValue(n.Id, out var v))
            {
                // New nodes grow out of their parent so insertions look like they "hang off" the tree.
                var start = this.layout.Parent.TryGetValue(n.Id, out var p) && this.nodes.TryGetValue(p, out var pv) ? pv.Pos : target;
                v = new NodeVis { Pos = start, Alpha = 0, Scale = 0.2f, Fill = Theme.Fill(mark) };
                this.nodes[n.Id] = v;
            }

            v.Target      = target;
            v.AlphaTarget = 1;
            v.ScaleTarget = 1;
            v.Mark        = mark;
            v.FillTarget  = Theme.Fill(mark);
            v.Label       = n.Label;
            v.Height      = n.Height;
            v.Balance     = n.Balance;
        }

        // Nodes that are not part of this step shrink and fade away where they were.
        foreach (var (id, v) in this.nodes)
        {
            if (live.Contains(id)) continue;
            v.AlphaTarget = 0;
            v.ScaleTarget = 0.5f;
            v.FillTarget  = Theme.Fill(Mark.Doomed);
        }

        var liveEdges = new HashSet<(int, int)>();
        foreach (var n in newStep.Tree.Nodes)
        {
            if (n.Left  >= 0) liveEdges.Add((n.Id, n.Left));
            if (n.Right >= 0) liveEdges.Add((n.Id, n.Right));
        }

        foreach (var e in liveEdges)
        {
            if (!this.edges.TryGetValue(e, out var ev))
                this.edges[e] = ev = new EdgeVis { Alpha = 0 };
            ev.AlphaTarget = 1;
            ev.Highlight   = newStep.Marks.ContainsKey(e.Item1) && newStep.Marks.ContainsKey(e.Item2);
        }
        foreach (var (key, ev) in this.edges)
            if (!liveEdges.Contains(key))
                ev.AlphaTarget = 0;
    }

    // =========================================================================================
    //  Per-frame update
    // =========================================================================================

    public void Update(float dt)
    {
        dt = Math.Min(dt, 0.1f);   // don't jump after a long frame

        float move  = this.Animate ? 1 - MathF.Exp(-9f  * this.Speed * dt) : 1f;
        float color = this.Animate ? 1 - MathF.Exp(-14f * this.Speed * dt) : 1f;

        List<int>? dead = null;
        foreach (var (id, v) in this.nodes)
        {
            v.Pos   += (v.Target - v.Pos) * move;
            v.Alpha += (v.AlphaTarget - v.Alpha) * move;
            v.Scale += (v.ScaleTarget - v.Scale) * move;
            v.Fill  += (v.FillTarget - v.Fill) * color;

            if (v.AlphaTarget == 0 && v.Alpha < 0.01f)
                (dead ??= new()).Add(id);
        }
        if (dead != null)
            foreach (var id in dead)
                this.nodes.Remove(id);

        List<(int, int)>? deadEdges = null;
        foreach (var (key, e) in this.edges)
        {
            e.Alpha += (e.AlphaTarget - e.Alpha) * move;
            if ((e.AlphaTarget == 0 && e.Alpha < 0.01f) || !this.nodes.ContainsKey(key.Item1) || !this.nodes.ContainsKey(key.Item2))
                (deadEdges ??= new()).Add(key);
        }
        if (deadEdges != null)
            foreach (var key in deadEdges)
                this.edges.Remove(key);

        this.UpdateCamera(dt);
    }

    void UpdateCamera(float dt)
    {
        this.cam.Offset = new Vector2(this.Canvas.X + this.Canvas.Width / 2, this.Canvas.Y + this.Canvas.Height / 2);

        if (!this.AutoFit || this.layout == null || this.layout.Pos.Count == 0)
            return;

        const float margin = 70f;
        var   size   = this.layout.Max - this.layout.Min + new Vector2(2 * margin + 2 * Radius, 2 * margin + 2 * Radius + 40);
        float zoom   = MathF.Min(this.Canvas.Width / size.X, this.Canvas.Height / size.Y);
        zoom         = Math.Clamp(zoom, 0.12f, 1.1f);
        var   center = (this.layout.Min + this.layout.Max) / 2 + new Vector2(0, 14);

        float k = this.Animate ? 1 - MathF.Exp(-5f * dt) : 1f;
        this.cam.Zoom   += (zoom - this.cam.Zoom) * k;
        this.cam.Target += (center - this.cam.Target) * k;
    }

    public void FitNow() => this.AutoFit = true;

    // =========================================================================================
    //  Input: hover, click, pan, zoom
    // =========================================================================================

    public void HandleInput(bool mouseBlockedByUi)
    {
        this.ClickedId = this.RightClickedId = -1;
        this.ClickedEmpty = false;

        var  mouse    = Raylib.GetMousePosition();
        bool inCanvas = Raylib.CheckCollisionPointRec(mouse, this.Canvas) && !mouseBlockedByUi;
        var  world    = Raylib.GetScreenToWorld2D(mouse, this.cam);

        this.HoverId = inCanvas ? this.PickNode(world) : -1;

        if (inCanvas)
        {
            float wheel = Raylib.GetMouseWheelMove();
            if (wheel != 0)
            {
                this.AutoFit = false;
                var before = Raylib.GetScreenToWorld2D(mouse, this.cam);
                this.cam.Zoom = Math.Clamp(this.cam.Zoom * (1 + wheel * 0.12f), 0.08f, 4f);
                var after = Raylib.GetScreenToWorld2D(mouse, this.cam);
                this.cam.Target += before - after;       // keep the point under the cursor fixed
            }

            if (Raylib.IsMouseButtonPressed(MouseButton.Left) || Raylib.IsMouseButtonPressed(MouseButton.Middle))
            {
                this.dragging     = true;
                this.dragDistance = 0;
                this.dragButton   = Raylib.IsMouseButtonPressed(MouseButton.Left) ? 0 : 1;
            }

            if (Raylib.IsMouseButtonReleased(MouseButton.Right) && this.HoverId >= 0)
                this.RightClickedId = this.HoverId;
        }

        if (this.dragging)
        {
            bool down = this.dragButton == 0 ? Raylib.IsMouseButtonDown(MouseButton.Left) : Raylib.IsMouseButtonDown(MouseButton.Middle);
            if (!down)
            {
                this.dragging = false;
                if (this.dragButton == 0 && this.dragDistance < 5 && inCanvas)
                {
                    if (this.HoverId >= 0) this.ClickedId = this.HoverId;
                    else                   this.ClickedEmpty = true;
                }
            }
            else
            {
                var delta = Raylib.GetMouseDelta();
                this.dragDistance += delta.Length();
                if (this.dragDistance >= 5)
                {
                    this.cam.Target -= delta / this.cam.Zoom;
                    this.AutoFit = false;
                }
            }
        }
    }

    int PickNode(Vector2 world)
    {
        int   best = -1;
        float bestDist = float.MaxValue;
        foreach (var (id, v) in this.nodes)
        {
            if (v.AlphaTarget <= 0) continue;
            float d = Vector2.Distance(world, v.Pos);
            if (d <= Radius + 4 && d < bestDist) { best = id; bestDist = d; }
        }
        return best;
    }

    // =========================================================================================
    //  Drawing
    // =========================================================================================

    public void Draw()
    {
        Raylib.BeginScissorMode((int)this.Canvas.X, (int)this.Canvas.Y, (int)this.Canvas.Width, (int)this.Canvas.Height);

        Raylib.BeginMode2D(this.cam);
        this.DrawGrid();
        this.DrawEdges();
        this.DrawNodes();
        Raylib.EndMode2D();

        if (this.nodes.Count == 0)
        {
            this.TextCentered("The tree is empty", new Vector2(this.Canvas.X + this.Canvas.Width / 2, this.Canvas.Y + this.Canvas.Height / 2 - 14), 28, Theme.Text);
            this.TextCentered("Type a value on the left and press Insert - or pick an example.",
                new Vector2(this.Canvas.X + this.Canvas.Width / 2, this.Canvas.Y + this.Canvas.Height / 2 + 20), 17, Theme.TextDim);
        }

        this.DrawCaption();
        this.DrawLegend();

        Raylib.EndScissorMode();
    }

    void DrawGrid()
    {
        float spacing = 64f;
        while (spacing * this.cam.Zoom < 22f) spacing *= 2;

        var tl = Raylib.GetScreenToWorld2D(new Vector2(this.Canvas.X, this.Canvas.Y), this.cam);
        var br = Raylib.GetScreenToWorld2D(new Vector2(this.Canvas.X + this.Canvas.Width, this.Canvas.Y + this.Canvas.Height), this.cam);

        float r = 1.6f / this.cam.Zoom;
        for (float x = MathF.Floor(tl.X / spacing) * spacing; x <= br.X; x += spacing)
            for (float y = MathF.Floor(tl.Y / spacing) * spacing; y <= br.Y; y += spacing)
                Raylib.DrawCircleV(new Vector2(x, y), r, Theme.Grid);
    }

    void DrawEdges()
    {
        foreach (var (key, e) in this.edges)
        {
            if (!this.nodes.TryGetValue(key.Item1, out var a) || !this.nodes.TryGetValue(key.Item2, out var b))
                continue;

            float alpha = e.Alpha * MathF.Min(a.Alpha, b.Alpha);
            if (alpha < 0.02f) continue;

            var delta = b.Pos - a.Pos;
            float len = delta.Length();
            if (len < 1) continue;
            var dir = delta / len;

            var from = a.Pos + dir * (Radius * a.Scale);
            var to   = b.Pos - dir * (Radius * b.Scale);
            Raylib.DrawLineEx(from, to, e.Highlight ? 4f : 3f, Theme.ToColor(e.Highlight ? new Vector4(170, 200, 255, 255) : new Vector4(96, 108, 138, 255), alpha));
        }
    }

    void DrawNodes()
    {
        float time = (float)Raylib.GetTime();

        // Fading-out nodes go underneath the live ones.
        foreach (var (id, v) in this.nodes) if (v.AlphaTarget == 0) this.DrawNode(id, v, time);
        foreach (var (id, v) in this.nodes) if (v.AlphaTarget != 0) this.DrawNode(id, v, time);
    }

    void DrawNode(int id, NodeVis v, float time)
    {
        float r = Radius * v.Scale;
        if (r < 1f || v.Alpha < 0.02f) return;

        var fill   = Theme.ToColor(v.Fill, v.Alpha);
        var border = Theme.ToColor(v.Fill * 1.35f + new Vector4(0, 0, 0, 0), v.Alpha);
        border.A   = (byte)(255 * v.Alpha);

        // soft shadow
        Raylib.DrawCircleV(v.Pos + new Vector2(0, 4), r + 1, new Color(0, 0, 0, (int)(70 * v.Alpha)));

        // glow for anything highlighted (pulses gently for the node being examined)
        if (v.Mark != Mark.None && v.AlphaTarget > 0)
        {
            float pulse = v.Mark == Mark.Current ? 1 + 0.18f * MathF.Sin(time * 7f) : 1f;
            Raylib.DrawCircleV(v.Pos, (r + 9) * pulse, Theme.ToColor(v.Fill, 0.22f * v.Alpha));
        }

        Raylib.DrawCircleV(v.Pos, r, fill);
        Raylib.DrawRing(v.Pos, MathF.Max(0, r - 2.5f), r, 0, 360, 48, border);

        if (id == this.SelectedId)
            Raylib.DrawRing(v.Pos, r + 5, r + 7.5f, 0, 360, 48, new Color(255, 255, 255, (int)(230 * v.Alpha)));
        else if (id == this.HoverId)
            Raylib.DrawRing(v.Pos, r + 5, r + 7f, 0, 360, 48, new Color(255, 255, 255, (int)(110 * v.Alpha)));

        // label, shrunk if it does not fit
        float fontSize = 22f;
        float width    = this.Measure(v.Label, fontSize).X;
        float maxWidth = r * 1.7f;
        if (width > maxWidth) fontSize *= maxWidth / width;
        this.TextCentered(v.Label, v.Pos, fontSize * v.Scale, Theme.TextOn(v.Fill, v.Alpha));

        if (v.Scale < 0.6f || v.AlphaTarget == 0)
            return;

        // height badge (top right)
        if (this.ShowHeights)
        {
            var bp = v.Pos + new Vector2(r * 0.82f, -r * 0.82f);
            Raylib.DrawCircleV(bp, 10.5f, new Color(14, 17, 26, (int)(235 * v.Alpha)));
            Raylib.DrawRing(bp, 9f, 10.5f, 0, 360, 24, new Color(120, 135, 175, (int)(255 * v.Alpha)));
            this.TextCentered(v.Height.ToString(), bp, 13f, new Color(190, 205, 240, (int)(255 * v.Alpha)));
        }

        // balance factor pill (below)
        if (this.ShowBalances)
        {
            int ab = Math.Abs(v.Balance);
            var pill = ab == 0 ? new Vector4(70, 170, 110, 255) : ab == 1 ? new Vector4(214, 176, 64, 255) : new Vector4(228, 72, 72, 255);
            string text = v.Balance > 0 ? $"+{v.Balance}" : v.Balance.ToString();
            var rect = new Rectangle(v.Pos.X - 17, v.Pos.Y + r + 6, 34, 18);
            Raylib.DrawRectangleRounded(rect, 0.6f, 8, Theme.ToColor(pill, v.Alpha));
            this.TextCentered(text, new Vector2(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), 14f, Theme.TextOn(pill, v.Alpha));
        }
    }

    void DrawCaption()
    {
        if (this.Caption.Length == 0) return;
        float cx = this.Canvas.X + this.Canvas.Width / 2;
        this.TextCentered(this.Caption, new Vector2(cx, this.Canvas.Y + 30), 26, Theme.Text);
        if (this.SubCaption.Length > 0)
            this.TextCentered(this.SubCaption, new Vector2(cx, this.Canvas.Y + 56), 16, Theme.TextDim);
    }

    void DrawLegend()
    {
        const float size = 15f, chip = 12f, gap = 18f;
        float maxW = this.Canvas.Width - 28;

        // lay entries out left-to-right, wrapping into rows
        var placed = new List<(Mark Mark, string Label, float X, int Row)>();
        float x = 0; int row = 0;
        foreach (var (mark, label) in Theme.Legend)
        {
            float w = chip + 6 + this.Measure(label, size).X;
            if (x > 0 && x + w > maxW) { x = 0; row++; }
            placed.Add((mark, label, x, row));
            x += w + gap;
        }

        float rowH = 22f;
        float y0   = this.Canvas.Y + this.Canvas.Height - 14 - (row + 1) * rowH;
        float x0   = this.Canvas.X + 14;

        foreach (var (mark, label, px, prow) in placed)
        {
            float cy = y0 + prow * rowH + rowH / 2;
            Raylib.DrawCircleV(new Vector2(x0 + px + chip / 2, cy), chip / 2, Theme.ToColor(Theme.Fill(mark)));
            var textSize = this.Measure(label, size);
            Raylib.DrawTextEx(this.Font, label, new Vector2(MathF.Round(x0 + px + chip + 6), MathF.Round(cy - textSize.Y / 2)), size, 1, Theme.TextDim);
        }

        if (this.ShowHeights || this.ShowBalances)
        {
            string hint = (this.ShowHeights ? "Top-right badge = height.  " : "") +
                          (this.ShowBalances ? "Pill below = balance (left height - right height); must stay between -1 and +1." : "");
            var hs = this.Measure(hint, 14);
            Raylib.DrawTextEx(this.Font, hint, new Vector2(x0, MathF.Round(y0 - hs.Y - 8)), 14, 1, new Color(110, 120, 146, 255));
        }
    }

    // ----- text helpers --------------------------------------------------------------------------

    Vector2 Measure(string text, float size) => Raylib.MeasureTextEx(this.Font, text, size, 1);

    void TextCentered(string text, Vector2 center, float size, Color color)
    {
        if (size < 1) return;
        var m = this.Measure(text, size);
        Raylib.DrawTextEx(this.Font, text, new Vector2(MathF.Round(center.X - m.X / 2), MathF.Round(center.Y - m.Y / 2)), size, 1, color);
    }

    // ----- picking helper for tooltips ------------------------------------------------------------

    public bool IsNodeVisible(int id) => this.nodes.TryGetValue(id, out var v) && v.AlphaTarget > 0;
}
