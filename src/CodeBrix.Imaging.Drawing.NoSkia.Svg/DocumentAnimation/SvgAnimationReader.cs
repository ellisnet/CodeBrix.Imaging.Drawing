using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// <summary>
// What reading a document's XML found: its own animations (SMIL elements and the CSS subset),
// the elements the static additions apply to (non-scaling strokes, mix-blend-mode, isolation),
// the warnings to report, and the PREPARED markup - the original text with an id inserted on
// every element that needs one to be addressed (the reference crate's "prepared" document; the
// ids start with SvgAnimationReader.SyntheticIdPrefix).
// </summary>
internal sealed class SvgDocumentReading
{
    public string PreparedMarkup { get; set; }

    public bool InsertedIds { get; set; }

    public List<(DrawingSvgWarningKind Kind, string Message)> Warnings { get; } = new();

    public List<SmilAnimation> Smil { get; } = new();

    public List<(XElement Node, Dictionary<string, string> Declarations)> CssTargets { get; } = new();

    public CssStyleSheet Sheet { get; set; }

    // The id every addressed element has in the prepared markup
    public Dictionary<XElement, string> Ids { get; } = new(ReferenceEqualityComparer.Instance);

    // The ids of shapes whose vector-effect is non-scaling-stroke
    public HashSet<string> NonScalingStrokes { get; } = new(StringComparer.Ordinal);

    // The ids of elements with a mix-blend-mode other than normal, and the mode's name
    public Dictionary<string, string> BlendModes { get; } = new(StringComparer.Ordinal);

    // The ids of elements with isolation: isolate
    public HashSet<string> Isolated { get; } = new(StringComparer.Ordinal);

    public bool HasAnimations => Smil.Count > 0 || CssTargets.Count > 0;

    public void Warn(DrawingSvgWarningKind kind, string message)
    {
        if (!Warnings.Contains((kind, message))) { Warnings.Add((kind, message)); }
    }
}

// <summary>
// Reads a document's own animations and the static additions' properties from its XML, the way
// the reference crate's DrawingSvg::from_svg does (it reads the XML that usvg drops them from).
// CodeBrix.SvgParse keeps neither the CSS animation rules nor the properties it does not know,
// so the XML is read a second time here, with System.Xml - only when the text mentions something
// to find, so a plain document costs one string scan.
// </summary>
internal static class SvgAnimationReader
{
    // The prefix of the ids given to addressed elements that have none
    public const string SyntheticIdPrefix = "codebrix-svg-part-";

    private static readonly Regex EventAttribute = new Regex(@"\son[a-zA-Z]+\s*=", RegexOptions.CultureInvariant);

    private static readonly string[] ShapeNames = { "rect", "circle", "ellipse", "line", "polyline", "polygon", "path" };

    // True when the text may hold something the reader acts on
    public static bool MayNeedReading(string markup, bool staticAdditions)
    {
        if (markup == null) { return false; }
        if (markup.Contains("<animate", StringComparison.Ordinal) || markup.Contains("<set", StringComparison.Ordinal)
            || markup.Contains("animation", StringComparison.Ordinal) || markup.Contains("keyframes", StringComparison.Ordinal)
            || markup.Contains("<script", StringComparison.Ordinal) || markup.Contains("<discard", StringComparison.Ordinal)
            || markup.Contains(":animate", StringComparison.Ordinal) || markup.Contains(":set", StringComparison.Ordinal)
            || EventAttribute.IsMatch(markup))
        {
            return true;
        }
        return staticAdditions && (markup.Contains("vector-effect", StringComparison.Ordinal)
            || markup.Contains("mix-blend-mode", StringComparison.Ordinal) || markup.Contains("isolation", StringComparison.Ordinal));
    }

    // Reads the document; null when the XML cannot be read (the SVG parser may still have read it)
    public static SvgDocumentReading Read(string markup, bool staticAdditions)
    {
        XDocument doc;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = new EmptyResolver(),
                MaxCharactersFromEntities = 10_000_000,
                IgnoreComments = false,
            };
            using var reader = XmlReader.Create(new StringReader(markup), settings);
            doc = XDocument.Load(reader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return null;
        }
        if (doc.Root == null || doc.Root.Name.LocalName != "svg") { return null; }

        var result = new SvgDocumentReading();
        List<XElement> all = doc.Descendants().ToList();
        foreach (XElement e in all)
        {
            string name = e.Name.LocalName;
            if (name == "script")
            {
                result.Warn(DrawingSvgWarningKind.ScriptIgnored, "The document has a <script>: scripts never run (scripted animation is not played).");
            }
            XAttribute on = e.Attributes().FirstOrDefault(a => a.Name.LocalName.StartsWith("on", StringComparison.Ordinal) && a.Name.LocalName.Length > 2);
            if (on != null)
            {
                result.Warn(DrawingSvgWarningKind.ScriptIgnored, $"The event attribute '{on.Name.LocalName}' is ignored: scripts never run.");
            }
            if (name == "animateColor" || name == "discard")
            {
                result.Warn(DrawingSvgWarningKind.AnimationIgnored,
                    $"<{name}> is not played (not part of the supported SMIL set: animate, set, animateTransform, animateMotion).");
            }
        }

