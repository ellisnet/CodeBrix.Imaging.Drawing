using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;

namespace CodeBrix.Imaging.Drawing.Tests.Graphite;

/// <summary>
/// One WebGPU device (Dawn, through CodeBrix.GraphicsCore) with Skia's Graphite renderer on it, shared by the
/// GPU tests of this suite and created on first use. Rendering is serialised (one recorder). A machine with no
/// WebGPU adapter (Vulkan on Linux, Direct3D 12 on Windows, Metal on macOS) FAILS these tests - they are the reason the GraphicsCore flavour exists.
/// </summary>
internal static unsafe class GraphiteTestDevice
{
    private static readonly object Gate = new object();
    private static SKGraphiteContext graphite;
    private static SKGraphiteRecorder recorder;

    /// <summary>
    /// Draws onto a Graphite surface (a GPU texture Graphite owns) of the given size, submits the recording and
    /// reads the pixels back.
    /// </summary>
    /// <param name="info">The surface's size and pixel format (Rgba8888, premultiplied).</param>
    /// <param name="draw">The drawing, onto the surface's canvas.</param>
    /// <returns>The surface's pixels, <paramref name="info" />'s row bytes per row.</returns>
    public static byte[] Render(SKImageInfo info, Action<SKCanvas> draw)
    {
        lock (Gate)
        {
            EnsureCreated();
            using SKSurface surface = SKSurface.Create(recorder, info);
            if (surface == null) throw new InvalidOperationException("Graphite could not create a " + info.Width + "x" + info.Height + " surface.");
            draw(surface.Canvas);
            using (SKGraphiteRecording recording = recorder.Snap())
            {
                if (graphite.InsertRecording(recording) != SKGraphiteInsertStatus.Success) throw new InvalidOperationException("Graphite refused the recording.");
            }

            byte[] pixels = null;
            graphite.RequestReadPixels(surface, info, new SKRectI(0, 0, info.Width, info.Height), result =>
            {
                if (result == null) return;
                pixels = new byte[info.BytesSize];
                result.CopyPlaneTo(0, pixels);
            });
            graphite.Submit(new SKGraphiteSubmitInfo { Sync = true });
            return pixels ?? throw new InvalidOperationException("Graphite did not read the surface back.");
        }
    }

    private static void EnsureCreated()
    {
        if (graphite != null) return;
        CodeBrixWebGpuNative.EnsureLoaded();
        InstanceDescriptor instanceDescriptor = default;
        Instance instance = WebGpu.CreateInstance(&instanceDescriptor);
        Adapter adapter = RequestAdapter(instance);
        Device device = RequestDevice(instance, adapter);
        Queue queue = WebGpu.DeviceGetQueue(device);

        //The instance, adapter, device and queue live as long as the test process
        var backend = new SKGraphiteDawnBackendContext { WgpuInstance = instance.Handle, WgpuDevice = device.Handle, WgpuQueue = queue.Handle };
        graphite = SKGraphiteContext.CreateDawn(backend) ?? throw new InvalidOperationException("SKGraphiteContext.CreateDawn returned null.");
        //A drawing session composites its layers' cached bitmaps as raster images, and Graphite DROPS a raster
        //image unless the recorder has an image provider that uploads it ("Couldn't convert SkImage to a
        //Graphite-backed representation"). Upload each one as it is drawn: the session's cache bitmaps change
        //from frame to frame, so a cache keyed by image would be the caller's own decision.
        recorder = graphite.CreateRecorder(-1, (owner, image, mipmapped) => image.ToTextureImage(owner, mipmapped));
    }

    private static Adapter RequestAdapter(Instance instance)
    {
        nint result = 0;
        RequestAdapterOptions options = default;
        var info = new RequestAdapterCallbackInfo { Mode = CallbackMode.AllowProcessEvents, Callback = &OnAdapter, Userdata1 = &result };
        WebGpu.InstanceRequestAdapter(instance, &options, info);
        while (result == 0) WebGpu.InstanceProcessEvents(instance);
        if (result == -1) throw new InvalidOperationException("No WebGPU adapter (Vulkan on Linux, Direct3D 12 on Windows, Metal on macOS).");
        return new Adapter(result);
    }

    private static Device RequestDevice(Instance instance, Adapter adapter)
    {
        nint result = 0;
        DeviceDescriptor descriptor = default;
        descriptor.UncapturedErrorCallbackInfo.Callback = &OnError;
        var info = new RequestDeviceCallbackInfo { Mode = CallbackMode.AllowProcessEvents, Callback = &OnDevice, Userdata1 = &result };
        WebGpu.AdapterRequestDevice(adapter, &descriptor, info);
        while (result == 0) WebGpu.InstanceProcessEvents(instance);
        if (result == -1) throw new InvalidOperationException("The WebGPU adapter gave no device.");
        return new Device(result);
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnAdapter(RequestAdapterStatus status, Adapter adapter, StringView message, void* userdata1, void* userdata2)
        => *(nint*)userdata1 = status == RequestAdapterStatus.Success ? adapter.Handle : -1;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnDevice(RequestDeviceStatus status, Device device, StringView message, void* userdata1, void* userdata2)
        => *(nint*)userdata1 = status == RequestDeviceStatus.Success ? device.Handle : -1;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnError(Device* device, ErrorType type, StringView message, void* userdata1, void* userdata2)
        => Console.Error.WriteLine("WebGPU " + type + ": " + WgpuString.ToManaged(message));
}
