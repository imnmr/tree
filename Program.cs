using Raylib_cs;
using ImGuiNET;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        // var tree = new Tree<int>();
        // tree.Add(6);
        // tree.Add(4);
        // tree.Add(8);
        // tree.Add(2);
        // tree.Add(1);
        // tree.Add(7);

        // void Print(Tree<int>.Node? node, int level = 0) {
        //     if (node == null)
        //         return;

        //     for (var i = 0; i < level; ++i)
        //         Console.Write("    ");
        //     Console.WriteLine(node.Value);

        //     Print(node.Left, level + 1);
        //     Print(node.Right, level + 1);
        // }

        Raylib.InitWindow(1440, 810, "Tree");
        Raygui.Setup(true);

        while (!Raylib.WindowShouldClose()) {
            Raylib.BeginDrawing();
            Raylib.ClearBackground(Color.Black);

            Raygui.Begin();

            ImGui.Text("Hello, world!");

            Raygui.End();

            Raylib.EndDrawing();
        }

        Raygui.Shutdown();
        Raylib.CloseWindow();
    }
}
