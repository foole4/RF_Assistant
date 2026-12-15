using System.Diagnostics;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;
if (args.Length > 0) return Run(args[0]);
while (true)
{
    Console.WriteLine("\nRF Assistant 0.1 | list / demo / selftest / exit");
    var command = Console.ReadLine();
    if (command is null || command == "exit") return 0;
    Run(command);
}
static int Run(string command)
{
    try
    {
        switch (command.Trim().ToLowerInvariant())
        {
            case "list":
                var count = 0;
                foreach (var p in Process.GetProcesses())
                {
                    using (p)
                    {
                        try
                        {
                            if (!p.ProcessName.Equals("RF_Online.bin", StringComparison.OrdinalIgnoreCase) &&
                                !p.ProcessName.Equals("RF_Online", StringComparison.OrdinalIgnoreCase)) continue;
                            Console.WriteLine($"PID={p.Id} HWND=0x{p.MainWindowHandle.ToInt64():X} {p.MainWindowTitle}");
                            count++;
                        }
                        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    }
                }
                Console.WriteLine($"Clients: {count}");
                return 0;
            case "demo":
                Console.WriteLine("SIMULATION ONLY — no game input");
                var player = new TestPlayer();
                var rng = new Random(42);
                for (var i = 0; i < 20; i++)
                {
                    char key = "WASD"[rng.Next(4)];
                    player.Move(key);
                    Console.WriteLine($"{key}: X={player.X}, Z={player.Z}");
                    Thread.Sleep(150);
                }
                return 0;
            case "selftest":
                var test = new TestPlayer();
                test.Move('W');
                if (test.Z != -1 || test.X != 0) throw new Exception("W failed");
                test.Move('A');
                if (test.X != -1) throw new Exception("A failed");
                test.Move('S'); test.Move('D');
                if (test.X != 0 || test.Z != 0) throw new Exception("Return failed");
                test.Move('?');
                if (test.X != 0 || test.Z != 0) throw new Exception("Unknown key failed");
                Console.WriteLine("4 checks passed");
                return 0;
            default: Console.WriteLine("Unknown command"); return 2;
        }
    }
    catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
}
sealed class TestPlayer
{
    public int X { get; private set; }
    public int Z { get; private set; }
    public void Move(char key)
    {
        switch (key)
        {
            case 'W': Z--; break;
            case 'S': Z++; break;
            case 'A': X--; break;
            case 'D': X++; break;
        }
    }
}
