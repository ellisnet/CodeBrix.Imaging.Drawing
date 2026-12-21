using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;

namespace AnimationDemoApp.Gpu;

/// <summary>
/// One WebGPU device (Dawn, through CodeBrix.GraphicsCore) with Skia's Graphite renderer on it: what the GPU modes
/// draw with. Whatever is drawn on a Graphite surface's canvas reaches the GPU when <see cref="Submit" /> snaps the
/// recorder's recording, inserts it into the Graphite context and submits it to the device's queue.
/// </summary>
internal sealed unsafe class GpuDevice : IDisposable
{
    private readonly SKGraphiteDawnBackendContext backend;
    private bool disposed;

    /// <summary>Creates the device and the Graphite context and recorder on it.</summary>
    /// <exception cref="InvalidOperationException">No WebGPU adapter or device, or Graphite could not start.</exception>
    public GpuDevice()
    {
        CodeBrixWebGpuNative.EnsureLoaded();
        InstanceDescriptor instanceDescriptor = default;
        Instance = WebGpu.CreateInstance(&instanceDescriptor);
        Adapter = RequestAdapter(Instance);
        Device = RequestDevice(Instance, Adapter);
        Queue = WebGpu.DeviceGetQueue(Device);
        AdapterInfo info = default;
        if (WebGpu.AdapterGetInfo(Adapter, &info) == Status.Success)
        {
            AdapterName = WgpuString.ToManaged(info.Device) + " (" + info.BackendType + ")";
            WebGpu.AdapterInfoFreeMembers(info);
        }

        backend = new SKGraphiteDawnBackendContext { WgpuInstance = Instance.Handle, WgpuDevice = Device.Handle, WgpuQueue = Queue.Handle };
        Graphite = SKGraphiteContext.CreateDawn(backend) ?? throw new InvalidOperationException("SKGraphiteContext.CreateDawn returned null.");

        // A drawing session composites its layers' cached bitmaps (and the GPU modes draw composed scenes) as RASTER
        // images. Graphite DROPS a raster image unless the recorder has an image provider that uploads it, so the
        // recorder gets one: each image is uploaded as it is drawn (the session's bitmaps change from frame to frame).
        Recorder = Graphite.CreateRecorder(-1, (owner, image, mipmapped) => image.ToTextureImage(owner, mipmapped))
            ?? throw new InvalidOperationException("Graphite could not create a recorder.");
    }

    /// <summary>The WebGPU instance.</summary>
    public Instance Instance { get; }

    /// <summary>The adapter the device is on.</summary>
    public Adapter Adapter { get; }

    /// <summary>The device.</summary>
    public Device Device { get; }

    /// <summary>The device's queue (Graphite submits to it).</summary>
    public Queue Queue { get; }

    /// <summary>The adapter's name and backend, for the log.</summary>
    public string AdapterName { get; } = "unknown adapter";

    /// <summary>Skia's Graphite renderer on the device.</summary>
    public SKGraphiteContext Graphite { get; }

    /// <summary>The recorder every Graphite surface of this device records into.</summary>
    public SKGraphiteRecorder Recorder { get; }

    /// <summary>Snaps what was drawn since the last call, inserts it and submits it to the queue.</summary>
    /// <param name="wait"><c>true</c> to wait for the GPU to finish (and run read-back callbacks).</param>
    /// <returns>False when Graphite refused the recording.</returns>
    public bool Submit(bool wait = false)
    {
        bool inserted = Insert();
        return Graphite.Submit(new SKGraphiteSubmitInfo { Sync = wait }) && inserted;
    }

    /// <summary>Reads a Graphite surface's pixels back (submits and waits).</summary>
    /// <param name="surface">The surface.</param>
    /// <param name="info">Its size; the pixels come back in this format.</param>
    /// <returns>The pixels, <paramref name="info" />'s row bytes per row.</returns>
    /// <exception cref="InvalidOperationException">The read failed.</exception>
    public byte[] ReadPixels(SKSurface surface, SKImageInfo info)
    {
        // The drawing must be in the context BEFORE the read is requested, or the read sees the surface without it.
        Insert();
        byte[] pixels = null;
        Graphite.RequestReadPixels(surface, info, new SKRectI(0, 0, info.Width, info.Height), result =>
        {
            if (result == null) return;
            pixels = new byte[info.BytesSize];
            result.CopyPlaneTo(0, pixels);
        });
        Graphite.Submit(new SKGraphiteSubmitInfo { Sync = true });
        return pixels ?? throw new InvalidOperationException("Graphite did not read the surface back.");
    }

    /// <summary>Snaps what was drawn since the last snap and inserts it into the Graphite context (not yet submitted).</summary>
    /// <returns>False when there was nothing to snap or Graphite refused the recording.</returns>
    public bool Insert()
    {
        using SKGraphiteRecording recording = Recorder.Snap();
        return recording != null && Graphite.InsertRecording(recording) == SKGraphiteInsertStatus.Success;
    }

    /// <summary>Lets WebGPU run its pending callbacks (errors, finished work).</summary>
    public void Poll() => WebGpu.InstanceProcessEvents(Instance);

    /// <summary>Releases Graphite, then the device.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Recorder.Dispose();
        Graphite.Dispose();
        backend.Dispose();
        WebGpu.QueueRelease(Queue);
        WebGpu.DeviceRelease(Device);
        WebGpu.AdapterRelease(Adapter);
        WebGpu.InstanceRelease(Instance);
    }

    private static Adapter RequestAdapter(Instance instance)
    {
        nint result = 0;
        RequestAdapterOptions options = default;
        var info = new RequestAdapterCallbackInfo { Mode = CallbackMode.AllowProcessEvents, Callback = &OnAdapter, Userdata1 = &result };
        WebGpu.InstanceRequestAdapter(instance, &options, info);
        while (result == 0) WebGpu.InstanceProcessEvents(instance);
        if (result == -1) throw new InvalidOperationException("No WebGPU adapter (Linux needs a Vulkan driver; Windows Direct3D 12; macOS Metal).");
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
