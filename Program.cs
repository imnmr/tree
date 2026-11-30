using Raylib_cs;
using ImGuiNET;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        Raylib.SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.Msaa4xHint | ConfigFlags.VSyncHint);
        Raylib.InitWindow(1440, 810, "AVL Tree Visualiser");
        Raylib.SetWindowMinSize(1100, 640);
        Raylib.SetExitKey(KeyboardKey.Null);

        Raygui.Setup(true);

        var app = new App();

        while (!Raylib.WindowShouldClose()) {
            Raylib.BeginDrawing();
            Raylib.ClearBackground(Theme.Background);

            Raygui.Begin();

            // The app builds the ImGui panels and draws the tree with raylib in the same frame.
            // ImGui is only rendered by Raygui.End(), so it ends up on top of the tree.
            app.Frame(Raylib.GetFrameTime());

            Raygui.End();

            Raylib.EndDrawing();
        }

        app.Unload();
        Raygui.Shutdown();
        Raylib.CloseWindow();
    }
}
