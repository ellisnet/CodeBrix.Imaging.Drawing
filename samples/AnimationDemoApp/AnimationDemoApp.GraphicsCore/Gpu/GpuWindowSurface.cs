using System;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using CodeBrix.Sdl3;
using static CodeBrix.Sdl3.SDL3;

namespace AnimationDemoApp.Gpu;

/// <summary>
/// An SDL window's swapchain on a <see cref="GpuDevice" />: a WebGPU surface made from the window's native handles
/// (X11 display + window, or Wayland display + surface - SDL only opens the window, it never links Dawn). Each frame,
/// <see cref="BeginFrame" /> wraps the swapchain texture as a Graphite <see cref="SKSurface" />, and
/// <see cref="EndFrame" /> submits what was drawn on it and presents - no CPU frame buffer, no upload of the frame.
/// </summary>
internal sealed unsafe class GpuWindowSurface : IDisposable
{
    private readonly GpuDevice gpu;
    private readonly Surface surface;
    private Texture frameTexture;
    private SKGraphiteBackendTexture frameTarget;
    private SKSurface frameSurface;
    private bool disposed;

    /// <summary>Creates the window's surface and configures it.</summary>
    /// <param name="gpu">The device.</param>
    /// <param name="window">The SDL window (x11 or wayland video driver).</param>
    /// <param name="width">The window's width in pixels.</param>
    /// <param name="height">The window's height in pixels.</param>
    /// <exception cref="InvalidOperationException">An unsupported video driver, missing handles, or no usable surface format.</exception>
    public GpuWindowSurface(GpuDevice gpu, SDL_Window* window, int width, int height)
    {
        this.gpu = gpu;
        surface = CreateSurface(gpu.Instance, window);

        // Skia's Graphite wants a non-sRGB 8-bit format (an sRGB one makes SKSurface.Create return null).
        SurfaceCapabilities capabilities = default;
        WebGpu.SurfaceGetCapabilities(surface, gpu.Adapter, &capabilities);
        for (nuint i = 0; i < capabilities.FormatCount; i++)
        {
            TextureFormat candidate = capabilities.Formats[i];
            if (candidate == TextureFormat.BGRA8Unorm || candidate == TextureFormat.RGBA8Unorm)
            {
                Format = candidate;
                break;
            }
        }

        WebGpu.SurfaceCapabilitiesFreeMembers(capabilities);
        if (Format == TextureFormat.Undefined)
        {
            WebGpu.SurfaceRelease(surface);
            throw new InvalidOperationException("The window's surface offers neither BGRA8Unorm nor RGBA8Unorm.");
        }

        ColorType = Format == TextureFormat.BGRA8Unorm ? SKColorType.Bgra8888 : SKColorType.Rgba8888;
        Configure(width, height);
    }

    /// <summary>The swapchain's pixel format.</summary>
    public TextureFormat Format { get; }

    /// <summary>The Skia colour type matching <see cref="Format" />.</summary>
    public SKColorType ColorType { get; }

    /// <summary>The configured width, pixels.</summary>
    public int Width { get; private set; }

    /// <summary>The configured height, pixels.</summary>
    public int Height { get; private set; }

