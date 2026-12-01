using System.Numerics;
using ImGuiNET;
using Raylib_cs;

/// <summary>
/// Glue between the Timeline (what happened), the TreeView (how it is drawn) and the ImGui panels
/// (how the user controls it).
/// </summary>
public class App
{
    // ----- layout ---------------------------------------------------------------------------
    private const float LeftW   = 330;
    private const float RightW  = 370;
    private const float BottomH = 104;
    private const float Gap     = 10;

    // ----- behaviour ------------------------------------------------------------------------
    private const float StepDelay         = 1.15f;   // seconds between steps while auto-playing at 1x
    private const int   BulkThreshold     = 40;      // inserting more values than this only records the result
    private const int   MaxTraversalNodes = 300;     // a traversal records one full snapshot per node

    const ImGuiWindowFlags PanelFlags = ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings;

    private static readonly Vector4 Accent  = new(0.45f, 0.72f, 1.00f, 1f);
    private static readonly Vector4 Dim     = new(0.60f, 0.65f, 0.76f, 1f);
    private static readonly Vector4 Warn    = new(1.00f, 0.50f, 0.45f, 1f);
    private static readonly Vector4 Good    = new(0.50f, 0.90f, 0.60f, 1f);
    private static readonly Vector4 Title   = new(1.00f, 0.86f, 0.42f, 1f);

    private record Example(string Name, int[] Values, string Hint);

    private static readonly Example[] Examples =
    {
        new("Right rotation  (30 20 10)",       new[] { 30, 20, 10 },                 "A straight line to the left. One right rotation fixes it."),
        new("Left rotation  (10 20 30)",        new[] { 10, 20, 30 },                 "A straight line to the right. One left rotation fixes it."),
        new("Left-right case  (30 10 20)",      new[] { 30, 10, 20 },                 "A zig-zag needs two rotations."),
        new("Right-left case  (10 30 20)",      new[] { 10, 30, 20 },                 "The mirror image of the left-right case."),
        new("Ascending 1..15",                  Enumerable.Range(1, 15).ToArray(),    "Sorted input is the worst case for a plain BST. Watch the AVL tree stay balanced."),
        new("Delete that needs a rotation",     new[] { 20, 10, 30, 5 },              "Now try deleting 30: the tree becomes unbalanced at 20."),
        new("Delete a node with two children",  new[] { 50, 30, 70, 20, 40, 60, 80 }, "Now try deleting 50 (the root) to see the in-order successor."),
    };

    private readonly Timeline timeline = new();
    private readonly TreeView view     = new();
    private readonly bool     ownsFont;

    private Step? shownStep;
    private bool  scrollToCurrent = true;

    private string valueText     = "";
    private string newValueText  = "";
    private string status        = "";
    private bool   statusIsError = false;
    private bool   focusValue    = true;
    private bool   focusNewValue = false;
    private int    randomCount   = 15;
    private int    contextValue  = 0;

    private bool  playing;
    private float playTimer;
    private float speed = 1f;

    private bool autoPlayNewOperations = true;
    private bool pauseAtOperationEnd   = true;
    private bool showHeights           = true;
    private bool showBalances          = true;
    private bool animate               = true;

    public App()
    {
        this.view.Font = LoadBestFont(out this.ownsFont);
        this.view.SetStep(this.timeline.Current);
        this.shownStep = this.timeline.Current;
    }

    public void Unload()
    {
        if (this.ownsFont)
            Raylib.UnloadFont(this.view.Font);
    }

    // =========================================================================================
    //  Frame
    // =========================================================================================

    public void Frame(float dt)
    {
        float w = Raylib.GetScreenWidth();
        float h = Raylib.GetScreenHeight();

        this.view.Canvas = new Rectangle(
            LeftW + 2 * Gap, 0,
            MathF.Max(100, w - LeftW - RightW - 4 * Gap),
            MathF.Max(100, h - BottomH - 2 * Gap));

        this.HandleShortcuts();

        this.LeftPanel(h);
        this.RightPanel(w, h);
        this.PlaybackBar(w, h);

        this.view.HandleInput(ImGui.GetIO().WantCaptureMouse);
        this.HandleCanvasClicks();
        this.NodeTooltip();

        this.AdvancePlayback(dt);

        // Show whatever step the playhead is on.
        var current = this.timeline.Current;
        if (!ReferenceEquals(this.shownStep, current))
        {
            this.view.SetStep(current);
            this.shownStep = current;
            this.scrollToCurrent = true;
        }

        if (this.view.SelectedId >= 0 && !current.Tree.TryGet(this.view.SelectedId, out _))
            this.view.SelectedId = -1;

        var op = this.timeline.CurrentOperation;
        this.view.Caption      = current.Title;
        this.view.SubCaption   = $"{op.Name}   -   step {this.timeline.Index - op.First + 1} of {op.Count}";
        this.view.Animate      = this.animate;
        this.view.Speed        = this.speed;
        this.view.ShowHeights  = this.showHeights;
        this.view.ShowBalances = this.showBalances;

        this.view.Update(dt);
        this.view.Draw();
    }

