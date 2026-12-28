using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using AnimationDemoApp.Demo;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Sdl3;
using static CodeBrix.Sdl3.SDL3;

namespace AnimationDemoApp.Gpu;

/// <summary>
/// The GPU live mode - what only CodeBrix.Imaging.Drawing.GraphicsCore can do: an SDL3 window, a WebGPU surface made
/// from its native handles (X11 or Wayland on Linux, Win32 on Windows, the layer of a Metal view on macOS), and every
/// frame drawn by Skia's Graphite renderer straight onto the swapchain texture on the GPU (<see cref="GpuFrame" />):
/// scenes that are one drawing session are rendered onto the window's canvas by
/// <see cref="DrawingSession.Render(GfxCanvas, GfxImageInfo, bool)" />, at the window's own resolution; the debug overlay
/// is a session rendered on top the same way. No CPU frame buffer is uploaded for those scenes (the session's cached layer
/// bitmaps go up as textures inside Graphite). Keys as in the main application's live view: Space pause/play,
/// Left/Right seek 1 s (Shift: scene), Home restart, D debug overlay, Esc quit.
/// </summary>
internal static unsafe class GpuLiveWindow
{
    /// <summary>Runs the live mode until the window is closed (or for a number of seconds).</summary>
    /// <param name="scenes">The scenes to play (comma-separated short names), or null for all.</param>
    /// <param name="seconds">Quit after this many seconds; 0 to run until closed.</param>
    /// <param name="videoDriver">The SDL video driver to ask for (on Linux "x11" or "wayland"), or null for SDL's choice.</param>
    /// <returns>The process exit code.</returns>
    public static int Run(string scenes, double seconds, string videoDriver)
    {
        if (!string.IsNullOrEmpty(videoDriver)) SDL_SetHint(SDL_HINT_VIDEO_DRIVER, videoDriver);
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_VIDEO))
        {
            Console.Error.WriteLine("SDL_Init failed: " + SDL_GetError());
            return 1;
        }

        // On macOS the window is made Metal-ready: Dawn draws on the CAMetalLayer of a Metal view made on it.
        SDL_WindowFlags flags = SDL_WindowFlags.SDL_WINDOW_RESIZABLE | SDL_WindowFlags.SDL_WINDOW_HIGH_PIXEL_DENSITY;
        if (OperatingSystem.IsMacOS()) flags |= SDL_WindowFlags.SDL_WINDOW_METAL;
        SDL_Window* window = SDL_CreateWindow("Animation Demo - GraphicsCore on the GPU", 1280, 720, flags);
        if (window == null)
        {
            Console.Error.WriteLine("SDL_CreateWindow failed: " + SDL_GetError());
            SDL_Quit();
            return 1;
        }

        IntPtr metalView = IntPtr.Zero;
        try
        {
            IntPtr metalLayer = IntPtr.Zero;
            if (OperatingSystem.IsMacOS())
            {
                metalView = SDL_Metal_CreateView(window);
                if (metalView == IntPtr.Zero) throw new InvalidOperationException("SDL_Metal_CreateView failed: " + SDL_GetError());
                metalLayer = SDL_Metal_GetLayer(metalView);
            }

            int pixelWidth;
            int pixelHeight;
            SDL_GetWindowSizeInPixels(window, &pixelWidth, &pixelHeight);
            using GpuDevice gpu = new GpuDevice();
            using GpuWindowSurface swapchain = new GpuWindowSurface(gpu, window, metalLayer, pixelWidth, pixelHeight);
            Console.WriteLine("GPU live mode: SDL video driver " + SDL_GetCurrentVideoDriver() + "; " + gpu.AdapterName + "; swapchain "
                + swapchain.Width + "x" + swapchain.Height + " " + swapchain.Format + "; drawing with Skia Graphite on Dawn.");
            Console.WriteLine("Keys: Space pause/play, Left/Right seek 1 s (Shift: scene), Home restart, D debug overlay, Esc quit.");
            using DemoFramePainter painter = new DemoFramePainter("graphicscore", scenes);
            return Loop(window, gpu, swapchain, painter, seconds);
        }
        catch (InvalidOperationException e)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        finally
        {
            if (metalView != IntPtr.Zero) SDL_Metal_DestroyView(metalView);
            SDL_DestroyWindow(window);
            SDL_Quit();
        }
    }

    /// <summary>
    /// The GPU mode without a window: the frames at the given times drawn exactly as the live mode draws them, onto
    /// an offscreen Graphite surface of the frame's size, read back and saved (Output/stills/frame-graphicscore-gpu-*.png)
    /// - so what the GPU draws can be looked at without a screen.
    /// </summary>
    /// <param name="scenes">The scenes to play, or null for all.</param>
    /// <param name="times">The demo times, comma-separated seconds.</param>
    /// <param name="folder">The folder to write into.</param>
    /// <returns>The process exit code.</returns>
    public static int Stills(string scenes, string times, string folder)
    {
        using GpuDevice gpu = new GpuDevice();
        Console.WriteLine("GPU stills: " + gpu.AdapterName + "; drawing with Skia Graphite on Dawn.");
        using DemoFramePainter painter = new DemoFramePainter("graphicscore", scenes);
        GpuFrame drawer = new GpuFrame(painter);
        var info = new GfxImageInfo(DemoFrame.Width, DemoFrame.Height, GfxColorType.Rgba8888, GfxAlphaType.Premul);
        byte[] straight = new byte[DemoFrame.Bytes];
        foreach (string item in times.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            double at = double.Parse(item, CultureInfo.InvariantCulture);
            using GfxSurface surface = GfxSurface.Create(gpu.Recorder, info) ?? throw new InvalidOperationException("Graphite could not create an offscreen surface.");
            bool direct = drawer.Draw(surface.Canvas, info, at);
            byte[] premultiplied = gpu.ReadPixels(surface, info);
            Unpremultiply(premultiplied, straight);
            string path = Path.Combine(folder, "frame-graphicscore-gpu-" + at.ToString("000.000", CultureInfo.InvariantCulture) + "s.png");
            FrameFiles.SaveRgba(straight, DemoFrame.Width, DemoFrame.Height, path);
            Console.WriteLine(path + (direct ? "  (session rendered onto the GPU surface)" : "  (composed frame drawn as a picture)"));
        }

        return 0;
    }

    private static int Loop(SDL_Window* window, GpuDevice gpu, GpuWindowSurface swapchain, DemoFramePainter painter, double seconds)
    {
        SceneCatalog catalog = painter.Catalog;
        GpuFrame drawer = new GpuFrame(painter);
        PlaybackController playback = new PlaybackController(catalog.Timeline);
        playback.Play();

        // The debug overlay: an empty session over the frame, rendered onto the same GPU canvas after the scene.
        using DrawingSession overlaySession = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(DemoFrame.Width, DemoFrame.Height) });
        DebugOverlay overlay = new DebugOverlay(DemoFonts.Registry, catalog.Timeline) { ShowCues = true, Corner = DebugOverlayCorner.BottomRight };

        Stopwatch clock = Stopwatch.StartNew();
        double last = 0;
        double titled = -1;
        int presented = 0;
        int direct = 0;
        int refused = 0;
        bool running = true;
        SDL_Event e;
        while (running)
        {
            while (SDL_PollEvent(&e))
            {
                SDL_EventType type = (SDL_EventType)e.type;
                if (type == SDL_EventType.SDL_EVENT_QUIT || type == SDL_EventType.SDL_EVENT_WINDOW_CLOSE_REQUESTED)
                {
                    running = false;
                }
                else if (type == SDL_EventType.SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED)
                {
                    swapchain.Configure(e.window.data1, e.window.data2);
                }
                else if (type == SDL_EventType.SDL_EVENT_KEY_DOWN)
                {
                    bool shift = (e.key.mod & SDL_Keymod.SDL_KMOD_SHIFT) != 0;
                    double now = playback.Time;
                    int scene = catalog.At(now).Index;
                    switch (e.key.key)
                    {
                        case SDL_Keycode.SDLK_ESCAPE:
                            running = false;
                            break;
                        case SDL_Keycode.SDLK_SPACE:
                            if (!e.key.repeat) playback.Toggle();
                            break;
                        case SDL_Keycode.SDLK_LEFT:
                            if (shift) playback.Seek(catalog.StartOf(now - catalog.StartOf(scene) > 0.5 ? scene : scene - 1));
                            else playback.SeekBy(-1);
                            break;
                        case SDL_Keycode.SDLK_RIGHT:
                            if (shift) playback.Seek(scene + 1 < catalog.Scenes.Count ? catalog.StartOf(scene + 1) : catalog.TotalSeconds);
                            else playback.SeekBy(1);
                            break;
                        case SDL_Keycode.SDLK_HOME:
                            playback.Restart();
                            break;
                        case SDL_Keycode.SDLK_D:
                            if (!e.key.repeat) overlaySession.DebugOverlay = overlaySession.DebugOverlay == null ? overlay : null;
                            break;
                    }
                }
            }

            double elapsed = clock.Elapsed.TotalSeconds;
            if (seconds > 0 && elapsed >= seconds) break;

            // A slow frame pauses the animation instead of skipping ahead (the controller caps each step).
            playback.Advance(elapsed - last);
            last = elapsed;
            double time = playback.Time;

            GfxSurface surface = swapchain.BeginFrame();
            gpu.Poll();
            if (surface == null)
            {
                SDL_Delay(5);
                continue;
            }

            var info = new GfxImageInfo(swapchain.Width, swapchain.Height, swapchain.ColorType, GfxAlphaType.Premul);
            bool sessionDrawn = drawer.Draw(surface.Canvas, info, time);
            overlaySession.Time = time;
            overlaySession.Render(surface.Canvas, info, clearCanvas: false);
            if (!swapchain.EndFrame()) refused++;
            presented++;
            if (sessionDrawn) direct++;

            if (Math.Abs(time - titled) >= 0.1)
            {
                titled = time;
                DemoScene current = catalog.Scenes[catalog.At(time).Index];
                SDL_SetWindowTitle(window, string.Format(CultureInfo.InvariantCulture,
                    "Animation Demo (GPU: Graphite on Dawn)  -  {0}  -  {1}  -  {2:0.0} s of {3:0.0}{4}  -  Space pause  Left/Right seek (Shift: scene)  Home restart  D overlay  Esc quit",
                    current.Title, sessionDrawn ? "session on the GPU surface" : "composed frame as a picture", time, catalog.TotalSeconds,
                    playback.IsPlaying ? string.Empty : " (paused)"));
            }
        }

        double total = clock.Elapsed.TotalSeconds;
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "Presented {0} frames in {1:0.0} s ({2:0.0} fps): {3} with the scene's session rendered straight onto the GPU surface, {4} as composed pictures; {5} recordings refused; demo time {6:0.0} s.",
            presented, total, presented / Math.Max(0.001, total), direct, presented - direct, refused, playback.Time));
        return refused == 0 ? 0 : 1;
    }

    private static void Unpremultiply(byte[] premultiplied, byte[] straight)
    {
        for (int i = 0; i < straight.Length; i += 4)
        {
            int a = premultiplied[i + 3];
            straight[i + 3] = (byte)a;
            for (int c = 0; c < 3; c++)
            {
                straight[i + c] = a is 0 or 255 ? premultiplied[i + c] : (byte)Math.Min(255, ((premultiplied[i + c] * 255) + (a / 2)) / a);
            }
        }
    }
}
