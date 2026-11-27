namespace BirdsHunterInstaller;

/// <summary>Console painting, prompts and the download progress bar.</summary>
public static class Ui
{
    public static bool Interactive => !Console.IsOutputRedirected && !Console.IsInputRedirected;

    public static int Width
    {
        get
        {
            try { return Math.Max(40, Console.WindowWidth); }
            catch (IOException) { return 80; }
        }
    }

    public static void Headline(string text)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("  " + text);
        Console.ResetColor();
    }

    public static void Rule() => Console.WriteLine("  " + new string('-', 62));

    public static void Blank() => Console.WriteLine();

    public static void Dim(string text)
    {
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine("  " + text);
        Console.ResetColor();
    }

    public static void Info(string text) => Console.WriteLine("  " + text);

    public static void Ok(string text)
    {
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine("  + " + text);
        Console.ResetColor();
    }

    public static void Warn(string text)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine("  ! " + text);
        Console.ResetColor();
    }

    public static void Error(string text)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("  x " + text);
        Console.ResetColor();
    }

    public static void Step(string text)
    {
        Console.ForegroundColor = ConsoleColor.White;
        Console.Write("  > ");
        Console.ResetColor();
        Console.WriteLine(text);
    }

    public static bool Confirm(string question, bool defaultYes = true)
    {
        if (!Interactive) return defaultYes;
        Console.Write($"  {question} [{(defaultYes ? "Y/n" : "y/N")}]: ");
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return defaultYes; }
            if (char.ToLowerInvariant(key.KeyChar) == 'y') { Console.WriteLine("yes"); return true; }
            if (char.ToLowerInvariant(key.KeyChar) == 'n') { Console.WriteLine("no"); return false; }
            if (key.Key == ConsoleKey.Escape) { Console.WriteLine(); return false; }
        }
    }

    public static string? Prompt(string label, string? current = null)
    {
        if (!Interactive) return null;
        Console.Write($"  {label}{(current == null ? "" : $" [{current}]")}: ");
        var value = Console.ReadLine()?.Trim();
        return string.IsNullOrEmpty(value) ? current : value;
    }

    public static void Pause()
    {
        if (!Interactive) return;
        Console.Write("  press any key to continue");
        Console.ReadKey(intercept: true);
        Console.WriteLine();
    }

    public static void Line(string text)
    {
        if (!Interactive) return;
        Console.Write("\r" + text.PadRight(Width - 1));
    }

    public static void Menu(Dictionary<ConsoleKey, string> items)
    {
        foreach (var item in items)
        {
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write("  [");
            Console.ResetColor();
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write((char)item.Key);
            Console.ResetColor();
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.Write("] ");
            Console.ResetColor();
            Console.WriteLine(item.Value);
        }
    }
}

/// <summary>Single-line progress bar; falls back to plain lines when output is redirected.</summary>
public sealed class ProgressBar : IProgress<DownloadProgress>, IDisposable
{
    private readonly bool _live;
    private bool _drawn;
    private long _lastDrawTicks;

    public ProgressBar()
    {
        _live = Ui.Interactive;
        if (!_live) return;
        try { Console.CursorVisible = false; } catch (IOException) { }
    }

    public void Report(DownloadProgress value)
    {
        if (!_live)
        {
            if (value.Total > 0 && value.Received == value.Total)
                Console.WriteLine($"  downloaded {Fmt(value.Received)}");
            return;
        }

        var now = Environment.TickCount64;
        if (value.Received < value.Total && now - _lastDrawTicks < 80 && value.Received > 0) return;
        _lastDrawTicks = now;

        var width = 28;
        var ratio = value.Total > 0 ? Math.Clamp((double)value.Received / value.Total, 0, 1) : 0;
        var filled = (int)Math.Round(ratio * width);
        var bar = new string('#', filled) + new string('-', width - filled);

        var line = $"  [{bar}] {ratio * 100,3:0}%  {Fmt(value.Received)} / {(value.Total > 0 ? Fmt(value.Total) : "?")}  {Fmt((long)value.BytesPerSecond)}/s";
        Console.Write("\r" + line.PadRight(Console.WindowWidth - 1));
        _drawn = true;
        if (value.Total > 0 && value.Received == value.Total)
        {
            Console.WriteLine();
            _drawn = false;
        }
    }

    public void ClearLine()
    {
        if (_live && _drawn)
        {
            Console.Write("\r" + new string(' ', Math.Max(0, Console.WindowWidth - 1)) + "\r");
            _drawn = false;
        }
    }

    public void Dispose()
    {
        if (_live)
        {
            try { Console.CursorVisible = true; } catch (IOException) { }
        }
    }

    private static string Fmt(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024 / 1024:0.00} GB",
        >= 1024L * 1024 => $"{bytes / 1024.0 / 1024:0.0} MB",
        >= 1024 => $"{bytes / 1024.0:0.0} KB",
        _ => $"{bytes} B"
    };
}

public readonly record struct DownloadProgress(long Received, long Total, double BytesPerSecond);