    /// <summary>(Re)configures the swapchain for a window size.</summary>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    public void Configure(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        var configuration = new SurfaceConfiguration
        {
            Device = gpu.Device,
            Format = Format,
            Usage = TextureUsage.RenderAttachment,
            Width = (uint)width,
            Height = (uint)height,
            AlphaMode = CompositeAlphaMode.Auto,
            PresentMode = PresentMode.Fifo,
        };
        WebGpu.SurfaceConfigure(surface, &configuration);
        Width = width;
        Height = height;
    }

    /// <summary>
    /// Acquires the next swapchain texture and wraps it as a Graphite surface; null when there is no frame to draw
    /// this time (the swapchain was out of date and has been reconfigured, or the window is hidden).
    /// </summary>
    /// <returns>The surface to draw this frame on, or null.</returns>
    /// <exception cref="InvalidOperationException">Graphite could not wrap the texture.</exception>
    public SKSurface BeginFrame()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (frameSurface != null) throw new InvalidOperationException("A frame is already open.");
        SurfaceTexture texture = default;
        WebGpu.SurfaceGetCurrentTexture(surface, &texture);
        if (texture.Status != SurfaceGetCurrentTextureStatus.SuccessOptimal && texture.Status != SurfaceGetCurrentTextureStatus.SuccessSuboptimal)
        {
            if (!texture.Texture.IsNull) WebGpu.TextureRelease(texture.Texture);
            if (texture.Status is SurfaceGetCurrentTextureStatus.Outdated or SurfaceGetCurrentTextureStatus.Lost) Configure(Width, Height);
            return null;
        }

        frameTexture = texture.Texture;
        frameTarget = SKGraphiteBackendTexture.CreateDawn(frameTexture.Handle);
        frameSurface = SKSurface.Create(gpu.Recorder, frameTarget, ColorType);
        if (frameSurface == null)
        {
            ReleaseFrame();
            throw new InvalidOperationException("Graphite could not wrap the swapchain texture (" + Format + ").");
        }

        return frameSurface;
    }

    /// <summary>Hands the frame's drawing to the GPU (snap, insert, submit) and presents it.</summary>
    /// <returns>False when Graphite refused the recording (the frame is still presented).</returns>
    public bool EndFrame()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (frameSurface == null) throw new InvalidOperationException("No frame is open.");
        bool drawn = gpu.Submit();
        WebGpu.SurfacePresent(surface);
        ReleaseFrame();
        return drawn;
    }

    /// <summary>Releases the surface (the device stays).</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        ReleaseFrame();
        WebGpu.SurfaceUnconfigure(surface);
        WebGpu.SurfaceRelease(surface);
    }

    private void ReleaseFrame()
    {
        frameSurface?.Dispose();
        frameSurface = null;
        frameTarget?.Dispose();
        frameTarget = null;
        if (!frameTexture.IsNull) WebGpu.TextureRelease(frameTexture);
        frameTexture = default;
    }

    //The WebGPU surface, from the native handles SDL reports for the window
    private static Surface CreateSurface(Instance instance, SDL_Window* window)
    {
        string driver = SDL_GetCurrentVideoDriver() ?? string.Empty;
        SDL_PropertiesID properties = SDL_GetWindowProperties(window);
        SurfaceDescriptor descriptor = default;
        Surface created;
        if (driver == "wayland")
        {
            var wayland = new SurfaceSourceWaylandSurface
            {
                Display = (void*)SDL_GetPointerProperty(properties, SDL_PROP_WINDOW_WAYLAND_DISPLAY_POINTER, IntPtr.Zero),
                Surface = (void*)SDL_GetPointerProperty(properties, SDL_PROP_WINDOW_WAYLAND_SURFACE_POINTER, IntPtr.Zero),
            };
            if (wayland.Display == null || wayland.Surface == null) throw new InvalidOperationException("SDL reported no Wayland display or surface.");
            wayland.Chain.SType = SurfaceSourceWaylandSurface.StructType;
            descriptor.NextInChain = &wayland.Chain;
            created = WebGpu.InstanceCreateSurface(instance, &descriptor);
        }
        else if (driver == "x11")
        {
            var xlib = new SurfaceSourceXlibWindow
            {
                Display = (void*)SDL_GetPointerProperty(properties, SDL_PROP_WINDOW_X11_DISPLAY_POINTER, IntPtr.Zero),
                Window = (ulong)SDL_GetNumberProperty(properties, SDL_PROP_WINDOW_X11_WINDOW_NUMBER, 0),
            };
            if (xlib.Display == null || xlib.Window == 0) throw new InvalidOperationException("SDL reported no X11 display or window.");
            xlib.Chain.SType = SurfaceSourceXlibWindow.StructType;
            descriptor.NextInChain = &xlib.Chain;
            created = WebGpu.InstanceCreateSurface(instance, &descriptor);
        }
        else
        {
            throw new InvalidOperationException("The SDL video driver '" + driver + "' is not supported by the GPU live mode (x11 and wayland are).");
        }

        if (created.IsNull) throw new InvalidOperationException("WebGPU could not create a surface for the " + driver + " window.");
        return created;
    }
}
