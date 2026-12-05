using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using CodeBrix.Imaging.Fonts;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
namespace CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

/// <summary>
/// A registry of fonts, loaded from files, byte arrays, or streams, that supplies the faces
/// every SVG text run is measured and outlined with. Text is laid out from the font files'
/// own outlines through CodeBrix.Imaging - never through a native typeface - so the same
/// document and the same font files lay out identically in both packages. Fonts are
/// registered explicitly, for headless determinism, instead of being discovered from the
/// system. Reach it through <c>DrawingSvg.Fonts</c>.
/// <para>
/// FACES AND FAMILIES: every registered file is one FACE of the family it declares (an
/// override name is one more name for that family). SVG text asks for a family together with a
/// weight (<c>font-weight</c>), a width (<c>font-stretch</c>) and a slope (<c>font-style</c>),
/// and the face is chosen among ALL the registered faces of that family by the CSS Fonts
/// matching rules - width first, then slope, then weight - so a bold run finds a separately
/// registered bold file. A registration that declares the same family, weight, width and slope
/// as an earlier one REPLACES it, and the replacement is reported in <see cref="Warnings"/>
/// (and in the warnings of every document loaded afterwards) naming both sources.
/// </para>
/// <para>
/// VARIABLE FONTS: a variable font registered WITHOUT axis values serves every instance its
/// axes reach: the weight a run asks for sets its <c>wght</c> axis, the width its <c>wdth</c>
/// axis, italic its <c>ital</c> axis and oblique its <c>slnt</c> axis (each clamped to the
/// axis's range), and in matching it covers those whole ranges - as a browser treats a variable
/// <c>@font-face</c>. A variable font registered WITH axis values
/// (<see cref="RegisterFont(byte[], string, IEnumerable{FontVariation})"/>) is one fixed face at
/// that instance, matched like any other file. <see cref="UseLegacyVariableFontInstances"/>
/// reproduces earlier versions, which drew a variable font at its default instance whatever the
/// text asked for.
/// </para>
/// </summary>
public sealed class SvgFontRegistry
{
    //The CSS oblique angle a font-style of "oblique" asks for (CSS Fonts: 14 degrees), as a slnt value
    private const float ObliqueSlant = -14f;

    private readonly object _syncRoot = new object();
    private bool _useLegacyEmptyGlyphLayout;
    private bool _useLegacyVariableFontInstances;
    private int _registrations;
    private readonly List<RegistryEntry> _entries = new List<RegistryEntry>();
    private readonly List<string> _warnings = new List<string>();

    //One face: the file (in a collection of its own, so a later file of the same family never
    //  stands in for it), what it declares, and what a variable face without fixed values reaches
    private sealed class RegistryEntry
    {
        public readonly List<string> Names = new List<string>();
        public string OverrideFamilyName;
        public FontFamily Family;
        public FontStyle Style;
        public byte[] Data;
        public string Source;
        public int Sequence;
        public FontVariation[] Variations;
        public IReadOnlyList<FontVariationAxis> Axes;
        public float Weight;
        public float Stretch;
        public SvgFontSlope Slope;
    }

    /// <summary>
    /// Whether this registry's fonts lay out their empty glyphs (spaces, no-break spaces, tabs)
    /// with the rule of earlier CodeBrix.Imaging versions; <c>false</c> by default - the same
    /// switch as the session font registry's. Set it only to reproduce SVG text pinned with those
    /// versions: the old rule gave some empty glyphs the font's whole bounding box, so a run in a
    /// font whose box reaches above its ascender (Roboto) that contained a second kind of empty
    /// glyph (a no-break space after a space, for example) was drawn lower. Set it before the
    /// first font is registered (<c>svg.Fonts.UseLegacyEmptyGlyphLayout = true;</c> straight after
    /// creating the document renderer).
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when set after a font was registered.</exception>
    public bool UseLegacyEmptyGlyphLayout
    {
        get
        {
            lock (_syncRoot) { return _useLegacyEmptyGlyphLayout; }
        }
        set
        {
            lock (_syncRoot)
            {
                if (_entries.Count > 0 && value != _useLegacyEmptyGlyphLayout)
                {
                    throw new InvalidOperationException("Set the empty-glyph layout rule before the first font is registered.");
                }
                _useLegacyEmptyGlyphLayout = value;
            }
        }
    }

    /// <summary>
    /// Reproduces the variable-font behaviour of earlier versions: a variable font registered
    /// without axis values is drawn at its DEFAULT instance whatever weight, width or slope the
    /// SVG text asks for, and is matched only as the face it declares. <c>false</c> by default: such
    /// a font serves the instance the text asks for (see the class remarks). Set it before loading
    /// the documents it should apply to (a loaded document's picture keeps the text it recorded).
    /// </summary>
    public bool UseLegacyVariableFontInstances
    {
        get
        {
            lock (_syncRoot) { return _useLegacyVariableFontInstances; }
        }
        set
        {
            lock (_syncRoot) { _useLegacyVariableFontInstances = value; }
        }
    }

