# tree

AVL tree visualisation slopware "written" in C#.

## Building

To build this program, you need to have the .NET 10.0 software development kit,
You can obtain the .NET 10.0 SDK from the [official website](https://dotnet.microsoft.com/en-us/download)
or from Visual Studio Installer program if you have it in your computer.

### Building using `dotnet` CLI tool

Clone this repository and run the following command:

    dotnet run

To build the program into an executable, run:

    dotnet build -c Release

The resulting program should be in `bin/Release/net10.0` under the name `Tree`
or `Tree.exe` depending on your operating system.

### Building using Microsoft Visual Studio

TODO

## License

Since the code is AI-generated, this program is released into the public domain
with no restrictions. See UNLICENSE for more details.

However, `Raygui.cs` is based on code from <https://github.com/raylib-extras/rlImGui-cs>
and remains subject to its original license and copyright notices. All credits
go to the original author(s).
