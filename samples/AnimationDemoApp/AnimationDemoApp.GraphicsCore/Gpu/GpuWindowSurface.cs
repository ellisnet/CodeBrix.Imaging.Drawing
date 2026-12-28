using System;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using CodeBrix.Sdl3;

namespace AnimationDemoApp.Gpu;

/// <summary>
/// An SDL window's swapchain on a <see cref="GpuDevice" />: a WebGPU surface made from the window's native handles
/// (X11 display + window, Wayland display + surface, Win32 HINSTANCE + HWND, or on macOS the CAMetalLayer of the
/// window's Metal view - SDL only opens the window, it never links Dawn). Each frame,
/// <see cref="BeginFrame" /> wraps the swapchain texture as a Graphite <see cref="GfxSurface" />, and
/// <see cref="EndFrame" /> submits what was drawn on it and presents - no CPU frame buffer, no upload of the frame.
/// </summary>
internal sealed unsafe class GpuWindowSurface : IDisposable
{
    private readonly GpuDevice gpu;
    private readonly Surface surface;
    private Texture frameTexture;
    private GfxGpuBackendTexture frameTarget;
    private GfxSurface frameSurface;
    private bool disposed;

    /// <summary>Creates the window's surface and configures it.</summary>
    /// <param name="gpu">The device.</param>
    /// <param name="window">The SDL window (x11, wayland, windows or cocoa video driver).</param>
    /// <param name="metalLayer">macOS: the <c>CAMetalLayer</c> of the window's Metal view; elsewhere <see cref="IntPtr.Zero" />.</param>
    /// <param name="width">The window's width in pixels.</param>
    /// <param name="height">The window's height in pixels.</param>
    /// <exception cref="InvalidOperationException">An unsupported video driver, missing handles, or no usable surface format.</exception>
    public GpuWindowSurface(GpuDevice gpu, SDL_Window* window, IntPtr metalLayer, int width, int height)
    {
        this.gpu = gpu;
        surface = CreateSurface(gpu.Instance, window, metalLayer);

        // Skia's Graphite wants a non-sRGB 8-bit format (an sRGB one makes GfxSurface.Create return null).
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

        ColorType = Format == TextureFormat.BGRA8Unorm ? GfxColorType.Bgra8888 : GfxColorType.Rgba8888;
        Configure(width, height);
    }

    /// <summary>The swapchain's pixel format.</summary>
    public TextureFormat Format { get; }

    /// <summary>The Skia colour type matching <see cref="Format" />.</summary>
    public GfxColorType ColorType { get; }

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
    public GfxSurface BeginFrame()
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
        frameTarget = GfxGpuBackendTexture.CreateWebGpu(frameTexture.Handle);
        frameSurface = GfxSurface.Create(gpu.Recorder, frameTarget, ColorType);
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

    //The WebGPU surface, from the native handles SDL reports for the window (on macOS, its Metal view's layer)
    private static Surface CreateSurface(Instance instance, SDL_Window* window, IntPtr metalLayer)
    {
        SDLNativeWindowHandles handles = SDLNativeWindowHandles.FromWindow(window);
        SurfaceDescriptor descriptor = default;
        Surface created;
        switch (handles.System)
        {
            case SDLNativeWindowSystem.Wayland:
            {
                if (!handles.IsAvailable) throw new InvalidOperationException("SDL reported no Wayland display or surface.");
                var wayland = new SurfaceSourceWaylandSurface { Display = (void*)handles.WaylandDisplay, Surface = (void*)handles.WaylandSurface };
                wayland.Chain.SType = SurfaceSourceWaylandSurface.StructType;
                descriptor.NextInChain = &wayland.Chain;
                created = WebGpu.InstanceCreateSurface(instance, &descriptor);
                break;
            }

            case SDLNativeWindowSystem.X11:
            {
                if (!handles.IsAvailable) throw new InvalidOperationException("SDL reported no X11 display or window.");
                var xlib = new SurfaceSourceXlibWindow { Display = (void*)handles.X11Display, Window = (ulong)handles.X11Window };
                xlib.Chain.SType = SurfaceSourceXlibWindow.StructType;
                descriptor.NextInChain = &xlib.Chain;
                created = WebGpu.InstanceCreateSurface(instance, &descriptor);
                break;
            }

            case SDLNativeWindowSystem.Windows:
            {
                if (!handles.IsAvailable) throw new InvalidOperationException("SDL reported no Win32 window.");
                var hwnd = new SurfaceSourceWindowsHWND { Hinstance = (void*)handles.Win32Instance, Hwnd = (void*)handles.Win32Hwnd };
                hwnd.Chain.SType = SurfaceSourceWindowsHWND.StructType;
                descriptor.NextInChain = &hwnd.Chain;
                created = WebGpu.InstanceCreateSurface(instance, &descriptor);
                break;
            }

            case SDLNativeWindowSystem.Cocoa:
            {
                // Dawn draws on the CAMetalLayer of a Metal view (SDL_Metal_CreateView), not on the NSWindow.
                if (metalLayer == IntPtr.Zero) throw new InvalidOperationException("The window has no Metal layer.");
                var metal = new SurfaceSourceMetalLayer { Layer = (void*)metalLayer };
                metal.Chain.SType = SurfaceSourceMetalLayer.StructType;
                descriptor.NextInChain = &metal.Chain;
                created = WebGpu.InstanceCreateSurface(instance, &descriptor);
                break;
            }

            default:
                throw new InvalidOperationException("The SDL video driver '" + handles.VideoDriver
                    + "' is not supported by the GPU live mode (x11, wayland, windows and cocoa are).");
        }

        if (created.IsNull) throw new InvalidOperationException("WebGPU could not create a surface for the " + handles.VideoDriver + " window.");
        return created;
    }
}