    /// <summary>Gets the number of faces registered (a registration that replaced an earlier face counts once).</summary>
    public int Count
    {
        get
        {
            lock (_syncRoot)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// What the registrations reported, one sentence each, in order: a registration that declares
    /// the same family, weight, width and slope as an earlier one replaced it (both sources are
    /// named). Every document loaded afterwards repeats these in its own warnings
    /// (<c>DrawingSvgWarningKind.FontReplaced</c>).
    /// </summary>
    public IReadOnlyList<string> Warnings
    {
        get
        {
            lock (_syncRoot) { return _warnings.ToArray(); }
        }
    }

    /// <summary>
    /// Registers a font from a file path (.ttf/.otf), keyed by the family name embedded in the font.
    /// </summary>
    /// <param name="path">The path to the font file.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(string path) => RegisterFont(path, null);

    /// <summary>
    /// Registers a font from a file path (.ttf/.otf) with an optional explicit family name override.
    /// </summary>
    /// <param name="path">The path to the font file.</param>
    /// <param name="familyNameOverride">
    /// An explicit family name to register the font under, or <c>null</c> to use the family name
    /// embedded in the font. The font's own family name always remains matchable as well.
    /// </param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(string path, string familyNameOverride)
    {
        if (path is null)
        {
            throw new ArgumentNullException(nameof(path));
        }

        return RegisterFontData(File.ReadAllBytes(path), familyNameOverride, null, "file '" + path + "'");
    }

    /// <summary>
    /// Registers a VARIABLE font file at the instance the axis values choose (see
    /// <see cref="RegisterFont(byte[], string, IEnumerable{FontVariation})"/>).
    /// </summary>
    /// <param name="path">The path to the font file.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <param name="variations">The axis values, in the axes' own units; or <c>null</c> for none.</param>
    /// <returns>The family name the font was registered under.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="path"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an axis value is refused (see the byte overload).</exception>
    public string RegisterFont(string path, string familyNameOverride, IEnumerable<FontVariation> variations)
    {
        if (path is null)
        {
            throw new ArgumentNullException(nameof(path));
        }

        return RegisterFontData(File.ReadAllBytes(path), familyNameOverride, variations, "file '" + path + "'");
    }

    /// <summary>
    /// Registers a font from raw font-file bytes, keyed by the family name embedded in the font.
    /// </summary>
    /// <param name="data">The raw font file data.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(byte[] data) => RegisterFont(data, null);

    /// <summary>
    /// Registers a font from raw font-file bytes with an optional explicit family name override.
    /// </summary>
    /// <param name="data">The raw font file data.</param>
    /// <param name="familyNameOverride">
    /// An explicit family name to register the font under, or <c>null</c> to use the family name
    /// embedded in the font. The font's own family name always remains matchable as well.
    /// </param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(byte[] data, string familyNameOverride)
    {
        if (data is null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        return RegisterFontData((byte[])data.Clone(), familyNameOverride, null, null);
    }

    /// <summary>
    /// Registers a VARIABLE font from its bytes as ONE FIXED FACE at the instance the axis values
    /// choose (a weight of 700, a width of 87.5) - matched like a static font by the weight, width
    /// and slope that instance has. Axes not named keep their defaults; no values (null or empty)
    /// register the font as <see cref="RegisterFont(byte[], string)"/> does: then, being variable,
    /// it serves whatever instance SVG text asks for. Values are checked against the font's axes
    /// with the session font registry's rules and messages.
    /// </summary>
    /// <param name="data">The raw font file data.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <param name="variations">The axis values, in the axes' own units (see <see cref="GetVariationAxes"/>); or <c>null</c> for none.</param>
    /// <returns>The family name the font was registered under.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="data"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an axis value names an axis the font does not have (any value, for a font that is not variable), lies outside its axis's range or is not finite, or gives an axis twice - the message names the font's axes. Nothing is registered then.</exception>
    public string RegisterFont(byte[] data, string familyNameOverride, IEnumerable<FontVariation> variations)
    {
        if (data is null)
        {
            throw new ArgumentNullException(nameof(data));
        }

        return RegisterFontData((byte[])data.Clone(), familyNameOverride, variations, null);
    }

    /// <summary>
    /// Registers a font from a stream of font-file data, keyed by the family name embedded in the font.
    /// </summary>
    /// <param name="stream">The stream containing the font file data.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(Stream stream) => RegisterFont(stream, null);

    /// <summary>
    /// Registers a font from a stream of font-file data with an optional explicit family name override.
    /// </summary>
    /// <param name="stream">The stream containing the font file data.</param>
    /// <param name="familyNameOverride">
    /// An explicit family name to register the font under, or <c>null</c> to use the family name
    /// embedded in the font. The font's own family name always remains matchable as well.
    /// </param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(Stream stream, string familyNameOverride) => RegisterFont(stream, familyNameOverride, null);

    /// <summary>
    /// Registers a VARIABLE font read from a stream at the instance the axis values choose (see
    /// <see cref="RegisterFont(byte[], string, IEnumerable{FontVariation})"/>).
    /// </summary>
    /// <param name="stream">The stream containing the font file data.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <param name="variations">The axis values, in the axes' own units; or <c>null</c> for none.</param>
    /// <returns>The family name the font was registered under.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when an axis value is refused (see the byte overload).</exception>
    public string RegisterFont(Stream stream, string familyNameOverride, IEnumerable<FontVariation> variations)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            return RegisterFontData(buffer.ToArray(), familyNameOverride, variations, null);
        }
    }

    /// <summary>
    /// The variation axes of the face a family name resolves to (its regular face), in the font's
    /// order; empty for a font that is not variable.
    /// </summary>
    /// <param name="familyName">The family (case-insensitive); or <c>null</c> for the first registered font.</param>
    /// <returns>The axes.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="familyName"/> is not registered.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no font is registered at all.</exception>
    public IReadOnlyList<FontVariationAxis> GetVariationAxes(string familyName = null)
    {
        lock (_syncRoot) { return ResolveOrThrow(familyName).Axes; }
    }

    /// <summary>
    /// The named instances ("Bold", "Condensed Light" ...) of the face a family name resolves to,
    /// each with its axis values - ready to pass to
    /// <see cref="RegisterFont(byte[], string, IEnumerable{FontVariation})"/>; empty for a font that
    /// is not variable or names none.
    /// </summary>
    /// <param name="familyName">The family (case-insensitive); or <c>null</c> for the first registered font.</param>
    /// <returns>The named instances.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="familyName"/> is not registered.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no font is registered at all.</exception>
    public IReadOnlyList<FontNamedInstance> GetNamedInstances(string familyName = null)
    {
        RegistryEntry entry;
        lock (_syncRoot) { entry = ResolveOrThrow(familyName); }
        return entry.Family.CreateFont(12f, entry.Style).NamedInstances;
    }

    /// <summary>
    /// The axis values the face a family name resolves to was registered with, as given (empty for
    /// a font registered without values).
    /// </summary>
    /// <param name="familyName">The family (case-insensitive); or <c>null</c> for the first registered font.</param>
    /// <returns>The axis values.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="familyName"/> is not registered.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no font is registered at all.</exception>
    public IReadOnlyList<FontVariation> GetVariations(string familyName = null)
    {
        lock (_syncRoot) { return (FontVariation[])ResolveOrThrow(familyName).Variations.Clone(); }
    }

    /// <summary>
    /// Gets the family names (override names where supplied, otherwise embedded names) of all
    /// registered fonts, in registration order.
    /// </summary>
    /// <returns>The list of registered family names.</returns>
    public IReadOnlyList<string> GetRegisteredFamilyNames()
    {
        lock (_syncRoot)
        {
            var names = new List<string>(_entries.Count);
            foreach (var entry in _entries)
            {
                names.AddRange(entry.Names);
            }

            return names;
        }
    }

    /// <summary>
    /// Attempts to find a registered font family matching the specified family name. The name is
    /// trimmed and compared case-insensitively against override names first, then against the
    /// family names embedded in the registered fonts. Comma-separated CSS-style family lists
    /// (for example <c>"Arial, sans-serif"</c>) are searched candidate by candidate.
    /// </summary>
    /// <param name="familyName">The family name (or comma-separated family list) to match.</param>
    /// <param name="family">When this method returns <c>true</c>, receives the matched family.</param>
    /// <returns><c>true</c> if a registered family matched; otherwise, <c>false</c>.</returns>
    public bool TryFindFamily(string familyName, out FontFamily family)
    {
        lock (_syncRoot)
        {
            var entry = FindEntry(familyName);
            if (entry is null)
            {
                family = default;
                return false;
            }

            family = entry.Family;
            return true;
        }
    }

    /// <summary>
    /// Gets the font file a family name resolves to, following exactly the rules rendering
    /// follows for upright text of normal weight and width: the requested name (or comma-separated
    /// family list) is matched against the override names first and the embedded family names
    /// second, the family's faces are matched by the CSS rules, and when nothing matches the first
    /// registered font's family is used as the fallback. A consumer that re-emits a picture into a
    /// container with its own font support - a PDF writer embedding the face, for example - gets
    /// back the very bytes the outlines were measured from.
    /// </summary>
    /// <param name="familyName">
    /// The family name (or comma-separated family list) to resolve; <c>null</c> or empty
    /// resolves straight to the fallback.
    /// </param>
    /// <param name="data">
    /// When this method returns <c>true</c>, receives a copy of the registered font file's
    /// bytes.
    /// </param>
    /// <param name="resolvedFamilyName">
    /// When this method returns <c>true</c>, receives the family name embedded in the font
    /// that was resolved - the same name the display list records in a text command's style.
    /// </param>
    /// <returns><c>true</c> when a font was resolved; <c>false</c> when nothing is registered.</returns>
    public bool TryGetFontData(string familyName, out byte[] data, out string resolvedFamilyName)
    {
        lock (_syncRoot)
        {
            var entry = MatchFace(familyName, 400f, 100f, SvgFontSlope.Normal, out _);
            if (entry is null)
            {
                data = null;
                resolvedFamilyName = null;
                return false;
            }

            data = (byte[])entry.Data.Clone();
            resolvedFamilyName = entry.Family.Name;
            return true;
        }
    }

    /// <summary>
    /// Attempts to get the first registered font family, used as the fallback when no registered
    /// family matches a requested name.
    /// </summary>
    /// <param name="family">When this method returns <c>true</c>, receives the first registered family.</param>
    /// <returns><c>true</c> if at least one font is registered; otherwise, <c>false</c>.</returns>
    public bool TryGetFirstFamily(out FontFamily family)
    {
        lock (_syncRoot)
        {
            if (_entries.Count > 0)
            {
                family = _entries[0].Family;
                return true;
            }
        }

        family = default;
        return false;
    }

    /// <summary>
    /// Gets a snapshot of all registered font families (one per registered face), in registration order.
    /// </summary>
    /// <returns>The list of registered families.</returns>
    public IReadOnlyList<FontFamily> GetFamilies()
    {
        lock (_syncRoot)
        {
            var families = new List<FontFamily>(_entries.Count);
            foreach (var entry in _entries)
            {
                families.Add(entry.Family);
            }

            return families;
        }
    }

    //The family names of the registered faces, each once, in registration order (the font
    //  fallback's search order)
    internal IReadOnlyList<string> GetFamilyNamesInOrder()
    {
        lock (_syncRoot)
        {
            var names = new List<string>(_entries.Count);
            foreach (var entry in _entries)
            {
                bool seen = false;
                foreach (string name in names)
                {
                    if (string.Equals(name, entry.Family.Name, StringComparison.OrdinalIgnoreCase)) { seen = true; break; }
                }
                if (!seen) { names.Add(entry.Family.Name); }
            }

            return names;
        }
    }

    //The family a requested name (or list) resolves to - the matched face's own family name, or
    //  the first registered font's when nothing matches; null when nothing is registered
    internal string ResolveFamilyName(string familyName)
    {
        lock (_syncRoot)
        {
            var entry = FindEntry(familyName) ?? (_entries.Count > 0 ? _entries[0] : null);
            return entry?.Family.Name;
        }
    }

    //The font SVG text in a family (or list) at a weight, a width (percent) and a slope is drawn
    //  with: the face the CSS rules choose among the family's faces (the first registered font's
    //  family when the name matches nothing), at the instance a variable face is asked for.
    //  withInstance false gives the face's own font (its fixed values only) - what a character
    //  map lookup needs. Null when nothing is registered
    internal Font CreateFont(string familyName, float weight, float stretch, SvgFontSlope slope, float size, bool withInstance = true)
    {
        RegistryEntry entry;
        SvgFontSlope category;
        bool legacy;
        lock (_syncRoot)
        {
            entry = MatchFace(familyName, weight, stretch, slope, out category);
            legacy = _useLegacyVariableFontInstances;
        }
        if (entry is null) { return null; }

        FontVariation[] variations = entry.Variations;
        if (withInstance && variations.Length == 0 && !legacy && entry.Axes.Count > 0)
        {
            variations = InstanceFor(entry.Axes, weight, stretch, category);
        }

        return variations.Length == 0
            ? entry.Family.CreateFont(size, entry.Style)
            : new Font(entry.Family, size, entry.Style, variations);
    }

    //The axis values a variable face without fixed values is drawn at for a request: wght, wdth,
    //  ital and slnt set (clamped to their ranges) when the font has them; values equal to the
    //  axis default are left out, so a request for the default instance IS the default font
    private static FontVariation[] InstanceFor(IReadOnlyList<FontVariationAxis> axes, float weight, float stretch, SvgFontSlope category)
    {
        var values = new List<FontVariation>(4);
        foreach (FontVariationAxis axis in axes)
        {
            float wanted;
            switch (axis.Tag)
            {
                case "wght": wanted = weight; break;
                case "wdth": wanted = stretch; break;
                case "ital": wanted = category == SvgFontSlope.Italic ? 1f : 0f; break;
                case "slnt": wanted = category == SvgFontSlope.Oblique ? ObliqueSlant : 0f; break;
                default: continue;
            }
            float value = axis.Clamp(wanted);
            if (value != axis.DefaultValue) { values.Add(new FontVariation(axis.Tag, value)); }
        }

        return values.ToArray();
    }

    private RegistryEntry FindEntry(string familyName)
    {
        if (string.IsNullOrWhiteSpace(familyName))
        {
            return null;
        }

        foreach (var candidate in SplitFamilyCandidates(familyName))
        {
            foreach (var entry in _entries)
            {
                foreach (string name in entry.Names)
                {
                    if (!string.Equals(name, entry.Family.Name, StringComparison.Ordinal) &&
                        string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return entry;
                    }
                }
            }

            foreach (var entry in _entries)
            {
                if (string.Equals(entry.Family.Name, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }
        }

        return null;
    }

    private RegistryEntry ResolveOrThrow(string familyName)
    {
        if (_entries.Count < 1)
        {
            throw new InvalidOperationException("No font is registered: register a font file before asking about it (system fonts are never used).");
        }
        if (familyName == null) { return _entries[0]; }
        RegistryEntry entry = FindEntry(familyName);
        if (entry is null)
        {
            throw new ArgumentException($"No font is registered under the family name '{familyName}'.", nameof(familyName));
        }
        return entry;
    }

    //CSS Fonts 4 font matching among the faces of the family a name resolves to: narrowed by
    //  width (font-stretch), then slope (font-style), then weight (font-weight), each by the
    //  specification's search order over the faces' values or - for a variable face without fixed
    //  values - the ranges its axes reach; faces still equal after that: the one registered last
    //  wins (as a later @font-face rule does). category receives the slope the face serves
    private RegistryEntry MatchFace(string familyName, float weight, float stretch, SvgFontSlope slope, out SvgFontSlope category)
    {
        category = SvgFontSlope.Normal;
        RegistryEntry named = FindEntry(familyName) ?? (_entries.Count > 0 ? _entries[0] : null);
        if (named is null) { return null; }

        var faces = new List<RegistryEntry>();
        foreach (var entry in _entries)
        {
            if (string.Equals(entry.Family.Name, named.Family.Name, StringComparison.OrdinalIgnoreCase)) { faces.Add(entry); }
        }

        bool legacy = _useLegacyVariableFontInstances;
        faces = Narrow(faces, entry => StretchRank(Range(entry, "wdth", entry.Stretch, legacy), stretch));
        faces = Narrow(faces, entry => SlopeRank(Slopes(entry, legacy), slope, out _));
        faces = Narrow(faces, entry => WeightRank(Range(entry, "wght", entry.Weight, legacy), weight));

        RegistryEntry chosen = faces[0];
        foreach (var entry in faces)
        {
            if (entry.Sequence > chosen.Sequence) { chosen = entry; }
        }
        SlopeRank(Slopes(chosen, legacy), slope, out category);
        return chosen;
    }

    //Keeps the faces with the smallest rank
    private static List<RegistryEntry> Narrow(List<RegistryEntry> faces, Func<RegistryEntry, double> rank)
    {
        double best = double.MaxValue;
        foreach (var entry in faces) { best = Math.Min(best, rank(entry)); }
        var kept = new List<RegistryEntry>(faces.Count);
        foreach (var entry in faces)
        {
            if (rank(entry) == best) { kept.Add(entry); }
        }
        return kept;
    }

    //The range of values a face covers on an axis: its declared value, or - for a variable face
    //  without fixed values (and not in the legacy mode) - the axis's whole range
    private static (float Low, float High) Range(RegistryEntry entry, string tag, float declared, bool legacy)
    {
        if (!legacy && entry.Variations.Length == 0)
        {
            foreach (FontVariationAxis axis in entry.Axes)
            {
                if (axis.Tag == tag) { return (axis.MinValue, axis.MaxValue); }
            }
        }
        return (declared, declared);
    }

    //A rank from a tier (which part of the search order) and the distance inside it
    private static double Rank(int tier, double distance) => (tier * 1e7) + distance;

    //font-weight: a face whose range holds the weight matches; otherwise for 400..500 heavier
    //  faces up to 500 first, then lighter ones, then heavier than 500; below 400 lighter faces
    //  first; above 500 heavier faces first - each nearest first
    private static double WeightRank((float Low, float High) range, float wanted)
    {
        if (wanted >= range.Low && wanted <= range.High) { return 0d; }
        float value = wanted < range.Low ? range.Low : range.High;
        if (wanted >= 400f && wanted <= 500f)
        {
            if (value > wanted && value <= 500f) { return Rank(1, value - wanted); }
            if (value < wanted) { return Rank(2, wanted - value); }
            return Rank(3, value - wanted);
        }
        if (wanted < 400f)
        {
            return value < wanted ? Rank(1, wanted - value) : Rank(2, value - wanted);
        }
        return value > wanted ? Rank(1, value - wanted) : Rank(2, wanted - value);
    }

    //font-stretch: a face whose range holds the width matches; otherwise at 100 % or narrower the
    //  narrower faces first, wider than 100 % the wider faces first - each nearest first
    private static double StretchRank((float Low, float High) range, float wanted)
    {
        if (wanted >= range.Low && wanted <= range.High) { return 0d; }
        float value = wanted < range.Low ? range.Low : range.High;
        if (wanted <= 100f)
        {
            return value < wanted ? Rank(1, wanted - value) : Rank(2, value - wanted);
        }
        return value > wanted ? Rank(1, value - wanted) : Rank(2, wanted - value);
    }

    //font-style: italic asks for italic, then oblique, then normal faces; oblique for oblique,
    //  italic, normal; normal for normal, oblique, italic
    private static double SlopeRank(SvgFontSlope[] supported, SvgFontSlope wanted, out SvgFontSlope served)
    {
        SvgFontSlope[] order = wanted switch
        {
            SvgFontSlope.Italic => new[] { SvgFontSlope.Italic, SvgFontSlope.Oblique, SvgFontSlope.Normal },
            SvgFontSlope.Oblique => new[] { SvgFontSlope.Oblique, SvgFontSlope.Italic, SvgFontSlope.Normal },
            _ => new[] { SvgFontSlope.Normal, SvgFontSlope.Oblique, SvgFontSlope.Italic },
        };
        for (int tier = 0; tier < order.Length; tier++)
        {
            if (Array.IndexOf(supported, order[tier]) >= 0)
            {
                served = order[tier];
                return tier;
            }
        }
        served = supported.Length > 0 ? supported[0] : SvgFontSlope.Normal;
        return order.Length;
    }

    //The slopes a face serves: the one it declares, plus - for a variable face without fixed
    //  values - italic and upright through an ital axis, oblique and upright through a slnt axis
    private static SvgFontSlope[] Slopes(RegistryEntry entry, bool legacy)
    {
        var slopes = new List<SvgFontSlope> { entry.Slope };
        if (!legacy && entry.Variations.Length == 0)
        {
            foreach (FontVariationAxis axis in entry.Axes)
            {
                if (axis.Tag == "ital")
                {
                    if (axis.MaxValue >= 1f) { AddOnce(slopes, SvgFontSlope.Italic); }
                    if (axis.MinValue <= 0f) { AddOnce(slopes, SvgFontSlope.Normal); }
                }
                else if (axis.Tag == "slnt")
                {
                    if (axis.MinValue < 0f) { AddOnce(slopes, SvgFontSlope.Oblique); }
                    if (axis.MinValue <= 0f && axis.MaxValue >= 0f) { AddOnce(slopes, SvgFontSlope.Normal); }
                }
            }
        }
        return slopes.ToArray();
    }

    private static void AddOnce(List<SvgFontSlope> slopes, SvgFontSlope slope)
    {
        if (!slopes.Contains(slope)) { slopes.Add(slope); }
    }

    private string RegisterFontData(byte[] data, string familyNameOverride, IEnumerable<FontVariation> variations, string source)
    {
        FontVariation[] values = variations == null ? Array.Empty<FontVariation>() : new List<FontVariation>(variations).ToArray();
        lock (_syncRoot)
        {
            //Every entry point funnels through one buffer, so the registry can hand the
            //  original font file back later (TryGetFontData) as well as render from it. Each
            //  file in a collection of its own: a later file that declares the same family and
            //  style never resolves to an earlier one
            using var stream = new MemoryStream(data, writable: false);
            var collection = new FontCollection { UseLegacyEmptyGlyphLayout = _useLegacyEmptyGlyphLayout };
            var family = collection.Add(stream, out FontDescription description);
            IReadOnlyList<FontVariationAxis> axes = family.CreateFont(12f, description.Style).VariationAxes;
            if (values.Length > 0)
            {
                string problem = CheckVariations(axes, values);
                if (problem != null) { throw new ArgumentException(problem, nameof(variations)); }
            }

            _registrations++;
            var overrideName = string.IsNullOrWhiteSpace(familyNameOverride) ? null : familyNameOverride.Trim();
            var entry = new RegistryEntry
            {
                OverrideFamilyName = overrideName,
                Family = family,
                Style = description.Style,
                Data = data,
                Source = source ?? ("the font data of registration " + _registrations.ToString(CultureInfo.InvariantCulture)),
                Sequence = _registrations,
                Variations = values,
                Axes = axes,
            };
            entry.Names.Add(overrideName ?? family.Name);
            Describe(entry, data, description);
            AddEntry(entry);
            return overrideName ?? family.Name;
        }
    }

    //A registration declaring the same family, weight, width and slope as a registered face
    //  replaces it in its place (keeping its names) and is reported - unless it is the very same
    //  font at the same values, which only adds a name
    private void AddEntry(RegistryEntry entry)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            RegistryEntry old = _entries[i];
            if (!string.Equals(old.Family.Name, entry.Family.Name, StringComparison.OrdinalIgnoreCase)
                || old.Weight != entry.Weight || old.Stretch != entry.Stretch || old.Slope != entry.Slope)
            {
                continue;
            }

            foreach (string name in old.Names)
            {
                bool present = false;
                foreach (string kept in entry.Names)
                {
                    if (string.Equals(kept, name, StringComparison.OrdinalIgnoreCase)) { present = true; break; }
                }
                if (!present) { entry.Names.Insert(entry.Names.Count - 1, name); }
            }

            bool same = SameBytes(old.Data, entry.Data) && SameValues(old.Variations, entry.Variations);
            if (!same)
            {
                _warnings.Add(string.Format(CultureInfo.InvariantCulture,
                    "The font from {0} declares the same face as the font from {1} (family '{2}', weight {3}, {4}, {5}): it replaces it.",
                    entry.Source, old.Source, entry.Family.Name, entry.Weight, StretchText(entry.Stretch), SlopeText(entry.Slope)));
            }
            _entries[i] = entry;
            return;
        }

        _entries.Add(entry);
    }

    //What a face declares: weight, width and slope - from a fixed instance's axis values, a
    //  variable font's default instance, or the OS/2 table (a font without one: bold and italic
    //  from its style)
    private static void Describe(RegistryEntry entry, byte[] data, FontDescription description)
    {
        float weight = (description.Style & FontStyle.Bold) != 0 ? 700f : 400f;
        float stretch = 100f;
        var slope = (description.Style & FontStyle.Italic) != 0 ? SvgFontSlope.Italic : SvgFontSlope.Normal;
        if (FontFaceTable.TryRead(data, out int weightClass, out int widthClass, out int selection))
        {
            if (weightClass >= 1 && weightClass <= 9) { weightClass *= 100; }
            if (weightClass >= 1 && weightClass <= 1000)
            {
                weight = weightClass;
                if ((description.Style & FontStyle.Bold) != 0 && weight < 600f) { weight = 700f; }
            }
            stretch = WidthClassPercent(widthClass);
            if ((selection & 0x0001) != 0) { slope = SvgFontSlope.Italic; }
            else if ((selection & 0x0200) != 0) { slope = SvgFontSlope.Oblique; }
        }

        foreach (FontVariationAxis axis in entry.Axes)
        {
            float value = axis.DefaultValue;
            foreach (FontVariation given in entry.Variations)
            {
                if (given.Tag == axis.Tag) { value = given.Value; }
            }
            switch (axis.Tag)
            {
                case "wght": weight = value; break;
                case "wdth": stretch = value; break;
                case "ital": if (value >= 0.5f) { slope = SvgFontSlope.Italic; } else if (slope == SvgFontSlope.Italic) { slope = SvgFontSlope.Normal; } break;
                case "slnt": if (value < 0f && slope != SvgFontSlope.Italic) { slope = SvgFontSlope.Oblique; } break;
            }
        }

        entry.Weight = weight;
        entry.Stretch = stretch;
        entry.Slope = slope;
    }

    private static float WidthClassPercent(int widthClass) => widthClass switch
    {
        1 => 50f,
        2 => 62.5f,
        3 => 75f,
        4 => 87.5f,
        6 => 112.5f,
        7 => 125f,
        8 => 150f,
        9 => 200f,
        _ => 100f,
    };

    private static string StretchText(float stretch) => stretch == 100f
        ? "normal width"
        : "width " + stretch.ToString(CultureInfo.InvariantCulture) + " %";

    private static string SlopeText(SvgFontSlope slope) => slope switch
    {
        SvgFontSlope.Italic => "italic",
        SvgFontSlope.Oblique => "oblique",
        _ => "upright",
    };

    private static bool SameBytes(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    private static bool SameValues(FontVariation[] a, FontVariation[] b)
    {
        if (a.Length != b.Length) { return false; }
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i]) { return false; }
        }
        return true;
    }

    //Checks axis values against a font's axes with the session font registry's messages
    private static string CheckVariations(IReadOnlyList<FontVariationAxis> axes, IReadOnlyList<FontVariation> variations)
    {
        for (int i = 0; i < variations.Count; i++)
        {
            FontVariation variation = variations[i];
            FontVariationAxis axis = null;
            foreach (FontVariationAxis candidate in axes)
            {
                if (candidate.Tag == variation.Tag) { axis = candidate; break; }
            }
            if (axis == null) { return $"The font has no '{variation.Tag}' axis; {AxesText(axes)}."; }
            for (int j = 0; j < i; j++)
            {
                if (variations[j].Tag == variation.Tag)
                {
                    return $"The '{variation.Tag}' axis is given more than once: give each axis one value ({AxesText(axes)}).";
                }
            }
            if (!float.IsFinite(variation.Value) || variation.Value < axis.MinValue || variation.Value > axis.MaxValue)
            {
                return $"The value {Number(variation.Value)} is outside the font's '{variation.Tag}' axis, which runs from {Number(axis.MinValue)} to {Number(axis.MaxValue)} (default {Number(axis.DefaultValue)}): pass a value in that range.";
            }
        }
        return null;
    }

    private static string AxesText(IReadOnlyList<FontVariationAxis> axes)
    {
        if (axes.Count == 0) { return "it has no variation axes (it is not a variable font): register it without axis values"; }
        var parts = new List<string>(axes.Count);
        foreach (FontVariationAxis axis in axes)
        {
            parts.Add($"{axis.Tag} {Number(axis.MinValue)}..{Number(axis.MaxValue)} (default {Number(axis.DefaultValue)})");
        }
        return "its axes are " + string.Join(", ", parts);
    }

    private static string Number(float value) => value.ToString(CultureInfo.InvariantCulture);

    private static IEnumerable<string> SplitFamilyCandidates(string familyName)
    {
        foreach (var part in familyName.Split(','))
        {
            var candidate = part.Trim().Trim('\'', '"').Trim();
            if (candidate.Length > 0)
            {
                yield return candidate;
            }
        }
    }

    //Reads usWeightClass, usWidthClass and fsSelection from a font file's OS/2 table (plain
    //  TrueType / OpenType, or WOFF); false for anything else (WOFF2, collections, no table)
    private static class FontFaceTable
    {
        public static bool TryRead(byte[] data, out int weightClass, out int widthClass, out int selection)
        {
            weightClass = 0;
            widthClass = 0;
            selection = 0;
            try
            {
                if (data.Length < 12) { return false; }
                uint tag = U32(data, 0);
                byte[] table = null;
                if (tag == 0x00010000u || tag == 0x4F54544Fu || tag == 0x74727565u)
                {
                    int count = U16(data, 4);
                    for (int i = 0; i < count; i++)
                    {
                        int record = 12 + (i * 16);
                        if (record + 16 > data.Length) { return false; }
                        if (U32(data, record) != 0x4F532F32u) { continue; }
                        int offset = (int)U32(data, record + 8);
                        int length = (int)U32(data, record + 12);
                        if (offset < 0 || length < 64 || offset + length > data.Length) { return false; }
                        table = new byte[length];
                        Array.Copy(data, offset, table, 0, length);
                        break;
                    }
                }
                else if (tag == 0x774F4646u)
                {
                    int count = U16(data, 12);
                    for (int i = 0; i < count; i++)
                    {
                        int record = 44 + (i * 20);
                        if (record + 20 > data.Length) { return false; }
                        if (U32(data, record) != 0x4F532F32u) { continue; }
                        int offset = (int)U32(data, record + 4);
                        int compressed = (int)U32(data, record + 8);
                        int length = (int)U32(data, record + 12);
                        if (offset < 0 || compressed <= 0 || length < 64 || offset + compressed > data.Length) { return false; }
                        if (compressed == length)
                        {
                            table = new byte[length];
                            Array.Copy(data, offset, table, 0, length);
                        }
                        else
                        {
                            using var input = new ZLibStream(new MemoryStream(data, offset, compressed, false), CompressionMode.Decompress);
                            using var output = new MemoryStream();
                            input.CopyTo(output);
                            table = output.ToArray();
                        }
                        break;
                    }
                }
                if (table == null || table.Length < 64) { return false; }
                weightClass = U16(table, 4);
                widthClass = U16(table, 6);
                selection = U16(table, 62);
                return true;
            }
            catch (Exception e) when (e is InvalidDataException || e is IOException || e is ArgumentException)
            {
                return false;
            }
        }

        private static uint U32(byte[] b, int i) => ((uint)b[i] << 24) | ((uint)b[i + 1] << 16) | ((uint)b[i + 2] << 8) | b[i + 3];

        private static int U16(byte[] b, int i) => (b[i] << 8) | b[i + 1];
    }
}

//The slope SVG text asks for (font-style) and a face serves
internal enum SvgFontSlope
{
    Normal = 0,
    Italic = 1,
    Oblique = 2,
}
