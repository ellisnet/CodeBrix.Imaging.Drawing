using System.Runtime.CompilerServices;

#if NOSKIA
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.NoSkia.Tests")]
#else
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.Tests")]
//The Skia flavour's SVG assembly (shipped inside this same NuGet package) reaches the element
//internals (MarkChanged) its SVG session element needs - as the NoSkia package's SVG assembly
//does through NoSkiaInternalsVisibleTo.cs.
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.Svg")]
#endif
