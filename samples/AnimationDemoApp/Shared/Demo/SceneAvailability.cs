namespace AnimationDemoApp.Demo;

/// <summary>
/// Which drawing package a scene can be drawn with. Every feature the demo shows exists in all three packages today;
/// a scene that shows a feature of only some is shown there and replaced by a plain placeholder frame in the others.
/// </summary>
internal enum SceneAvailability
{
    /// <summary>The scene is drawn by every package.</summary>
    BothPackages = 0,

    /// <summary>
    /// The scene is drawn only by the Skia-based packages: CodeBrix.Imaging.Drawing (SkiaSharp) and
    /// CodeBrix.Imaging.Drawing.GraphicsCore.
    /// </summary>
    SkiaOnly = 1,

    /// <summary>The scene is drawn only by CodeBrix.Imaging.Drawing.NoSkia.</summary>
    NoSkiaOnly = 2,
}
