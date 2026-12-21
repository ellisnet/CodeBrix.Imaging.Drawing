using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using AnimationDemoApp.Demo;
using AnimationDemoApp.Gpu;

namespace AnimationDemoApp;

/// <summary>
/// The demo scenes drawn with CodeBrix.Imaging.Drawing.GraphicsCore: the same scene code as the main application,
/// built against the GraphicsCore flavour (Skia m159 with the Graphite GPU renderer on WebGPU / Dawn, through
/// CodeBrix.GraphicsCore - no SkiaSharp). Linux (x64, Arm64, RISC-V 64), macOS (Arm64, x64) and Windows (x64, Arm64).
/// <code>
/// dotnet run -- 2,10,20                      # the frames at those times -> Output/stills/frame-graphicscore-*.png
/// dotnet run -- 1,3 --scene text,fade        # only those scenes, on their own timeline
/// dotnet run -- --serve [--scene text]       # draw frames on request (this is how the main application uses it)
/// dotnet run -- --live                       # the GPU live mode: the scenes drawn straight onto the window's GPU
///                                            #   surface (Graphite on Dawn); add --scene, --seconds N (quit after N
///                                            #   seconds) and on Linux --video-driver x11|wayland as wanted
/// dotnet run -- --gpu-stills 2,10,20         # the GPU mode without a window: those frames drawn onto an offscreen
///                                            #   Graphite surface, read back -> Output/stills/frame-graphicscore-gpu-*.png
/// </code>
/// TWO ROLES. As a PAINTER (stills, <c>--serve</c>) it works like AnimationDemoApp.NoSkia: the main application
/// starts it with <c>--serve</c> for <c>--engine graphicscore</c> and asks for frames over its standard input and
/// output (four bytes "RDY" + newline once ready; then one line per request - the demo time in seconds - answered
/// with that frame as raw straight-alpha RGBA, <see cref="DemoFrame.Width" /> x <see cref="DemoFrame.Height" />; it
/// ends when its standard input is closed). In the GPU LIVE MODE it shows what only this package can do: an SDL3
/// window, a WebGPU surface made from the window's native handles (X11, Wayland, Win32 or a Metal layer), and each scene's drawing session rendered
/// straight onto the swapchain texture through Graphite (see <see cref="GpuLiveWindow" />).
/// </summary>
internal static class Program
{
    /// <summary>The painter's short name, used in file names and window titles.</summary>
    private const string Name = "graphicscore";

    private static int Main(string[] args)
    {
        try
        {
            bool serve = false;
            bool live = false;
            string gpuStills = null;
            double seconds = 0;
            string driver = null;
            string times = "2,10,20";
            string scenes = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--serve") serve = true;
                else if (args[i] == "--live") live = true;
                else if (args[i] == "--gpu-stills" && i + 1 < args.Length) gpuStills = args[++i];
                else if (args[i] == "--scene" && i + 1 < args.Length) scenes = args[++i];
                else if (args[i] == "--seconds" && i + 1 < args.Length) seconds = double.Parse(args[++i], CultureInfo.InvariantCulture);
                else if (args[i] == "--video-driver" && i + 1 < args.Length) driver = args[++i];
                else if (!args[i].StartsWith("--", StringComparison.Ordinal)) times = args[i];
                else throw new ArgumentException("Unexpected argument '" + args[i] + "'.");
            }

            if (serve) return Serve(scenes);
            if (live) return GpuLiveWindow.Run(scenes, seconds, driver);
            string folder = Path.Combine(OutputFolder(), "stills");
            if (gpuStills != null) return GpuLiveWindow.Stills(scenes, gpuStills, folder);

            Stopwatch clock = Stopwatch.StartNew();
            using DemoFramePainter painter = new DemoFramePainter(Name, scenes);
            byte[] frame = new byte[DemoFrame.Bytes];
            foreach (string item in times.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                double at = double.Parse(item, CultureInfo.InvariantCulture);
                clock.Restart();
                painter.RenderFrame(at, frame);
                string path = Path.Combine(folder, "frame-" + Name + "-" + at.ToString("000.000", CultureInfo.InvariantCulture) + "s.png");
                FrameFiles.SaveRgba(frame, DemoFrame.Width, DemoFrame.Height, path);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}  ({1:0.00} s)", path, clock.Elapsed.TotalSeconds));
            }

            return 0;
        }
        catch (Exception e) when (e is ArgumentException or FormatException or IOException or InvalidOperationException)
        {
            Console.Error.WriteLine(e.Message);
            return 2;
        }
    }

    private static int Serve(string scenes)
    {
        using Stream replies = Console.OpenStandardOutput();
        using DemoFramePainter painter = new DemoFramePainter(Name, scenes);
        replies.Write("RDY\n"u8);
        replies.Flush();
        byte[] frame = new byte[DemoFrame.Bytes];
        string request;
        while ((request = Console.In.ReadLine()) != null)
        {
            painter.RenderFrame(double.Parse(request, CultureInfo.InvariantCulture), frame);
            replies.Write(frame, 0, frame.Length);
            replies.Flush();
        }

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
}
