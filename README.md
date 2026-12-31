# CodeBrix.Imaging.Drawing

A stroke-based drawing, painting and highlighting library for .NET applications, built on SkiaSharp. CodeBrix.Imaging.Drawing captures pointer (mouse, pen, or touch) input as resolution-independent calibrated strokes on named, colored layers, renders them with translucent "highlighter" compositing over a background image — or over a transparent canvas above live content such as a webcam video feed — and exports finished drawings as PNG/JPEG images or CodeBrix.Imaging images. It works with any UI framework that can host a Skia drawing surface, including CodeBrix.Platform (all Skia heads), native WinUI 3, WPF, and .NET MAUI. CodeBrix.Imaging.Drawing is provided as a .NET 10 library and associated `CodeBrix.Imaging.Drawing.ApacheLicenseForever` NuGet package.

A companion package, `CodeBrix.Imaging.Drawing.NoSkia.ApacheLicenseForever`, offers the identical drawing-session API with no native libraries at all, adding a fully managed 2D drawing engine (`DrawingCanvas`, `DrawingBitmap`, `DrawingPaint`, `DrawingPath`, gradients, pattern fills, blend modes, clipping, save-layers) in the `CodeBrix.Imaging.Drawing.NoSkia` namespace, and a fully managed build of the same SVG renderer (`DrawingSvg`, in `CodeBrix.Imaging.Drawing.NoSkia.Svg`). A third package, `CodeBrix.Imaging.Drawing.GraphicsCore.ApacheLicenseForever`, offers the same API running on CodeBrix.GraphicsCore (Skia with the Graphite GPU renderer on WebGPU) instead of SkiaSharp, and renders drawing sessions straight onto GPU surfaces as well; where a member takes, returns or is named after a SkiaSharp type (`SKCanvas`, `ToSKColor()`), it has CodeBrix.GraphicsCore's name there (`GfxCanvas`, `ToGfxColor()`). The three packages are either/or alternatives — they compile the same drawing-session sources into the same namespaces — so an application references exactly one of them.

CodeBrix.Imaging.Drawing supports applications and assemblies that target Microsoft .NET version 10.0 and later.
Microsoft .NET version 10.0 is a Long-Term Supported (LTS) version of .NET, and was released on Nov 11, 2025; and will be actively supported by Microsoft until Nov 14, 2028.
Please update your C#/.NET code and projects to the latest LTS version of Microsoft .NET.

## Installation

```
dotnet add package CodeBrix.Imaging.Drawing.ApacheLicenseForever
```

Note that the NuGet package ID and the namespaces are different - there is no package named plain `CodeBrix.Imaging.Drawing`:

* NuGet package ID: `CodeBrix.Imaging.Drawing.ApacheLicenseForever`
* Assembly and primary namespace: `CodeBrix.Imaging.Drawing` - i.e. `using CodeBrix.Imaging.Drawing;` - which holds `DrawingSession`, the entry point
* SVG: `CodeBrix.Imaging.Drawing.Svg` (`DrawingSvg`, `DrawingSvgShape`), in its own assembly in the same package
* Additional namespaces: `CodeBrix.Imaging.Drawing.Models` (`DrawingLayer`, `Stroke` and the other model types), `CodeBrix.Imaging.Drawing.Shapes` (the geometric primitives), `CodeBrix.Imaging.Drawing.Rendering` (`DrawingRenderer`, `CanvasCalibration`), `CodeBrix.Imaging.Drawing.Extensions` (the color, geometry and image bridge extensions), and the animation-frame namespaces `CodeBrix.Imaging.Drawing.Animation`, `CodeBrix.Imaging.Drawing.Fills`, `CodeBrix.Imaging.Drawing.Text`, `CodeBrix.Imaging.Drawing.Captions`, `CodeBrix.Imaging.Drawing.SafeAreas`, `CodeBrix.Imaging.Drawing.Planes`, `CodeBrix.Imaging.Drawing.Layout`, `CodeBrix.Imaging.Drawing.Paths`, `CodeBrix.Imaging.Drawing.Images`, `CodeBrix.Imaging.Drawing.Effects`, `CodeBrix.Imaging.Drawing.Painting`, `CodeBrix.Imaging.Drawing.Strokes`, `CodeBrix.Imaging.Drawing.Water`, `CodeBrix.Imaging.Drawing.Formations` and `CodeBrix.Imaging.Drawing.Lottie`

