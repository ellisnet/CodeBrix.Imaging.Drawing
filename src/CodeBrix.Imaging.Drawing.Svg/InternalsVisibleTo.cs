using System.Runtime.CompilerServices;

//The Skia suite runs the SVG tests linked from the NoSkia suite; two of them drive the compiler's
//own display list directly - to raise the warning kinds no markup can produce - so they reach the
//intermediate types this assembly does not export (as the NoSkia SVG assembly grants its suite).
//The GraphicsCore flavour's SVG assembly links this file with GRAPHICSCORE defined and grants the
//same to the GraphicsCore suite.
#if GRAPHICSCORE
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.GraphicsCore.Tests")]
#else
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.Tests")]
#endif