        //SMIL animation elements
        int order = 0;
        foreach (XElement e in all.Where(n => SmilAnimation.Elements.Contains(n.Name.LocalName)))
        {
            SmilAnimation a = SmilAnimation.Read(e, doc, order, out string why);
            if (a != null)
            {
                result.Smil.Add(a);
            }
            else
            {
                string id = (string)e.Attribute("id");
                result.Warn(DrawingSvgWarningKind.AnimationIgnored, $"The <{e.Name.LocalName}>{(id != null ? " '" + id + "'" : String.Empty)} is ignored: {why}.");
            }
            order++;
        }

        //The CSS subset: <style> text, cascaded per element
        string css = String.Join("\n", all.Where(n => n.Name.LocalName == "style")
            .Select(s => String.Concat(s.DescendantNodes().OfType<XText>().Select(t => t.Value))));
        result.Sheet = CssStyleSheet.Parse(css, result.Warn);
        foreach (XElement e in all)
        {
            Dictionary<string, string> decls = result.Sheet.HasAnimations || (((string)e.Attribute("style"))?.Contains("animation") ?? false)
                ? result.Sheet.Computed(e)
                : null;
            if (decls != null && (decls.ContainsKey("animation") || decls.ContainsKey("animation-name")))
            {
                result.CssTargets.Add((e, decls));
            }
        }

        //Every addressed element needs an id: one is given to those without
        var existing = new HashSet<string>(all.Select(n => (string)n.Attribute("id")).Where(i => i != null), StringComparer.Ordinal);
        var inserts = new List<(int At, string Text)>();
        int counter = 0;
        var lines = new LineIndex(markup);
        string IdOf(XElement node)
        {
            if (result.Ids.TryGetValue(node, out string known)) { return known; }
            string id = (string)node.Attribute("id");
            if (id == null)
            {
                id = SyntheticIdPrefix + counter;
                while (existing.Contains(id))
                {
                    counter++;
                    id = SyntheticIdPrefix + counter;
                }
                counter++;
                int at = lines.NameEnd(node);
                if (at < 0) { return null; }
                inserts.Add((at, $" id=\"{id}\""));
            }
            result.Ids[node] = id;
            return id;
        }
        foreach (SmilAnimation a in result.Smil) { IdOf(a.Target); }
        foreach ((XElement node, Dictionary<string, string> _) in result.CssTargets) { IdOf(node); }

        if (staticAdditions)
        {
            foreach (XElement e in all)
            {
                string name = e.Name.LocalName;
                if (ShapeNames.Contains(name) && result.Sheet.NonScalingStroke(e))
                {
                    string id = IdOf(e);
                    if (id != null) { result.NonScalingStrokes.Add(id); }
                }
                string blend = result.Sheet.Cascaded(e, "mix-blend-mode");
                if (blend != null && blend != "normal" && e != doc.Root)
                {
                    string id = IdOf(e);
                    if (id != null) { result.BlendModes[id] = blend; }
                }
                string isolation = result.Sheet.Cascaded(e, "isolation");
                if (isolation == "isolate" && e != doc.Root)
                {
                    string id = IdOf(e);
                    if (id != null) { result.Isolated.Add(id); }
                }
            }
        }

        if (inserts.Count == 0)
        {
            result.PreparedMarkup = markup;
            return result;
        }
        var prepared = new StringBuilder(markup);
        foreach ((int at, string text) in inserts.OrderByDescending(i => i.At)) { prepared.Insert(at, text); }
        result.PreparedMarkup = prepared.ToString();
        result.InsertedIds = true;
        return result;
    }

    // Maps an element's line information back to its place in the text
    private sealed class LineIndex
    {
        private readonly string _text;
        private readonly List<int> _starts = new List<int> { 0 };

        public LineIndex(string text)
        {
            _text = text;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') { i++; }
                    _starts.Add(i + 1);
                }
                else if (text[i] == '\n')
                {
                    _starts.Add(i + 1);
                }
            }
        }

        // The index just after the element's qualified name in its start tag; -1 when not found
        public int NameEnd(XElement e)
        {
            var info = (IXmlLineInfo)e;
            if (!info.HasLineInfo() || info.LineNumber < 1 || info.LineNumber > _starts.Count) { return -1; }
            int at = _starts[info.LineNumber - 1] + info.LinePosition - 1;
            if (at < 0 || at > _text.Length) { return -1; }
            int lt = at < _text.Length && _text[at] == '<' ? at : (at > 0 && _text[at - 1] == '<' ? at - 1 : -1);
            if (lt < 0) { return -1; }
            int i = lt + 1;
            while (i < _text.Length && !(Char.IsWhiteSpace(_text[i]) || _text[i] == '/' || _text[i] == '>')) { i++; }
            string written = _text.Substring(lt + 1, i - lt - 1);
            int colon = written.IndexOf(':');
            string local = colon >= 0 ? written.Substring(colon + 1) : written;
            return local == e.Name.LocalName ? i : -1;
        }
    }

    // External DTDs and entities resolve to nothing (nothing is fetched)
    private sealed class EmptyResolver : XmlResolver
    {
        public override object GetEntity(Uri absoluteUri, string role, Type ofObjectToReturn) => new MemoryStream(Array.Empty<byte>());
    }
}
