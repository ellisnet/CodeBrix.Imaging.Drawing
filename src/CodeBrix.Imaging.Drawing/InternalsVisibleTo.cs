using System.Runtime.CompilerServices;

#if NOSKIA
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.NoSkia.Tests")]
#elif GRAPHICSCORE
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.GraphicsCore.Tests")]
//The GraphicsCore flavour's SVG assembly, as for the Skia flavour below.
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.GraphicsCore.Svg")]
#else
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.Tests")]
//The Skia flavour's SVG assembly (shipped inside this same NuGet package) reaches the element
//internals (MarkChanged) its SVG session element needs - as the NoSkia package's SVG assembly
//does through NoSkiaInternalsVisibleTo.cs.
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.Svg")]
#endif
