using System;
using System.Collections.Generic;
using System.IO;
using CodeBrix.Imaging.Fonts;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;

/// <summary>
/// The earlier name of <see cref="SvgFontRegistry"/>, kept so existing code keeps compiling: a
/// thin view of one <see cref="SvgFontRegistry"/> with the same members, which converts to and
/// from it implicitly (so <c>NoSkiaFontRegistry fonts = svg.Fonts;</c> still compiles and
/// registers into the document's own registry). Use <see cref="SvgFontRegistry"/>, the name both
/// packages share.
/// </summary>
[Obsolete("Use SvgFontRegistry.")]
public sealed class NoSkiaFontRegistry
{
    private readonly SvgFontRegistry _registry;

    /// <summary>Creates an empty registry (a new <see cref="SvgFontRegistry"/>).</summary>
    public NoSkiaFontRegistry()
        : this(new SvgFontRegistry())
    {
    }

    private NoSkiaFontRegistry(SvgFontRegistry registry)
    {
        _registry = registry;
    }

    /// <summary>The registry this name stands for.</summary>
    /// <param name="registry">The registry under its earlier name; <c>null</c> converts to <c>null</c>.</param>
    public static implicit operator SvgFontRegistry(NoSkiaFontRegistry registry) => registry?._registry;

    /// <summary>A registry under its earlier name (the same registry: what is registered through either is in both).</summary>
    /// <param name="registry">The registry; <c>null</c> converts to <c>null</c>.</param>
    public static implicit operator NoSkiaFontRegistry(SvgFontRegistry registry) => registry == null ? null : new NoSkiaFontRegistry(registry);

    /// <summary>See <see cref="SvgFontRegistry.UseLegacyEmptyGlyphLayout"/>.</summary>
    /// <exception cref="InvalidOperationException">Thrown when set after a font was registered.</exception>
    public bool UseLegacyEmptyGlyphLayout
    {
        get => _registry.UseLegacyEmptyGlyphLayout;
        set => _registry.UseLegacyEmptyGlyphLayout = value;
    }

    /// <summary>See <see cref="SvgFontRegistry.UseLegacyVariableFontInstances"/>.</summary>
    public bool UseLegacyVariableFontInstances
    {
        get => _registry.UseLegacyVariableFontInstances;
        set => _registry.UseLegacyVariableFontInstances = value;
    }

    /// <summary>Gets the number of faces registered.</summary>
    public int Count => _registry.Count;

    /// <summary>See <see cref="SvgFontRegistry.Warnings"/>.</summary>
    public IReadOnlyList<string> Warnings => _registry.Warnings;

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(string, string, IEnumerable{FontVariation})"/>.</summary>
    /// <param name="path">The path to the font file.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <param name="variations">The axis values; or <c>null</c> for none.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(string path, string familyNameOverride, IEnumerable<FontVariation> variations)
        => _registry.RegisterFont(path, familyNameOverride, variations);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(byte[], string, IEnumerable{FontVariation})"/>.</summary>
    /// <param name="data">The raw font file data.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <param name="variations">The axis values; or <c>null</c> for none.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(byte[] data, string familyNameOverride, IEnumerable<FontVariation> variations)
        => _registry.RegisterFont(data, familyNameOverride, variations);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(Stream, string, IEnumerable{FontVariation})"/>.</summary>
    /// <param name="stream">The stream containing the font file data.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <param name="variations">The axis values; or <c>null</c> for none.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(Stream stream, string familyNameOverride, IEnumerable<FontVariation> variations)
        => _registry.RegisterFont(stream, familyNameOverride, variations);

    /// <summary>See <see cref="SvgFontRegistry.GetVariationAxes"/>.</summary>
    /// <param name="familyName">The family; or <c>null</c> for the first registered font.</param>
    /// <returns>The axes.</returns>
    public IReadOnlyList<FontVariationAxis> GetVariationAxes(string familyName = null) => _registry.GetVariationAxes(familyName);

    /// <summary>See <see cref="SvgFontRegistry.GetNamedInstances"/>.</summary>
    /// <param name="familyName">The family; or <c>null</c> for the first registered font.</param>
    /// <returns>The named instances.</returns>
    public IReadOnlyList<FontNamedInstance> GetNamedInstances(string familyName = null) => _registry.GetNamedInstances(familyName);

