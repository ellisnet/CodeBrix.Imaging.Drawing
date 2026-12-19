using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using AnimationDemoApp.Demo;

namespace AnimationDemoApp.Hosting;

/// <summary>
/// The scenes drawn by another build of the same scene code, in a program of its own: one application cannot
/// reference two of the drawing packages (they declare the same types), so the NoSkia drawing
/// (AnimationDemoApp.NoSkia, copied into the "noskia" folder beside this application when it is built) and the
/// GraphicsCore drawing (AnimationDemoApp.GraphicsCore, copied into "graphicscore") each run as a second program.
/// This class starts such a program once, with <c>--serve</c>, and keeps it running: each frame is asked for with
/// one line on its standard input (the demo time) and read back from its standard output as raw pixels.
/// </summary>
internal sealed class ProcessPainter : IFramePainter
{
    private readonly Process process;
    private readonly Stream replies;
    private double? asked;
    private bool disposed;

    /// <summary>Starts a painter program and waits until it is ready to draw.</summary>
    /// <param name="name">The painter's short name ("noskia" or "graphicscore"), also the folder it is copied into.</param>
    /// <param name="program">The program's file name in that folder (for example AnimationDemoApp.NoSkia.dll).</param>
    /// <param name="scenes">The scenes to play (the same choice the main application was given); or null for all.</param>
    /// <exception cref="InvalidOperationException">The program is missing, or did not start.</exception>
    public ProcessPainter(string name, string program, string scenes)
    {
        Name = name;
        string folder = Path.Combine(AppContext.BaseDirectory, name);
        string path = Path.Combine(folder, program);
        if (!File.Exists(path)) throw new InvalidOperationException("The " + name + " painter is missing from " + folder + ". Build AnimationDemoApp.slnx.");

        ProcessStartInfo start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            WorkingDirectory = Environment.CurrentDirectory,
        };
        start.ArgumentList.Add(path);
        start.ArgumentList.Add("--serve");
        if (!string.IsNullOrWhiteSpace(scenes))
        {
            start.ArgumentList.Add("--scene");
            start.ArgumentList.Add(scenes);
        }

        process = Process.Start(start) ?? throw new InvalidOperationException("The " + name + " painter did not start.");
        replies = process.StandardOutput.BaseStream;

        // The program says "RDY" once its scenes are built.
        Span<byte> ready = stackalloc byte[4];
        Read(ready);
        if (!ready.SequenceEqual("RDY\n"u8)) throw new InvalidOperationException("The " + name + " painter did not start properly.");
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>Asks the painter program for a frame now, so it draws while this process draws its own.</summary>
    /// <param name="seconds">The demo time.</param>
    public void Prepare(double seconds)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (asked != null) return;
        process.StandardInput.WriteLine(seconds.ToString("R", CultureInfo.InvariantCulture));
        process.StandardInput.Flush();
        asked = seconds;
    }

    /// <inheritdoc />
    public void RenderFrame(double seconds, Span<byte> rgba)
    {
        if (rgba.Length < DemoFrame.Bytes) throw new ArgumentException("The frame buffer is too small.", nameof(rgba));

        // A frame asked for earlier must be read before another can be asked for; one for another time is dropped.
        if (asked != null && asked != seconds) Read(rgba.Slice(0, DemoFrame.Bytes));
        if (asked != seconds)
        {
            asked = null;
            Prepare(seconds);
        }

        Read(rgba.Slice(0, DemoFrame.Bytes));
        asked = null;
    }

    /// <summary>Ends the painter program.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try
        {
            process.StandardInput.Close(); // the program ends when its input does
            if (!process.WaitForExit(5000)) process.Kill();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            // The program had already gone.
        }

        process.Dispose();
    }

    private void Read(Span<byte> buffer)
    {
        try
        {
            replies.ReadExactly(buffer);
        }
        catch (EndOfStreamException e)
        {
            throw new InvalidOperationException("The " + Name + " painter stopped unexpectedly.", e);
        }
    }
}
