using System.Text;

if (!OperatingSystem.IsWindows())
    return Diffodil.Commands.Run(args);

// Names from a game can have any letters. Windows replaces those that are not in its old code page with question marks.
var usual = Console.OutputEncoding;
try
{
    Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    return Diffodil.Commands.Run(args);
}
finally
{
    // The setting belongs to the terminal and would stay.
    Console.OutputEncoding = usual;
}
