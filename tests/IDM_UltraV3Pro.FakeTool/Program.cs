using System.Text.Json;

if (args.Length == 0)
{
    Console.Error.WriteLine("A fake-tool command is required.");
    return 2;
}

switch (args[0])
{
    case "--version":
    case "version":
        Console.WriteLine("fake-tool 1.2.3");
        return 0;

    case "echo-args":
        Console.WriteLine(JsonSerializer.Serialize(args.Skip(1).ToArray()));
        return 0;

    case "flood":
        int lines = args.Length > 1 && int.TryParse(args[1], out int parsedLines)
            ? Math.Clamp(parsedLines, 1, 200_000)
            : 20_000;
        for (int index = 0; index < lines; index++)
        {
            Console.Out.WriteLine($"stdout-{index:D6}-{new string('o', 96)}");
            Console.Error.WriteLine($"stderr-{index:D6}-{new string('e', 96)}");
        }

        return 0;

    case "sleep":
        int milliseconds = args.Length > 1 && int.TryParse(args[1], out int parsedDelay)
            ? Math.Clamp(parsedDelay, 1, 60_000)
            : 1_000;
        await Task.Delay(milliseconds);
        Console.WriteLine("awake");
        return 0;

    case "exit":
        return args.Length > 1 && int.TryParse(args[1], out int exitCode) ? exitCode : 1;

    default:
        Console.Error.WriteLine($"Unknown fake-tool command: {args[0]}");
        return 3;
}
