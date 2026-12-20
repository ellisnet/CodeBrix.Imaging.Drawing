using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using CodeBrix.SvgParse;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg;

// VENDORING SHIM: The CodeBrix.SvgParse package grants InternalsVisibleTo only to the
// original "CodeBrix.SkiaSvg" assembly. This vendored assembly has a different name, so
// the internal members the vendored code relies on are re-provided here:
//   1. SvgElementAddress - an internal SvgParse class built entirely on public API; a
//      verbatim local copy lives below (it shadows the inaccessible SvgParse one because
//      types in the containing namespace take precedence over using-imported types).
//   2. SvgElement.Attributes (internal property; its type, SvgAttributeCollection, is public) -
//      read via cached reflection by SvgScenePaintingService.GetAcyclicGradient, which copies
//      attributes along a cyclic gradient's href chain onto a detached, href-free copy.
// The vendored code's other uses of SvgParse internals have public replacements and need no shim:
// SvgElement.WithTemporaryParent is public, and the internal SvgElement._parent field is set
// through the public SvgElement.SetDetachedParent (at the "Vendoring change:" call sites).
internal static class SvgParseInternals
{
    private static readonly PropertyInfo AttributesProperty =
        typeof(SvgElement).GetProperty("Attributes", BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingMemberException(typeof(SvgElement).FullName, "Attributes");

    // Mirrors the internal SvgElement.Attributes property from CodeBrix.SvgParse.
    internal static SvgAttributeCollection GetAttributes(SvgElement element)
    {
        return (SvgAttributeCollection)AttributesProperty.GetValue(element);
    }
}

// Verbatim vendored copy of the internal CodeBrix.SvgParse.SvgElementAddress class
// (it only uses public SvgParse API: Parent, Children, IndexOf).
internal sealed class SvgElementAddress
{
    public SvgElementAddress(int[] childIndexes)
    {
        ChildIndexes = childIndexes;
    }

    public int[] ChildIndexes { get; }

    public string Key => string.Join("/", ChildIndexes.Select(static index => index.ToString(CultureInfo.InvariantCulture)));

    public static SvgElementAddress Create(SvgElement element)
    {
        var indexes = new Stack<int>();
        var current = element;

        while (current.Parent is { } parent)
        {
            indexes.Push(parent.Children.IndexOf(current));
            current = parent;
        }

        return new SvgElementAddress(indexes.ToArray());
    }

    public SvgElement Resolve(SvgDocument document)
    {
        SvgElement current = document;

        foreach (var childIndex in ChildIndexes)
        {
            if (childIndex < 0 || childIndex >= current.Children.Count)
            {
                return null;
            }

            current = current.Children[childIndex];
        }

        return current;
    }
}
