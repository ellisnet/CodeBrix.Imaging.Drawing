================================================================================
MAINTAINER-README: CodeBrix.Imaging.Drawing
Notes for people and agents MAINTAINING this repository — not for package consumers
================================================================================

If you are consuming one of this repository's NuGet packages, read the
AGENT-README file for that package instead (see README-INDEX.txt). Everything
below is about building, testing, packaging and evolving the repository
itself.

PURPOSE AND SCOPE
=================

The repository produces THREE NuGet packages out of NINE projects under
src/. The three packages are deliberate EITHER/OR alternatives: they compile
the same drawing-session source files into the same CodeBrix.Imaging.Drawing
namespaces, so an application references exactly one of them.

  CodeBrix.Imaging.Drawing.ApacheLicenseForever
      Packed by      src/CodeBrix.Imaging.Drawing.Package/
                     CodeBrix.Imaging.Drawing.Package.csproj
      Assemblies     CodeBrix.Imaging.Drawing
                     CodeBrix.Imaging.Drawing.Svg
      Backend        SkiaSharp
      Consumer guide AGENT-README-SKIA.txt

  CodeBrix.Imaging.Drawing.NoSkia.ApacheLicenseForever
      Packed by      src/CodeBrix.Imaging.Drawing.NoSkia.Package/
                     CodeBrix.Imaging.Drawing.NoSkia.Package.csproj
      Assemblies     CodeBrix.Imaging.Drawing.NoSkia
                     CodeBrix.Imaging.Drawing.NoSkia.Svg
      Backend        fully managed (no native libraries at all)
      Consumer guide AGENT-README-NOSKIA.txt

  CodeBrix.Imaging.Drawing.GraphicsCore.ApacheLicenseForever
      Packed by      src/CodeBrix.Imaging.Drawing.GraphicsCore.Package/
                     CodeBrix.Imaging.Drawing.GraphicsCore.Package.csproj
      Assemblies     CodeBrix.Imaging.Drawing.GraphicsCore
                     CodeBrix.Imaging.Drawing.GraphicsCore.Svg
      Backend        CodeBrix.GraphicsCore (Skia m159; raster canvases, and
                     Graphite on WebGPU / Dawn for GPU surfaces)
      Consumer guide AGENT-README-GRAPHICSCORE.txt

The Skia and NoSkia packages are published on nuget.org; the GraphicsCore
package is not yet, because it pins TEMPORARY local-feed builds (see LOCAL
FEED below). All three carry SVG with the same API: the SVG assemblies
compile one copy of the scene compiler and the facade (see SVG IN BOTH
PACKAGES below).

THE GRAPHICSCORE FLAVOUR IS THE SKIA FLAVOUR ON ANOTHER SKIA. Its two
assemblies compile the Skia flavour's sources UNCHANGED (linked, with the
GRAPHICSCORE compile symbol, which only switches their SkiaSharp using
directives to CodeBrix.GraphicsCore.Skia - the same SK* types, ported from
SkiaSharp). So wherever this file compares "both packages", "the two
packages" or "the Skia flavour" with the NoSkia one, it is comparing the two
ENGINES: everything said of the Skia flavour holds for the GraphicsCore
flavour, and the parity suites prove it (see TESTING).

REPOSITORY LAYOUT
=================