    // =========================================================================================
    //  Playback
    // =========================================================================================

    private void AdvancePlayback(float dt)
    {
        if (!this.playing)
            return;

        this.playTimer += dt * this.speed;
        if (this.playTimer < StepDelay)
            return;
        this.playTimer = 0;

        if (this.timeline.AtEnd || (this.pauseAtOperationEnd && this.timeline.IsLastStepOfOperation))
        {
            this.playing = false;
            return;
        }

        this.timeline.StepForward();
    }

    private void TogglePlay()
    {
        if (this.playing)
        {
            this.playing = false;
            return;
        }

        // Pressing play on the last step: continue into the next operation, or replay this one.
        if (this.pauseAtOperationEnd && this.timeline.IsLastStepOfOperation)
        {
            if (this.timeline.AtEnd)
                this.timeline.JumpToOperation(this.timeline.CurrentOperationIndex);
            else
                this.timeline.StepForward();
        }
        else if (this.timeline.AtEnd)
        {
            this.timeline.JumpToOperation(this.timeline.CurrentOperationIndex);
        }

        this.playing   = true;
        this.playTimer = 0;
    }

    private void Pause()              { this.playing = false; }
    private void StepForward()        { this.Pause(); this.timeline.StepForward(); }
    private void StepBack()           { this.Pause(); this.timeline.StepBack(); }
    private void GoToOperationStart() { this.Pause(); this.timeline.GoToOperationStart(); }
    private void GoToOperationEnd()   { this.Pause(); this.timeline.GoToOperationEnd(); }

    private void HandleShortcuts()
    {
        if (ImGui.GetIO().WantTextInput)
            return;

        static bool Pressed(KeyboardKey k) => Raylib.IsKeyPressed(k) || Raylib.IsKeyPressedRepeat(k);

        if (Pressed(KeyboardKey.Right))
            this.StepForward();

        if (Pressed(KeyboardKey.Left))
            this.StepBack();

        if (Raylib.IsKeyPressed(KeyboardKey.Space))
            this.TogglePlay();

        if (Raylib.IsKeyPressed(KeyboardKey.Home))
            this.GoToOperationStart();

        if (Raylib.IsKeyPressed(KeyboardKey.End))
            this.GoToOperationEnd();

        if (Raylib.IsKeyPressed(KeyboardKey.PageUp))
        {
            this.Pause();
            this.timeline.JumpToOperation(this.timeline.CurrentOperationIndex - 1);
        }

        if (Raylib.IsKeyPressed(KeyboardKey.PageDown))
        {
            this.Pause();
            this.timeline.JumpToOperation(this.timeline.CurrentOperationIndex + 1);
        }

        if (Raylib.IsKeyPressed(KeyboardKey.F))
            this.view.FitNow();

        if (Raylib.IsKeyPressed(KeyboardKey.Escape))
            this.view.SelectedId = -1;

        if (
            Raylib.IsKeyPressed(KeyboardKey.Delete) && this.view.SelectedId >= 0
            && this.timeline.Current.Tree.TryGet(this.view.SelectedId, out var n)
        )
        {
            this.valueText = n.Label;
            this.DoDelete();
        }
    }

    // =========================================================================================
    //  Operations
    // =========================================================================================

    private void StartOperation(string name, Action<Tree<int>> action, bool bulk = false)
    {
        if (bulk)
            this.timeline.RunBulk(name, action);
        else
            this.timeline.Run(name, action);

        this.scrollToCurrent = true;
        this.playTimer       = 0;
        this.playing         = this.autoPlayNewOperations && this.timeline.CurrentOperation.Count > 1;
        this.SetInfo("");
    }

    private void SetError(string text) { this.status = text; this.statusIsError = true; }
    private void SetInfo(string text)  { this.status = text; this.statusIsError = false; }