    /// <summary>See <see cref="SvgFontRegistry.GetVariations"/>.</summary>
    /// <param name="familyName">The family; or <c>null</c> for the first registered font.</param>
    /// <returns>The axis values.</returns>
    public IReadOnlyList<FontVariation> GetVariations(string familyName = null) => _registry.GetVariations(familyName);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(string)"/>.</summary>
    /// <param name="path">The path to the font file.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(string path) => _registry.RegisterFont(path);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(string, string)"/>.</summary>
    /// <param name="path">The path to the font file.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(string path, string familyNameOverride) => _registry.RegisterFont(path, familyNameOverride);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(byte[])"/>.</summary>
    /// <param name="data">The raw font file data.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(byte[] data) => _registry.RegisterFont(data);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(byte[], string)"/>.</summary>
    /// <param name="data">The raw font file data.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(byte[] data, string familyNameOverride) => _registry.RegisterFont(data, familyNameOverride);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(Stream)"/>.</summary>
    /// <param name="stream">The stream containing the font file data.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(Stream stream) => _registry.RegisterFont(stream);

    /// <summary>See <see cref="SvgFontRegistry.RegisterFont(Stream, string)"/>.</summary>
    /// <param name="stream">The stream containing the font file data.</param>
    /// <param name="familyNameOverride">An explicit family name, or <c>null</c> for the font's own.</param>
    /// <returns>The family name the font was registered under.</returns>
    public string RegisterFont(Stream stream, string familyNameOverride) => _registry.RegisterFont(stream, familyNameOverride);

    /// <summary>See <see cref="SvgFontRegistry.GetRegisteredFamilyNames"/>.</summary>
    /// <returns>The list of registered family names.</returns>
    public IReadOnlyList<string> GetRegisteredFamilyNames() => _registry.GetRegisteredFamilyNames();

    /// <summary>See <see cref="SvgFontRegistry.TryFindFamily"/>.</summary>
    /// <param name="familyName">The family name (or comma-separated family list) to match.</param>
    /// <param name="family">When this method returns <c>true</c>, receives the matched family.</param>
    /// <returns><c>true</c> if a registered family matched; otherwise, <c>false</c>.</returns>
    public bool TryFindFamily(string familyName, out FontFamily family) => _registry.TryFindFamily(familyName, out family);

    /// <summary>See <see cref="SvgFontRegistry.TryGetFontData"/>.</summary>
    /// <param name="familyName">The family name (or comma-separated family list) to resolve.</param>
    /// <param name="data">When this method returns <c>true</c>, receives a copy of the font file's bytes.</param>
    /// <param name="resolvedFamilyName">When this method returns <c>true</c>, receives the resolved font's own family name.</param>
    /// <returns><c>true</c> when a font was resolved; <c>false</c> when nothing is registered.</returns>
    public bool TryGetFontData(string familyName, out byte[] data, out string resolvedFamilyName)
        => _registry.TryGetFontData(familyName, out data, out resolvedFamilyName);

    /// <summary>See <see cref="SvgFontRegistry.TryGetFirstFamily"/>.</summary>
    /// <param name="family">When this method returns <c>true</c>, receives the first registered family.</param>
    /// <returns><c>true</c> if at least one font is registered; otherwise, <c>false</c>.</returns>
    public bool TryGetFirstFamily(out FontFamily family) => _registry.TryGetFirstFamily(out family);

    /// <summary>See <see cref="SvgFontRegistry.GetFamilies"/>.</summary>
    /// <returns>The list of registered families.</returns>
    public IReadOnlyList<FontFamily> GetFamilies() => _registry.GetFamilies();

    /// <summary>Whether another object is this registry, under either name.</summary>
    /// <param name="obj">The object to compare with.</param>
    /// <returns><c>true</c> when it stands for the same <see cref="SvgFontRegistry"/>.</returns>
    public override bool Equals(object obj) => obj is NoSkiaFontRegistry other
        ? ReferenceEquals(other._registry, _registry)
        : ReferenceEquals(obj, _registry);

    /// <summary>The hash code of the registry this name stands for.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode() => _registry.GetHashCode();
}