src/CodeBrix.Imaging.Drawing/          the SkiaSharp-backed library; the
                                       CANONICAL copy of the drawing-session
                                       sources (the NoSkia project links them)
  DrawingSession.cs                    main entry point (root namespace)
  DrawingSessionOptions.cs             session construction options
  FrameSequenceRenderer.cs             frames N..M of a timeline-driven scene,
                                       optionally on several threads (and the
                                       FrameRenderedCallback delegate); its
                                       KeepSessions pool reuses sessions
  FrameCache.cs                        renders ahead of a moving play head on
                                       background workers (one kept session
                                       each) into a bounded buffer
  CalibrationSizing.cs                 explicit factory sizing choice (enum)
  MaskMeaning.cs                       what an exported mask measures:
                                       coverage or visible alpha (enum)
  SessionBlendMode.cs                  the blend modes of elements, layers
                                       and live renders (enum)
  SessionRenderOptions.cs              a live render's blend mode and opacity
                                       for the whole picture
  SessionReport.cs, SessionReportKind.cs   the session's non-fatal reports
  SessionPaint.cs, SessionPaintKind.cs, LinePaint.cs   a live render's look
                                       (as authored, line drawing, flat)
  SessionWipe.cs, WipeEdge.cs, WipeEdgeKind.cs   the wipe between two renders
  InternalsVisibleTo.cs                grants internals to each flavour's test
                                       assembly (CodeBrix.Imaging.Drawing.Tests,
                                       .NoSkia.Tests and .GraphicsCore.Tests,
                                       because the same sources compile into
                                       all three) and to its SVG assembly
  Models/                              DrawingElement, Stroke, StrokePoint,
                                       DrawingLayer, and the animation model's
                                       DrawingTransform, DrawingCamera,
                                       DrawingAnimations, AnimationBinding,
                                       AnimatedProperty, StaggerOptions,
                                       StaggerOrder, ElementAxes, BindingMode,
                                       PathTravelOptions, PathTrain(+Car,
                                       Options), and the internal AngleUnits
                                       (the one degrees/radians conversion)
  Shapes/                              DrawingShape + Line/Arrow/Circle/Ellipse/
                                       Rectangle/Polyline/Text/Particles shapes,
                                       DrawingGroup, AnimatedShape, PathShape,
                                       ImageShape, SpriteShape, TextBlockShape,
                                       BrushStrokeShape, NoiseShape (+Options;
                                       noise computed per output pixel),
                                       OwnershipShape (+Options; a coloured
                                       ownership map with soft seams),
                                       ParticleEdgeMode, BrushStrokesShape
                                       (+Options; a stroke set drawn by the
                                       stroke rasteriser, see THE STROKE
                                       RASTERISER below)
  Paths/                               PathGeometry (+Builder, Contour, Segment,
                                       Point, Polyline, FillRule), PathMorph,
                                       PathStrokeStyle (+Cap, Join),
                                       PathBooleanOperation, the internal
                                       PathMath (Bezier arithmetic, Wang's
                                       formula, de Casteljau),
                                       SvgPathDataParser and PathClipper (path
                                       combining, simplify, stroke-to-outline
                                       and inflate through CodeBrix.PolygonTools
                                       - see PATH COMBINING below), and
                                       PathAreaQuery (the point queries: a
                                       geometry flattened once, kept per
                                       tolerance, float arithmetic),
                                       StrokeWidthMode, SketchOptions and the
                                       internal PathPointReducer (ReducePoints)
                                       and PathSketcher (Sketch). Geometry in
                                       shared managed double arithmetic; the
                                       only backend types are the path
                                       converters (ToBackendPath and the
                                       From/To escape hatches)
  Images/                              ImageSource (pictures, stored as
                                       unpremultiplied backend bitmaps),
                                       SpriteSheet, ImageSampling, SpritePlayback
  Effects/                             DrawingEffects (shadow/glow/blur values),
                                       ShadowDirection and DrawingMask (+Kind),
                                       DrawingFrameOperations (+ FrameToneCurve,
                                       FrameVignette, FrameBloom: a layer's
                                       tone curve, gamma, vignette and bloom)
  Fills/                               ShapeFill, GradientFill, Linear/Radial
                                       gradient fills, ColorStop, GradientSpread,
                                       ColorInterpolation and ColorMix (the
                                       sRGB / linear / Oklab / Oklch mixing)
  Animation/                           Easing, EasingKind, StepPosition,
                                       CubicBezierEasing, ColorRamp,
                                       AnimationTimeline, TimelineCue,
                                       Keyframe, KeyframeTrack and the
                                       Float/Point/Color/Bool tracks, TrackLoopMode,
                                       PlaybackController (no session
                                       knowledge)
  Layout/                              DrawingLayout, LayoutAnchor,
                                       LayoutPosition, LayoutReference
  Text/                                FontRegistry, TextAlign, MissingCharacter,
                                       MissingCharacterMode (+ the internal
                                       MissingGlyphs: cmap lookups and the
                                       hollow box), the text-block
                                       engine (TextLayoutEngine, its options,
                                       run descriptors and result types:
                                       lines, clusters, pieces), the text
                                       enums (TextShapingMode among them),
                                       and the internals TextShaping
                                       (one run shaped by CodeBrix.Imaging.Fonts,
                                       mapped back to text clusters; or, for
                                       whole-paragraph shaping, shaped once
                                       with its glyphs kept per cluster) and
                                       TextOutline (single-line TextShape
                                       layout, glyph outline storage)
  Captions/                            CaptionTrack/Cue/Style/Format,
                                       CaptionPlacement, the
                                       internal SRT/WebVTT CaptionParser, and
                                       CaptionPresenter (cues -> text blocks
                                       on boxes, placed with DrawingLayout)
  SafeAreas/                           safe-area guides, presets, check results
                                       and the preview overlay
  Rendering/                           DrawingRenderer, CanvasCalibration,
                                       DebugOverlay(+Corner), and the internal
                                       ElementPainter (draws transformed,
                                       faded, grouped, masked and animated
                                       elements, and elements with effects),
                                       EffectProcessor (shadow/glow/blur from
                                       read-back pixels via the planes
                                       arithmetic), PaintContext, and the
                                       internal BlendModes (the one
                                       SessionBlendMode -> canvas mapping) and
                                       FixedWidthStroke (strokes measured in a
                                       reference space), the look pieces
                                       (SceneLook: the thread's current look;
                                       LookPainter: shapes drawn in it;
                                       LookColors: representative colours),
                                       DeviceRaster (pixels computed per output
                                       pixel and put down 1:1), LayerFrame (a
                                       layer's frame operations and transition
                                       pass) and LayerTransitionState,
                                       LayerSurfacePass (a layer's surface
                                       finish and water, per pixel) and
                                       HeightSink (a finished layer's height
                                       record), and the
                                       hard-edged pair: HardEdgeRasterizer
                                       (THE pixel rule, plus the double
                                       HardEdgeMatrix) and CoverageCollector
                                       (elements -> areas in output pixels)
  Painting/                            the painterly tools: DrawingOwnershipMap
                                       (with the exact nearest fill),
                                       ElementPixel, KeyframePlayer,
                                       KeyframePaintCallback,
                                       PlaneKeyframePlayer and their internal
                                       KeyframeCache (one background worker,
                                       bounded cache); the painting planning
                                       and colour: DirectionField (+ the
                                       options, DirectionGuide), DetailMap
                                       (+ EdgeDetailOptions), StrokeLayout (+
                                       StrokeSize, options), PaintingTimeline
                                       (+ PaintingStage, StrokeOrder),
                                       ColorRules (+ PaintPalette,
                                       PaletteMode, BrokenColor) and the
                                       internal PictureMeasures (luminance,
                                       Sobel, bilinear) - shared managed code
                                       on Planes types; no backend type
  Strokes/                             stroke sets: BrushStrokeRecord,
                                       BrushStrokeSet, BrushTip(s),
                                       StrokeAnchor, StrokeBoil, StrokeFlow,
                                       StrokePickup, StrokeColorSource,
                                       stroke-level transitions
                                       (BrushStrokeMorph, StrokePair,
                                       StrokePairingOptions, the internal
                                       StrokePairKind), and the internal
                                       StrokeRasterizer and StrokeColorMath
                                       (see THE STROKE RASTERISER below) -
                                       shared managed code, no backend type
  Water/                               ripple fields and what is seen through
                                       them: RippleField, RippleDrop,
                                       RippleOptions, RippleRain,
                                       RippleSwell, SwellWave, WaterSource
                                       (+ Kind), WaterRefraction,
                                       WaterGlints, CausticLight,
                                       WaterReflection, and the internal
                                       RippleMath (packing and per-point
                                       evaluation), RippleSample and
                                       WaterTap - shared managed code, no
                                       backend type
  Lottie/                              Lottie animations: DrawingLottie (the
                                       document), DrawingLottieShape (the
                                       session element) and its session
                                       extension, the play options, ranges,
                                       markers, image assets, warnings and the
                                       draw list (LottieDrawList and its
                                       commands, paints, LottieStroke);
                                       Internal/ (the JSON reader, the
                                       recording sink, group folding, the
                                       canvas painter, double-precision path
                                       and affine helpers) and Velato/ (the
                                       evaluated model, values and renderer,
                                       translated from the velato crate - see
                                       LOTTIE below and PROVENANCE)
  Formations/                          many objects filling a shape: FormationArea
                                       (geometry or mask; the internal
                                       MaskDistance exact distance transform),
                                       FormationTargets and options, the
                                       IArrivalOrder family, FormationPose, the
                                       IArrivalPath styles (ArrivalMath holds
                                       their shared checks), ArrivalSchedule +
                                       ArrivalRateProfile, FormationMember and
                                       FormationElements (made by
                                       DrawingAnimations.BindFormation)
  Extensions/                          ImagingBridgeExtensions,
                                       ColorBridgeExtensions,
                                       GeometryBridgeExtensions
  Planes/                              float planes and images (DrawingPlane,
                                       DrawingPlaneImage), their filters,
                                       DrawingTransition (+ DrawingWipeProfile),
                                       DrawingRandom, DrawingNoise, the
                                       particle system and the motion-blur
                                       accumulator, DrawingFilterPrimitives (the
                                       SVG filter primitives tile, morphology,
                                       displacement, convolution, turbulence and
                                       lighting, with DrawingTurbulence,
                                       DrawingLightSource and their enums; the
                                       internal TurbulenceNoise is the
                                       specification's reference noise);
                                       PlaneKernels holds the
                                       shared internal arithmetic, ShaderNoise
                                       the reference renderer's on-screen noise
                                       (see THE GPU-HASH NOISE below) and
                                       WorkingColorSpace the internal
                                       colour-space switch. Pure managed code on
                                       CodeBrix.Imaging value types - it must
                                       never reference SkiaSharp or the NoSkia
                                       engine, which is what makes its results
                                       bit-identical in both packages

src/CodeBrix.Imaging.Drawing.NoSkia/   the managed workalike engine plus the
                                       LINKED drawing-session sources
  Drawing*.cs                          the SkiaSharp-shaped public types
                                       (DrawingCanvas, DrawingBitmap,
                                       DrawingPaint, DrawingPath, ... )
  Pictures/                            the public display-list surface:
                                       DrawingPicture, DrawingCommand and its
                                       command records, DrawingTextStyle,
                                       IDrawingCommandVisitor,
                                       IDrawingTextOutliner,
                                       DrawingFontSlant/Weight/Width,
                                       DrawingTextAlign - a grouping folder
                                       whose files stay in the root
                                       CodeBrix.Imaging.Drawing.NoSkia
                                       namespace
  Raster/                              internal rasterizer: Bezier flattening,
                                       stroke outlining, dash splitting,
                                       scanline polygon filling, blending,
                                       shader/paint sources, and
                                       StrokeOutlineCache (recent stroke
                                       outlines - see THE ANIMATION MODEL)
  NoSkiaTypeAliases.cs                 the global using aliases (see below)
  NoSkiaInternalsVisibleTo.cs          grants internals to the .NoSkia.Svg
                                       assembly

src/CodeBrix.Imaging.Drawing.NoSkia.Svg/   the managed SVG renderer, and the
                                       ONE copy of the SVG sources both
                                       packages compile (see SVG IN BOTH
                                       PACKAGES below)
  ShimSkiaSharp/, Model/, SceneGraph/  the VENDORED scene compiler (display
                                       list + model + scene graph) - shared
  DrawingSvg.cs                        the public facade - shared
  DrawingSvgShape.cs, DrawingSvgPart.cs, DrawingSvgAspect.cs,
  DrawingSvgSessionExtensions.cs       the SVG session element and its
                                       per-part overrides (public, at the
                                       assembly root like the facade) - shared
  DrawingSvg.Backend.cs                the managed backend's part of the
                                       facade (picture conversion,
                                       re-recording) - NoSkia only
  Rendering/                           shared: ImagingSvgAssetLoader (text
                                       layout and image identification on
                                       CodeBrix.Imaging), SvgFontRegistry (in
                                       both compiles; NoSkiaFontRegistry.cs,
                                       its obsolete earlier name, is NoSkia
                                       only and not linked),
                                       ShimPathConverter (shim paths and clip
                                       paths to backend paths: the one copy
                                       of that arithmetic), SvgFilterPrimitiveRunner
                                       (the shared filter primitives - see SVG
                                       FILTER PRIMITIVES IN SHARED MANAGED
                                       CODE) and SvgPartRenderer
                                       (re-records the scene with part
                                       overrides - see SVG ELEMENTS below);
                                       NoSkia only: the display-list
                                       replayer (NoSkiaModel),
                                       DrawingPictureConverter,
                                       ImagingTextOutliner,
                                       NoSkiaImageFilterFactory,
                                       NoSkiaTextRenderer

src/CodeBrix.Imaging.Drawing.NoSkia.Package/   packaging-only project (no code)

src/CodeBrix.Imaging.Drawing.Svg/      the Skia flavour's SVG assembly: LINKS
                                       the shared SVG sources above and adds
                                       its SkiaSharp backend
  SvgTypeAliases.cs                    global aliases Drawing* -> SkiaSharp
                                       SK* for the linked sources (the mirror
                                       of NoSkiaTypeAliases.cs)
  DrawingSvg.Backend.cs                the SkiaSharp backend's part of the
                                       facade
  Rendering/SkiaSvgModel.cs            records the compiled display list as
                                       an SKPicture (adapted from
                                       CodeBrix.SkiaSvg's SkiaModel)
  Rendering/SkiaManagedFilterLayer.cs  a filtered layer evaluated by the
                                       shared managed filter code when drawn

src/CodeBrix.Imaging.Drawing.Package/  packaging-only project (no code) for
                                       the Skia package

src/CodeBrix.Imaging.Drawing.GraphicsCore/   the GraphicsCore flavour: no
                                       sources of its own - it LINKS every
                                       source of src/CodeBrix.Imaging.Drawing
                                       with GRAPHICSCORE defined, and
                                       references CodeBrix.GraphicsCore
src/CodeBrix.Imaging.Drawing.GraphicsCore.Svg/   its SVG assembly: no
                                       sources of its own - it links exactly
                                       what src/CodeBrix.Imaging.Drawing.Svg
                                       compiles (the shared SVG sources and
                                       that project's own files) with
                                       GRAPHICSCORE defined
src/CodeBrix.Imaging.Drawing.GraphicsCore.Package/   packaging-only project
                                       (no code) for the GraphicsCore package

tests/                                 see TESTING below
samples/                               sample applications, each with its own
                                       solution; see EXTRAS-README.txt

Root solutions:
  CodeBrix.Imaging.Drawing.slnx          cross-platform: every src project and
                                         every test project; builds with the plain
                                         .NET SDK on Linux/macOS/Windows (the
                                         GraphicsCore suites RUN on Linux x64 only:
                                         the only CodeBrix.GraphicsCore platform
                                         package so far)
  CodeBrix.Imaging.Drawing.Windows.slnx  a Windows-host superset that additionally
                                         carries the sample's native WinUI 3 and
                                         WPF heads

The library layers cleanly: Animation, Fills, Text, Planes, Paths (no session
knowledge; Paths uses CodeBrix.PolygonTools) -> Images, Effects -> Models +
Shapes (DrawingAnimations binds Animation tracks to them) -> Rendering,
SafeAreas, Layout -> Captions (builds shapes, places them with Layout) ->
DrawingSession and FrameSequenceRenderer (facade, plus the SafeAreas check)
-> Extensions (the CodeBrix.Imaging bridge). Formations sits beside Models: its
pure parts (areas, targets, orders, poses, arrival styles, schedules) use only
Paths and Planes; DrawingAnimations.BindFormation turns them into session
elements. Painting sits beside Rendering: its maps are made
by DrawingRenderer.RenderToOwnershipMap and its players use only Planes;
its planning uses Planes, Paths and Formations. Strokes (records, tips,
the stroke rasteriser) uses Planes, Models (anchors) and Painting (colour
rules); BrushStrokesShape in Shapes draws it through DeviceRaster. Water uses
Planes and Images only; the renderer's LayerSurfacePass applies it (and a
layer's SurfaceFinish, which lives in Effects) to layer bitmaps. Planes
depends only on System and CodeBrix.Imaging; the session side uses it
(DrawingRenderer.RenderToPlaneImage/RenderToMask, ParticlesShape) and never
the other way round. Nothing in src/ references any UI framework, and
nothing may start to.

THE LINKED-SOURCE / NOSKIA-SYMBOL MECHANISM (three assemblies, one code copy)
============================================================================

This is the single most important thing to understand before editing
anything under src/.

1. There is exactly ONE copy of the drawing-session code, and it lives in
   src/CodeBrix.Imaging.Drawing/. The NoSkia project pulls it in with

       <Compile Include="..\CodeBrix.Imaging.Drawing\**\*.cs"
                Exclude="..\CodeBrix.Imaging.Drawing\bin\**;..\CodeBrix.Imaging.Drawing\obj\**"
                LinkBase="Shared" />

   so a change to DrawingSession.cs changes both packages at once. Never
   copy a shared source file into the NoSkia project.

2. The NoSkia project defines the NOSKIA compile symbol. In the shared
   sources that symbol switches their `using SkiaSharp;` directives to
   `using CodeBrix.Imaging.Drawing.NoSkia;`, where the workalike types live.
   The GraphicsCore project links the same sources (the same Compile item)
   and defines GRAPHICSCORE, which switches them to
   `using CodeBrix.GraphicsCore.Skia;`. The pattern in every shared file that
   names an engine type:

       #if NOSKIA
       using CodeBrix.Imaging.Drawing.NoSkia;
       #elif GRAPHICSCORE
       using CodeBrix.GraphicsCore.Skia;
       #else
       using SkiaSharp;
       #endif

   A Skia-flavour-only file that must spell SkiaSharp.X fully qualified (the
   SVG backend, where the vendored shim types carry the same SK names) adds
   `#if GRAPHICSCORE` / `using SkiaSharp = CodeBrix.GraphicsCore.Skia;` /
   `#endif` instead, so its text stays as it is; SvgTypeAliases.cs (and the
   test suite's SvgTestTypeAliases.cs) carry their alias list twice, in an
   #if GRAPHICSCORE / #else pair - global alias targets cannot go through
   another alias. A new shared file that names an engine type follows the
   same pattern, or the GraphicsCore build fails.

3. NoSkiaTypeAliases.cs is the ONE deliberate exception to the family's
   "no global usings" convention. It carries a global using alias per
   SkiaSharp type name (SKCanvas -> DrawingCanvas, SKColor -> DrawingColor,
   and so on), which is what lets the shared sources keep spelling the SK
   names and stay byte-identical between the two packages. The consumer-facing
   rename map in AGENT-README-NOSKIA.txt is generated from this file - when
   you add an alias here, update that map.

4. The SVG renderer is a SEPARATE assembly on purpose: the vendored shim
   types are literally named SKPaint/SKCanvas/..., and they would collide
   with the global aliases if they were compiled into the core NoSkia
   assembly. Because that Svg assembly references the core assembly, neither
   project can pack the pair on its own - hence the packaging-only project.
   The Skia flavour has the same pair for the same reason:
   src/CodeBrix.Imaging.Drawing.Svg references src/CodeBrix.Imaging.Drawing,
   and src/CodeBrix.Imaging.Drawing.Package packs both.

5. GenerateDocumentationFile is ON for every project that has code,
   including src/CodeBrix.Imaging.Drawing.NoSkia.Svg
   (CodeBrix.Imaging.Drawing.NoSkia.Svg.csproj sets it to true, and the
   packaging project packs the resulting
   CodeBrix.Imaging.Drawing.NoSkia.Svg.xml). The vendored code does not
   carry complete XML documentation, and suppressing CS1591 is never done
   in this repository - what keeps that assembly CS1591-clean is the
   internalize pass (internalize-surface.sh, see the re-vendoring recipe):
   it makes the vendored types internal and demotes their "///" doc
   comments to "//", so only the documented facade remains public. New code
   written for that assembly still documents every public member. The
   fourth project, CodeBrix.Imaging.Drawing.NoSkia.Package, has no code of
   its own and therefore generates no documentation file.

BUILDING
========

    dotnet restore CodeBrix.Imaging.Drawing.slnx
    dotnet build CodeBrix.Imaging.Drawing.slnx

- Everything targets net10.0 and nothing else. netstandard targets are not
  used anywhere in this repository.
- global.json at the root pins the SDK: version 10.0.404 with rollForward
  latestFeature and allowPrerelease false, so the newest installed 10.0 SDK
  at or above 10.0.404 builds the repository (never a later major or minor
  release, never a preview). It also selects the Microsoft.Testing.Platform
  test runner.
- GeneratePackageOnBuild is TRUE on the packable projects (the three
  packaging-only projects), so an ordinary build produces .nupkg files (see
  PACKAGING AND PUBLISHING).
- No sample is in the root cross-platform solution; each sample has its own
  solution under samples/ (EXTRAS-README.txt). Samples other than
  PainDiagram consume the library by PackageReference; to try unpublished
  library changes in one, restore it with an extra --source pointing at a
  local folder holding this build's .nupkg files. The repository's
  nuget.config adds exactly one extra source, the TEMPORARY local feed of
  LOCAL FEED below; never add another.
- PENDING SVGPARSE REPLACEMENTS: two reflection workarounds stand in for
  public CodeBrix.SvgParse API that exists in that library's source but is
  not yet in the pinned (published) package. Once a CodeBrix.SvgParse with it
  is published and pinned in both SVG projects:
  (1) delete src/CodeBrix.Imaging.Drawing.NoSkia.Svg/DocumentAnimation/
      SvgElementAttributes.cs and, in SvgDocumentAnimation.Apply, keep
      element.CaptureAttribute(name) snapshots in _originals and put them
      back with element.RestoreAttribute(snapshot) (the snapshot restores
      backing-field geometry too; keep SvgElementAttributesTests, retargeted
      at the snapshot calls);
  (2) in SceneGraph/SvgParseInternalsShim.cs, replace WithTemporaryParent by
      the public SvgElement.WithTemporaryParent and SetParent by
      SvgElement.SetDetachedParent at their "Vendoring change:" call sites,
      then drop the _parent field reflection (GetAttributes stays until the
      vendored GetAcyclicGradient no longer needs the collection).
  Both workaround sites carry a comment saying so. Re-run the trimmed
  publish check (NOTES, TRIMMING) afterwards.
- The Windows-only solution needs Windows build tooling for the sample's
  native WinUI 3 head; the src projects and the test projects build
  everywhere.

TESTING
=======

    dotnet test CodeBrix.Imaging.Drawing.slnx

Five test projects, plus a folder of linked helper sources:

  tests/CodeBrix.Imaging.Drawing.Tests
      The canonical suite, against the SkiaSharp backend. References the
      SkiaSharp.NativeAssets.{Linux,macOS,Win32} packages so it runs
      anywhere. Contains the pixel-level rendering assertions. It also
      LINKS the flavour-neutral SVG tests of the NoSkia suite (the other
      direction of the usual linking: SvgReferenceTests, Svg/DrawingSvgTests,
      DrawingSvgSceneTests, DrawingSvgShapeTests, DrawingSvgSurfaceTests,
      DrawingSvgWarningTests, SvgFontRegistryTests (also the face matching,
      replacements and variable instances), DrawingSvgAnimationTests,
      DrawingSvgDocumentAnimationTests, DrawingSvgAdditionsTests,
      SvgAdditionsReferenceTests, SvgFilterReferenceTests,
      DrawingSvgFilterPrimitivesTests, DrawingSvgReferenceCycleTests) and runs them against
      the Skia flavour's SVG assembly - the committed reference images
      included. Their Drawing* engine names resolve through
      TestSupport/SvgTestTypeAliases.cs (empty under NOSKIA); their NOSKIA
      conditionals pick each package's namespaces. Tests that walk the
      managed display list stay NoSkia-only.

  tests/CodeBrix.Imaging.Drawing.NoSkia.Tests
      The SAME session suite - linked sources, NOSKIA symbol, plus a link to
      NoSkiaTypeAliases.cs - run against the managed backend, so both
      backends must satisfy every behavioral guarantee. Needs NO native
      library. On top of the linked session suite it carries its own
      authored files:
        - the engine suite: DrawingPathTests, DrawingShaderTests,
          DrawingShaderPatternTests, DrawingColorFilterTests,
          DrawingBlendModeExtensionsTests, DrawingImageFilterScaleTests,
          SvgFilterScaleTests, StrokeOutlineCacheTests (+
          DrawingSurfaceMemoryTests in the same file)
        - Pictures/: DrawingCanvasPictureTests, DrawingPictureTests
        - Svg/: DrawingSvgTests, DrawingSvgSceneTests, DrawingSvgSurfaceTests,
          DrawingSvgFixtureTests, DrawingSvgWarningTests,
          DrawingPictureConverterTests, SvgFontRegistryTests,
          DrawingSvgAnimationTests (ports of the reference crate's SMIL and
          CSS host tests), DrawingSvgDocumentAnimationTests,
          DrawingSvgAdditionsTests (ports of its bounds tests),
          SvgAdditionsReferenceTests, SvgFilterReferenceTests,
          DrawingSvgFilterPrimitivesTests, DrawingSvgReferenceCycleTests
          (documents with reference cycles: each first checks that the
          compiler's reference guard and the gradient chain walk are in
          place, so a regression fails an assertion instead of overflowing
          the stack, and renders under a time limit),
          NoSkiaFontRegistryTests (the obsolete earlier name still compiles
          and works - the one place the repository uses it, under a local
          pragma)
        - NoSkiaPublicSurfaceTests.cs, the exported-surface guard described
          under the re-vendoring recipe
        - SvgReferenceTests.cs, which renders every sample SVG through
          DrawingSvg and compares against the committed reference PNGs.

  tests/CodeBrix.Imaging.Drawing.ParityTests
      References BOTH drawing libraries at once through extern aliases
      "skia" and "noskia" (the two assemblies declare the same types in the
      same namespaces, so aliases are the only way to hold them together).
      SessionParityTests.cs renders identical scenes through both backends
      and asserts near-identical pixels. SvgParityTests.cs renders every
      tests/SvgAssets/*.svg through the SkiaSharp SVG stack
      (CodeBrix.SkiaSvg, referenced ONLY by this test project) and through
      the NoSkia SVG renderer. SvgFlavourParityTests.cs compares the two
      packages' OWN SVG renderers directly: every sample within the ordinary
      image tolerance (SvgTestAssets.GetFlavourTolerance), the scene tree,
      bounds, declared sizes, warnings and part bounds EXACTLY,
      positioned-glyph text and an embedded image, an SVG element animated
      per part, and the exported API (the same types and members once the
      engine types and the registry's name are folded together).
      PackageContentTests.cs opens the newest package each packaging project
      produced (the suite references the three projects so a test build
      packs them) and checks its files and declared dependencies - the Skia
      package carries the SVG assembly, CodeBrix.SvgParse and exactly the
      pinned SkiaSharp, and nothing HarfBuzz; the GraphicsCore package
      depends on CodeBrix.GraphicsCore instead of SkiaSharp and on no
      platform package; the three declare the NoSkia package's dependencies
      at equal versions; each carries the AGENT-README written for it.
      THE THIRD FLAVOUR: the suite also references the GraphicsCore flavour
      and its SVG assembly under the alias "graphicscore" (its SVG assembly
      declares the Skia flavour's SVG namespaces, so it needs the alias too)
      and the CodeBrix.GraphicsCore.LinuxX64 platform package - SkiaSharp's
      and CodeBrix.GraphicsCore's natives load side by side in one process.
      GraphicsCoreFlavourParityTests.cs (with GraphicsCoreSessionAdapter and
      GraphicsCoreFrameAdapter, the adapters of the graphicscore alias)
      compares the GraphicsCore flavour with the Skia flavour: the same
      exported API (core and SVG assemblies, SK types folded), and session
      scenarios, frames, masks, overlays, every SVG sample (plus the filter
      and addition samples) and every Lottie document drawn within the
      image tolerance AND byte for byte - the two builds of Skia m159
      rasterise alike on Linux x64. If a future CodeBrix.GraphicsCore build
      makes that byte-for-byte check fail by a level, keep the tolerance
      check and decide about the exact one; do not loosen anything else.

  tests/CodeBrix.Imaging.Drawing.GraphicsCore.Tests
      The canonical suite again, against the GraphicsCore flavour: it LINKS
      every source of tests/CodeBrix.Imaging.Drawing.Tests plus exactly the
      files that project links itself (keep that list equal to the Skia
      suite's), with GRAPHICSCORE defined (the same #elif GRAPHICSCORE
      usings as the library sources), and references the
      CodeBrix.GraphicsCore.LinuxX64 platform package for the natives. Its
      OWN files are under Graphite/: a session rendered straight onto a
      Graphite surface on a WebGPU (Dawn) device - as on a raster canvas, its
      live caches kept across GPU frames, SVG and Lottie elements included.
      They need a WebGPU adapter (a Vulkan driver) and FAIL without one.
      GRAPHITE AND RASTER IMAGES: the renderer composites its layers' cached
      bitmaps onto the target canvas as raster images, and Graphite drops a
      raster image unless the recorder was created with an image provider
      that uploads it (GraphiteTestDevice creates one; the consumer guide
      says so).

  tests/CodeBrix.Imaging.Drawing.GraphicsCore.ParityTests
      The parity suite again, with the GraphicsCore flavour in the skia
      seat: it LINKS every source of tests/CodeBrix.Imaging.Drawing.ParityTests
      except PackageContentTests.cs, SvgParityTests.cs and GraphicsCore*.cs
      (they do not involve the skia seat, or need both Skia flavours at
      once) and binds the "skia" alias to the GraphicsCore flavour, so
      every guarantee the Skia flavour keeps against the NoSkia flavour is
      checked for the GraphicsCore flavour too. GRAPHICSCORE is defined for
      the few places that differ: the canvases the skia seat draws on, the
      assembly name the alias check expects, and
      FilterPrimitivesParityTests' comparison with CodeBrix.SkiaSvg's native
      filters (SkiaSharp-typed; compiled out here). With the graphicscore
      comparisons of the parity suite, the parity is three-way.

  tests/Shared/
      ImageComparison.cs and SvgTestAssets.cs, linked into the test
      projects (the canonical suite takes ImageComparison.cs for the
      pinned-output test and SvgTestAssets.cs for the linked SVG tests). Not
      a project of its own.

  The animation-frame features have their own files in the canonical
  suite (DrawingSessionPixelExportTests, DrawingSessionOpacityTests,
  DrawingSessionPlaneExportTests, and the Animation/, Fills/, Text/,
  SafeAreas/ folders plus Shapes/TextShapeTests, Shapes/ShapeBoundsTests and
  Shapes/ParticlesShapeTests); they link into NoSkia.Tests like the rest.
  Planes/ holds the plane, filter, transition, random, noise, particle and
  accumulator tests (linked into the NoSkia suite like every other file
  there); they pin exact values derived from the documented arithmetic, and
  PlaneKernelsTests pins thread-count independence through an internal,
  thread-local MaxDegreeOfParallelism hook.
  Text tests use the committed tests/SvgAssets/Fonts/OpenSans-Regular.ttf,
  located from the source file's own path by TestSupport/TestAssets.cs, and
  the committed tests/SvgAssets/Fonts/Roboto-Regular.ttf (OFL-Roboto.txt
  beside it) - the KERNING TEST FONT: Open Sans carries no kerning data,
  Roboto carries GPOS kern pairs and fi/ffi ligatures. Open Sans has Hebrew
  (the right-to-left tests use it); Roboto has none.
  tests/SvgAssets/Fonts/Roboto.ttf is the VARIABLE Roboto (wght 100..900,
  wdth 75..100; the same OFL-Roboto.txt), byte for byte from
  CodeBrix.Platform.Fonts.Roboto; it declares the same family and style as
  Roboto-Regular.ttf, which the registry tests use on purpose. Text/KerningTests,
  Text/TextLayoutEngineTests, Shapes/TextBlockShapeTests, Captions/ and
  Models/DrawingAnimationsStaggerTests cover the text blocks; they link into
  the NoSkia suite like everything else. ParityTests/TextParityTests asserts
  every layout value (line metrics, cluster positions, glyph outlines as SVG
  path data, text along a path, caption placement, stagger states) EQUAL
  across the two assemblies, and the drawn text within the image tolerance.
  The NoSkia suite's Svg/DrawingSvgShapeTests cover the SVG session element
  with inline documents (not in tests/SvgAssets, whose every .svg is a
  reference-image fixture).
  ParityTests/FrameParityTests.cs (through IFrameAdapter and its two
  implementations) asserts that what these features COMPUTE in managed code
  - easing values, ramp colors, text widths and outline bounds, safe-area
  zones and findings, particle data - is identical between the backends,
  and that what they draw (gradients, text, fades, overlays, raw frames,
  plane-image and mask exports, particle dots) is within the image
  tolerance; it also asserts that each backend's plane-image export holds
  exactly its own raw frame and a one-layer mask exactly its own alpha.
  ParityTests/PlaneParityTests.cs runs identical plane work through both
  assemblies and asserts BYTE-FOR-BYTE equality - no tolerance, because
  nothing there goes through a rasterizer.
  The animation model has its own files in the canonical suite
  (DrawingSessionAnimationTests, FrameSequenceRendererTests, Animation/
  timeline, track and playback tests, Models/ transform, camera and binding
  tests, Shapes/DrawingGroupTests, Layout/, SafeAreas/
  SafeAreaTransformedCheckTests, Rendering/DebugOverlayTests).
  DrawingSessionAnimationTests compares the live render after any sequence
  of seeks with a fresh render (byte for byte), and reads the renderer's
  internal LayerFullRedrawCount to prove that time-keyed elements appearing
  in order stay incremental. ParityTests/AnimationParityTests.cs asserts the
  computed values equal across the two assemblies and the drawn frames
  (including multi-threaded frame sequences) within the image tolerance.
  DrawingSessionPinnedOutputTests pins a scene that uses none of the
  animation model - its export AND its live, cached render - to PNGs in
  tests/CodeBrix.Imaging.Drawing.Tests/References, one pair per package,
  rendered on Linux x64 by the library before the animation model existed.
  The NoSkia suite compares byte for byte (the managed rasterizer is the
  same code on every OS). The SkiaSharp suite compares through the shared
  ImageComparison tolerance (tests/Shared/ImageComparison.cs, linked into
  that project for this test), because Skia's native rasterizer may
  anti-alias a few edge pixels differently on Windows or macOS; the exact
  guarantee is pinned instead by two tests that run in BOTH suites within
  one run: the cached live render (three renders while the scene grows)
  equals one fresh render byte for byte, and merely constructing animation
  objects (timeline, transform, group, camera, track; Time = 0, Camera =
  null) changes no exported or live byte. Together they are the guard that
  unanimated drawings keep their pixels. The references are raw bytes stored
  as PNG (the live one holds the canvas's own bytes, so premultiplied for
  Skia) and are never regenerated as part of a change; a missing file is
  written only when CREATE_PINNED_REFERENCES=1 is set.
  Paths, pictures, masks and effects have their own files: Paths/ (exact
  geometry values; PathGeometryCombiningTests for combining, stroke
  outlines and inflating, by exact areas and bounds), Images/, Effects/,
  Shapes/PathShapeTests, ImageShapeTests (pictures and sprites), ShapeOutlineTests and
  Models/PathAnimationTests; the masked/effect tests also compare a live
  render after changes with a fresh one byte for byte.
  Rendering/EffectProcessorTests pins the effect-size rule (radius scale,
  scene-fixed and turning offsets) exactly; Effects/DrawingEffectsTests
  checks it in pixels and renders one turned, scaled, zoomed scene at 1x and
  2x, comparing after a 2x downsample (resolution independence).
  ParityTests/PathCombiningParityTests.cs asserts combined paths, stroke
  outlines, inflated shapes and merged glyph outlines EQUAL across the two
  assemblies (SVG path data of every result), and draws them, transformed
  effects and both mask meanings within the image tolerance.
  The painterly tools: DrawingSessionHardEdgedMaskTests (exact pixels of
  the rule, ties included), Painting/DrawingOwnershipMapTests (numbering,
  counts, bounds, the nearest fill against a brute-force search and its tie
  rule, seams, colour pickup incl. half-size and transparent sources, brush
  textures, thread-count independence), Painting/KeyframePlayerTests (frames
  equal DrawingTransition on the spot after seeks, painting ahead, one
  worker, failures, disposal, the banded parallel dissolve) and
  Shapes/BrushStrokeShapeTests. ParityTests/PaintingParityTests.cs reduces
  every result of a scene that touches each route into the rule (filled and
  outlined shapes, glyphs, freehand stroke, brushstrokes, a turned group,
  a camera with parallax, a letterboxed non-integral fit, both backgrounds)
  to a SHA-256 and asserts the two assemblies EQUAL.
  The motion and formation tools: Paths/PathGeometryQueryTests,
  Animation/KeyframeDerivationTests, Models/DrawingAnimationsCombineTests,
  Models/PathTravelTests, Formations/FormationTests (including a live render
  of a formation that stays incremental and equals a fresh one),
  DrawingLayerVisibilityTests, FrameCacheTests (frames equal the sequence
  renderer's, sessions kept across seeks, eviction, threads, failure,
  disposal, KeepSessions) and Shapes/PathShapeFillTests, linked into the
  NoSkia suite; the NoSkia suite's own StrokeOutlineCacheTests and
  DrawingSurfaceMemoryTests; ParityTests/MotionAndFormationParityTests.cs
  (exact).
  The opt-in additions (blend modes, layer time windows, function bindings,
  reports, brushstroke progress, point reduction, sketches, fixed-width
  strokes, color spaces, missing characters) have their own files in the
  canonical suite: SessionBlendModeTests, DrawingLayerTimeWindowTests,
  SessionReportTests, Models/DrawingAnimationsFunctionBindingTests,
  Paths/PathGeometryReduceTests, Paths/PathGeometrySketchTests (both port the
  reference crate's host tests), Paths/StrokeWidthModeTests,
  Fills/ColorMixTests, Text/MissingCharacterTests, Text/TextShapingModeTests
  (whole-paragraph shaping - the default - against per-cluster shaping:
  marks, right-to-left runs, tabs, soft hyphens, missing-character boxes,
  long paragraphs and glyphs taller than the ascender; ports of the
  reference crate's cluster and direction tests),
  Text/FontRegistryVariationTests
  (variable fonts, one file per registration, the legacy empty-glyph
  switch; ports of the reference crate's variation tests),
  Captions/CaptionPlacementTests (the frame placement; ports of the
  reference crate's caption-area tests), plus additions to
  Shapes/BrushStrokeShapeTests, Animation/ColorRampTests and
  Fills/GradientFillTests. ParityTests/SketchAndColorParityTests.cs asserts
  the computed results EQUAL across the assemblies (reduced and sketched paths
  as SVG path data, mixed and ramp colors as bytes, painted-on outlines,
  missing-character reports and tofu outlines);
  ParityTests/BlendAndStrokeWidthParityTests.cs compares what they draw
  within the image tolerance. ParityTests/TextShapingParityTests.cs asserts
  whole-paragraph layouts (marks, right-to-left runs, mixed runs, tracking,
  ellipsis, tofu), whole-paragraph text shapes, pieces and text along a
  path, variable-font measurements, outlines and axis listings, and
  frame-placed captions EQUAL across the assemblies, and draws them within
  the image tolerance.
  The looks and the layer post-process set have their own files in the
  canonical suite: SessionPaintTests (every look against each kind of
  drawing, masks keeping coverage, the caches left with the authored
  drawing), SessionWipeTests, DrawingSessionLayerTransitionTests,
  Effects/DrawingFrameOperationsTests, Planes/ShaderNoiseTests,
  Shapes/NoiseShapeTests, Shapes/OwnershipShapeTests, plus additions to
  Planes/DrawingTransitionTests, Planes/DrawingNoiseTests (with
  ShaderNoiseTests, the port of the reference crate's caustics tests),
  Shapes/ParticlesShapeTests and SessionReportTests.
  ParityTests/PostProcessPlaneParityTests.cs asserts the shared arithmetic
  (angled and iris wipes in both profiles, a session wipe's transition,
  caustics, the noise a NoiseShape shows, an ownership map coloured with
  seams, frame operations on a plane image) BYTE FOR BYTE;
  ParityTests/LooksAndPostProcessParityTests.cs compares what they draw
  (looks, frame operations, layer transitions, session wipes, noise,
  ownership and falloff particles) within the image tolerance.
  Stroke sets and painting planning have their own files in the canonical
  suite: Strokes/ (BrushStrokeRecordTests, BrushStrokeSetTests,
  BrushTipsTests, StrokeColorMathTests, StrokeRasterizerTests - the last
  pins one thread against many and one target box against another through
  the PlaneKernels hook), Painting/ (ColorRulesTests, DirectionFieldTests,
  DetailMapTests, StrokeLayoutTests, PaintingTimelineTests - ports of the
  reference crate's host tests) and Shapes/BrushStrokesShapeTests (the
  session path). Stroke-level transitions, the surface finish and the
  water have their own files: Strokes/BrushStrokeMorphTests (ports of the
  reference crate's host tests: pairing, endpoints, the shorter turn,
  Oklab colour, the spread, the two orders, own weights, the binding;
  plus fraction 0 and 1 drawing exactly the plain sets and one thread
  against many), Effects/SurfaceFinishTests (checks, the weave and
  shading CPU mirrors, the height record a finished layer collects, the
  finish on a plane image equal to the finished layer, the looks),
  Water/RippleFieldTests (ports of the reference crate's ripple tests)
  and Water/WaterRefractionTests (the shader-mirror tests: the per-pixel
  ripple loop equals the field's queries, offsets, light, height
  pictures, the mirror, region growth; layer and session paths, the cap
  report, threads). ParityTests/MorphFinishWaterParityTests.cs asserts a
  transition's raster and height pass, the finish and the water on plane
  images, and the ripple queries EQUAL across the assemblies (SHA-256 of
  the float bits, or text), and finished, refracted, reflected layers and
  a live session refraction within the image tolerance.
  ParityTests/StrokeSetParityTests.cs asserts the
  rasteriser's plane images (SHA-256 of the float bits, four
  configurations: tips and head softness, boil and flow, pickup with rules
  and own weights, anchors) and every planning and colour result EQUAL
  across the assemblies, and a drawn stroke set within the image tolerance.
  ParityTests/PathParityTests.cs asserts that both assemblies compute the
  SAME geometry (lengths, points and tangents at fractions, bounds, trims,
  dashes, flattening, morphs, transforms, outlines, motion along a path,
  sprite frames) - compared through round-trip text of every float, no
  tolerance. ParityTests/DrawingFeatureParityTests.cs compares paths,
  pictures, sprites, clips, mattes, plane masks and effects as drawn, over a
  background and over transparency, within the image tolerance; and shows
  that effects on content both canvases draw identically (a picture copied
  1:1) differ by at most 2 levels.

Test conventions: xUnit v3, the Microsoft.Testing.Platform runner, and
SilverAssertions fluent assertions.

SVG addition references: tests/SvgAssets/Additions holds samples of the
document animation and the static additions (written for this repository)
and Additions/References their reference PNGs, which THIS repository's managed
renderer produced and a person checked by eye (CodeBrix.SkiaSvg plays no SMIL
or CSS). SvgAdditionsReferenceTests (linked into both suites) compares both
packages with them within the ordinary tolerance; a missing one is written
only by the NoSkia suite with CREATE_SVG_ADDITION_REFERENCES=1. The folder
is not a top-level sample folder, so the enumerating SVG tests do not see it.
SvgFlavourParityTests also asserts the evaluated animation values EQUAL across
the packages and compares animated frames and the opted-in additions within
the image tolerance.

SVG filter references: tests/SvgAssets/Filters holds samples of the filter
primitives computed by shared managed code (feTile, feMorphology,
feDisplacementMap, feConvolveMatrix, feTurbulence, the lighting primitives,
two combinations and an animated document whose filtered groups hold moving
content; written for this repository) and Filters/References their reference
PNGs, which THIS repository's managed renderer produced and a person checked
by eye. SvgFilterReferenceTests (linked into both suites) compares both
packages with them within the ordinary tolerance; a missing one is written
only by the NoSkia suite with CREATE_SVG_FILTER_REFERENCES=1. Like Additions,
the folder is not seen by the enumerating SVG tests. Svg/DrawingSvgFilterPrimitivesTests
(linked) covers results feeding other primitives, subregions, the lighting
colour space, translation, tiling, a single zero morphology radius,
fractional morphology radii, when kernelUnitLength is reported and the
drawn bounds; Planes/DrawingFilterPrimitivesTests (canonical suite, linked)
pins the arithmetic on small hand-computed cases and thread-count
independence; ParityTests/FilterPrimitivesParityTests.cs asserts the pixel
code BYTE FOR BYTE across the assemblies, the samples and an animated frame
within the image tolerance across the flavours, and - for tiling,
morphology, convolution and displacement only - the managed result against
CodeBrix.SkiaSvg's native filters within the ordinary tolerance. The
displacement sample's feImage maps are authored so their filter regions
start at the user-space origin (each panel moved into place by a group),
where every compiler generation of feImage agrees; its displacement is a
nearest-pixel lookup, so a one-level difference between the two
rasterisers' map gradients moves whole pixels - keep it well inside the
tolerance when changing it.

SVG reference images: tests/SvgAssets/References/*.png are produced by the
CodeBrix.SkiaSvg stack from the ParityTests suite - any missing reference is generated
automatically, and setting the environment variable
REGENERATE_SVG_REFERENCES=1 forces a full refresh - and they are checked into
the repository. The NoSkia.Tests suite then compares the managed renderer's
output against those committed references on any machine, with no Skia
present; the canonical suite compares the Skia flavour's SVG renderer
against the same references. SVG text renders with the committed
tests/SvgAssets/Fonts/OpenSans-Regular.ttf (OFL), never system fonts, so
output is machine-independent.

Cross-engine comparisons are tolerance-based - two independent rasterizers
never produce bit-identical anti-aliased edges. The metrics are premultiplied
per-channel mean delta and the fraction of noticeably different pixels, with
per-sample limits in SvgTestAssets.GetTolerance.

Rendering tests assert on actual pixels (for example the highlighter
guarantee: two overlapping strokes on one layer produce pixel-identical
output to one stroke; a blue shape on a red layer renders blue). When
changing either renderer, keep the pixel tests passing, and never reintroduce
per-frame rescaling of the background image - that was the cause of a 17x
drawing-lag bug (66 ms -> 4 ms per frame once fixed).

PACKAGING AND PUBLISHING
========================

Versioning. The packable projects compute the version in MSBuild at build
time as 1.<years since the base year>.<day of year>.<minute of day>, all from
System.DateTime.UtcNow, with the base year set by the _VersionBaseYear
property. Never hardcode a <Version>. Consequences to remember: every build
produces a new version; two builds within the same UTC minute produce the
SAME version, so do not publish two packages from within one minute; and this
is date-stamp versioning, not SemVer - major/minor do not signal API
compatibility.

What the Skia package ships. src/CodeBrix.Imaging.Drawing and
src/CodeBrix.Imaging.Drawing.Svg both set IsPackable=false; the
packaging-only project src/CodeBrix.Imaging.Drawing.Package (package id
CodeBrix.Imaging.Drawing.ApacheLicenseForever) sets IncludeBuildOutput=false
and folds the two referenced assemblies plus their XML documentation into
lib/<tfm> through the IncludeSkiaAssembliesInPackage target - the same
mechanism as the NoSkia packaging project below. It packs, from the
repository root, icon-codebrix-128.png, README.md, THIRD-PARTY-NOTICES.txt,
and AGENT-README-SKIA.txt renamed inside the package to AGENT-README.txt.
Declared dependencies: SkiaSharp, CodeBrix.Imaging.ApacheLicenseForever,
CodeBrix.PolygonTools.MitLicenseForever and
CodeBrix.SvgParse.MsplLicenseForever - nothing else. SkiaSharp stays pinned
at the version CodeBrix.Platform locks; never add HarfBuzzSharp or another
SkiaSharp.* package (SVG text is laid out by CodeBrix.Imaging), and keep the
SvgParse version equal to the one the NoSkia SVG assembly pins.
PackageContentTests guards all of this.

What the NoSkia package ships. src/CodeBrix.Imaging.Drawing.NoSkia and
src/CodeBrix.Imaging.Drawing.NoSkia.Svg both set IsPackable=false; the
packaging-only project src/CodeBrix.Imaging.Drawing.NoSkia.Package sets
IncludeBuildOutput=false (its own assembly is empty and excluded) and folds
the two referenced assemblies plus their XML documentation into
lib/<tfm> through the IncludeNoSkiaAssembliesInPackage target hooked onto
TargetsForTfmSpecificContentInPackage. The two ProjectReferences carry
PrivateAssets="all" so they do not surface as package dependencies; the
genuine dependencies (CodeBrix.Imaging.ApacheLicenseForever,
CodeBrix.PolygonTools.MitLicenseForever and
CodeBrix.SvgParse.MsplLicenseForever) are declared explicitly on the
packaging project so consumers restore them. CodeBrix.PolygonTools is
referenced by src/CodeBrix.Imaging.Drawing (shared Paths/ code) and by
src/CodeBrix.Imaging.Drawing.NoSkia (which compiles those sources), and
declared again on both packaging projects; keep the versions equal (the same
goes for CodeBrix.SvgParse across the two SVG assemblies and both packaging
projects).
The packaging project packs the same four root files, with
AGENT-README-NOSKIA.txt renamed inside the package to AGENT-README.txt.

What the GraphicsCore package ships. src/CodeBrix.Imaging.Drawing.GraphicsCore
and src/CodeBrix.Imaging.Drawing.GraphicsCore.Svg both set IsPackable=false;
the packaging-only project src/CodeBrix.Imaging.Drawing.GraphicsCore.Package
(package id CodeBrix.Imaging.Drawing.GraphicsCore.ApacheLicenseForever) folds
the two assemblies and their XML documentation into lib/<tfm> through the
IncludeGraphicsCoreAssembliesInPackage target - the same mechanism as the
other two. It packs the same four root files, with
AGENT-README-GRAPHICSCORE.txt renamed inside the package to AGENT-README.txt.
Declared dependencies: CodeBrix.GraphicsCore.ApacheLicenseForever,
CodeBrix.Imaging.ApacheLicenseForever, CodeBrix.PolygonTools.MitLicenseForever
and CodeBrix.SvgParse.MsplLicenseForever - the Skia package's list with
CodeBrix.GraphicsCore in SkiaSharp's place, and NO platform package (the
application adds CodeBrix.GraphicsCore's platform package for each platform
it runs on, as for any CodeBrix.GraphicsCore application). Keep the shared
dependencies at the versions the other two packages declare.

So each package contains exactly one file named AGENT-README.txt, and it is
the right one for that package. If you rename a root AGENT-README file, fix
the matching <None Include=...> line in the packing csproj.

Publishing checklist: build the solution (which packs), confirm each .nupkg
carries the expected AGENT-README.txt, and tag the repository with the
version that was pushed. The GraphicsCore package cannot be published while
it pins local-feed builds (LOCAL FEED). All three packages carry
PackageRequireLicenseAcceptance=true and the Apache-2.0 license expression;
the ".ApacheLicenseForever" suffix on the package IDs is a permanent promise
that those IDs are only ever published under Apache-2.0.

LOCAL FEED
==========

The GraphicsCore flavour depends on CodeBrix.GraphicsCore.ApacheLicenseForever,
and its test projects and the AnimationDemoApp.GraphicsCore sample on
CodeBrix.GraphicsCore.LinuxX64.ApacheLicenseForever (the native libraries),
pinned to TEMPORARY packages built from the local CodeBrix.GraphicsCore
repository: neither is on nuget.org yet. Their dependency
CodeBrix.Sdl3.ZlibLicenseForever is a local build too (newer than the
published one). nuget.config at the repository root adds the feed folder
~/ClaudeHome/local-feed-codebrix-graphicscore for them; that folder exists
only on the development machine, and NuGet fails any restore that has to
download a package while a listed local source folder is missing (NU1301) -
so on any other machine this repository does not restore (any flavour)
until the folder exists or the line is gone. The
AnimationDemoApp.GraphicsCore sample also pins this repository's own
CodeBrix.Imaging.Drawing.GraphicsCore.ApacheLicenseForever from that feed
(a Release pack of src/CodeBrix.Imaging.Drawing.GraphicsCore.Package, the
.nupkg copied into the folder).

Where the pins are: src/CodeBrix.Imaging.Drawing.GraphicsCore and
src/CodeBrix.Imaging.Drawing.GraphicsCore.Package (CodeBrix.GraphicsCore);
tests/CodeBrix.Imaging.Drawing.GraphicsCore.Tests,
tests/CodeBrix.Imaging.Drawing.GraphicsCore.ParityTests,
tests/CodeBrix.Imaging.Drawing.ParityTests and
samples/AnimationDemoApp/AnimationDemoApp.GraphicsCore (the LinuxX64
platform package; the sample also pins CodeBrix.Sdl3 at the version
CodeBrix.GraphicsCore depends on, and the GraphicsCore flavour package).

The publish chain is CodeBrix.Sdl3 -> CodeBrix.GraphicsCore (+ its platform
packages) -> the GraphicsCore package of this repository -> the sample's
pin. Once CodeBrix.GraphicsCore and its platform package are on nuget.org:
pin the published versions in the places above, pin the published
GraphicsCore flavour package in the sample once it is out, delete the
local-feed line from nuget.config (and nuget.config itself if nothing is
left in it, with its .slnx entries), delete the "TEMPORARY local-feed"
comments above those PackageReferences, and delete this section.

PROVENANCE AND VENDORED SOURCES
===============================

THIRD-PARTY-NOTICES.txt at the repository root is authoritative; keep it in
sync with anything below that changes.

- src/CodeBrix.Imaging.Drawing (the Skia library, and through the linked
  sources the NoSkia one) incorporates third-party source only where the
  entries below say so (the feTurbulence code and the Lottie evaluation);
  Fills/ColorMix.cs ports the color-space conversions and interpolation of
  the "color" Rust crate (MIT / Apache-2.0; the notice is in
  THIRD-PARTY-NOTICES.txt). Everything else is original. Its
  drawing-primitives geometry is original code
  rendered through the SkiaSharp NuGet dependency (BSD-3-Clause, consumed as
  a package only). Portions were adapted from the NuraPad application and the
  CodeBrix.Prism libraries, earlier projects by the same author, as is the
  body-map image used by the sample.

- src/CodeBrix.Imaging.Drawing/Planes/TurbulenceNoise.cs translates the
  reference C code of the feTurbulence filter primitive from the W3C SVG 1.1
  (Second Edition) specification (W3C Document License, which permits
  derivative works in software that implements the specification; notice in
  THIRD-PARTY-NOTICES.txt and in the file's comment). The SVG 1.1 code is
  used, not the Filter Effects Module Level 1 copy (W3C Software and Document
  License), because the later copy adds a rejection loop for gradient vectors
  that renderers do not apply. Keep the arithmetic and its order as the
  reference has them. The rest of DrawingFilterPrimitives is original code
  written from the specifications' prose and formulas.

- src/CodeBrix.Imaging.Drawing.NoSkia (the workalike engine) is original
  managed code that mirrors the API SHAPE of SkiaSharp (MIT) and of Skia
  (BSD-3-Clause) so that SkiaSharp code can be retargeted mechanically. No
  SkiaSharp or Skia source is incorporated. Heavy lifting is delegated to
  CodeBrix.Imaging wherever that library already has it (codecs, resamplers,
  Gaussian blur, font parsing); the rasterizer, stroker, clipping, gradients
  and blend stack are original to this repository because CodeBrix.Imaging
  has no general vector-drawing engine.

- src/CodeBrix.Imaging.Drawing.NoSkia.Svg VENDORS the scene compiler from
  CodeBrix.SkiaSvg (MIT, Svg.Skia lineage - Svg.Skia is MIT, Copyright (c)
  Wiesław Šoltés), including its ShimSkiaSharp display-list model and its
  Svg.Model scene compiler, with namespaces renamed to
  CodeBrix.Imaging.Drawing.NoSkia.Svg.*. Keep the vendored code byte-faithful
  to upstream where possible so future refreshes stay mechanical: put new
  behavior in Rendering/ (the managed backend), not in the vendored folders.
  The carried-forward notices live in
  src/CodeBrix.Imaging.Drawing.NoSkia.Svg/VENDORED-NOTICES.txt. The same
  folders are LINKED into src/CodeBrix.Imaging.Drawing.Svg (the Skia
  flavour's SVG assembly) and compiled a second time there, unchanged and
  with the same (internal) namespaces; that assembly's SkiaSharp backend,
  Rendering/SkiaSvgModel.cs, is adapted from CodeBrix.SkiaSvg's SkiaModel
  and carries that file's original copyright header.

  RE-VENDORING RECIPE. After copying a refreshed compiler in (into
  src/CodeBrix.Imaging.Drawing.NoSkia.Svg only - the Skia flavour links it):
    1. Rename the namespaces to CodeBrix.Imaging.Drawing.NoSkia.Svg.* (in
       both compiles; the vendored types are internal, so the name is never
       seen by a consumer of either package, and they cannot collide with
       CodeBrix.SkiaSvg's public types in an application that references
       both CodeBrix.SkiaSvg and the Skia package).
    2. Run src/CodeBrix.Imaging.Drawing.NoSkia.Svg/internalize-surface.sh.
       It makes every top-level type in ShimSkiaSharp/, Model/, SceneGraph/
       and Rendering/ internal (the font registry, SvgFontRegistry, and its
       obsolete earlier name NoSkiaFontRegistry are the exceptions) and
       demotes their "///" doc comments to "//". Both halves are required.
       Internalizing alone is NOT enough: the compiler writes .xml entries
       for internal types too, and an entry's name attribute carries the
       member's parameter and return types - so one documented
       ToDrawingShader(SKShader) would put a Skia-named type into the
       packaged documentation file however its prose reads. The script is
       idempotent, so re-run it freely; a partial refresh is fine.
    3. Build and run the suites - the solution builds BOTH SVG assemblies,
       and a new vendored file that uses a SkiaSharp-shaped name the Skia
       compile cannot resolve fails there. NoSkiaPublicSurfaceTests is the guard: it
       asserts the exported-type list of the SVG assembly exactly, and scans
       both packaged .xml files for any "Skia" that is not part of "NoSkia".
       A re-vendor that re-publicises a type or reintroduces a doc comment
       fails there. Fix it at the call site or by re-running the script -
       never by re-publicising a type or by post-processing the .xml.
       For the Skia compile the guard is SvgFlavourParityTests'
       Both_flavours_export_the_same_svg_api (the two assemblies export the
       same types and members) and the linked DrawingSvgSurfaceTests.
    4. A vendored change to how a display-list command is drawn needs the
       matching change in BOTH backends: NoSkiaModel/DrawingPictureConverter
       and SkiaSvgModel. SvgFlavourParityTests catches a backend that drifted.
    5. CodeBrix.SvgParse grants its internals only to the CodeBrix.SkiaSvg
       assembly, so upstream code that uses an SvgParse internal (the
       SvgElement._parent field, SvgElement.Attributes, WithTemporaryParent)
       does not compile here. Re-apply this repository's own lines: each such
       use goes through SceneGraph/SvgParseInternalsShim.cs, with a
       "// Vendoring change:" comment above it (grep for it to find them all).
       Those comments and the shim file are the ONLY departures from upstream
       besides the namespace rename and the internalize pass.
    6. Compare each vendored file with upstream modulo those three things (a
       sed of the namespace, "///" -> "//" and "^public " -> "internal ")
       before and after; only the files upstream changed should differ.
    7. Update the VENDORED STATE record below.

  VENDORED STATE. The vendored folders (ShimSkiaSharp/, Model/, SceneGraph/)
  equal CodeBrix.SkiaSvg's src/CodeBrix.SkiaSvg at commit 555d6aa plus that
  repository's uncommitted fixes of 2026-12-01 (filter compiler gaps and
  reference-cycle guards; re-vendored files: ShimSkiaSharp/SKImageFilter.cs,
  Model/Services/FilterEffectsService.cs,
  Model/Services/SvgPatternPaintStateResolver.cs,
  SceneGraph/SvgSceneFilterContext.cs, SceneGraph/SvgSceneReferenceGuard.cs,
  SceneGraph/SvgScenePaintingService.cs, SceneGraph/SvgSceneCompiler.cs).
  Replace this line with the commit id once those fixes are committed there.

- Opt-in Skia type names. src/CodeBrix.Imaging.Drawing.NoSkia.Package/build/
  CodeBrix.Imaging.Drawing.NoSkia.ApacheLicenseForever.props carries the
  global-using aliases that a consumer turns on with
  CodeBrixUseSkiaTypeNames. NuGet imports build/$(PackageId).props into every
  consuming project automatically, so the file's NAME must keep matching the
  package id. SYNC RULE: that file and
  src/CodeBrix.Imaging.Drawing.NoSkia/NoSkiaTypeAliases.cs are two lists of
  the same correspondence - the .cs file covers what the linked shared
  sources compile against, the .props file covers everything a consumer can
  name. Adding a workalike type means adding it to the .props file (and to
  the .cs file if the shared sources need it) and to the correspondence
  table in AGENT-README-NOSKIA.txt. The props file is the ONLY place in the
  package where Skia type names appear.

- The SVG parsing dependency, CodeBrix.SvgParse.MsplLicenseForever (Ms-PL,
  SVG.NET lineage), is consumed as a NuGet package only.

- The GraphicsCore flavour's drawing dependency,
  CodeBrix.GraphicsCore.ApacheLicenseForever (Apache-2.0 AND BSD-3-Clause;
  the CodeBrix family's Skia/Graphite/Dawn stack, its drawing API ported from
  SkiaSharp), is consumed as a NuGet package only; the GraphicsCore flavour
  adds no source of its own (it links the Skia flavour's), so it brings no
  new third-party code. Its entry is in THIRD-PARTY-NOTICES.txt.

- The polygon clipping dependency of both packages,
  CodeBrix.PolygonTools.MitLicenseForever (MIT AND BSL-1.0 - the CodeBrix
  family's managed library derived from the Clipper library by Angus
  Johnson), is consumed as a NuGet package only; no source of it is in this
  repository. It is the one dependency added to the drawing packages for the
  animation work, by the owner's explicit decision.

- src/CodeBrix.Imaging.Drawing/Lottie/Velato/ translates velato 0.12.0's
  runtime (model, animated values, render.rs: layers, parenting, masks,
  mattes, precompositions, the shape batch, repeaters, trims) and
  Lottie/Internal/LottieReader.cs's gradient stop conversion translates its
  conv_stops; the arc subdivision and rectangle / ellipse path order
  translate kurbo 0.13.1 (both MIT / Apache-2.0; notices in
  THIRD-PARTY-NOTICES.txt; the files carry velato's header and a
  //was previously: note). Everything else under Lottie/ is our own port of
  the reference crate's lottie module (no notice).
- tests/LottieAssets holds Lottie documents written for this repository (the
  features-*.json documents by a generator kept outside the repository; the
  others are the reference crate's own test documents) and References/ their
  checked-by-eye PNGs.
- tests/SvgAssets/Fonts/OpenSans-Regular.ttf is SIL OFL 1.1 (OFL.txt sits
  beside it) and is used solely to make SVG text rendering deterministic.
  Never replace it: the committed SVG reference images depend on it.
- tests/SvgAssets/Fonts/Roboto-Regular.ttf is SIL OFL 1.1 (OFL-Roboto.txt
  sits beside it), a test-only asset used because it carries kerning data.

CODING CONVENTIONS
==================

CodeBrix family conventions, all of which apply here:

- Nullable reference types are OFF family-wide: no "?" annotations on
  reference types (string?, MyClass?), no null-forgiveness operator (!).
  Value-type nullables (int?, SKPointI?, Color?) are fine.
- No global usings and no ImplicitUsings - with the single documented
  exception of NoSkiaTypeAliases.cs. All using directives sit at the top of
  each file, System.* first.
- File-scoped namespaces only (namespace X; - never braced blocks).
- XML documentation comments are REQUIRED on every public type and member.
  GenerateDocumentationFile is on in every library project, including the
  vendored SVG assembly, and CS1591 is fixed at source, never suppressed.
  The vendored assembly can afford that because it exports only the facade
  (see the re-vendoring recipe below): everything else is internal and its
  doc comments are demoted to plain comments, so there is nothing
  undocumented for CS1591 to find.
- No project-level warning suppression: no <NoWarn>, no pragma disables.
- Tests: xUnit v3 plus SilverAssertions fluent assertions
  (value.Should().Be(expected)); test classes named <ClassUnderTest>Tests;
  methods in Member_snake_case or snake_case form; //Arrange //Act //Assert
  comments in multi-statement tests.
- The date-stamped package version is computed by MSBuild at build time -
  never hardcode <Version>.
- Source organization: entry-point types at the project root, everything else
  in sub-folders whose names match their namespace suffix (Models, Shapes,
  Rendering, Extensions, Raster). The one deliberate exception is
  src/CodeBrix.Imaging.Drawing.NoSkia/Pictures/, a grouping folder for the
  display-list types: all of its files declare the root
  CodeBrix.Imaging.Drawing.NoSkia namespace, because the display list is
  part of the engine's top-level surface.

Shared-source rules learned adding the animation-frame features:
- No unsafe code in the shared sources: RenderToPixels reads the frame into
  a pinned pooled array and copies it to the caller's span.
- Text is laid out with CodeBrix.Imaging.Fonts in managed code at TextShape
  construction and stored as verbs + points, so both backends draw the same
  outline. TextMeasurer.Measure rounds its box up to whole units; advances
  are therefore summed from TryMeasureCharacterDimensions instead.
- KERNING: CodeBrix.Imaging applies GPOS kern / legacy kern tables by default
  (KerningMode.Normal; None switches it off). A whole run must be shaped at
  once for kerning to apply, so tracked text and text blocks shape each run
  ONCE (TextShaping.Shape: TryMeasureCharacterDimensions over the run) and map
  the shaped glyphs back to text clusters by code point (characters a glyph
  does not name - ligature components, combining marks folded into a
  precomposed glyph - join the previous cluster; a default-ignorable code
  point such as U+200B advances by 0, because the font stack reports a bogus
  width for it but places nothing). Each cluster is then OUTLINED ON ITS OWN
  at the pen position the run gave it. For the tracked TextShape the pen is
  `pen + (count * trackingUnits)` exactly as before, so for a font without
  kerning (Open Sans) tracked text is bit-for-bit what it always was - the
  pinned-output test's tracked line proves it. Untracked TextShape keeps the
  old whole-run render (kerned by the font stack's default).
- TEXT BLOCKS: line breaking, alignment, justification, vertical alignment
  and trimming are this repository's managed code over the shaped clusters
  (TextLayoutEngine.Builder); a paragraph is shaped once per run, never per
  line, so a kern pair across a wrap point stays in the earlier cluster's
  advance. Glyph points are produced by the font stack at their final
  position (no translation arithmetic afterwards), which is what makes the
  geometry identical in both assemblies. Bidi reordering is not done.
- WHOLE-PARAGRAPH SHAPING (TextShapingMode.WholeParagraph, THE DEFAULT;
  TextShapingMode.PerCluster is the path described above, kept bit for bit
  as "the text layout of earlier versions" - the enum's zero value is the
  default, so WholeParagraph = 0): TextShaping.ShapeWhole shapes a run's
  part of a paragraph once through TextShaper.ShapeText with an EXPLICIT
  TextDirection - the direction of the run's first strong character
  (CodePoint.GetBidiClass: L, R or AL) - because an explicit direction makes
  CodeBrix.Imaging's layout treat the whole run as one level (no bidi
  reordering inside it), which is the reference renderer's documented limit.
  It shapes at Dpi = 1 and also takes TryMeasureCharacterDimensions of the
  same layout (both are one entry per layout glyph, in the same order):
  * ADVANCES are the layout widths x 72f - bit for bit the widths per-cluster
    shaping measures at 72 DPI (a tab's width includes its tab stop, which
    ShapedGlyph.AdvanceX does not) - except that a glyph whose AdvanceX is 0
    (a mark) advances by 0 (its layout width falls back to its ink width,
    which is what per-cluster shaping wrongly adds) and default-ignorables
    advance by 0 as before;
  * PLACEMENT: the layout's pen is re-added glyph by glyph in its own float
    order (the layout widths are exactly its ScaledAdvance), so ShapedGlyph.X
    minus that pen is the glyph's own offset (0 for a base glyph, a mark's
    anchor offset); a glyph's dx in its cluster is the cluster's earlier
    advances plus that offset. Subtracting an independently summed pen from
    the absolute X (the first version) drifted up to 0.08 px two thousand
    characters into a run, because the layout accumulates in inches;
  * a COLR layer shares its character's place (the pen moves once);
  * default-ignorable glyphs (soft hyphen, joiners) are not drawn
    (RenderGlyphs), as TextRenderer draws nothing for them;
  * each placed glyph keeps its character (PlacedGlyph.CodePoint), which
    TextOutline.Builder uses to size a ShowTofu box (RenderGlyphOutline
    reports no character for glyph 0).
  Clusters: each glyph's StringIndex widened to the start of its grapheme
  (StringInfo.GetNextTextElementLength), so a base and its marks are one
  cluster; characters before the first glyph's join the first cluster;
  each glyph is drawn by Font.RenderGlyphOutline at the cluster's final pen
  - no re-shaping. ShapeText returns a right-to-left run in drawing order;
  clusters are stored in TEXT order with a RightToLeft flag and
  PositionItems places each stretch of right-to-left items before the line's
  trailing spaces in reverse (VisualOrder). Without the flag the order is the
  identity and the arithmetic is exactly the old loop. For ordinary text
  (precomposed letters, tabs, ligatures, kerning) the two modes give the
  same lines, clusters, positions and advances bit for bit; outlines differ
  by a few millionths (TextRenderer versus RenderGlyphOutline).
  PER-CLUSTER LIMITS kept for bit-identical output with earlier versions
  (whole-paragraph shaping is the fix): the per-cluster mapping by code
  point makes a separately encoded combining mark a cluster of its own whose
  measured width is negative (it pulls the following text left, and the mark
  is drawn unpositioned); it can fold a ligature's following letter into it
  ("fif" in "fifty"); each cluster is drawn through a line box the font
  stack grows to fit a glyph taller than the ascender, so such a glyph
  (Roboto's A-ring and Vietnamese capitals: up to 214 units) is drawn
  lower - an untracked TextShape lowers its whole line; an untracked
  TextShape leaves a gap at a soft hyphen; and it scrambles right-to-left
  runs (CodeBrix.Imaging reorders them, the mapping does not expect that).
- VARIABLE FONTS: FontRegistry keeps each registration's FontVariation list
  and creates new Font(family, size, style, variations) when it is not
  empty (a plain registration keeps family.CreateFont exactly). Values are
  checked against the font's fvar axes with the reference crate's messages
  (CheckVariations). EVERY REGISTRATION HAS ITS OWN FontCollection: with one
  shared collection a later file declaring the same family name and style
  resolved to the first file (FontFamily.CreateFont looks the face up by
  name and style), which made a variable Roboto registered after a static
  one silently draw the static font. That was a bug for any two files of one
  family and style; a registry of distinct families resolves exactly as
  before.
- THE EMPTY-GLYPH LAYOUT (CodeBrix.Imaging): the CodeBrix.Imaging this
  repository builds against gives every empty glyph a zero ink box by
  default (earlier versions gave some of them the font's whole box). In this
  repository that moves exactly one thing, and only with PerCluster shaping
  (whole-paragraph shaping draws every glyph on the baseline itself): an
  untracked single-line TextShape (TextRenderer over the whole run, origin at the line
  top lifted by the ascent) in a font whose head box reaches above its
  ascender (Roboto: 263 units) whose text holds a second kind of empty glyph
  was drawn up to 0.128 em LOWER than its baseline under the old rule; it is
  now on its baseline. Clusters of text blocks are rendered one at a time
  and never contain two empty glyphs, tracked lines likewise, and widths
  come from advances, so none of them move; no existing test or pinned
  output changed. FontRegistry.UseLegacyEmptyGlyphLayout (init-only) passes
  FontCollection.UseLegacyEmptyGlyphLayout to every registration's
  collection for consumers who must reproduce old pixels (with PerCluster).
  The SVG registry has the same switch (settable before the first font);
  its text is outlined by ImagingSvgAssetLoader, not by the shaping modes.
- CAPTION PLACEMENT: CaptionStyle.Placement = Frame measures a safe-area
  position against the frame inset by Margin x the text size; the presenter
  then places the column with its own copy of DrawingLayout.PlaceBox's
  arithmetic (PlaceBox), and columns are keyed by position AND reference
  rectangle. With the default SafeArea placement the reference equals
  Layout.GetRectangle(position.Reference), so Layout.PlaceBox is called as
  before and the keying changes nothing.
- TextBlockShape draws fully revealed glyphs one path per paint (runs with
  their own colour or fill get their own), and a partly revealed glyph in a
  save-layer at its alpha. StrokePlacement.Outside draws the stroke in a
  save-layer and cuts the glyph shape out of it with a DstOut fill (glyph
  contours often overlap). MergeOverlaps instead draws each glyph's contours
  united (PathGeometry.Simplify at TextBlockShape.MergeTolerance), cached per
  cluster in the shape.
- Never write "Skia" (other than inside "NoSkia") in shared XML
  documentation: NoSkiaPublicSurfaceTests scans the packaged .xml files. In
  the shared SVG facade a doc comment that must say something different in
  the Skia package sits in the #else branch of an #if NOSKIA pair.
- Every new opacity path keeps the default bit-identical: a factor of 1
  composites with exactly the old alpha and no save-layer is opened.
- ONE VOCABULARY for the animation-era API (keep new members in step):
  * Angles: DEGREES everywhere in the public surface, clockwise on screen
    from +x (y down) - parameters, properties and animated track values.
    Trig works in radians inside; convert with Models/AngleUnits (degrees x
    pi / 180 in double). Planes/ may not depend on Models, so the particle
    system writes the same expression inline. What path geometry reports
    (PathPoint.Angle) must be passable straight to anything that takes an
    angle.
  * Time: double seconds. Moments are named ...Time (Time, StartTime,
    EndTime, BirthTime, PlaybackStartTime), spans Duration / Interval /
    MaxStep - never a "Seconds" suffix and never StopTime. A method's moment
    parameter is `seconds`; a constructor (or Add/Draw factory) parameter that
    becomes a Time property takes that property's name (time, startTime).
  * "Now": wherever a session or renderer supplies the clock, an unset time
    means its current Time (CheckSafeArea uses session.Time, full stop;
    SafeAreaOverlay.Time and DebugOverlay.Time default to the renderer's).
    Only clock-less geometry (SafeAreaGuide methods, SafeAreaTimeRule,
    DrawingLayout) treats a missing time as unknown, where every rule applies.
  * Names follow the published vocabulary: Align (not Alignment),
    ...ImagingImage for CodeBrix.Imaging's Image<Rgba32> (FromImagingImage,
    ToImagingImage), TextIndex/TextLength for text ranges, IsActiveAt(t) for
    "is this span live at t", Hold for "stay on the end value".
  * Parameter order: a session method that forwards to an engine type or a
    shape constructor takes that callee's parameters in the callee's order,
    minus what the session supplies (fonts, the layout default).
  * Enums: the zero value is the API's default (TrackLoopMode.Hold,
    ImageSampling.Linear, DrawingPlaneResampling.Bilinear, PathStrokeCap.Round,
    PathStrokeJoin.Round, ...). Nothing persists enum numbers.
  * Backend resources: an added type that keeps a backend object is
    IDisposable (DrawingMask for a plane mask's bitmap, ImageSource,
    SpriteSheet) and documents who owns it; otherwise it makes the object per
    draw (ShapeFill creates its shader for each paint, which keeps its own
    reference) so nothing needs disposing.

THE ANIMATION MODEL AND THE RENDER CACHES
=========================================

The live Render keeps one cache bitmap per layer (LayerCache) and one
composited scene bitmap; exports never use either (from-scratch every call).
The animation model lets elements change after they are drawn, so the layer
cache no longer assumes "a prefix of immutable marks". How it stays correct
AND keeps old drawings on the old code path:

- "Dynamic" elements. DrawingElement has an internal IsDynamic flag, set
  (and never cleared) by any setter of the new properties (Transform,
  Opacity, StartTime, EndTime) and from birth for DrawingGroup and
  AnimatedShape; appearance changes also take a fresh value of one global
  Interlocked counter (the element's Stamp). GetRenderStamp(time) is the
  state a cache compares: the stamp, or for a group a 64-bit hash over its
  own stamp and each child's (visibility, stamp), or for an animated shape
  its stamp mixed with its current shape's.
- The layer cache records how many leading entries it has PROCESSED
  (DrawnElementCount - each drawn, or skipped because it did not exist at
  the render time) and, once the layer holds a dynamic element, an
  ElementState per processed entry (tracked?, visible?, stamp). Static layers
  never allocate the states.
- Each Render: a full redraw when the bitmap size, ResetVersion, or the
  layer's VIEW (camera with parallax, then layer transform, as a Matrix3x2)
  changed. Otherwise TryKeepProcessedPrefix walks the processed entries,
  looking only at dynamic ones; at the first one whose visibility or stamp
  differs (or that became dynamic after it was drawn), the tail from there
  is forgotten if every entry in it drew nothing, else the layer is fully
  redrawn. Then the unprocessed tail is processed in order. Result: appends
  and in-order appearances are incremental; any change inside drawn content
  redraws that one layer.
- ContentVersion increments whenever a cache bitmap changes; the scene cache
  compares it (besides the old checks), because a truncate-and-redraw can
  leave the element count unchanged.
- DrawElement keeps the ORIGINAL drawing code for a plain element (identity
  transform, opacity 1, not a group or animated shape) on a layer with no
  view; strokes then keep their canvas-pixel path. Everything else goes
  through ElementPainter on a canvas mapped to calibrated units: the
  layer's view, then the element's transform, then a SaveLayer at the
  element's opacity, then the content (groups recurse, animated shapes draw
  their current shape). Transforms are canvas operations
  (Translate/RotateDegrees/Scale, which both canvases implement with the
  same pre-concatenation semantics) - never matrix types, so the shared
  sources stay identical; the managed Matrix3x2 copies exist only for
  bounds, cache comparison and the public ToMatrix/GetMatrix.
- Element visibility (time windows) is evaluated by the renderer at its
  Time; DrawingSession.Time also applies DrawingAnimations and updates
  every AnimatedShape (walking groups, skipping non-dynamic elements).
- Debug overlays follow the safe-area overlay's pattern exactly: a renderer
  property drawn only by Render, and explicit export overloads.
- Masks have two meanings (MaskMeaning): Coverage reads each layer's
  private bitmap alpha and unions them (the original rule, the default);
  VisibleAlpha renders the frame through RenderToPixelsCore without the
  background and keeps alpha / 255 - so it can never disagree with an
  export. The DrawingPlane overloads write into the caller's plane.
- The safe-area overlay draws its tint (MaskColor alpha x Opacity, via
  ScaleAlpha) as opaque zone rects in one save-layer, then the outline as
  four opaque bands just outside SafeAreaGuide.GetSafeRectangle in a second
  save-layer at the outline colour's alpha - both non-anti-aliased, so the
  two packages draw them alike.
- Paths, pictures, masks and effects (shared sources):
  * New element kinds are ordinary DrawingShape subclasses. PathShape and
    ImageShape are static until a changeable value is set (it calls
    MarkChanged); SpriteShape is dynamic from birth and folds the frame it
    shows at the render time into GetRenderStamp, so a frame change redraws
    its layer; ElementPainter routes it (with the time) like a group.
  * Effects: DrawingElement.Effects routes an element through ElementPainter
    (NeedsCalibratedPath) with a PaintContext (device size, calibrated ->
    device scale) that the renderer builds per layer bitmap. EffectProcessor
    draws the element into a device-sized offscreen whose canvas takes the
    current canvas's TotalMatrix (Concat - both canvases accept their own
    matrix type, so the shared code names no matrix type), reads it back as
    straight RGBA through SKImage.ReadPixels (Skia stores premultiplied
    bytes, the managed engine straight - never read SKBitmap.Bytes of a
    premultiplied bitmap in shared code), crops to the coverage box grown by
    the effects' reach, computes with DrawingPlane/DrawingPlaneImage, writes
    an UNPREMULTIPLIED bitmap (both engines store those bytes as given) and
    composites it 1:1 with ResetMatrix. A canvas that is not drawn by the
    renderer (no PaintContext) skips effects.
  * Effect SIZES follow the content: EffectProcessor.Measure takes the
    element's full linear map to device pixels (its own transform times the
    canvas TotalMatrix - read as a Matrix3x2, the one #if NOSKIA in that
    file, because SKCanvas.TotalMatrix is an SKMatrix and the managed canvas
    keeps a Matrix3x2) and the scene's rotation (the camera roll for that
    layer, carried in PaintContext.SceneRotation, built per layer bitmap):
    radii x sqrt|det F|; the offset through F (RotatesWithElement) or through
    the left stretch sqrt(F^T F) after the scene rotation (FixedInScene, the
    default). A layer's effects use layer transform x camera x calibration
    scale. For F = s I and no camera the arithmetic is exactly the old
    "radius x scale, offset x scale" (the square roots of exact squares), so
    untransformed content keeps its pixels.
  * Masks: content into a save-layer, then the mask's coverage drawn into a
    second save-layer composited DstIn (keep) or DstOut (cut). Canvas clips
    are deliberately not used - both engines apply a clip to every draw
    inside a save-layer, which would double the edge coverage where
    elements overlap. SKBlendMode and SKColorFilter were added to
    NoSkiaTypeAliases.cs for this (the .props and the README table already
    carried them).
  * A layer with a Mask or Effects is post-processed in DrawLayerBitmap
    (exports and live alike): the live cache keeps a 64-bit stamp of
    everything that went in (element count, reset version, dynamic elements'
    states, the mask's stamp including a mask layer's content, the effects'
    values) and redraws the layer whole when it changes - no incremental
    appends on such a layer.
  * Pictures are kept as unpremultiplied backend bitmaps filled through
    GetPixels + Marshal.Copy; decoding is CodeBrix.Imaging's, so both
    packages hold identical pixels. Tint is a colour-matrix colour filter.
- Combined bindings (BindingMode.Add / Multiply): an AnimationBinding
  carries its Mode; a combining binding registers, per (target, slot) it
  touches - TranslationX/Y, Rotation, ScaleX, ScaleY, Opacity; camera
  PanX/Y, Rotation, Zoom - a RESTING value taken at the first combining bind
  of that slot (reference-counted, dropped with the last such binding).
  DrawingAnimations.Apply with no combining binding is the old loop exactly;
  otherwise: restore every registered slot, run Replace (and callback)
  bindings in order, then Multiply, then Add. That order is what makes the
  result independent of binding order and every frame a function of its time
  (no accumulation from one apply to the next).
- Travel along a path (BindAlongPath with PathTravelOptions): the roll is
  (progress - upright) x (length / radius x 180 / pi) in that operation
  order; for a FloatTrack it is evaluated by KeyframeTrack.EvaluateMapped
  (each segment interpolated between the CONVERTED key values with the same
  easing), so it equals a rotation track mirrored key by key - the
  AutumnAviana sample's roll stayed byte-identical on the switch. Facing adds
  point.Angle + offset before the roll. With neither roll nor extension the
  call forwards to the plain BindAlongPath. PathTrain applies all its cars
  in one binding (double arithmetic for distances and rolls).
- Blend modes (opt-in; Normal takes exactly the old code): a blended
  ELEMENT routes through ElementPainter (NeedsCalibratedPath includes
  IsBlended; setting a mode calls MarkChanged), which opens one SaveLayer
  whose paint carries the element's alpha and BlendModes.ToBackend(mode) and
  draws the element inside at alpha 255 (effects included) - the reference
  crate's order: blend group around the effects group. A blended LAYER
  changes only the paint its finished bitmap is composited with
  (CreateLayerCompositePaint: a Normal layer gets exactly the old paint);
  SceneLayerState records BlendMode so a change recomposites without
  redrawing. SessionRenderOptions (live Render only) put the scene bitmap
  (and the in-progress stroke, through one SaveLayer when there is one) down
  with BlendModes.CreateCompositePaint; overlays are drawn after. Exports
  take no render options.
- Layer time windows: every place that tested DrawingLayer.IsVisible now
  tests IsVisibleAt(time) (the renderer's _time; CheckSafeArea the session's
  time), including SceneLayerState.Visible, so crossing a window edge
  recomposites like showing or hiding. A matte (FromLayer) ignores it.
- Fixed-width strokes: the renderer builds, per layer bitmap, the drawing's
  REFERENCE matrix (camera for the layer's parallax x calibration scale x
  drawing-rect offset; PaintContext.Reference) and names it for the thread
  (FixedWidthStroke.Enter, a [ThreadStatic] scope) around each element draw
  and the layer mask. PathShape and TextBlockShape, when their style is not
  ScalesWithElement, call FixedWidthStroke.TryDraw: local = total x
  reference^-1 (double), the geometry transformed by it and dashed there,
  then stroked with the canvas matrix set to the reference (OutputPixels:
  the identity). A canvas drawn outside a renderer has no reference (the
  identity). Coverage areas and ToStrokeOutline stay in element units.
- Color spaces in gradients (an implementation detail, kept out of the
  consumer guides): a GradientFill whose Interpolation is not Srgb hands the
  canvas a DENSIFIED stop list - every segment of distinct positions split
  into GradientFill.SegmentPieces (64) straight pieces whose inner stops
  ColorMix computes as 8-bit colors - so both canvases interpolate straight
  between stops that already follow the curve; at 64 pieces the chord error
  stays well under one 8-bit level. A jump (two stops at one position) is
  left as it is. Srgb returns exactly the old two arrays.
- Missing characters: MissingGlyphs.Find asks the font's character map
  (GlyphType.Fallback) per code point, skipping default-ignorables and
  controls. FontDefault draws exactly as before (TextOutline's untracked
  whole-run path). Another mode with a missing character makes TextOutline
  take its per-cluster path (the advance still from the whole run) with a
  TextOutline.Builder told the mode: Blank refuses glyph 0 in BeginGlyph;
  ShowTofu lets glyph 0 draw and, when it emitted no points, appends the
  hollow box at the cluster's pen. The layout engine does the same per
  cluster. Reports: DrawingSession keeps a pending list and a seen set under
  one lock (each distinct report once); CommitShape and LayoutText report.
- Render-time looks (SessionRenderOptions.Paint / Effects / AuthoredLayers):
  a live render whose options have a look builds a scene of its own
  (DrawingRenderer.RenderLookScene: the background as the scene cache has
  it, then every visible layer through DrawLayerBitmap with the layer's
  look) and leaves the layer and scene caches with the authored drawing.
  DrawLayerBitmap names the look for the thread (SceneLook.Enter, a
  [ThreadStatic] like FixedWidthStroke) around the element draws; a look
  that repaints shapes sends every element through ElementPainter, which
  draws shapes and strokes through LookPainter (as authored when no look
  changes paint - the original calls exactly). Line: each built-in shape's
  GetOutline stroked in the line style (FixedWidthStroke for fixed widths)
  with the paper fill under filled shapes; pictures, sprites, particles,
  noise and ownership shapes left out. Flat: DrawingShape.CreateFillPaint
  turns a gradient fill into its average (LookColors.GradientAverage: 256
  samples, the reference crate's rule), pictures and sprites become the
  average of the part they show (cached per picture and part), noise its
  ramp's average, ownership its owners' area average. Unknown shape types
  are drawn as authored. DrawingMask.Apply enters a COVERAGE scope
  (SceneLook.EnterCoverage), inside which there is no look - that is how
  masks keep their shape. Effects = false skips element effects
  (ElementPainter) and layer effects (DrawLayerBitmap) but keeps
  LayerFrame.
- THE LAYER POST-PROCESS ORDER (DrawLayerBitmap, exports and live alike):
  elements (under the look) -> Mask -> EffectProcessor.ApplyToLayer, which
  reads the bitmap back as straight RGBA, crops to the coverage box grown
  by every reach (blur, glow, shadow, bloom; the whole frame for a fade
  through a colour) and computes with planes: (1) the effects' blur;
  (2) LayerFrame.ApplyToContent - the bloom's light (premultiplied content
  in the working space, Gaussian of sigma x scale, times the gain), then
  tone curve, gamma, vignette (DrawingPlaneImage's own operations; the
  vignette centre moved back half a pixel so it is measured at pixel
  centres), then the light added (alpha a + la (1 - a)); (3) shadow and
  glow composited under the content; (4) LayerFrame.ApplyTransition - the
  incoming layer's weight (DrawingTransition.LayerWeight / its EdgeGeometry,
  in device pixels relative to the drawing rectangle, softness and iris
  centre x scale) multiplies its alpha, or a fade through a colour mixes the
  colour in; then the result is composited 1:1. A layer with neither frame
  operations nor a transition pass takes exactly the old ApplyToLayer path
  (frame null), so effects-only layers keep their bits. Slides and pushes are
  not passes: DrawLayerComposite moves the finished bitmap by whole pixels,
  clipped to the drawing rectangle; SceneLayerState records the shift so a
  change recomposites. COMPOSITE ORDER: every loop that composites layers
  (the scene cache, the look scene, exports) walks
  DrawingRenderer.CompositeOrder(layers) - the same list, except that an
  incoming layer lying below the outgoing one is moved to just after it while
  a transition is set (setting one marks the scene dirty); masks and
  coverage are unions and keep the list order. The post-process stamp mixes in LayerFrame's state
  (frame operations, transition kind/parameters/fraction), so a running
  transition redraws only the incoming layer. Coverage masks read layer
  bitmaps, so they see frame operations and transition passes as they see
  effects.
- THE WORKING COLOUR SPACE SWITCH: the per-pixel arithmetic translated from
  the reference renderer's shaders (the bloom's add, a transition's colour
  mix, ownership seams, falloff particle compositing, the noise ramp) goes
  through Planes/WorkingColorSpace.cs: values are converted INTO the
  working space (premultiplied) and back with WorkingColorSpaces.ToWorking /
  FromWorking. WorkingColorSpaces.Default is Encoded (identity conversions:
  the library's sRGB-encoded convention, consistent with the planes). The
  reference renderer works in linear light; switching Default to Linear
  makes those steps do the same (MathF.Pow transfer curves). It is
  deliberately internal; there is no public linear mode. The canvas's own
  compositing (layers, wipe pictures) stays encoded either way.
- THE GPU-HASH NOISE (Planes/ShaderNoise.cs): NoiseShape shows the reference
  renderer's ON-SCREEN noise, which is a different pattern from
  DrawingNoise: its shader's 32-bit noise_hash, quintic fade, corner values
  and gradients and fractal loop, transcribed in uint (unchecked) and float
  arithmetic in the shader's operation order (WGSL mix = a (1 - t) + b t;
  2D noise skips the z = 1 corners, which do not change the result). Keep
  it a transcription: never "fix" it towards DrawingNoise, and never change
  DrawingNoise's value and gradient kinds (their pinned values are tested).
  The caustics kind is the reference crate's CPU twin of the same shader
  code and is shared by DrawingNoise.Caustics and NoiseShape. Seeds: 64 bits
  folded as (seed ^ seed >> 32) for value and gradient, the low 32 bits for
  caustics, as the reference does.
- THE STROKE RASTERISER (Strokes/StrokeRasterizer.cs, StrokeColorMath.cs):
  a stroke set is drawn by shared managed code, transcribed from the
  reference renderer's stroke shader (vertex stage -> Prepare, fragment
  stage -> Shade), never through a canvas path. PREPARE: per draw, every
  record up to the last started one (BrushStrokeSet.DrawnCount, a binary
  search over suffix minima of the starts) becomes a Prepared value - its
  progress (exactly 1 from the end on, a comparison), boil (the shader's
  32-bit hash of (boil seed, stroke seed, redraw number, k)), flow
  (ShaderNoise.Once), the two anchors mixed coefficient by coefficient
  (WGSL mix order), the element-to-device matrix (the canvas TotalMatrix,
  or RenderToPlaneImage's transform), the thin-stroke rule, the colour
  (own, or picked: taps, alpha-weighted linear mean, the rules in the
  shader's own Oklab with the pow cube root, the Oklab own-colour mix) as
  premultiplied working-space values, the affine device -> (s, across) map
  and the oriented box (painted part +- one device pixel) with its device
  bounds. Records are prepared row-parallel (each by one thread). TILES:
  the target box is even-aligned; it is cut into 64 x 64 tiles; strokes are
  binned once, in record order (counting pass, prefix sums, fill pass);
  PlaneKernels.ForRows runs the tiles, each drawing its bin in record order
  over its own pixels. Per stroke and tile, rows go in pairs and columns
  in pairs - the 2 x 2 quads of the GPU, aligned to EVEN DEVICE
  COORDINATES - over the stroke's row span (the oriented box clipped per
  row, one column of margin); f = |a - c(s)| - h(s) is evaluated at the
  four pixels and its fine derivatives are the quad's differences (what
  dpdx/dpdy give; an analytic derivative of h blows up at the tips); the
  head cut uses the analytic |grad s|; the tip level is log2 of the larger
  screen-axis footprint from the analytic derivatives of (u, v), trilinear
  between levels, bilinear and edge-clamped within one; then source-over.
  SAME BITS: every pixel is written by one thread, strokes in record order,
  and a pixel's value depends only on its own quad - so neither the thread
  count, nor the box, nor the tile layout changes a bit (tests pin all
  three). Through a session, the device matrix is each canvas's
  TotalMatrix, so the two packages agree to the bit when those matrices
  do, and within the image tolerance otherwise. COST MODEL: prepare is
  O(strokes) and cheap (a pickup adds a few samples per stroke); the
  raster is O(sum of each stroke's oriented-box pixels) with one MathF.Pow
  per pixel (two squarings for the default profile 4) and, with a tip, two
  bilinear lookups and a MathF.Log2; binning is O(strokes x tiles touched).
  In practice roughly half a second on one thread for fifty thousand small
  tipped strokes at 1280 x 720, divided by the cores available. No
  checkpoint cache (a later speed-up that would change no pixel). HEIGHT PASS: Rasterize
  takes an optional height buffer and adds coverage x tip height x the
  stroke's height scale (alpha before colour) - the reference's
  fs_stroke_height - which a finished layer's HeightSink collects and
  BrushStrokesShape.RenderHeightPlane returns. Stroke-level transitions feed
  PrepareStroke interpolated records with its `painted` and `reversed`
  arguments (see STROKE-LEVEL TRANSITIONS below). The layer cache: the shape is
  dynamic from birth; GetRenderStamp mixes in the time unless every stroke
  is whole and nothing boils or flows, plus each followed element's stamp.
- STROKE-LEVEL TRANSITIONS (Strokes/BrushStrokeMorph.cs): Pair is the
  reference crate's greedy pairing (a grid of the second set's centres,
  the first set's strokes in a Fisher-Yates order from DrawingRandom,
  cheapest free partner, ties by index). StrokeRasterizer.PrepareMorph is
  vs_stroke's STROKE_MORPH part: the slots in the nearer painting's order
  (VariantOrder 0 below fraction 0.5, 1 from it), each at its own
  fraction under the spread; a pair between its ends goes through
  PrepareMorphed (strokes.wgsl morph_record: the angle the shorter way in
  RADIANS with floor wrapping, the own colour mixed in StrokeColorMath's
  Oklab from linear light, not rounded) and PrepareStroke (PrepareOne
  with an angle and own-colour override and the own weight as a float);
  at 0 and 1 every slot is its own record, so the output equals the
  plain set's to the bit (tested). RecordAt / MorphRecord is the CPU
  mirror in degrees, colour rounded to bytes, used for coverage areas.
  BrushStrokesShape.Morph is a static factory (a constructor taking the
  morph would make `new BrushStrokesShape(null)` ambiguous).
- THE SURFACE FINISH AND THE WATER (Rendering/LayerSurfacePass.cs): one
  per-pixel pass, the transcription of effects.wgsl fs_composite's water
  and finish part, run by LayerFrame.ApplyToContent AFTER the bloom's
  light is taken and BEFORE the tone curve, gamma and vignette (the
  reference's order). Per pixel p (device pixel centre of the layer
  bitmap): the water at p's point in the water's space (slot A: the
  refraction's tap; slot B: the reflection's own, else A); the content
  read at p + the refraction's offset (bilinear in premultiplied working
  values, clamped to the processed region; read directly when the offset
  is zero, so strength 0 changes no bit); finish_colour (heights from the
  HeightSink at the pixel and one either side, the weave by
  WeaveHeight/WeaveNoise on ShaderNoise.Hash, FinishShade); water_light
  (shading, caustics through ShaderNoise.Caustics, glints) and
  with_reflection (6 taps of the ORIGINAL content). The premultiplied
  arithmetic is written on straight colour (divided by alpha), which is
  the same picture. Rows run in parallel, each value by one thread. The
  effect processor grows the region by the refraction's reach and the
  mirrored part of the content box. THE HEIGHT RECORD: DrawLayerBitmap
  makes a HeightSink for a layer whose finish is drawn and enters it
  ([ThreadStatic], like DeviceRaster); BrushStrokesShape.DrawAt asks the
  rasteriser for its height pass and adds it at its device box times
  HeightSink.CurrentOpacity (ElementPainter.Draw multiplies each
  element's opacity in) times the impasto, in element order on the
  drawing thread; masks are drawn with no sink. The pass's GetStateHash
  covers every parameter and, for moving water, the time, so the layer
  cache redraws exactly when the water changes. The session refraction
  (SessionRenderOptions.Refraction) runs the same pass over the live
  scene bitmap (EffectProcessor.ApplyToLayer with a frame holding only
  the water), before the options' blend and opacity. A ripple field past
  its cap is reported through DrawingRenderer.ReportSink (set by the
  session; SessionReportKind.Water). The colours the water adds (glints,
  caustic light, tint) go through the working colour space switch.
- DeviceRaster: NoiseShape and falloff particles compute their pixels per
  OUTPUT pixel: the element's box through the canvas TotalMatrix gives a
  device box (clamped to the device the renderer names for the thread with
  DeviceRaster.Enter - DrawLayerBitmap and the incremental cache update do;
  MaxSide pixels a side otherwise), each pixel centre is mapped back by the
  inverse matrix, and the result is drawn 1:1 with ResetMatrix under an
  anti-aliased ClipPath of the element's outline. A clip is safe here (one
  draw), unlike for masks.
- SessionWipe renders each side into a canvas-sized bitmap (Render with the
  options' look only), cuts them with DrawingTransition.GetWipeWeights
  (first: cleared where the weight is 1; second: alpha times the weight) and
  puts them down with each side's blend mode and opacity. Progress 0 and 1
  call the plain Render.
- Caption reports: DrawCaptions builds the presenter's AnimatedShape itself
  (presenter.GetShapeAt, as CreateShape does) and reports each shown text
  block's missing characters.
- DrawingLayer.IsVisible: every renderer loop over layers (live cache
  update, scene composite, exports, all three mask meanings, ownership maps)
  and CheckSafeArea skip a hidden layer; SceneLayerState records Visible so
  showing/hiding recomposites; a hidden layer's cache is neither updated nor
  pruned (it is still in the list), so showing it again is at most one
  redraw. A matte (DrawingMask.FromLayer) reads the layer's elements
  directly and ignores visibility, as it ignores opacity.
- NoSkia StrokeOutlineCache (engine only; the Skia package strokes natively):
  DrawingCanvas.DrawPath's stroke branch asks the cache for the outline in
  the path's own coordinates, keyed by the path's verbs and points
  (compared value for value, bit for bit), stroke width, miter limit, cap,
  join, dash intervals and phase, and the matrix's largest scale (which sets
  the flattening and arc tolerances); a miss builds it exactly as before
  (Flatten, DashSplitter, StrokeBuilder). The canvas matrix is applied to a
  fresh copy every draw, so a hit fills the very polygons a miss would - the
  pixels cannot change (StrokeOutlineCacheTests compares cached with
  StrokeOutlineCache.Enabled = false, exported and live). Global, locked,
  cleared whole when it holds too many points. Strokes drawn by other canvas
  calls (lines, ovals) are not cached.
- FrameCache: workers are plain threads (below normal priority) started by
  the first SetPlayHead; each builds its session on its own thread and keeps
  it. One lock guards the frame map, the in-flight set, the spare buffers and
  the play head; the window end (the Capacity-th wanted frame) is computed
  when the head moves. Frames are exactly FrameSequenceRenderer's
  (RenderInto's three steps). Frame buffers may be reused after eviction
  (TryGetFrame copies under the lock, so a reader never sees one reused).
- Rules: keep the pinned-output test passing unmodified; a new element
  property that changes pixels must call MarkChanged (and so make the element
  dynamic); never make the plain path depend on the new state; never share
  cache state between renderers.

LOTTIE: READER, EVALUATION, DRAW LIST, ELEMENT
==============================================

All shared source (src/CodeBrix.Imaging.Drawing/Lottie), so both packages
read, evaluate and draw a document the same way; the reference is the Rust
crate's lottie module and the velato crate it evaluates with. Four parts:

1. THE READER (Internal/LottieReader.cs) reads the JSON with System.Text.Json
   (part of .NET - no package) straight into the evaluated model, TOLERANTLY:
   what the reference crate's pass over the JSON (document_check.rs) reports
   and repairs before velato reads a file is reported and handled here in the
   same words (text and other layer types as null layers, solid layers as
   rectangles, hidden items, masks of mode "none", unknown and unapplied shape
   items removed, old-format keyframes completed, per-dimension easing reduced
   to the first curve, whole numbers written as floats, repeaters limited),
   and the model is built with velato importer's defaults. BEYOND the
   reference (drawn, not reported): stroke dashes, the even-odd fill rule, a
   gradient's own opacity, a split position on a shape group's transform,
   and images embedded as data: URLs (decoded into ImageSource at read time;
   the document owns and disposes them). Only a file that is not a Lottie
   animation throws FormatException.
2. THE EVALUATION (Velato/): LottieValue (keyframe search, bezier easing -
   the curve's x solved by bracketed bisection - and per-component
   interpolation), LottieModel (layers, transforms, geometry, strokes,
   brushes, colour stops, repeaters, trims), LottieRenderer (velato's
   render.rs: layers bottom to top, parenting, masks as clips, mattes as a
   normal group holding the matte and a SourceIn / SourceOut group, the shape
   batch with geometry merging, repeater copies and their opacity layers,
   trims measured by arc length). Double precision, a fixed order, no math
   intrinsics: the same bits in both packages. Arc lengths use an adaptive
   Gauss-Legendre rule (more exact than the reference's 0.1 accuracy; trims
   land within a hair of the reference's). Port velato changes across here.
   One guard the reference lacks: a precomposition is not entered again
   while it is being drawn (LottieRenderer's open set), so one that holds
   itself is drawn once instead of fanning out to 2^64 layer visits under
   the depth limit (which now only ends mattes that refer to each other).
3. THE DRAW LIST: Internal/LottieRecordingSink turns the evaluation's calls
   into LottieDrawCommands (top-level layers' blend modes applied as groups,
   colour bytes rounded half away from zero in single precision);
   Internal/LottieGroupFolding folds one-draw normal groups into their draw.
   Commands keep double-precision paths and transforms internally (the
   public Path / Transform are the single-precision views).
4. THE ELEMENT (DrawingLottieShape) is dynamic from birth; GetRenderStamp
   mixes in the frame its options give at the render time, and Draw reads
   the render time from RenderClock (see SVG DOCUMENT ANIMATION), so it is a
   pure function of the session's time; it caches the last frame's list.
   Internal/LottieCanvasPainter replays the list: groups that are not a
   matte's content group and whose draws' box is known are drawn into an
   offscreen bitmap of just that device box (DeviceRaster.TryGetDeviceBox)
   and put down 1:1 with their alpha and blend mode - the NoSkia engine's
   save-layers are full-canvas, so this keeps many small groups (repeater
   fades) cheap in both packages; other groups are save-layers; clips are
   canvas clips for upright rectangles and a layer cut destination-in by the
   path otherwise (so the clip's edge applies once); the looks repaint fills,
   strokes and pictures as the reference's scene_look does, and a matte's
   content group enters SceneLook's coverage scope.
Tests: Lottie/DrawingLottieTests (reading, report, ranges, draw-list values
at known frames - ports of the reference crate's host tests on the same
documents), LottiePlayOptionsTests, DrawingLottieShapeTests (the element,
images, reports, looks, live = fresh renders), DrawingLottieWarningTests
(one document per category, and documents that report nothing),
LottieReferenceTests (tests/LottieAssets/References; a missing reference is
written by the NoSkia suite with CREATE_LOTTIE_REFERENCES=1); all linked into
the NoSkia suite. ParityTests/LottieParityTests asserts draw lists, frames,
marker times and reports EQUAL across the assemblies and the drawn frames and
looks within the image tolerance.

SVG ELEMENTS: DrawingSvgShape AND THE PART RENDERER
===================================================

DrawingSvgShape (Svg assembly root) is an ordinary DrawingShape subclass, so
the shared session code treats it like any element; the Svg assembly reaches
DrawingShape's internals (MarkChanged) through NoSkiaInternalsVisibleTo.cs.
With no part override it draws DrawingSvg.Picture as loaded. With overrides
it calls Rendering/SvgPartRenderer, which re-records the compiled scene
(SvgSceneDocument, kept by DrawingSvg after a load together with its
converter and model) into a shim picture: the walk MIRRORS
SceneGraph/SvgSceneRenderer.RenderNodeToCanvas step for step, adding at each
node whose ElementId has an override (1) a Save + SetMatrix(P E P^-1) where P
is the node's parent's matrix in the scene as authored and E the override in
document space (so the content lands at E applied after P), and an opacity
save-layer, before the node's own Save; (2) skipping hidden parts; (3)
replacing the node's LocalModel by a copy whose stroked DrawPath commands
carry trimmed geometry (shim path -> backend path through ShimPathConverter
-> PathGeometry.FromDrawingPath / FromSkiaPath -> Trim -> shim path, so both
packages trim exactly the same points). Mask nodes are walked the same way.
The walk is shared source; what happens to its result is the backend's
(DrawingSvg.TryRecordWithOverrides in each DrawingSvg.Backend.cs): the
managed backend converts it with DrawingPictureConverter.ConvertTransient,
the Skia backend records it with SkiaSvgModel.ConvertTransient. Either way
the root and the trimmed copies are converted WITHOUT entering the backend's
identity cache (they are recorded afresh on every change), while the nodes'
own LocalModel pictures go through the cache and are shared with the loaded
picture. DrawingSvg.RenderLock serializes re-recordings (neither backend's
cache is thread-safe). No vendored file was changed for this.
RE-VENDORING: after refreshing the scene compiler, compare
SvgSceneRenderer.RenderNodeToCanvas with SvgPartRenderer's walk and carry any
change across (the NoSkia Svg/DrawingSvgShapeTests test
A_re_recorded_scene_without_visible_change_draws_the_loaded_picture_byte_for_byte
catches a walk that drifted). The
public types live in the assembly root, which internalize-surface.sh never
walks; SvgPartRenderer uses "//" comments, so the script leaves it as it is.
NoSkiaPublicSurfaceTests lists the exported types; add new public types to
it deliberately.

SVG DOCUMENT ANIMATION, THE DOCUMENT BOX AND THE STATIC ADDITIONS
=================================================================

All of it is shared source in src/CodeBrix.Imaging.Drawing.NoSkia.Svg (none of
it vendored): DocumentAnimation/ (internal, linked into the Skia compile by a
wildcard), Rendering/SvgRecordOptions.cs and Rendering/SvgDrawnBounds.cs
(linked one by one, like the other shared Rendering files) and the facade
files DrawingSvg.Additions.cs, DrawingSvgAnimationFrame.cs,
DrawingSvgPartOverride.cs and DrawingSvgFeatures.cs. The evaluator is a port
of the reference Rust crate's svg/animation module (our own code, no notice):
SmilTiming (clock values, begin / end lists, intervals, phases),
SvgAnimationValue (values, interpolation, addition, paced distance),
SmilAnimation, CssAnimation (our own small CSS reader - CodeBrix.SvgParse
keeps neither @keyframes nor properties it does not know - plus the CSS 2D
matrix decomposition) and SvgAnimations (the SMIL sandwich, then CSS). Port
changes to the reference module across, keeping the arithmetic in SvgAffine
(double precision, the reference's A * B = B first).

READING: SvgAnimationReader parses the document's TEXT a second time with
System.Xml (CodeBrix.SvgParse drops what it needs) - only when a cheap scan of
the text finds something to act on, so a plain document is untouched. It
returns the PREPARED markup: the original text with ` id="codebrix-svg-part-N"`
inserted (at the end of the element name, found through the XML line
information) on every element that must be addressed and has no id. The
facade's Load(Stream) and Load(path) therefore keep the document's bytes /
text; the SVG parser still reads exactly the same bytes as before.

PLAYING (SvgDocumentAnimation): the prepared markup is parsed into a SECOND
SvgDocument and compiled into its own scene; the loaded document, scene and
picture are never touched. Each frame: the animations are evaluated into
attribute text per element id; the attributes that changed since the last
applied frame are written onto the second document (TrySetAnimationValue;
the document's own value is put back through SvgElementAttributes, which
reaches the attribute collection by reflection - CodeBrix.SvgParse has no
public way to restore a typed value - and, where the typed property keeps a
backing field besides the collection (circle, ellipse, rect and line
geometry), drives the property's setter back to the value it reported
before the override, so the geometry and its cached path are restored too;
SvgElementAttributesTests) and only those elements are recompiled
(SvgSceneDocument.ApplyMutation, falling back to a full TryCompile when a
mutation is refused). Inherited properties are thereby resolved by the
compiler exactly as in a static document. The frame is re-recorded through
SvgPartRenderer (part overrides and record options included) and converted
by a frame converter / model of its own (DrawingSvg.Backend.cs, each
flavour), whose identity cache shares the unchanged nodes' pictures between
frames and is replaced when it holds more than FrameCacheLimit pictures. A
shape keeps its last picture per look, keyed by the frame's attribute text,
so an unchanged frame costs one evaluation. The test hook
DrawingSvg.AnimationIncremental = false compiles every frame from scratch;
DrawingSvgDocumentAnimationTests proves the incremental frames equal those
byte for byte. Nothing reads a clock. PLAYING IS THE DEFAULT for a shape a
session draws: the renderer names its time for the drawing thread
(Rendering/RenderClock.cs, a [ThreadStatic] scope entered by
DrawingRenderer.DrawElement and by a layer mask's element loop - the same
pattern as SceneLook and DeviceRaster), the shape draws its document at that
time, and its GetRenderStamp(time) mixes in the frame key at that time (the
shape is made dynamic at construction when the document animates), so the
layer caches redraw exactly when the frame changes. DrawingElement.
OnSessionTime (called from DrawingSession.Time's walk) keeps the session's
last time for queries made between renders (GetPartBounds). Setting the
shape's Time, or binding it, takes the clock; outside a renderer there is no
clock and the shape draws the loaded picture unless PlayDocumentAnimations
was set explicitly or Time given (the earlier behaviour of an explicit
opt-in). PlayDocumentAnimations = false is the earlier default.

RECORD OPTIONS (SvgRecordOptions, applied by the SvgPartRenderer walk; null
options record exactly what the walk always recorded): mix-blend-mode as a
blend save-layer around the element (outside its part overrides), isolation
as a plain save-layer, the whole document isolated when any element blends;
non-scaling strokes and fixed-width line-look strokes drawn pre-transformed
into drawing units under the inverse matrix (SvgDisplayListRewriter - the
drawing matrix is the shape's fit, identity for the document's own picture);
the line and flat looks rewriting a node's own display list (coverage layers
and mask content untouched); the effects switch leaving filter save-layers
out. The opted-in static additions are recorded into Picture at load, so
Render and the Rasterize methods draw them too.

DRAWN BOUNDS (SvgDrawnBounds) walk the shim display list of the loaded scene
(flavour-neutral, so both packages measure the same numbers): stroke
outlines through PathGeometry.ToStrokeOutline, clip boxes as limits, a mask
layer's content box as the limit of the layer it masks, three sigma for a
blur, the whole filter region for a filter holding a primitive of the shared
managed filter code.

TEXT ON A PATH needed no code: the vendored compiler places textPath glyphs
itself and records them as ordinary text commands.

SVG IN BOTH PACKAGES: ONE SOURCE, TWO COMPILES
==============================================

Both packages render SVG with the same public API: DrawingSvg and its
companion types, DrawingSvgShape and its parts, DrawingSvgSessionExtensions.
The NoSkia package's are in CodeBrix.Imaging.Drawing.NoSkia.Svg(.Rendering),
the Skia package's in CodeBrix.Imaging.Drawing.Svg(.Rendering) - the
mirror-image naming of the engine namespaces - and the font registry is
SvgFontRegistry in both. The NoSkia package also keeps NoSkiaFontRegistry,
the registry's earlier name there, as an obsolete thin view of one
SvgFontRegistry (same members, implicit conversions both ways, so code that
named the old type - a variable assigned from DrawingSvg.Fonts included -
still compiles with a warning); SvgFlavourParityTests allows exactly that
one extra type. Everything else (type names, members, behaviour) is the
same, because it is the same source:

- The vendored compiler, the facade files at the root of
  src/CodeBrix.Imaging.Drawing.NoSkia.Svg (except DrawingSvg.Backend.cs) and
  the shared Rendering/ files (ImagingSvgAssetLoader, SvgFontRegistry,
  ShimPathConverter, SvgPartRenderer, SvgRecordOptions, SvgDrawnBounds,
  SvgFilterPrimitiveRunner) are LINKED into
  src/CodeBrix.Imaging.Drawing.Svg. src/CodeBrix.Imaging.Drawing.NoSkia.Svg
  defines NOSKIA; the shared non-vendored files use it for their namespace
  line, a few using directives and the few doc comments
  whose wording differs. SvgTypeAliases.cs in the Skia project maps the
  Drawing* engine names the shared files spell onto the SkiaSharp types of
  the same shape (DrawingCanvas -> SKCanvas, DrawingPicture -> SKPicture,
  DrawingPathBuilder -> SKPathBuilder, ...). Never copy a shared file.
- DrawingSvg is partial: DrawingSvg.Backend.cs (one per project) turns the
  compiled display list into the package's picture, re-records with part
  overrides, says whether the document draws text, draws a recorded
  picture (DrawRecorded: the Skia flavour draws a live drawable where the
  picture stands for one), and (Skia only) releases held-back filter
  warnings after a render (OnRendered).
- THE SKIA BACKEND (SkiaSvgModel) draws what the managed backend draws:
  paths from ShimPathConverter (arcs, ovals and round rectangles as the same
  cubics; clip paths flattened into the same canvas clips); text outlined
  through the shared ImagingSvgAssetLoader from the registered font files
  (no HarfBuzz, no SkiaSharp typeface, no system font) with the run's paint
  rebuilt exactly as ImagingTextOutliner rebuilds it, per run or per code
  point (TextEmission); images decoded by CodeBrix.Imaging; colour spaces
  dropped and stop colours rounded as the managed backend rounds them;
  matrices affine. Filters use SkiaSharp's own primitives for the set the
  managed evaluator implements (blur with ONE sigma - the mean of the two,
  as the managed evaluator blurs; offset; colour filters; merge; blend;
  arithmetic; flood with the paint's colour only; picture and image
  inputs). feTile, feMorphology, feDisplacementMap, feConvolveMatrix,
  feTurbulence and the lighting primitives are NOT Skia's - see SVG
  FILTER PRIMITIVES IN SHARED MANAGED CODE below. Because SkiaSharp builds
  the filter at recording time, the warnings raised while converting a
  filter graph are held back and released by DrawingSvg.NotifyRendered
  (after Render, the Rasterize methods and DrawingSvgShape.Draw) - the
  moment the managed backend evaluates the filter and raises them.
- The managed filter evaluator receives the layer's whole matrix
  (DrawingImageFilter.Apply(source, deviceScale, layerMatrix), whose default
  forwards to the scale-only overload) and places the content it draws
  itself - picture and image inputs (SourceGraphic reaches it as a picture
  input) and crop regions - under the layer's translation; without a
  translation the arithmetic is exactly the scale-only one.
- PLATFORM: the Skia package's only Skia reference is the SkiaSharp version
  CodeBrix.Platform locks; the SVG assembly adds CodeBrix.SvgParse (the
  version CodeBrix.SkiaSvg is built against) and nothing else. An application
  may reference CodeBrix.SkiaSvg and the Skia package together: the vendored
  types are internal and the public SVG types live in
  CodeBrix.Imaging.Drawing.Svg. The two DRAWING packages stay either/or.
- THE SVG FONT REGISTRY (Rendering/SvgFontRegistry.cs, shared): one entry per
  FACE, each in a FontCollection of its own; the family lookup is shared (a
  name resolves to an entry by override names then embedded names, and the
  candidate faces are every entry of that entry's EMBEDDED family), and the
  face is chosen by CSS Fonts 4 matching (MatchFace: stretch, then slope, then
  weight, ranked by the specification's search order; ties to the latest
  registration). A face's descriptors come from its OS/2 table (read from the
  bytes, WOFF tables inflated; otherwise the FontDescription style), a
  variable font's from its default instance or its fixed values. A variable
  face without fixed values covers its axes' ranges and is drawn at the
  instance asked for (InstanceFor: wght, wdth, ital, slnt clamped; values
  equal to the default dropped, so the default instance is the plain font -
  the same object CodeBrix.Imaging returns for it). A registration with the
  same (embedded family, weight, stretch, slope) replaces the entry in place
  and adds a Warnings line naming both sources; DrawingSvg's load copies those
  lines into its warnings as FontReplaced. UseLegacyVariableFontInstances
  turns the ranges and instances off (the earlier default instance). The
  loader (ImagingSvgAssetLoader) asks the registry for a Font by family,
  weight, stretch percent and slope at its three sites (metrics, measuring,
  outlines) and for the font fallback's family order.
- The document-animation, document-box and static-addition code (see SVG
  DOCUMENT ANIMATION ...) is shared like the rest; a re-vendor of the scene
  compiler must keep SvgSceneDocument.ApplyMutation and SvgSceneNode's
  ElementId / TransformedBounds / TotalTransform, which it relies on.

SVG FILTER PRIMITIVES IN SHARED MANAGED CODE
============================================

feTile, feMorphology, feDisplacementMap, feConvolveMatrix, feTurbulence,
feDiffuseLighting and feSpecularLighting are computed ONCE, by managed code
both packages share, so they draw the same picture (Skia's native versions of
those filters differ - they are deliberately not used):

- The pixel arithmetic is public planes API:
  src/CodeBrix.Imaging.Drawing/Planes/DrawingFilterPrimitives.cs (with
  DrawingTurbulence, DrawingLightSource and the small enums beside it) and the
  internal TurbulenceNoise.cs (the specification's reference Perlin code - see
  PROVENANCE). It follows the planes rules below (row / column parallel, one
  writer per value, fixed operation order, no vector intrinsics: the lighting
  dot products and normalisations are written out), so it is the SAME BITS in
  both assemblies and for any thread count; FilterPrimitivesParityTests and
  DrawingFilterPrimitivesTests prove both.
- src/CodeBrix.Imaging.Drawing.NoSkia.Svg/Rendering/SvgFilterPrimitiveRunner.cs
  (shared, linked into the Skia compile) is the ONE mapping from a compiled
  shim filter node to that code: user-space parameters to device pixels,
  primitive subregions (the compiled crop rectangles - also the "image edges"
  of the neighbourhood primitives), the inverse kernel convention the
  compiler hands Skia (rotated kernel, gain = 1 / divisor, bias x 255), spot
  cones. A backend gives it the evaluated inputs as straight 8-bit RGBA of the
  layer's size plus the user -> pixel matrix and draws back what it returns.
- Everything the runner needs comes from the compiled graph: a stitched
  feTurbulence is a noise shader with a tile size (the runner stitches over
  the primitive subregion itself, in user units); feMorphology radii are
  floats in user units (rounded half up at device scale by the runner); the
  lighting-color arrives already in the primitive's colour space (the
  compiler converts it to linearRGB with its own 8-bit table - the runner
  must not convert it again); kernelUnitLength is carried on the convolve and
  lighting records (null when absent or invalid) and is NOT applied - the
  runner reports FilterAttributeIgnored when a primitive carries one. An
  feImage of a local element is compiled like a use placed at the primitive
  subregion's origin (browser behaviour), so a map element is authored at
  0 0 of the filtered element's user space.
- NoSkia: NoSkiaImageFilterFactory evaluates a managed node's inputs to
  layer bitmaps and calls the runner (EvaluateManaged); the layer matrix is
  the scale and translation the evaluator always used.
- Skia: SkiaSvgModel records a save-layer whose filter graph holds a managed
  node (SvgFilterPrimitiveRunner.ContainsManaged) as a SkiaManagedFilterLayer
  - an SKDrawable holding the layer's content (recorded live) and the shim
  graph, bounded by the filter-region clip the compiler records just before
  the layer. Recordings that hold one (HoldsManaged, nested pictures
  included) end as LIVE drawables (EndRecordingAsDrawable); Convert returns
  the drawable's snapshot (evaluated at one pixel per unit) and
  ConvertTransient an empty placeholder, and SkiaSvgModel.TryGetLive maps
  either picture back to its drawable. DrawingSvg.DrawRecorded (each
  Backend.cs; NoSkia simply draws the picture) is what Render, the Rasterize
  methods and DrawingSvgShape.Draw call, so they draw the live drawable.
  When drawn, the layer takes the canvas's whole matrix and clip, rasterises
  what each managed node reads at device resolution (the content under
  SkiaSharp's own filters for the rest of the graph), runs the runner, and
  feeds the results back to the graph as picture leaves drawn under the
  inverse matrix; graph conversion takes SkiaSvgModel.SyncRoot (render
  threads), and its warnings are deferred to NotifyRendered like every filter
  warning. A picture SHADER or feImage whose content holds a managed layer
  uses that content's snapshot.
- Documents without these primitives take exactly the old paths in both
  backends (no drawable, no extra recording) - the SVG references prove it.
- Drawn bounds: a layer whose filter holds a managed node reaches as far as
  the filter-region clip (SvgDrawnBounds, ManagedReach).
- Known differences: the NoSkia layer machinery evaluates rotated or skewed
  filtered layers with the transform's scale (as for every filter), the Skia
  flavour with the whole matrix; and native crops of fractional subregions
  (feFlood/feOffset with x/y/width/height off the pixel grid) are
  anti-aliased by Skia but cut on whole pixels by the managed evaluator,
  which shows in feTile of such an input. Comparisons with the resvg test
  suite's references (CodeBrix.SkiaSvg's externals, read only) found the
  managed turbulence and lighting far closer to them than Skia's native
  filters; that is why the parity tests compare only tiling, morphology,
  convolution and displacement with Skia native.

PLANES: THE BIT-IDENTICAL GUARANTEE
===================================

What is promised: everything in src/CodeBrix.Imaging.Drawing/Planes/ gives
the SAME BITS in both packages on the same machine and runtime, for any
thread count. It holds because the folder is ordinary shared C# on float,
double and integer arrays (one compiled copy of the same source in each
assembly), every output value is computed by exactly one thread in a fixed
operation order (PlaneKernels.ForRows splits rows only), and no rasterizer
is involved. PlaneParityTests is the proof; keep it byte-for-byte.

What is NOT promised: identical bits across operating systems or
processors for the few operations that call the runtime's math library -
Math.Exp (Gaussian kernel weights), MathF.Pow (ApplyGamma), Math.Log and
Math.Cos (DrawingRandom.Normal), Math.Cos and Math.Sin (particle directions
and spawn offsets). Those go to the platform's math library and may differ
in the last bit; a value near a rounding boundary can then move one 8-bit
level. Plain +, -, *, /, Math.Sqrt and Math.Floor are IEEE-exact
everywhere, so everything built only from them (fills, mixing, compositing,
resampling, downsampling, vignettes, tone curves, transitions, the integer
random sequence, noise, motion blur) is identical across machines too.
Anything a session RASTERIZES (ExportPlaneImage, ExportMask with Coverage or
VisibleAlpha, ParticlesShape dots) is outside the guarantee: it goes through
each backend's anti-aliased canvas and matches within the image tolerance
only. The hard-edged tools (MaskMeaning.HardEdged, ownership maps) are NOT
rasterized - see THE HARD-EDGED PIXEL RULE below - and are inside it.

Rules that keep the guarantee true:
- Never reference SK*/Drawing* engine types from Planes/.
- No System.Numerics.Vector<T>/intrinsics, Math.FusedMultiplyAdd or
  reductions whose order depends on scheduling; a parallel loop may only
  write values that one thread computes alone.
- A new call into the math library is a documented exception: list it here
  and in the consumer guides' bit-identical paragraph.
- Paths/ follows the same discipline for MEASURING (only +, -, *, /,
  Math.Sqrt, Math.Floor, Math.Ceiling; fixed operation order; no
  intrinsics), so path geometry is identical across machines; building arcs
  (ArcTo, AddArc), stars, regular and rounded polygons uses Math.Sin,
  Math.Cos, Math.Tan, Math.Atan2 and Math.Acos - the documented exception.
  Effects use the planes Gaussian (Math.Exp) on rasterized pixels.
- PATH COMBINING (Paths/PathClipper.cs): curves are flattened in double
  (Wang's formula at the caller's tolerance), every point rounded ONCE to a
  grid of 1/1024 unit (Math.Round, away from zero; GridScale, a power of two
  so grid points divide back to exact floats), checked against +/- a
  million units (MaxCoordinate; keeps CodeBrix.PolygonTools in its fast
  64-bit range), then combined by PolyClip in exact integer arithmetic.
  Results are closed line polygons, NonZero. The stroker builds a stroke as
  positively wound pieces (a hexagon per segment whose end edges pass
  through the contour point's own grid point, an outer-side join wedge per
  corner with that grid point as apex, caps through it too) and unites them
  with the NonZero rule; pieces that touch share EXACT grid edges, which is
  what keeps the union free of hairline slits (an earlier version without
  the shared centre points left them on curves). Inflate/Deflate is the
  region united with / less its boundary stroked to twice the distance.
  Round joins, caps and dots call Math.Acos/Cos/Sin/Atan2 - the documented
  exception; everything else there is +, -, *, /, sqrt and integer work.
  PathCombiningParityTests compares results as text, exactly.
- Point reduction (Paths/PathPointReducer.cs) is double +, -, *, /,
  Math.Sqrt. Sketching (Paths/PathSketcher.cs) is double arithmetic on the
  shared flattening plus Math.Atan2 in its corner test - the documented
  exception; its random sequence is a splitmix64 hash of (seed, pass,
  contour, salt, sample), as in the reference crate (not DrawingRandom).
  ColorMix (Fills/ColorMix.cs) works in single precision like the reference
  crate: +, -, *, / plus MathF.Pow (the sRGB transfer curve), MathF.Cbrt
  (Oklab), MathF.Atan2, MathF.Sin and MathF.Cos (Oklch) - the documented
  exception; its Srgb space is the ramp's double channel rule.
- The angled wipe calls Math.Cos and Math.Sin of its angle (once per
  frame); the iris is double +, -, *, /, Math.Sqrt. The stroke rasteriser
  is float arithmetic plus MathF.Pow, MathF.Sqrt, MathF.Cos, MathF.Sin,
  MathF.Log2 and (in the pickup's colour rules) MathF.Atan2; ColorRules and
  the painting planning (DirectionField, DirectionGuide, DetailMap,
  StrokeLayout, PaintingTimeline) add Math.Atan2, Math.Cos, Math.Sin,
  Math.Tan, Double/Single.Hypot, MathF.Cbrt and the planes' Gaussian - the
  documented exception; everything runs in a fixed order on one thread
  except the rasteriser's tiles and prepare, where each value is computed
  by one thread. ShaderNoise (and so the
  caustics kind and NoiseShape) is float and uint arithmetic plus MathF.Sin
  and MathF.Cos (the caustics warp and orbit, the 2D gradient directions) -
  the documented exception. LookColors is float/double arithmetic in a
  fixed order. The water (Water/, Rendering/LayerSurfacePass.cs) adds
  MathF.Exp, MathF.Sin, MathF.Cos and MathF.Sqrt per ring, Math.Exp,
  Math.Log, Math.Cos and Math.Sin when a field is packed for a time, and
  MathF.Pow for glints; the finish MathF.Sin, MathF.Cos (the weave) and
  MathF.Pow (the highlight); stroke-level transitions MathF.Floor, Cbrt
  and Pow through the Oklab helpers - the documented exception; every
  value is computed by one thread in a fixed order. WorkingColorSpace's Linear mode (not the default) would add
  MathF.Pow.
- DrawingFilterPrimitives is float arithmetic (turbulence in double, as its
  reference) plus MathF.Sqrt; the documented exceptions are MathF.Pow (the
  lighting exponents) and Math.Cos / Math.Sin (DrawingLightSource.Distant
  from angles, a spot light's cone, once per call).
- Formations/ and the path point queries follow the same discipline: the
  queries are float +, -, *, /, MathF.Sqrt in a fixed order on the flattened
  polylines (both packages share the flattening); MaskDistance is double +,
  -, *, /, Math.Sqrt. Documented math-library exceptions: SwayingFallArrival
  (Math.Sin, Math.Cos, Math.Exp), SpiralArrival and DirectionalArrivalOrder
  (Math.Cos, Math.Sin), ArrivalRateProfile (Math.Pow), HeapArrivalOrder's
  lumps (DrawingNoise). MotionAndFormationParityTests compares every result
  as text, exactly.
- The Gaussian kernel is built entirely in double (weights, sum, division)
  and rounded to float once per weight; the documented arithmetic in the
  AGENT-READMEs and the XML comments must change with the code.

THE HARD-EDGED PIXEL RULE AND THE PAINTERLY TOOLS
=================================================

One rule, implemented once in Rendering/HardEdgeRasterizer.cs and used by
MaskMeaning.HardEdged and by every ownership map:

  A pixel belongs to a shape when its CENTRE (x + 0.5, y + 0.5), in output
  pixels, is inside the shape under the shape's own fill rule (non-zero:
  winding number not 0; even-odd: odd). A centre exactly on an edge follows
  the top-left rule: it is inside on a left or top edge and outside on a right
  or bottom edge (an edge counts for a row when yTop <= cy < yBottom, a
  crossing counts for a centre when crossingX <= cx; horizontal edges never
  count) - so two shapes sharing an edge never both take, or both miss, a
  centre lying on it.

How it is kept identical in both packages: CoverageCollector turns each
element into AREAS (DrawingShape.GetCoverageAreas; Stroke handled inside the
collector) and maps them by a double-precision HardEdgeMatrix composed from
the element transform, group transforms, the layer view
(DrawingRenderer.GetLayerViewMatrix) and the same aspect-fit the exports use
(CanvasCalibration.GetDrawingRect: plain float arithmetic, shared). Curves are
flattened in the element's own units at 0.1 output pixel divided by the
matrix's largest stretch (CoverageCollector.FrameTolerance); outline bands
come from PathGeometry.ToStrokeOutline (PolygonTools, exact integers). The
rasterizer maps every point once, builds edges, crosses each row at
x = xt + (cy - yt) * ((xb - xt) / (yb - yt)) and compares centres with
FirstCentreAtOrAfter (p + 0.5 >= value, exactly in double). Nothing calls a
canvas, so there is no backend type in the path at all. Elements are skipped
exactly when the renderer would skip them (time window; ScaleAlpha(255,
Opacity) == 0); paint (colour alpha, fills, effects, masks) never counts.
An ownership map rasterizes element by element in painting order and simply
overwrites (later wins); a hard-edged mask writes 1.

DrawingOwnershipMap.NearestFill is a separable squared-distance transform in
integers: per column the nearest owned row (ties: the upper); per row the
lower envelope of (x - q)^2 + d(q)^2 with every breakpoint kept as an exact
fraction (numerator, denominator; compared by cross-multiplication in long),
ties to the smaller column - which makes the documented tie rule (smallest
x, then smallest y) exact. Brute-force agreement is tested. Colour pickup
sums in double (or long for bytes), row-major, on ONE thread, so the order of
additions is fixed. FillByElement and ApplyColors are row-parallel through
PlaneKernels.ForRows (each value computed once by one thread).
Math-library calls (the documented cross-OS exception): Math.Cos/Math.Sin of
an element's axes angle in FillByElement, and Math.Cos, Math.Sin, Math.Pow
and Math.Sqrt in BrushStrokeShape's outline. Within one machine and runtime
both packages give the same bits.

Rules: never route the hard-edged path through a canvas; keep
GetCoverageAreas in step with what Draw paints (a new built-in shape must
override it, and GetAxes where it has a natural frame); never reuse a
keyframe buffer after it was handed out (KeyframeCache allocates per
keyframe precisely so readers may keep a dropped one); the keyframe worker
stays single (the paint function is documented as never entered twice).
Hard-edged ORDINARY rendering of elements or layers was deliberately not
added: the backends' aliased fills follow no shared rule, and a managed fill
inside the layer caches would disturb the default path.

SkiaSharp API notes for code in src/CodeBrix.Imaging.Drawing (and therefore
for the workalike engine that has to match it): SKPath.MoveTo/LineTo are
obsolete - build a path with SKPathBuilder and then detach it - and the
DrawBitmap overloads require an SKSamplingOptions argument. The managed
engine mirrors both shapes (DrawingPathBuilder, DrawingSamplingOptions).
CodeBrix.GraphicsCore.Skia has every SkiaSharp member these sources use (the
same names, overloads and obsolete markers), so the GraphicsCore compile
needs nothing more than the using switch; keep new code to members both
have - the GraphicsCore build (in the root solution) is the check.

NOTES
=====

- Both root .slnx solutions list the repository's plain-text documents under
  a "Solution Items" folder, and both already name the split files:
  AGENT-README-SKIA.txt, AGENT-README-NOSKIA.txt,
  AGENT-README-GRAPHICSCORE.txt, MAINTAINER-README.txt, EXTRAS-README.txt,
  README-INDEX.txt, README.md, THIRD-PARTY-NOTICES.txt, nuget.config, LICENSE
  and icon-codebrix-128.png (the cross-platform solution adds .gitignore and
  global.json). There is no combined AGENT-README.txt in this
  repository. Add any new root document to both lists.
- The eight AI-agent pointer files at the root (AGENTS.md, CLAUDE.md,
  .clinerules, .cursorrules, .cursor/rules/agent-readme.mdc, .windsurfrules,
  .github/copilot-instructions.md, .junie/guidelines.md) are pointer-only
  stubs that route a reader to README-INDEX.txt. They are maintained centrally
  across the CodeBrix family from a canonical copy - do not hand-edit them
  here.
- README.md is the human-facing overview shown on GitHub and on nuget.org,
  and all three packages embed it. Keep it short and keep it consistent with the
  AGENT-README files.
- The packages must be shipped as a matched set (the GraphicsCore package
  too, once it can be published), since they carry the same session
  sources.
- TRIMMING: the NoSkia package's assemblies and CodeBrix.Imaging.Drawing are
  trim-clean; the Skia flavour's SVG assembly compiles the same reflection
  (SvgParseInternals, SvgElementAttributes) and is checked with the same recipe. A fully trimmed publish of
  a small console app referencing the three src projects, with a
  <TrimmerRootAssembly> item for each so every type is analysed
  (PublishTrimmed=true, TrimmerSingleWarn=false, -r linux-x64), reports no
  ILLink warnings of their own. The only reflection reaches CodeBrix.SvgParse
  members looked up by constant names, which the trimmer sees and keeps:
  SvgParseInternals (the SvgElement._parent field and the SvgElement.Attributes
  property) and DocumentAnimation's SvgElementAttributes (the same property;
  the typed properties it restores are reached through public SvgParse API);
  an SVG using <use> renders
  byte-identically trimmed and untrimmed. CodeBrix.PolygonTools (rooted the
  same way in that check) reports no ILLink warnings either.
  CodeBrix.Imaging builds before 1.0.285.619 reported an IL2075 of their own that consumers of this package
  inherited. Re-run that trimmed publish after adding reflection.
