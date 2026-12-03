using System.Globalization;
using LinuXperience.Core.Bench;
using LinuXperience.Core.Power;
using LinuXperience.Core.Resources;
using LinuXperience.Core.Settings;
using LinuXperience.Platform.Windows;

namespace LinuXperience.BatteryBench;

/// <summary>
/// Neutral battery recorder. The SAME tool records both conditions, so its own (tiny) cost is identical in both.
/// It wakes once per interval, reads the battery level, appends one line to a file, and sleeps again.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { PrintHelp(); return 0; }
        switch (args[0].ToLowerInvariant())
        {
            case "record": return Record(args.Skip(1).ToArray());
            case "report": return Report(args.Skip(1).ToArray());
            case "resources": return Resources(args.Skip(1).ToArray());
            default:
                Console.Error.WriteLine("Unknown command: " + args[0]);
                PrintHelp();
                return 1;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("LinuXperience.BatteryBench - measure real battery drain, with and without LinuXperience");
        Console.WriteLine();
        Console.WriteLine("  record --condition baseline|linuxperience [--minutes 60] [--interval 60] [--out FILE]");
        Console.WriteLine("  report [FOLDER]");
        Console.WriteLine("  resources record --condition baseline|linuxperience [--minutes 5] [--interval 5] [--out FILE]");
        Console.WriteLine("  resources report [FOLDER]");
        Console.WriteLine();
        Console.WriteLine(BenchReport.HowToMeasure());
        Console.WriteLine();
        Console.WriteLine(ResourceReport.HowToMeasure());
    }

    private static string? Option(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    private static int Record(string[] args)
    {
        var condition = Option(args, "--condition")?.ToLowerInvariant();
        if (!BenchCondition.IsValid(condition))
        {
            Console.Error.WriteLine("--condition must be 'baseline' or 'linuxperience'.");
            return 1;
        }
        if (!int.TryParse(Option(args, "--minutes") ?? "60", NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes is < 20 or > 600)
        {
            Console.Error.WriteLine("--minutes must be between 20 and 600 (shorter runs cannot measure a rate reliably).");
            return 1;
        }
        if (!int.TryParse(Option(args, "--interval") ?? "60", NumberStyles.None, CultureInfo.InvariantCulture, out var interval) || interval is < 10 or > 300)
        {
            Console.Error.WriteLine("--interval must be between 10 and 300 seconds.");
            return 1;
        }

        var source = new WindowsPowerSource();
        var first = source.Read();
        if (!first.Known || !first.HasBattery || first.BatteryPercent is null)
        {
            Console.Error.WriteLine("No readable battery was found. This tool needs a laptop or tablet.");
            return 2;
        }
        if (!first.OnBattery)
        {
            Console.Error.WriteLine("The PC is plugged in. Unplug it first; a run on AC power measures nothing.");
            return 2;
        }

        var path = Option(args, "--out");
        if (string.IsNullOrWhiteSpace(path))
        {
            var dir = AppPaths.ForCurrentUser().BenchDir;
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, $"bench-{condition}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        }
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        }

        File.WriteAllText(path, BenchCsv.Header(condition!));
        Console.WriteLine($"Recording '{condition}' for {minutes} min (one reading every {interval} s) to:");
        Console.WriteLine("  " + path);
        Console.WriteLine("Keep the PC unplugged and leave it alone. Press Ctrl+C to stop early (a short run will be marked unusable).");

        var end = DateTimeOffset.UtcNow.AddMinutes(minutes);
        var count = 0;
        while (true)
        {
            var now = DateTimeOffset.UtcNow;
            var p = source.Read();
            if (p.Known && p.HasBattery && p.BatteryPercent is int pct)
            {
                var onAc = !p.OnBattery;
                File.AppendAllText(path, BenchCsv.Row(new BenchSample(now, pct, onAc)));
                count++;
                if (count % 5 == 1) Console.WriteLine($"  {DateTime.Now:HH:mm:ss}  {pct}%");
                if (onAc)
                {
                    Console.Error.WriteLine("AC power was connected. Stopping: this run cannot be used.");
                    return 3;
                }
            }
            if (now >= end) break;
            Thread.Sleep(TimeSpan.FromSeconds(interval));
        }
        Console.WriteLine($"Done. {count} readings saved. Run 'report' to see the result.");
        return 0;
    }

    private static int Report(string[] args)
    {
        var dir = args.Length > 0 ? args[0] : AppPaths.ForCurrentUser().BenchDir;
        Console.WriteLine(BenchFolder.LoadReport(dir));
        return 0;
    }

    private static int Resources(string[] args)
    {
        if (args.Length == 0) { PrintHelp(); return 1; }
        var rest = args.Skip(1).ToArray();
        if (args[0].Equals("report", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine(ResourceReport.LoadReport(rest.Length > 0 ? rest[0] : AppPaths.ForCurrentUser().BenchDir));
            return 0;
        }
        if (!args[0].Equals("record", StringComparison.OrdinalIgnoreCase)) { PrintHelp(); return 1; }

        var condition = Option(rest, "--condition")?.ToLowerInvariant();
        if (condition != "baseline" && condition != "linuxperience") { Console.Error.WriteLine("--condition must be 'baseline' or 'linuxperience'."); return 1; }
        if (!int.TryParse(Option(rest, "--minutes") ?? "5", NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes is < 1 or > 120)
        { Console.Error.WriteLine("--minutes must be between 1 and 120."); return 1; }
        if (!int.TryParse(Option(rest, "--interval") ?? "5", NumberStyles.None, CultureInfo.InvariantCulture, out var interval) || interval is < 2 or > 60)
        { Console.Error.WriteLine("--interval must be between 2 and 60 seconds."); return 1; }

        var sampler = new WindowsResourceSampler("LinuXperience");
        var running = sampler.AppIsRunning();
        if (condition == "linuxperience" && !running) Console.Error.WriteLine("Note: LinuXperience.exe is not running, so its own columns will be zero.");
        if (condition == "baseline" && running) Console.Error.WriteLine("Note: LinuXperience.exe is running. A baseline should be recorded with it closed and Windows restored.");

        var path = Option(rest, "--out");
        if (string.IsNullOrWhiteSpace(path))
        {
            var dir = AppPaths.ForCurrentUser().BenchDir;
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, $"res-{condition}-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        }
        else Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        File.WriteAllText(path, ResourceCsv.Header(condition));
        Console.WriteLine($"Recording '{condition}' for {minutes} min (one reading every {interval} s) to:\n  {path}\nLeave the PC idle with the same apps open in both runs.");
        sampler.Read();   // starting point: CPU needs two readings
        var end = DateTimeOffset.UtcNow.AddMinutes(minutes);
        var count = 0;
        while (DateTimeOffset.UtcNow < end)
        {
            Thread.Sleep(TimeSpan.FromSeconds(interval));
            var sample = sampler.Read();
            if (sample is null) continue;
            File.AppendAllText(path, ResourceCsv.Row(sample));
            count++;
        }
        Console.WriteLine($"Done. {count} readings saved. Run 'resources report' to see the result.");
        return 0;
    }
}
