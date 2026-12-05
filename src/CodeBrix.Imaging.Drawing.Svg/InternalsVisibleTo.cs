using System.Runtime.CompilerServices;

//The Skia suite runs the SVG tests linked from the NoSkia suite; two of them drive the compiler's
//own display list directly - to raise the warning kinds no markup can produce - so they reach the
//intermediate types this assembly does not export (as the NoSkia SVG assembly grants its suite).
[assembly: InternalsVisibleTo("CodeBrix.Imaging.Drawing.Tests")]