    private bool TryParseValues(out List<int> values)
    {
        values = new List<int>();
        foreach (var token in this.valueText.Split(new[] { ' ', ',', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(token, out int x))
            {
                this.SetError($"'{token}' is not a whole number.");
                return false;
            }
            values.Add(x);
        }

        if (values.Count == 0)
        {
            this.SetError("Enter a whole number first.");
            return false;
        }
        return true;
    }

    static string Describe(string verb, List<int> values)
        => values.Count <= 6
            ? $"{verb} {string.Join(", ", values)}"
            : $"{verb} {string.Join(", ", values.Take(5))}, ... ({values.Count} values)";

    private void DoInsert()
    {
        if (!this.TryParseValues(out var values))
            return;
        this.StartOperation(Describe("Insert", values), t => { foreach (var x in values) t.Add(x); }, values.Count > BulkThreshold);
        this.valueText = "";
        this.focusValue = true;
    }

    private void DoDelete()
    {
        if (!this.TryParseValues(out var values))
            return;
        this.StartOperation(Describe("Delete", values), t => { foreach (var x in values) t.Remove(x); }, values.Count > BulkThreshold);
        this.valueText = "";
        this.focusValue = true;
    }

    private void DoSearch()
    {
        if (!this.TryParseValues(out var values))
            return;
        this.StartOperation(Describe("Search", values), t => { foreach (var x in values) t.Search(x); }, false);
    }

    private void DoModify()
    {
        if (!int.TryParse(this.valueText.Trim(), out int oldValue))
        {
            this.SetError("Put the value you want to change (one whole number) in the box above.");
            return;
        }
        if (!int.TryParse(this.newValueText.Trim(), out int newValue))
        {
            this.SetError("The new value must be a whole number.");
            return;
        }

        this.StartOperation($"Modify {oldValue} -> {newValue}", t => t.Modify(oldValue, newValue));
        this.valueText = this.newValueText = "";
        this.view.SelectedId = -1;
    }

    private void DoTraverse(Tree<int>.Traversal kind, string name)
    {
        if (this.timeline.Tree.Count > MaxTraversalNodes)
        {
            this.SetError($"Traversal animations are limited to {MaxTraversalNodes} nodes (each step stores the whole tree).");
            return;
        }
        this.StartOperation($"{name} traversal", t => t.Traverse(kind));
    }

    private void DoRandom()
    {
        var rng      = Random.Shared;
        var existing = new HashSet<int>(this.timeline.Tree.InOrder().Select(n => n.Value));
        int max      = Math.Max(99, (existing.Count + this.randomCount) * 3);

        var values = new List<int>();
        for (int guard = 0; values.Count < this.randomCount && guard < 100000; ++guard)
        {
            int x = rng.Next(1, max + 1);
            if (existing.Add(x))
                values.Add(x);
        }

        this.StartOperation($"Insert {values.Count} random values", t => { foreach (var x in values) t.Add(x); }, values.Count > BulkThreshold);
    }

    private void DoClear() => this.StartOperation("Clear tree", t => t.Clear());

    private void LoadExample(Example ex)
    {
        this.StartOperation( $"Example: {ex.Name.Split("  ")[0]}", t => { t.Clear(); foreach (var x in ex.Values) t.Add(x); }, ex.Values.Length > BulkThreshold);
        this.SetInfo(ex.Hint);
        this.view.SelectedId = -1;
    }

    // =========================================================================================
    //  Canvas interaction (selection, context menu, tooltip)
    // =========================================================================================

    void HandleCanvasClicks()
    {
        if (this.view.ClickedId >= 0 && this.timeline.Current.Tree.TryGet(this.view.ClickedId, out var n))
        {
            this.view.SelectedId = this.view.ClickedId;
            this.valueText = n.Label;
            this.SetInfo($"Selected {n.Label}.");
        }
        else if (this.view.ClickedEmpty)
        {
            this.view.SelectedId = -1;
        }

        if (
            this.view.RightClickedId >= 0 && this.timeline.Current.Tree.TryGet(this.view.RightClickedId, out var r)
            && int.TryParse(r.Label, out this.contextValue)
        )
        {
            ImGui.OpenPopup("node_context");
        }

        if (ImGui.BeginPopup("node_context"))
        {
            ImGui.TextColored(Accent, $"Node {this.contextValue}");
            ImGui.Separator();
            if (ImGui.MenuItem("Search for it"))   { this.valueText = this.contextValue.ToString(); this.DoSearch(); }
            if (ImGui.MenuItem("Delete it"))       { this.valueText = this.contextValue.ToString(); this.DoDelete(); }
            if (ImGui.MenuItem("Modify it..."))    { this.valueText = this.contextValue.ToString(); this.newValueText = ""; this.focusNewValue = true; }
            ImGui.EndPopup();
        }
    }

    private void NodeTooltip()
    {
        int id = this.view.HoverId;
        if (id < 0 || ImGui.GetIO().WantCaptureMouse || !this.timeline.Current.Tree.TryGet(id, out var n))
            return;

        string Child(int c) => c >= 0 && this.timeline.Current.Tree.TryGet(c, out var cn) ? cn.Label : "none";

        ImGui.BeginTooltip();
        ImGui.TextColored(Accent, $"Value {n.Label}");
        ImGui.Text($"Height  {n.Height}");
        ImGui.Text($"Balance {(n.Balance > 0 ? "+" : "")}{n.Balance}");
        ImGui.Text($"Left    {Child(n.Left)}");
        ImGui.Text($"Right   {Child(n.Right)}");
        ImGui.TextColored(Dim, "Click to select, right-click for actions");
        ImGui.EndTooltip();
    }

    // =========================================================================================
    //  Panels
    // =========================================================================================

    private static void Section(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(Accent, title);
        ImGui.Separator();
    }

    private void LeftPanel(float h)
    {
        ImGui.SetNextWindowPos(new Vector2(Gap, Gap), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(LeftW, h - 2 * Gap), ImGuiCond.Always);
        ImGui.Begin("AVL Tree Visualiser", PanelFlags);

        var snap = this.timeline.Current.Tree;
        ImGui.TextColored(Dim, $"Nodes: {snap.Count}      Levels: {(snap.Count == 0 ? 0 : snap.TrueHeight() + 1)}");

        // ---- edit ---------------------------------------------------------------------------
        Section("Edit the tree");
        ImGui.Text("Value(s)  - separate several with spaces");
        ImGui.SetNextItemWidth(-1);
        if (this.focusValue)
        {
            ImGui.SetKeyboardFocusHere();
            this.focusValue = false;
        }
        if (ImGui.InputTextWithHint("##value", "e.g.  42   or   10 20 30", ref this.valueText, 128, ImGuiInputTextFlags.EnterReturnsTrue))
        {
            this.DoInsert();
            this.focusValue = true;
        }

        bool  hasValue = this.valueText.Trim().Length > 0;
        float spacing  = ImGui.GetStyle().ItemSpacing.X;
        float bw       = (ImGui.GetContentRegionAvail().X - 2 * spacing) / 3;

        ImGui.BeginDisabled(!hasValue);
        if (ImGui.Button("Insert", new Vector2(bw, 30)))
            this.DoInsert();
        Tip("Add the value(s). Press Enter in the box as a shortcut.");
        ImGui.SameLine();

        if (ImGui.Button("Delete", new Vector2(bw, 30)))
            this.DoDelete();
        Tip("Remove the value(s) and rebalance.");
        ImGui.SameLine();

        if (ImGui.Button("Search", new Vector2(bw, 30)))
            this.DoSearch();
        Tip("Show how the value is found (or not found).");
        ImGui.EndDisabled();

        ImGui.Spacing();
        ImGui.Text("Change the value above into:");

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - 84);
        if (this.focusNewValue)
        {
            ImGui.SetKeyboardFocusHere();
            this.focusNewValue = false;
        }

        bool enterNew = ImGui.InputTextWithHint("##newvalue", "new value", ref this.newValueText, 32, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        ImGui.BeginDisabled(!hasValue || this.newValueText.Trim().Length == 0);
        if (ImGui.Button("Modify", new Vector2(-1, 0)) || (enterNew && hasValue))
            this.DoModify();
        Tip("Edits in place if the order stays valid, otherwise deletes and re-inserts.");
        ImGui.EndDisabled();

        if (this.status.Length > 0)
        {
            ImGui.Spacing();
            ImGui.PushStyleColor(ImGuiCol.Text, this.statusIsError ? Warn : Good);
            ImGui.TextWrapped(this.status);
            ImGui.PopStyleColor();
        }

        // ---- quick tools --------------------------------------------------------------------
        Section("Quick tools");
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderInt("##random", ref this.randomCount, 1, 100, "%d random values");
        if (ImGui.Button("Insert random values", new Vector2(-1, 26)))
            this.DoRandom();
        Tip($"Up to {BulkThreshold} values record every step; more only record the result.");

        ImGui.Spacing();
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##examples", "Load an example..."))
        {
            foreach (var ex in Examples)
            {
                if (ImGui.Selectable(ex.Name))
                    this.LoadExample(ex);
            }
            ImGui.EndCombo();
        }

        ImGui.Spacing();
        float half = (ImGui.GetContentRegionAvail().X - spacing) / 2;
        if (ImGui.Button("Clear tree", new Vector2(half, 26)))
            this.DoClear();

        ImGui.SameLine();
        if (ImGui.Button("Forget history", new Vector2(half, 26)))
        {
            this.timeline.ResetHistory();
            this.playing = false;
            this.scrollToCurrent = true;
        }
        Tip("Keep the tree, but delete all recorded steps (frees memory).");

        // ---- traversals ---------------------------------------------------------------------
        Section("Traversals");
        if (ImGui.Button("In-order", new Vector2(half, 26)))
            this.DoTraverse(Tree<int>.Traversal.InOrder, "In-order");

        ImGui.SameLine();
        if (ImGui.Button("Pre-order", new Vector2(half, 26)))
            this.DoTraverse(Tree<int>.Traversal.PreOrder, "Pre-order");

        if (ImGui.Button("Post-order", new Vector2(half, 26)))
            this.DoTraverse(Tree<int>.Traversal.PostOrder, "Post-order");

        ImGui.SameLine();
        if (ImGui.Button("Level-order", new Vector2(half, 26)))
            this.DoTraverse(Tree<int>.Traversal.LevelOrder, "Level-order");

        // ---- options ------------------------------------------------------------------------
        Section("Options");
        ImGui.Checkbox("Auto-play new operations", ref this.autoPlayNewOperations);
        Tip("When off, a new operation waits on its first step so you can click through it yourself.");
        ImGui.Checkbox("Pause at the end of each operation", ref this.pauseAtOperationEnd);
        ImGui.Checkbox("Animate movement", ref this.animate);
        ImGui.Checkbox("Show heights", ref this.showHeights);
        ImGui.Checkbox("Show balance factors", ref this.showBalances);
        bool fit = this.view.AutoFit;
        if (ImGui.Checkbox("Auto-fit view", ref fit))
            this.view.AutoFit = fit;
        Tip("The camera follows the tree. Panning or zooming with the mouse turns this off.");

        // ---- help ---------------------------------------------------------------------------
        if (ImGui.CollapsingHeader("Controls"))
        {
            ImGui.BulletText("Left / Right: step back / forward");
            ImGui.BulletText("Space: play / pause");
            ImGui.BulletText("Home / End: start / end of operation");
            ImGui.BulletText("PgUp / PgDn: previous / next operation");
            ImGui.BulletText("Click a node: select it");
            ImGui.BulletText("Right-click a node: actions");
            ImGui.BulletText("Delete: remove the selected node");
            ImGui.BulletText("Drag: pan    Wheel: zoom    F: fit");
        }

        ImGui.End();
    }

    private void RightPanel(float w, float h)
    {
        ImGui.SetNextWindowPos(new Vector2(w - RightW - Gap, Gap), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(RightW, h - 2 * Gap), ImGuiCond.Always);
        ImGui.Begin("What is happening", PanelFlags);

        var op   = this.timeline.CurrentOperation;
        var step = this.timeline.Current;

        ImGui.TextColored(Accent, op.Name);
        ImGui.TextColored(Dim, $"Step {this.timeline.Index - op.First + 1} of {op.Count}");
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.PushStyleColor(ImGuiCol.Text, Title);
        ImGui.TextWrapped(step.Title);
        ImGui.PopStyleColor();
        ImGui.Spacing();
        ImGui.TextWrapped(step.Detail);

        float avail = ImGui.GetContentRegionAvail().Y;

        // ---- steps of this operation (click to jump) ----------------------------------------
        Section("Steps in this operation");
        if (ImGui.BeginChild("steps", new Vector2(0, MathF.Max(80, avail * 0.52f))))
        {
            for (int i = op.First; i <= op.Last; ++i)
            {
                bool selected = i == this.timeline.Index;
                if (ImGui.Selectable($"{i - op.First + 1}.  {this.timeline.Steps[i].Title}##step{i}", selected))
                {
                    this.Pause();
                    this.timeline.Seek(i);
                }
                if (selected && this.scrollToCurrent)
                    ImGui.SetScrollHereY(0.5f);
            }
        }
        ImGui.EndChild();

        // ---- history ----------------------------------------------------------------------------
        Section("History (click to jump)");
        if (ImGui.BeginChild("history", new Vector2(0, MathF.Max(60, ImGui.GetContentRegionAvail().Y))))
        {
            int current = this.timeline.CurrentOperationIndex;
            for (int i = this.timeline.Operations.Count - 1; i >= 0; --i)
            {
                var o = this.timeline.Operations[i];
                if (ImGui.Selectable($"{o.Id}.  {o.Name}  ({o.Count})##op{o.Id}", i == current))
                {
                    this.Pause();
                    this.timeline.JumpToOperation(i);
                }
            }
        }
        ImGui.EndChild();

        this.scrollToCurrent = false;
        ImGui.End();
    }

    private void PlaybackBar(float w, float h)
    {
        float x     = LeftW + 2 * Gap;
        float width = MathF.Max(100, w - LeftW - RightW - 4 * Gap);

        ImGui.SetNextWindowPos(new Vector2(x, h - BottomH - Gap), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new Vector2(width, BottomH), ImGuiCond.Always);
        ImGui.Begin("Playback", PanelFlags | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar);

        float spacing = ImGui.GetStyle().ItemSpacing.X;
        float bw      = (ImGui.GetContentRegionAvail().X - 4 * spacing) / 5;
        var   size    = new Vector2(bw, 32);

        ImGui.BeginDisabled(this.timeline.AtStart && this.timeline.IsFirstStepOfOperation);
        if (ImGui.Button("|<  Start", size))
            this.GoToOperationStart();
        Tip("Jump to the start of this operation (again: the previous one).  Home");
        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.BeginDisabled(this.timeline.AtStart);
        if (ImGui.Button("<  Back", size))
            this.StepBack();
        Tip("One step back.  Left arrow");
        ImGui.EndDisabled();

        ImGui.SameLine();
        string playLabel = this.playing ? "Pause" : (this.timeline.AtEnd && this.timeline.IsLastStepOfOperation ? "Replay" : "Play");
        if (ImGui.Button(playLabel, size))
            this.TogglePlay();
        Tip("Automatically step through the operation.  Space");

        ImGui.SameLine();
        ImGui.BeginDisabled(this.timeline.AtEnd);
        if (ImGui.Button("Next  >", size))
            this.StepForward();
        Tip("One step forward.  Right arrow");
        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.BeginDisabled(this.timeline.AtEnd && this.timeline.IsLastStepOfOperation);
        if (ImGui.Button("End  >|", size))
            this.GoToOperationEnd();
        Tip("Skip to the result of this operation.  End");
        ImGui.EndDisabled();

        // second row: scrubber + speed
        ImGui.Spacing();
        int total = this.timeline.Steps.Count;
        int shown = this.timeline.Index + 1;
        ImGui.BeginDisabled(total <= 1);
        ImGui.SetNextItemWidth(width * 0.60f);
        if (ImGui.SliderInt("##scrub", ref shown, 1, Math.Max(2, total), $"step %d / {total}"))
        {
            this.Pause();
            this.timeline.Seek(shown - 1);
        }
        Tip("Drag to scrub through the whole history.");
        ImGui.EndDisabled();

        ImGui.SameLine();
        ImGui.SetNextItemWidth(-1);
        ImGui.SliderFloat("##speed", ref this.speed, 0.25f, 4f, "speed %.2fx");
        Tip("Playback and animation speed.");

        ImGui.End();
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
    }

    // =========================================================================================
    //  Fonts
    // =========================================================================================

    /// <summary>
    /// Raylib's built-in font is tiny and looks blurry when scaled, so try to load a nicer one.
    /// Drop a "font.ttf" next to the executable to use your own.
    /// </summary>
    private static Font LoadBestFont(out bool owned)
    {
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "font.ttf"),
            @"C:\Windows\Fonts\segoeui.ttf",
            @"C:\Windows\Fonts\arial.ttf",
            "/System/Library/Fonts/Supplemental/Arial.ttf",
            "/Library/Fonts/Arial.ttf",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/TTF/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
            "/usr/share/fonts/noto/NotoSans-Regular.ttf",
        };

        foreach (var path in candidates)
        {
            if (!File.Exists(path))
                continue;

            var font = Raylib.LoadFontEx(path, 48, null!, 0);
            if (Raylib.IsFontValid(font))
            {
                Raylib.SetTextureFilter(font.Texture, TextureFilter.Bilinear);
                owned = true;
                return font;
            }
        }

        var fallback = Raylib.GetFontDefault();
        Raylib.SetTextureFilter(fallback.Texture, TextureFilter.Bilinear);
        owned = false;
        return fallback;
    }
}