XML documentation (IntelliSense) ships alongside the assemblies.

The package pulls in the following automatically; no version pinning is needed in the consuming project:

* `SkiaSharp` - the rendering engine
* `CodeBrix.Imaging.ApacheLicenseForever` - colors, sizes, image decoding and encoding, and the `Image<Rgba32>` export type
* `CodeBrix.PolygonTools.MitLicenseForever` - the managed polygon clipping engine behind path combining, stroke outlines and inflating
* `CodeBrix.SvgParse.MsplLicenseForever` - the SVG document model the SVG renderer compiles

## CodeBrix.Imaging.Drawing supports:

* Interactive stroke drawing driven by simple pointer events (`PointerPressed` / `PointerMoved` / `PointerReleased`) forwarded from any UI framework's canvas control
* Resolution-independent stroke storage in a calibrated logical space, so drawings survive window resizing, DPI changes, and orientation flips
* Named, colored drawing layers (for example Pain / Numbness / Tingling) with translucent highlighter compositing — overlapping strokes within a layer never double-darken
* Annotating photos and images of any aspect ratio: `DrawingSession.CreateForImage(...)` takes an explicit calibration size — or an explicit `CalibrationSizing.DeriveFromBackgroundImage` choice that computes it from the image — and the parameterless export methods produce the annotated image at its original resolution with no distortion
* Drawing over a background image (such as a black-and-white line diagram), over a solid fill, or over a fully transparent canvas above externally rendered content such as a live video frame
* Incremental rendering with per-layer bitmap caches, so live drawing stays fast at large stroke counts
* Programmatic drawing primitives — lines, arrows, circles, ellipses, rectangles, and polylines/polygons (outline or filled) — using plain coordinates and CodeBrix.Imaging colors, with no low-level graphics knowledge required; ideal for computer-vision-driven annotation of a live video feed
* Clear, per-layer clear, and undo-last-stroke operations (shapes and strokes share one undo history)
* SVG documents rasterized at any scale with explicitly registered fonts (output never depends on system fonts), every filter primitive drawn (and drawn alike in both packages), and placed in a drawing session as elements whose parts are animated by element id and that play the document's own SMIL and CSS animation at the session's time (`DrawingSvg`, `DrawingSvgShape`)
* A setting that keeps SVG documents from fetching what they link to (`DrawingSvg.EnableExternalResources`), for SVGs from people the application does not know
* Lottie animations read from their JSON and played as drawing-session elements at the session's time (loop, ping-pong or hold, speed, frame or marker ranges), with everything not drawn as written reported (`DrawingLottie`, `DrawingLottieShape`)
* Export to PNG or JPEG bytes, to an `SKImage`, to a CodeBrix.Imaging `Image<Rgba32>` for further processing, or as plain straight-alpha RGBA bytes (`ExportPixels`) ready for a video encoder
* Animation-frame building blocks: easing curves (`Easing`, `CubicBezierEasing`), multi-stop color ramps (`ColorRamp`), linear and radial gradient fills (mixed in sRGB, linear light, Oklab or Oklch), text drawn from a font file you register (never a system font; a variable font at the axis values you choose), shape bounds, and whole-frame and per-layer fades
* Pixel planes for generating frames in float colour: per-pixel procedural fills, blur, bloom, vignette and tone curves, compositing, frame transitions (dissolve, wipe at any angle or as an iris, slide, push, fade through a colour), seeded random numbers, coherent noise (caustics too, and noise drawn as an element), the SVG filter primitives (tiling, morphology, displacement, convolution, turbulence, lighting), particles and motion-blur averaging - plain managed arithmetic that gives bit-identical results in both packages - plus session exports into float images and masks (coverage, or the visible alpha)
* An animation model, all opt-in: a timeline with named cues, keyframe tracks (float, point, color; eased per segment, hold keys, loop and ping-pong) bound to properties, element, group and layer transforms, opacity and blend modes, elements and layers that exist only within a time window, transitions between layers, render-time looks (a line drawing, flat colours) and wipes between two renders, shapes rebuilt from the time, a camera with per-layer parallax, layout anchors against the frame or a safe area, a frame-sequence renderer that can use several threads, a UI-free playback controller, and an opt-in debug overlay (timecode, frame number, cues) - a drawing that uses none of it renders exactly as before
* General paths built from lines, curves and arcs (or SVG path data), stroked with caps, joins and dashes and filled with a colour or gradient; draw-on by trimming, motion along a path with tangent rotation, and morphing between paths; paths combined as areas (union, intersection, difference, exclusive-or), strokes turned into fillable outlines and shapes inflated or deflated, in exact integer arithmetic; strokes that keep a fixed width under scaling, point reduction, and sketched, boiling lines - every measurement and every combined outline computed in shared managed code, identical in both packages
* Pictures and sprites as elements (from encoded bytes, raw RGBA/BGRA pixels, CodeBrix.Imaging images or float planes; nearest or bilinear sampling, tint, source rectangle, frames by index or by time), clipping and masks per layer and per group (inside or outside a path, a matte from another layer, an alpha mask from a pixel plane), and drop shadow, glow and blur per element, group or layer (and a layer's tone curve, gamma, vignette and bloom) computed from the drawn pixels with the shared planes blur - sized with the element's scale and the camera's zoom, the shadow's light fixed in the scene or turning with the element
* Text for animation: kerned text (tracked text included); laid-out blocks wrapped to a width, aligned (left, centre, right, justified), spaced and trimmed with an ellipsis, with every line's metrics and every character's box and glyph outline (`TextLayoutEngine`, `TextBlockShape`); typewriter and soft reveals by character, word or line; characters, words and lines as separate elements with staggered entrances (`BindStagger`); outlined, gradient, drawn-on text and text along a path; missing characters reported and drawn as the font's own glyph, a box or nothing; whole-paragraph shaping that keeps each cluster's glyphs and places right-to-left runs right to left (earlier versions' layout as an option); and burned-in captions from SRT or WebVTT placed on a safe area or against the frame (`CaptionTrack`, `DrawCaptions`) - layout computed in shared managed code, identical in both packages
* Painterly tools, computed in shared managed code and identical in both packages: hard-edged masks under one written-down pixel rule (a pixel belongs to a shape when its centre is inside it), ownership maps (which element owns each pixel, gaps filled from the nearest owner; drawn as an element with soft seams), colour pickup (each element takes the mean colour of a picture beneath it), brush textures measured along and across each element, a tapered, bowed brushstroke shape that can paint on, stroke sets (tens of thousands of brushstrokes as one element - brush tips, anchors, boil, flow, colour picked from a picture - drawn by a tile-parallel stroke rasteriser, and stroke-level transitions that turn one painting into another stroke by stroke), a lit surface finish (canvas weave and paint thickness), water (ripple fields with drops, rain, swell and walls seen through as refraction with glints and caustic light, and reflections below a waterline), painting planning (direction fields, detail maps, stroke layout, a painting timeline, palettes and broken colour), and keyframe playback that paints every few seconds in the background and dissolves between
* Motion and formations: point queries on paths (inside, distance to the edge, nearest point, distance between shapes); elements that roll along a path (facing and rolling add, overshoot past the end and settle), trains of elements - or the letters of a word - travelling one path and settling in place; additive and multiplicative bindings that combine whatever their order; layers switched on and off over time at no cost while hidden; formations of many objects arriving along natural-looking paths (a swaying fall, straight, curved, spiralling) to fill a shape in a chosen order (random, centre out, a sweep, or bottom up like a growing heap) on a schedule that completes exactly on time - all computed in shared managed code, identical in both packages; and a frame cache that renders ahead of a moving play head on background threads for live playback
* Social-media and broadcast safe-area guides (advisory presets for Instagram, Facebook, YouTube Shorts, TikTok, broadcast title/action safe and YouTube end screens): an opt-in check of the elements you mark, and an opt-in preview overlay (a light tint with an edge line, adjustable) that never appears in an export unless asked for

## Native assets: one package your application must add

The SkiaSharp native binaries do not arrive transitively. An application built on CodeBrix.Platform gets them from its platform head package; a plain .NET application adds the SkiaSharp native-asset package for each platform it runs on - for example, a Linux console or service app adds:

```
dotnet add package SkiaSharp.NativeAssets.Linux
```

Use the `SkiaSharp.NativeAssets.macOS` or `SkiaSharp.NativeAssets.Win32` variant per platform. Without the matching package the project still compiles, and then fails at run time on the first drawing call with a native-library load error.

## Sample Code

### Drawing on a canvas with highlighter layers

```csharp
using CodeBrix.Imaging;                 // Color, Size
using CodeBrix.Imaging.Drawing;         // DrawingSession
using CodeBrix.Imaging.Drawing.Models;  // DrawingLayer

var session = new DrawingSession();
session.SetBackgroundImage(File.ReadAllBytes("body_map.png"));
session.BackgroundFillColor = Color.White;

DrawingLayer pain = session.AddLayer("Pain", Color.FromRgb(255, 30, 230));
DrawingLayer numbness = session.AddLayer("Numbness", Color.FromRgb(30, 128, 204));
session.ActiveLayer = pain;

// Hook the session to your UI framework's canvas control:
session.RedrawRequested += (s, e) => canvasControl.Invalidate();
// In the control's PaintSurface handler:
//   session.Render(e.Surface, e.Info);
// In the control's pointer handlers (left button):
//   session.PointerPressed(point, viewSize); session.PointerMoved(point, viewSize); session.PointerReleased();

// Save the finished drawing:
byte[] png = session.ExportPng(new Size(1000, 1000));
File.WriteAllBytes("highlighted_body_map.png", png);
```

### Annotating a photo (any aspect ratio)

```csharp
using CodeBrix.Imaging;          // Color, Size
using CodeBrix.Imaging.Drawing;  // DrawingSession, CalibrationSizing

// You explicitly choose the calibrated drawing space: pass a size, or ask for it
// to be derived from the photo's aspect ratio
var session = DrawingSession.CreateForImage(
    File.ReadAllBytes("car_photo.jpg"),
    CalibrationSizing.DeriveFromBackgroundImage);
session.AddLayer("Damage", Color.Red);

// ...wire pointer events and PaintSurface as above, draw on the photo...

// Exports at the photo's original resolution, never distorted
File.WriteAllBytes("car_photo_annotated.png", session.ExportPng());
```

The `samples/PainDiagram` folder of this repository contains a complete reference application that runs on every CodeBrix.Platform Skia head (Windows Win32 and WPF-hosted, Linux X11 / Wayland / framebuffer, macOS) plus native WinUI 3 and WPF heads, all sharing one view model.

## Documentation

The NuGet package includes `AGENT-README.txt`, a complete API reference and usage guide written for AI coding agents - point your agent at that file when it is writing code against this library.

Additional sample code and usage examples are available in the `CodeBrix.Imaging.Drawing.Tests` project:
https://github.com/ellisnet/CodeBrix.Imaging.Drawing/tree/main/tests/CodeBrix.Imaging.Drawing.Tests

## License

CodeBrix.Imaging.Drawing is licensed under the Apache License 2.0 - see the
[LICENSE](https://github.com/ellisnet/CodeBrix.Imaging.Drawing/blob/main/LICENSE) file.

For licensing and provenance information about the open source code included in
this package, see [THIRD-PARTY-NOTICES.txt](https://github.com/ellisnet/CodeBrix.Imaging.Drawing/blob/main/THIRD-PARTY-NOTICES.txt).
