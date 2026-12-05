using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using CodeBrix.SvgParse;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// <summary>
// Reads and restores an element's raw attribute values. CodeBrix.SvgParse sets an animated value
// publicly (SvgElement.TrySetAnimationValue) but has no public way to put the value the document
// had back as it was (ClearAnimationValue removes the attribute; the typed value cannot be set
// again through the public setter), so the attribute collection is reached by reflection - the
// same technique the vendored scene compiler uses for an element's parent (SvgParseInternals).
// When the member cannot be found the value is restored from its text instead.
//
// Writing the collection alone is not enough: some SvgParse properties keep a BACKING FIELD
// besides the collection and their getters read the field (the geometry of circle, ellipse, rect
// and line - cx, r, x, width, x1, ... - and a few non-drawn elements), and their setters also mark
// the cached path dirty. So Read also records what the typed property reported (public
// SvgElement.GetAnimationValue), and Restore drives the property's setter back to that value
// whenever the property still reports something else after the collection is put back - the same
// semantics as SvgParse's own CaptureAttribute / RestoreAttribute.
//
// TEMPORARY WORKAROUND: CodeBrix.SvgParse's working tree has a public replacement -
// SvgElement.CaptureAttribute(name) returning SvgAttributeSnapshot, and
// SvgElement.RestoreAttribute(snapshot). Once a CodeBrix.SvgParse with that API is published and
// pinned, delete this file and use those two calls in SvgDocumentAnimation.Apply (_originals then
// holds the snapshots); see MAINTAINER-README "PENDING SVGPARSE REPLACEMENTS".
// </summary>
internal static class SvgElementAttributes
{
    private static readonly PropertyInfo AttributesProperty =
        typeof(SvgElement).GetProperty("Attributes", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static IDictionary<string, object> Of(SvgElement element)
        => AttributesProperty?.GetValue(element) as IDictionary<string, object>;

    // The attribute's raw value (and whether the element has it), and what its typed property reports
    public static SvgAttributeOriginal Read(SvgElement element, string name)
    {
        bool present;
        object value;
        IDictionary<string, object> attributes = Of(element);
        if (attributes != null)
        {
            present = attributes.TryGetValue(name, out value);
        }
        else
        {
            present = element.TryGetAttribute(name, out string text);
            value = text;
        }
        bool hasProperty = TryReadProperty(element, name, out object propertyValue);
        return new SvgAttributeOriginal(present, present ? value : null, hasProperty, propertyValue);
    }

    // Puts a value read by Read back: the collection entry (the very instance, or no entry) and,
    //   where the typed property keeps its own state, that state too
    public static void Restore(SvgElement element, string name, SvgAttributeOriginal original)
    {
        IDictionary<string, object> attributes = Of(element);
        PutBack(element, name, original, attributes);
        if (!original.HasProperty || !TryReadProperty(element, name, out object now) || SameValue(now, original.PropertyValue))
        {
            return;
        }
        //A backing field still holds the overriding value: drive the setter (which also marks the
        //  path dirty) with the value the element had - the stored instance when it set the
        //  attribute, what the property reported when it did not - then put the collection back again
        object typed = original.Present && attributes != null ? original.Value : original.PropertyValue;
        SetProperty(element, name, typed);
        PutBack(element, name, original, attributes);
    }

    private static void PutBack(SvgElement element, string name, SvgAttributeOriginal original, IDictionary<string, object> attributes)
    {
        if (attributes != null)
        {
            if (original.Present) { attributes[name] = original.Value; }
            else { attributes.Remove(name); }
            return;
        }
        if (original.Present) { element.TrySetAnimationValue(name, TextOf(original.Value)); }
        else { element.ClearAnimationValue(name); }
    }

    // The typed property's value (the descriptor's getter); false for an attribute SvgParse does
    //   not model, or one whose getter cannot compute a value for this element
    private static bool TryReadProperty(SvgElement element, string name, out object value)
    {
        try
        {
            value = element.GetAnimationValue(name);
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidCastException or NullReferenceException or ArgumentException)
        {
            value = null;
        }
        return value != null;
    }

    private static bool SameValue(object a, object b)
        => ReferenceEquals(a, b) || Equals(a, b);

    // Sets the typed property: exactly, through the public setter, for the geometry properties that
    //   keep a backing field; otherwise from the value's text, the way the parser sets it
    private static void SetProperty(SvgElement element, string name, object value)
    {
        if (value is SvgUnit unit && TrySetGeometry(element, name, unit)) { return; }
        element.TrySetAnimationValue(name, TextOf(value));
    }

    private static bool TrySetGeometry(SvgElement element, string name, SvgUnit unit)
    {
        switch (element)
        {
            case SvgCircle circle:
                switch (name)
                {
                    case "cx": circle.CenterX = unit; return true;
                    case "cy": circle.CenterY = unit; return true;
                    case "r": circle.Radius = unit; return true;
                }
                return false;
            case SvgEllipse ellipse:
                switch (name)
                {
                    case "cx": ellipse.CenterX = unit; return true;
                    case "cy": ellipse.CenterY = unit; return true;
                    case "rx": ellipse.RadiusX = unit; return true;
                    case "ry": ellipse.RadiusY = unit; return true;
                }
                return false;
            case SvgRectangle rectangle:
                switch (name)
                {
                    case "x": rectangle.X = unit; return true;
                    case "y": rectangle.Y = unit; return true;
                    case "width": rectangle.Width = unit; return true;
                    case "height": rectangle.Height = unit; return true;
                    case "rx": rectangle.CornerRadiusX = unit; return true;
                    case "ry": rectangle.CornerRadiusY = unit; return true;
                }
                return false;
            case SvgLine line:
                switch (name)
                {
                    case "x1": line.StartX = unit; return true;
                    case "y1": line.StartY = unit; return true;
                    case "x2": line.EndX = unit; return true;
                    case "y2": line.EndY = unit; return true;
                }
                return false;
            default:
                return false;
        }
    }

    private static string TextOf(object value)
        => value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
}

// <summary>
// What an attribute was before an override: whether the element set it and the stored value, and
// what the element's typed property reported (null when SvgParse does not model the attribute).
// </summary>
internal readonly struct SvgAttributeOriginal
{
    public SvgAttributeOriginal(bool present, object value, bool hasProperty, object propertyValue)
    {
        Present = present;
        Value = value;
        HasProperty = hasProperty;
        PropertyValue = propertyValue;
    }

    public bool Present { get; }

    public object Value { get; }

    public bool HasProperty { get; }

    public object PropertyValue { get; }
}
