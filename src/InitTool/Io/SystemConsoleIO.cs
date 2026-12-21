namespace InitTool.Io;

public sealed class SystemConsoleIO : IConsoleIO
{
    public string Ask(string question, string? defaultValue = null)
    {
        Console.Write(defaultValue is null ? $"{question} " : $"{question} [{defaultValue}] ");
        var line = Console.ReadLine()?.Trim();
        return string.IsNullOrEmpty(line) ? defaultValue ?? "" : line;
    }

    public int Choose(string question, IReadOnlyList<string> options)
    {
        if (options.Count == 0) return -1;
        Console.WriteLine(question);
        for (var i = 0; i < options.Count; i++) Console.WriteLine($"  {i + 1}. {options[i]}");
        while (true)
        {
            Console.Write($"Chon 1-{options.Count}: ");
            var line = Console.ReadLine();
            if (line is null) return -1;
            if (int.TryParse(line.Trim(), out var n) && n >= 1 && n <= options.Count) return n - 1;
        }
    }

    public bool ConfirmCo(string question)
    {
        Console.Write($"{question} (go CO de dong y): ");
        return string.Equals(Console.ReadLine()?.Trim(), "CO", StringComparison.Ordinal);
    }

    public void Info(string text) => Console.WriteLine(text);

    public void Warn(string text)
    {
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine(text);
        Console.ForegroundColor = previous;
    }
}
