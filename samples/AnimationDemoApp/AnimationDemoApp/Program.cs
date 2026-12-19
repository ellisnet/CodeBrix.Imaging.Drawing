using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AnimationDemoApp.Demo;
using AnimationDemoApp.Hosting;

namespace AnimationDemoApp;

/// <summary>
/// A tour of the CodeBrix.Imaging.Drawing animation features, scene by scene, drawn with CodeBrix.Imaging.Drawing
/// and shown side by side with the same scenes drawn through CodeBrix.Imaging.Drawing.NoSkia (and, on request,
/// CodeBrix.Imaging.Drawing.GraphicsCore). 1280x720.
/// <code>
/// dotnet run                                   # live, in a window: Skia | NoSkia side by side (Tab switches view)
/// dotnet run -- --stills 2,10,20               # frames at those times -> Output/stills (one per painter, plus a
///                                              #   side-by-side "compare" image)
/// dotnet run -- --scene text,fade              # only those scenes (any of the above), on their own timeline
/// dotnet run -- --list                         # the scenes, with their times
/// dotnet run -- --sequence 3,5,12             # numbered frames from 3 s to 5 s at 12 per second -> Output/sequence
/// dotnet run -- --stills 2 --out FOLDER         # stills or a sequence into another folder
/// dotnet run -- --engine skia                  # any of the above with chosen painters: a comma-separated list of
///                                              #   skia, noskia and graphicscore (the default is skia,noskia)
/// dotnet run -- --engine skia,noskia,graphicscore   # all three side by side (live, stills and sequences)
/// </code>
/// THE THREE PAINTERS: <c>skia</c> is this application's own drawing, with CodeBrix.Imaging.Drawing. <c>noskia</c>
/// is the same scene code built against the completely managed package, and <c>graphicscore</c> the same scene code
/// built against CodeBrix.Imaging.Drawing.GraphicsCore (Linux x64): one application cannot reference two of the
/// packages, so each runs as a program of its own (the AnimationDemoApp.NoSkia and AnimationDemoApp.GraphicsCore
/// projects) that this one starts and asks for frames - see <see cref="ProcessPainter" />. The GraphicsCore program
/// also has a live mode of its own, drawing straight onto the GPU (see its Program.cs). The scenes are listed in
/// Shared/Demo/SceneCatalog.cs.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        List<IFramePainter> painters = new List<IFramePainter>();
        try
        {
            Dictionary<string, string> options = Parse(args);
            options.TryGetValue("scene", out string scenes);
            using SceneCatalog catalog = new SceneCatalog(scenes);
            if (options.ContainsKey("list")) return List(catalog);

            string[] engines = (options.TryGetValue("engine", out string chosen) ? chosen.ToLowerInvariant() : "skia,noskia")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (engines.Length == 0 || engines.Distinct().Count() != engines.Length || engines.Any(e => e is not ("skia" or "noskia" or "graphicscore")))
            {
                throw new ArgumentException("--engine takes a comma-separated list of skia, noskia and graphicscore (the default is skia,noskia).");
            }

            foreach (string engine in engines)
            {
                Console.WriteLine("Starting the " + engine + " painter ...");
                painters.Add(engine switch
                {
                    "noskia" => new ProcessPainter("noskia", "AnimationDemoApp.NoSkia.dll", scenes),
                    "graphicscore" => new ProcessPainter("graphicscore", "AnimationDemoApp.GraphicsCore.dll", scenes),
                    _ => new DemoFramePainter("skia", scenes),
                });
            }

            string output = options.TryGetValue("out", out string chosenFolder) && chosenFolder.Length > 0 ? chosenFolder : OutputFolder();
            if (options.TryGetValue("stills", out string times)) return Stills(painters, times, output);
            if (options.TryGetValue("sequence", out string range)) return Sequence(painters, range, output);
            return LiveWindow.Run(painters, catalog);
        }
        catch (Exception e) when (e is ArgumentException or FormatException or IOException or InvalidOperationException)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
        finally
        {
            for (int i = painters.Count - 1; i >= 0; i--) painters[i].Dispose();
        }
    }

    private static int List(SceneCatalog catalog)
    {
        for (int i = 0; i < catalog.Scenes.Count; i++)
        {
            DemoScene scene = catalog.Scenes[i];
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,6:0.0} s  {1,-12} {2} ({3:0.0} s) - {4}",
                catalog.StartOf(i), scene.Name, scene.Title, scene.DurationSeconds, scene.Description));
        }

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,6:0.0} s  end", catalog.TotalSeconds));
        return 0;
    }

    private static int Stills(List<IFramePainter> painters, string times, string output)
    {
        const int W = DemoFrame.Width;
        const int H = DemoFrame.Height;
        string folder = Path.Combine(output, "stills");
        byte[] frame = new byte[DemoFrame.Bytes];
        byte[] both = painters.Count > 1 ? new byte[painters.Count * DemoFrame.Bytes] : null;
        foreach (string item in times.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            double seconds = double.Parse(item, CultureInfo.InvariantCulture);
            string stamp = seconds.ToString("000.000", CultureInfo.InvariantCulture) + "s.png";
            foreach (IFramePainter painter in painters) painter.Prepare(seconds);
            for (int p = 0; p < painters.Count; p++)
            {
                painters[p].RenderFrame(seconds, frame);
                string path = Path.Combine(folder, "frame-" + painters[p].Name + "-" + stamp);
                FrameFiles.SaveRgba(frame, W, H, path);
                Console.WriteLine(path);
                if (both == null) continue;
                for (int y = 0; y < H; y++)
                {
                    frame.AsSpan(y * W * 4, W * 4).CopyTo(both.AsSpan(((y * painters.Count) + p) * W * 4, W * 4));
                }
            }

            if (both == null) continue;
            string compare = Path.Combine(folder, "compare-" + stamp);
            FrameFiles.SaveRgba(both, painters.Count * W, H, compare);
            Console.WriteLine(compare);
        }

        return 0;
    }

    //Numbered frames between two times (both included) at a frame rate, one file per painter and frame:
    //  sequence/frame-<painter>-0000.png, -0001.png, ... - for judging motion without a window
    private static int Sequence(List<IFramePainter> painters, string range, string output)
    {
        string[] parts = range.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 3) throw new ArgumentException("--sequence takes start,end,fps (seconds, seconds, frames per second).");
        double start = double.Parse(parts[0], CultureInfo.InvariantCulture);
        double end = double.Parse(parts[1], CultureInfo.InvariantCulture);
        double fps = double.Parse(parts[2], CultureInfo.InvariantCulture);
        if (!(fps > 0) || end < start) throw new ArgumentException("--sequence needs end >= start and a positive frame rate.");
        string folder = Path.Combine(output, "sequence");
        byte[] frame = new byte[DemoFrame.Bytes];
        int count = (int)Math.Floor(((end - start) * fps) + 1e-9) + 1;
        for (int n = 0; n < count; n++)
        {
            double seconds = start + (n / fps);
            foreach (IFramePainter painter in painters) painter.Prepare(seconds);
            foreach (IFramePainter painter in painters)
            {
                painter.RenderFrame(seconds, frame);
                string path = Path.Combine(folder, "frame-" + painter.Name + "-" + n.ToString("0000", CultureInfo.InvariantCulture) + ".png");
                FrameFiles.SaveRgba(frame, DemoFrame.Width, DemoFrame.Height, path);
            }
        }

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0} frames per painter -> {1}", count, folder));
        return 0;
    }

    /// <summary>The sample's Output folder (git-ignored), next to AnimationDemoApp.slnx.</summary>
    private static string OutputFolder()
    {
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            DirectoryInfo folder = new DirectoryInfo(start);
            while (folder != null)
            {
                if (File.Exists(Path.Combine(folder.FullName, "AnimationDemoApp.slnx"))) return Path.Combine(folder.FullName, "Output");
                folder = folder.Parent;
            }
        }

        return Path.Combine(Environment.CurrentDirectory, "Output");
    }

    private static Dictionary<string, string> Parse(string[] args)
    {
        Dictionary<string, string> options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Unexpected argument '" + args[i] + "'.");
            string name = args[i].Substring(2);
            string value = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) ? args[++i] : string.Empty;
            options[name] = value;
        }

        return options;
    }
}
