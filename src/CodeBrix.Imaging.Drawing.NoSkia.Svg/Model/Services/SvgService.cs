// Copyright (c) Wiesław Šoltés. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for details.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.SvgParse;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services; //Was previously: namespace Svg.Model.Services;

// <summary>Provides services for loading and parsing SVG and VectorDrawable documents.</summary>
internal static class SvgService
{
    // <summary>Overrides the system language used for conditional processing in SVG documents.</summary>
    public static CultureInfo s_systemLanguageOverride = default;

    private static readonly char[] s_spaceTab = { ' ', '\t' };

    private static readonly char[] s_comma = { ',' };

    internal const string MimeTypeSvg = "image/svg+xml";

    private static byte[] GZipMagicHeaderBytes => new byte[] { 0x1f, 0x8b };

    internal static HashSet<string> s_supportedFeatures = new()
    {
        "http://www.w3.org/TR/SVG11/feature#SVG",
        "http://www.w3.org/TR/SVG11/feature#SVGDOM",
        "http://www.w3.org/TR/SVG11/feature#SVG-static",
        "http://www.w3.org/TR/SVG11/feature#SVGDOM-static",
        "http://www.w3.org/TR/SVG11/feature#SVG-animation",
        "http://www.w3.org/TR/SVG11/feature#SVGDOM-animation",
        "http://www.w3.org/TR/SVG11/feature#SVG-dynamic",
        "http://www.w3.org/TR/SVG11/feature#SVGDOM-dynamic",
        "http://www.w3.org/TR/SVG11/feature#CoreAttribute",
        "http://www.w3.org/TR/SVG11/feature#Structure",
        "http://www.w3.org/TR/SVG11/feature#BasicStructure",
        "http://www.w3.org/TR/SVG11/feature#ContainerAttribute",
        "http://www.w3.org/TR/SVG11/feature#ConditionalProcessing",
        "http://www.w3.org/TR/SVG11/feature#Image",
        "http://www.w3.org/TR/SVG11/feature#Style",
        "http://www.w3.org/TR/SVG11/feature#ViewportAttribute",
        "http://www.w3.org/TR/SVG11/feature#Shape",
        "http://www.w3.org/TR/SVG11/feature#Text",
        "http://www.w3.org/TR/SVG11/feature#BasicText",
        "http://www.w3.org/TR/SVG11/feature#PaintAttribute",
        "http://www.w3.org/TR/SVG11/feature#BasicPaintAttribute",
        "http://www.w3.org/TR/SVG11/feature#OpacityAttribute",
        "http://www.w3.org/TR/SVG11/feature#GraphicsAttribute",
        "http://www.w3.org/TR/SVG11/feature#BasicGraphicsAttribute",
        "http://www.w3.org/TR/SVG11/feature#Marker",
        "http://www.w3.org/TR/SVG11/feature#ColorProfile",
        "http://www.w3.org/TR/SVG11/feature#Gradient",
        "http://www.w3.org/TR/SVG11/feature#Pattern",
        "http://www.w3.org/TR/SVG11/feature#Clip",
        "http://www.w3.org/TR/SVG11/feature#BasicClip",
        "http://www.w3.org/TR/SVG11/feature#Mask",
        "http://www.w3.org/TR/SVG11/feature#Filter",
        "http://www.w3.org/TR/SVG11/feature#BasicFilter",
        "http://www.w3.org/TR/SVG11/feature#DocumentEventsAttribute",
        "http://www.w3.org/TR/SVG11/feature#GraphicalEventsAttribute",
        "http://www.w3.org/TR/SVG11/feature#AnimationEventsAttribute",
        "http://www.w3.org/TR/SVG11/feature#Cursor",
        "http://www.w3.org/TR/SVG11/feature#Hyperlinking",
        "http://www.w3.org/TR/SVG11/feature#XlinkAttribute",
        "http://www.w3.org/TR/SVG11/feature#ExternalResourcesRequired",
        "http://www.w3.org/TR/SVG11/feature#View",
        "http://www.w3.org/TR/SVG11/feature#Script",
        "http://www.w3.org/TR/SVG11/feature#Animation",
        "http://www.w3.org/TR/SVG11/feature#Font",
        "http://www.w3.org/TR/SVG11/feature#BasicFont",
        "http://www.w3.org/TR/SVG11/feature#Extensibility"
    };

    internal static HashSet<string> s_supportedExtensions = new();

    static SvgService()
    {
        // SvgDocument.SkipGdiPlusCapabilityCheck = true;
        SvgDocument.PointsPerInch = 96;
    }

    internal static T GetReference<T>(this SvgElement svgElement, Uri uri) where T : SvgElement
    {
        if (uri is null)
        {
            return default;
        }

        var uriString = uri.OriginalString;
        if (uri.IsAbsoluteUri)
        {
            if (string.IsNullOrEmpty(uri.Fragment))
            {
                return default;
            }
        }
        else if (uriString.IndexOf('#') < 0)
        {
            return default;
        }

        var svgElementById = GetElementByLink(svgElement.OwnerDocument, uri);
        if (svgElementById is { })
        {
            return svgElementById as T;
        }

        return default;
    }

    //was previously: SvgDocument.GetElementById(Uri), which fetches another document itself, once for
    // every look-up and without a useful time limit, and throws when it cannot
    internal static SvgElement GetElementByLink(SvgDocument document, Uri uri)
    {
        if (document is null || uri is null)
        {
            return null;
        }

        var link = uri.OriginalString.Trim();
        if (link.StartsWith("url(", StringComparison.OrdinalIgnoreCase) && link.EndsWith(")", StringComparison.Ordinal))
        {
            link = link.Substring(4, link.Length - 5).Trim().Trim('"', '\'').Trim();
        }

        var fragmentIndex = link.LastIndexOf('#');
        if (fragmentIndex <= 0)
        {
            return document.GetElementById(uri);
        }

        // The fragment is looked up as a local link is, so that an escaped id is found.
        return Uri.TryCreate(link.Substring(0, fragmentIndex), UriKind.RelativeOrAbsolute, out var documentUri)
            ? SvgExternalResources.GetDocument(document, documentUri)?.GetElementById(new Uri(link.Substring(fragmentIndex), UriKind.Relative))
            : null;
    }

    internal static bool ElementReferencesUri<T>(this T svgElement, Func<T, Uri> getUri, HashSet<Uri> uris, SvgElement svgReferencedElement) where T : SvgElement
    {
        if (svgReferencedElement is null)
        {
            return false;
        }

        // Only references to elements of the type T are remembered below, so a cycle through others (markers
        // that use each other) is not seen there. It ends here, before the stack does.
        //was previously: no check; such a cycle recursed until the stack overflowed
        if (!SvgSceneReferenceGuard.HasSufficientStack)
        {
            return true;
        }

        if (svgReferencedElement is T svgElementT)
        {
            var referencedElementUri = getUri(svgElementT);

            if (referencedElementUri is null)
            {
                return false;
            }

            if (uris.Contains(referencedElementUri))
            {
                return true;
            }

            if (GetReference<T>(svgElement, referencedElementUri) is { })
            {
                uris.Add(referencedElementUri);
            }

            return ElementReferencesUri(
                svgElementT,
                getUri,
                uris,
                GetReference<SvgElement>(svgElementT, referencedElementUri));
        }

        foreach (var svgChildElement in svgReferencedElement.Children)
        {
            if (ElementReferencesUri(svgElement, getUri, uris, svgChildElement))
            {
                return true;
            }
        }

        return false;
    }

    internal static bool HasRecursiveReference<T>(this T svgElement, Func<T, Uri> getUri, HashSet<Uri> uris)
        where T : SvgElement
    {
        var referencedElementUri = getUri(svgElement);
        if (referencedElementUri is null)
        {
            return false;
        }

        var svgReferencedElement = GetReference<SvgElement>(svgElement, referencedElementUri);
        if (uris.Contains(referencedElementUri))
        {
            return true;
        }

        uris.Add(referencedElementUri);
        return ElementReferencesUri(svgElement, getUri, uris, svgReferencedElement);
    }

    internal static Uri GetUri(this SvgElement svgElement, string name)
    {
        if (svgElement.TryGetAttribute(name, out string uriString))
        {
            return Uri.TryCreate(uriString, UriKind.RelativeOrAbsolute, out var uri) ? uri : default; //was previously: new Uri(uriString, UriKind.RelativeOrAbsolute), which threw for a value that is no URI
        }

        return default;
    }

    internal static bool TryGetAttribute(this SvgElement svgElement, string name, out string value)
    {
        return svgElement.TryGetAttribute(name, out value);
    }

    // image-rendering (SVG 1.1, 11.7.5) is inherited. "optimizeSpeed" asks for the picture elements as they are,
    // and CSS Images 3 reads it as "pixelated".
    //was previously: the property was ignored, every picture was smoothed
    internal static SKFilterQuality GetImageFilterQuality(SvgElement element)
    {
        for (var current = element; current is not null; current = current.Parent)
        {
            if (current.TryGetAttribute("image-rendering", out string value) &&
                !string.IsNullOrWhiteSpace(value) &&
                value.Trim() is var trimmed &&
                trimmed != "inherit")
            {
                return trimmed is "optimizeSpeed" or "pixelated" or "crisp-edges"
                    ? SKFilterQuality.None
                    : SKFilterQuality.High;
            }
        }

        return SKFilterQuality.High;
    }

    // clip-path, mask and filter apply to container elements as well (SVG 1.1, 14.3.5, 14.4 and 15.4). The
    // parser knows the properties of SvgVisualElement; those of svg, mask, a and pattern elements are read here.
    //was previously: they were ignored on svg, mask, a and pattern elements
    internal static Uri GetClipPathUri(SvgElement element)
    {
        return element is SvgVisualElement visualElement ? visualElement.ClipPath : GetPropertyUri(element, "clip-path");
    }

    // Not of a mask: filter applies to container elements except mask (SVG 1.1, 15.4).
    internal static Uri GetFilterUri(SvgElement element)
    {
        if (element is SvgMask)
        {
            return null;
        }

        return element is SvgVisualElement visualElement ? visualElement.Filter : GetPropertyUri(element, "filter");
    }

    internal static Uri GetMaskUri(SvgElement element)
    {
        return GetPropertyUri(element, "mask");
    }

    internal static bool HasGroupProperties(SvgElement element)
    {
        return element is SvgVisualElement or SvgFragment or SvgMask or SvgAnchor or SvgPatternServer;
    }

    internal static bool IsDisplayNone(SvgElement element)
    {
        var display = element is SvgVisualElement visualElement
            ? visualElement.Display
            : element.TryGetAttribute("display", out var value) ? value : null;
        return string.Equals(display?.Trim(), "none", StringComparison.OrdinalIgnoreCase);
    }

    private static Uri GetPropertyUri(SvgElement element, string name)
    {
        if (element is null || !element.TryGetAttribute(name, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        value = value.Trim();
        return !value.Equals("none", StringComparison.OrdinalIgnoreCase) &&
               !value.Equals("inherit", StringComparison.OrdinalIgnoreCase) &&
               Uri.TryCreate(value, UriKind.RelativeOrAbsolute, out var uri)
            ? uri
            : null;
    }

    internal static T GetUriElementReference<T>(this SvgElement svgOwnerElement, string name, HashSet<Uri> uris)
        where T : SvgElement
    {
        var uri = svgOwnerElement.GetUri(name);
        if (uri is null)
        {
            return default;
        }

        if (HasRecursiveReference(svgOwnerElement, (e) => e.GetUri(name), uris))
        {
            return default;
        }

        return GetReference<T>(svgOwnerElement, uri) ?? default;
    }

    internal static bool HasRequiredFeatures(this SvgElement svgElement)
    {
        // Chrome ignores requiredFeatures, and the W3C PNG baselines for this
        // slice are stale. Match current browser behavior for rendering parity.
        return true;
    }

    internal static bool HasRequiredExtensions(this SvgElement svgElement)
    {
        if (!TryGetAttribute(svgElement, "requiredExtensions", out var requiredExtensionsString))
        {
            return true;
        }

        if (string.IsNullOrEmpty(requiredExtensionsString))
        {
            return false;
        }

        var extensions = requiredExtensionsString.Trim().Split(s_spaceTab, StringSplitOptions.RemoveEmptyEntries);
        if (extensions.Length <= 0)
        {
            return false;
        }

        var hasRequiredExtensions = true;
        foreach (var extension in extensions)
        {
            if (!s_supportedExtensions.Contains(extension))
            {
                hasRequiredExtensions = false;
                break;
            }
        }

        return hasRequiredExtensions;
    }

    internal static bool HasSystemLanguage(this SvgElement svgElement)
    {
        if (!TryGetAttribute(svgElement, "systemLanguage", out var systemLanguageString))
        {
            return true;
        }

        if (string.IsNullOrEmpty(systemLanguageString))
        {
            return false;
        }

        var languages = systemLanguageString.Trim().Split(s_comma, StringSplitOptions.RemoveEmptyEntries);
        if (languages.Length <= 0)
        {
            return false;
        }

        var systemLanguage = s_systemLanguageOverride ?? CultureInfo.InstalledUICulture;
        var systemLanguageTag = GetSystemLanguageTag(systemLanguage);
        if (string.IsNullOrWhiteSpace(systemLanguageTag))
        {
            return false;
        }

        foreach (var language in languages)
        {
            if (MatchesSystemLanguage(systemLanguageTag, language.Trim()))
            {
                return true;
            }
        }

        return false;
    }

    private static string GetSystemLanguageTag(CultureInfo culture)
    {
        var languageTag = culture.Name;
        return string.IsNullOrWhiteSpace(languageTag)
            ? null
            : languageTag.Replace('_', '-');
    }

    private static bool MatchesSystemLanguage(string systemLanguageTag, string requestedLanguage)
    {
        if (string.IsNullOrWhiteSpace(requestedLanguage))
        {
            return false;
        }

        requestedLanguage = requestedLanguage.Replace('_', '-');

        if (systemLanguageTag.Equals(requestedLanguage, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return systemLanguageTag.Length > requestedLanguage.Length &&
               systemLanguageTag.StartsWith(requestedLanguage, StringComparison.OrdinalIgnoreCase) &&
               systemLanguageTag[requestedLanguage.Length] == '-';
    }

    internal static bool IsContainerElement(this SvgElement svgElement)
    {
        return svgElement switch
        {
            SvgAnchor _ => true,
            SvgDefinitionList _ => true,
            SvgMissingGlyph _ => true,
            SvgGlyph _ => true,
            SvgGroup _ => true,
            SvgMarker _ => true,
            SvgMask _ => true,
            SvgPatternServer _ => true,
            SvgFragment _ => true,
            SvgSwitch _ => true,
            SvgSymbol _ => true,
            _ => false
        };
    }

    internal static bool IsKnownElement(this SvgElement svgElement)
    {
        return svgElement switch
        {
            SvgAnchor _ => true,
            SvgCircle _ => true,
            SvgEllipse _ => true,
            SvgFragment _ => true,
            SvgGroup _ => true,
            SvgImage _ => true,
            SvgLine _ => true,
            SvgPath _ => true,
            SvgPolyline _ => true,
            SvgPolygon _ => true,
            SvgRectangle _ => true,
            SvgSwitch _ => true,
            SvgText _ => true,
            SvgUse _ => true,
            _ => false
        };
    }

    internal static double DegreeToRadian(this double degrees)
    {
        return Math.PI * degrees / 180.0;
    }

    internal static double RadianToDegree(this double radians)
    {
        return radians * (180.0 / Math.PI);
    }

    internal static Uri GetImageUri(string uriString, SvgDocument svgOwnerDocument)
    {
        return GetImageUri(uriString, (SvgElement)svgOwnerDocument);
    }

    // False for a missing link and for one that is no URI; the element then has no picture.
    internal static bool TryGetImageUri(string uriString, SvgElement svgOwnerElement, out Uri uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(uriString))
        {
            return false;
        }

        try
        {
            uri = GetImageUri(uriString, svgOwnerElement);
            return true;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }

    // SvgUnitConverter throws for a value that is no length. SVG treats such an attribute as if it
    // was not specified (as in browsers; SVG 1.1, F.2 would end the drawing at the element in error).
    internal static bool TryParseUnit(string value, out SvgUnit unit)
    {
        unit = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            unit = SvgUnitConverter.Parse(value.AsSpan().Trim());
            return !float.IsNaN(unit.Value) && !float.IsInfinity(unit.Value);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    internal static Uri GetImageUri(string uriString, SvgElement svgOwnerElement)
    {
        // Uri MaxLength is 65519 (https://msdn.microsoft.com/en-us/library/z6c2z492.aspx)
        // if using data URI scheme, very long URI may happen.
        var safeUriString = uriString.Length > 65519 ? uriString.Substring(0, 65519) : uriString;
        var uri = new Uri(safeUriString, UriKind.RelativeOrAbsolute);

        // handle data/uri embedded images (http://en.wikipedia.org/wiki/Data_URI_scheme)
        if (uri.IsAbsoluteUri && uri.Scheme == "data")
        {
            return uri;
        }

        if (!uri.IsAbsoluteUri)
        {
            if (TryGetBaseUri(svgOwnerElement, out var baseUri))
            {
                uri = ResolveLink(baseUri, uri);
            }
        }

        return uri;
    }

    // A Uri made from a file path takes '%' and '#' of a relative link as letters of the file name: "a%20b.png"
    // was looked for under this very name, and "a.svg#id" too. Made from the text of its address it reads a link
    // as a link. A file that really has such a name is still found.
    //was previously: new Uri(baseUri, link)
    internal static Uri ResolveLink(Uri baseUri, Uri link)
    {
        if (!baseUri.IsAbsoluteUri || !baseUri.IsFile)
        {
            return new Uri(baseUri, link);
        }

        var uri = new Uri(new Uri(baseUri.AbsoluteUri, UriKind.Absolute), link);
        if (uri.IsFile && link.OriginalString.IndexOfAny(s_escapeCharacters) >= 0 && !System.IO.File.Exists(uri.LocalPath))
        {
            var literalUri = new Uri(baseUri, link);
            if (System.IO.File.Exists(literalUri.LocalPath))
            {
                return literalUri;
            }
        }

        return uri;
    }

    private static readonly char[] s_escapeCharacters = { '%', '#' };

    private static bool TryGetBaseUri(SvgElement svgOwnerElement, out Uri baseUri)
    {
        baseUri = default!;

        if (svgOwnerElement is null)
        {
            return false;
        }

        var baseUriFragments = new Stack<string>();
        for (var current = svgOwnerElement; current is not null; current = current.Parent)
        {
            if (TryGetXmlBase(current, out var baseUriFragment) &&
                !string.IsNullOrWhiteSpace(baseUriFragment))
            {
                baseUriFragments.Push(baseUriFragment.Trim());
            }
        }

        var resolvedBaseUri = svgOwnerElement.OwnerDocument?.BaseUri;
        while (baseUriFragments.Count > 0)
        {
            var nextBaseUri = new Uri(baseUriFragments.Pop(), UriKind.RelativeOrAbsolute);
            if (!nextBaseUri.IsAbsoluteUri)
            {
                if (resolvedBaseUri is null)
                {
                    return false;
                }

                nextBaseUri = ResolveLink(resolvedBaseUri, nextBaseUri);
            }

            resolvedBaseUri = nextBaseUri;
        }

        if (resolvedBaseUri is null)
        {
            return false;
        }

        baseUri = resolvedBaseUri;
        return true;
    }

    private static bool TryGetXmlBase(SvgElement element, out string value)
    {
        if (element.TryGetAttribute("base", out value))
        {
            return true;
        }

        return element.CustomAttributes.TryGetValue($"{SvgNamespaces.XmlNamespace}:base", out value);
    }

    internal static Uri GetImageDocumentUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || string.IsNullOrEmpty(uri.Fragment))
        {
            return uri;
        }

        var builder = new UriBuilder(uri)
        {
            Fragment = string.Empty
        };

        return builder.Uri;
    }

    internal static HashSet<Uri> ExtendImageReferences(HashSet<Uri> references, SvgFragment fragment)
    {
        var document = fragment as SvgDocument ?? fragment?.OwnerDocument;
        var nextReferences = references is null ? null : new HashSet<Uri>(references);

        if (document?.BaseUri is not { } baseUri)
        {
            return nextReferences;
        }

        nextReferences ??= new HashSet<Uri>();
        nextReferences.Add(GetImageDocumentUri(baseUri));
        return nextReferences;
    }

    internal static object GetImage(string uriString, SvgDocument svgOwnerDocument, ISvgAssetLoader assetLoader)
    {
        return GetImage(uriString, (SvgElement)svgOwnerDocument, assetLoader);
    }

    //was previously: WebRequest in GetImageFromWeb, any scheme WebRequest knows, no useful time limit, and a
    // failure written to Debug, which is not in a Release build
    internal static object GetImage(string uriString, SvgElement svgOwnerElement, ISvgAssetLoader assetLoader)
    {
        return SvgExternalResources.GetImage(uriString, svgOwnerElement, assetLoader);
    }

    internal static object GetImageFromDataUri(string uriString, SvgElement svgOwnerElement, ISvgAssetLoader assetLoader)
    {
        if (uriString is null)
        {
            return default;
        }

        var imageBaseUri = GetImageUri(uriString, svgOwnerElement);

        var headerStartIndex = 5;
        var headerEndIndex = uriString.IndexOf(",", headerStartIndex, StringComparison.Ordinal);
        if (headerEndIndex < 0 || headerEndIndex + 1 >= uriString.Length)
        {
            throw new Exception("Invalid data URI");
        }

        // Without a media type the content decides, as in browsers.
        //was previously: the media type was text/plain then, and there was no picture
        var mimeType = string.Empty;
        var charset = string.Empty;
        var base64 = false;

        var headers = new List<string>(uriString.Substring(headerStartIndex, headerEndIndex - headerStartIndex).Split(';'));
        if (headers[0].Contains("/"))
        {
            mimeType = headers[0].Trim();
            headers.RemoveAt(0);
        }

        if (headers.Count > 0 &&
            headers[headers.Count - 1].Trim().Equals("base64", StringComparison.OrdinalIgnoreCase))
        {
            base64 = true;
            headers.RemoveAt(headers.Count - 1);
        }

        foreach (var param in headers)
        {
            var p = param.Split('=');
            if (p.Length < 2)
            {
                continue;
            }

            var attribute = p[0].Trim();
            if (attribute.Equals("charset", StringComparison.OrdinalIgnoreCase))
            {
                charset = p[1].Trim();
            }
        }

        // The data of a URI may be percent-encoded, with base64 as well as without (RFC 2397).
        //was previously: it was used as written, so an encoded SVG document gave no picture
        var data = Uri.UnescapeDataString(uriString.Substring(headerEndIndex + 1));
        var isText = !base64;
        var bytes = base64 ? Convert.FromBase64String(data) : Encoding.UTF8.GetBytes(data);
        var isCompressed = bytes.Length > 2 && bytes[0] == GZipMagicHeaderBytes[0] && bytes[1] == GZipMagicHeaderBytes[1];

        var isSvg = mimeType.Equals(MimeTypeSvg, StringComparison.OrdinalIgnoreCase) ||
                    (mimeType.Length == 0 && (isCompressed || StartsWithMarkup(bytes)));
        if (isSvg)
        {
            if (isCompressed)
            {
                using var compressedStream = new System.IO.MemoryStream(bytes);
                return LoadSvgz(compressedStream, imageBaseUri);
            }

            if (!isText && !string.IsNullOrEmpty(charset))
            {
                // The charset of the link counts, and not what the document says of its encoding; a byte order mark
                // counts before both (RFC 7303, 3).
                //was previously: only the encodings .NET has without its code pages, and what the document said counted again
                var encoding = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble)
                    ? Encoding.UTF8
                    : CodePagesEncodingProvider.Instance.GetEncoding(charset) ?? Encoding.GetEncoding(charset);
                var svgDocument = FromSvg(encoding.GetString(bytes).TrimStart('\uFEFF'));
                svgDocument.BaseUri = imageBaseUri;
                return svgDocument;
            }

            using var stream = new System.IO.MemoryStream(bytes);
            return LoadSvg(stream, imageBaseUri);
        }

        if (mimeType.Length == 0 ||
            mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
            mimeType.StartsWith("img/", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = new System.IO.MemoryStream(bytes);
            return isCompressed
                ? LoadSvgz(stream, svgOwnerElement.OwnerDocument.BaseUri)
                : assetLoader.LoadImage(stream);
        }

        return default;
    }

    private static bool StartsWithMarkup(byte[] bytes)
    {
        var index = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        while (index < bytes.Length && char.IsWhiteSpace((char)bytes[index]))
        {
            index++;
        }

        return index < bytes.Length && bytes[index] == (byte)'<';
    }

    internal static SvgDocument LoadSvg(System.IO.Stream stream, Uri baseUri)
    {
        var svgDocument = SvgDocumentCompatibilityLoader.Open<SvgDocument>(stream, new SvgOptions());
        svgDocument.BaseUri = baseUri;
        return svgDocument;
    }

    internal static SvgDocument LoadSvgz(System.IO.Stream stream, Uri baseUri)
    {
        using var gzipStream = new GZipStream(stream, CompressionMode.Decompress);
        using var memoryStream = new System.IO.MemoryStream();
        gzipStream.CopyTo(memoryStream);
        memoryStream.Position = 0;

        var svgDocument = SvgDocumentCompatibilityLoader.Open<SvgDocument>(memoryStream, new SvgOptions());
        svgDocument.BaseUri = baseUri;
        return svgDocument;
    }

    // <summary>Gets the dimensions of an SVG fragment.</summary>
    // <param name="svgFragment">The SVG fragment.</param>
    // <param name="skViewport">The viewport rectangle for percentage calculations.</param>
    // <returns>The computed dimensions.</returns>
    public static SKSize GetDimensions(SvgFragment svgFragment, SKRect skViewport = default)
    {
        var size = GetExactDimensions(svgFragment, skViewport);
        var hasViewBox = svgFragment.ViewBox.Width > 0 && svgFragment.ViewBox.Height > 0;
        return new SKSize(RoundSize(size.Width, hasViewBox), RoundSize(size.Height, hasViewBox));
    }

    // To whole units, but not to nothing: a viewBox would be drawn at the scale 0.
    //was previously: Math.Round alone, so a document with a size below half a unit and a viewBox drew nothing
    private static float RoundSize(float value, bool hasViewBox)
    {
        var rounded = (float)Math.Round(value);
        return rounded == 0f && value > 0f && hasViewBox ? value : rounded;
    }

    // <summary>
    // The size of an svg element without rounding. Only the size of a picture is rounded; an svg element inside another
    // one is a part of its drawing.
    // </summary>
    internal static SKSize GetExactDimensions(SvgFragment svgFragment, SKRect skViewport)
    {
        float w, h;
        var isWidthperc = svgFragment.Width.Type == SvgUnitType.Percentage;
        var isHeightperc = svgFragment.Height.Type == SvgUnitType.Percentage;

        var percentViewport = skViewport;

        if (svgFragment is SvgDocument)
        {
            if (percentViewport.IsEmpty && svgFragment.ViewBox.Width > 0 && svgFragment.ViewBox.Height > 0)
            {
                percentViewport = SKRect.Create(
                    svgFragment.ViewBox.MinX,
                    svgFragment.ViewBox.MinY,
                    svgFragment.ViewBox.Width,
                    svgFragment.ViewBox.Height);
            }
        }
        else if (percentViewport.IsEmpty && svgFragment.ViewBox.Width > 0 && svgFragment.ViewBox.Height > 0)
        {
            percentViewport = SKRect.Create(
                svgFragment.ViewBox.MinX,
                svgFragment.ViewBox.MinY,
                svgFragment.ViewBox.Width,
                svgFragment.ViewBox.Height);
        }

        // Where a viewBox begins says nothing about the size. Only a document without a viewBox, whose viewport is the
        // bounds of its content, reaches from (0,0) to the end of these.
        //was previously: the left and top were added for a viewBox too, so "-50 -50 100 100" gave a picture of 50 by 50
        var hasViewBox = svgFragment.ViewBox.Width > 0 && svgFragment.ViewBox.Height > 0;

        if (isWidthperc && svgFragment is SvgDocument)
        {
            var bounds = percentViewport;
            w = (hasViewBox ? bounds.Width : bounds.Width + bounds.Left) * (svgFragment.Width.Value * 0.01f);
        }
        else
        {
            w = svgFragment.Width.ToDeviceValue(UnitRenderingType.Horizontal, svgFragment, percentViewport);
        }

        if (isHeightperc && svgFragment is SvgDocument)
        {
            var bounds = percentViewport;
            h = (hasViewBox ? bounds.Height : bounds.Height + bounds.Top) * (svgFragment.Height.Value * 0.01f);
        }
        else
        {
            h = svgFragment.Height.ToDeviceValue(UnitRenderingType.Vertical, svgFragment, percentViewport);
        }

        if (float.IsNaN(w) || float.IsInfinity(w))
        {
            w = 0f;
        }

        if (float.IsNaN(h) || float.IsInfinity(h))
        {
            h = 0f;
        }

        return new SKSize(w, h);
    }

    // <summary>
    // The viewport that the percentages of the size of a root element refer to, for compiling it: the one the caller
    // has, otherwise the size of the viewBox. It is the resolved size where no percentage of the root changes it.
    // </summary>
    //was previously: always the resolved size, so a percentage was taken a second time, of its own result: the content
    // of width="50%" height="50%" filled a quarter of its picture
    internal static SKRect GetRootCompilationViewport(SvgFragment svgFragment, SKRect outerViewport, SKRect resolvedViewport)
    {
        if (!IsPartOfViewport(svgFragment.Width) && !IsPartOfViewport(svgFragment.Height))
        {
            return resolvedViewport;
        }

        if (!outerViewport.IsEmpty)
        {
            return SKRect.Create(0f, 0f, outerViewport.Width, outerViewport.Height);
        }

        return svgFragment.ViewBox.Width > 0f && svgFragment.ViewBox.Height > 0f
            ? SKRect.Create(0f, 0f, svgFragment.ViewBox.Width, svgFragment.ViewBox.Height)
            : resolvedViewport;
    }

    private static bool IsPartOfViewport(SvgUnit size)
    {
        return size.Type == SvgUnitType.Percentage && Math.Abs(size.Value - 100f) > 0.0001f;
    }

    // <summary>Opens an SVG document from a file path.</summary>
    // <param name="path">The file path to the SVG file.</param>
    // <param name="parameters">Optional SVG parsing parameters.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument OpenSvg(string path, SvgParameters? parameters = null)
    {
        return SvgDocumentCompatibilityLoader.Open<SvgDocument>(path, new SvgOptions(parameters?.Entities, parameters?.Css));
    }

    // <summary>Opens a compressed SVG (.svgz) document from a file path.</summary>
    // <param name="path">The file path to the .svgz file.</param>
    // <param name="parameters">Optional SVG parsing parameters.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument OpenSvgz(string path, SvgParameters? parameters = null)
    {
        using var fileStream = System.IO.File.OpenRead(path);
        using var gzipStream = new GZipStream(fileStream, CompressionMode.Decompress);
        using var memoryStream = new System.IO.MemoryStream();

        gzipStream.CopyTo(memoryStream);
        memoryStream.Position = 0;

        var svgDocument = Open(memoryStream, parameters);
        if (svgDocument is { })
        {
            svgDocument.BaseUri = new Uri(System.IO.Path.GetFullPath(path), UriKind.Absolute); //was previously: no address, so relative links in an .svgz file led nowhere
        }

        return svgDocument;
    }

    // <summary>Opens an SVG or VectorDrawable document from a file path, detecting format by extension.</summary>
    // <param name="path">The file path.</param>
    // <param name="parameters">Optional SVG parsing parameters.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument Open(string path, SvgParameters? parameters = null)
    {
        var extension = System.IO.Path.GetExtension(path);
        return extension.ToLower() switch
        {
            ".svg" => OpenSvg(path, parameters),
            ".svgz" => OpenSvgz(path, parameters),
            ".xml" => IsVectorDrawablePath(path) ? OpenVectorDrawable(path, parameters) : OpenSvg(path, parameters),
            _ => OpenSvg(path, parameters),
        };
    }

    // The same as Open(path, parameters), but without the files of the document's @import rules when external
    // resources are off: the parser imports nothing for a document without an address, which is set afterwards.
    internal static SvgDocument Open(string path, SvgParameters? parameters, bool enableExternalResources)
    {
        if (enableExternalResources || path is null)
        {
            return Open(path, parameters);
        }

        var extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".svgz" || (extension == ".xml" && IsVectorDrawablePath(path)))
        {
            return Open(path, parameters);
        }

        using var fileStream = System.IO.File.OpenRead(path);
        var svgDocument = Open(fileStream, parameters);
        if (svgDocument is { })
        {
            svgDocument.BaseUri = new Uri(System.IO.Path.GetFullPath(path), UriKind.Absolute);
        }

        return svgDocument;
    }

    internal static SvgDocument Open(XmlReader reader, bool enableExternalResources)
    {
        if (enableExternalResources || reader is null)
        {
            return Open(reader);
        }

        var baseUri = reader.BaseURI;
        var svgDocument = Open(new XmlReaderWithoutBaseUri(reader));
        if (svgDocument is { } && Uri.TryCreate(baseUri, UriKind.Absolute, out var uri))
        {
            svgDocument.BaseUri = uri;
        }

        return svgDocument;
    }

    // <summary>Opens a VectorDrawable document from a file path.</summary>
    // <param name="path">The file path to the VectorDrawable XML file.</param>
    // <param name="parameters">Optional SVG parsing parameters.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument OpenVectorDrawable(string path, SvgParameters? parameters = null)
    {
        _ = parameters;

        using var fileStream = System.IO.File.OpenRead(path);
        var svgDocument = OpenVectorDrawable(fileStream);
        if (svgDocument is { })
        {
            svgDocument.BaseUri = new Uri(System.IO.Path.GetFullPath(path));
        }

        return svgDocument;
    }

    // <summary>Opens a VectorDrawable document from a stream.</summary>
    // <param name="stream">The stream containing VectorDrawable XML.</param>
    // <param name="parameters">Optional SVG parsing parameters.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument OpenVectorDrawable(System.IO.Stream stream, SvgParameters? parameters = null)
    {
        _ = parameters;
        return VectorDrawableConverter.Open(stream);
    }

    // <summary>Parses a VectorDrawable from an XML string.</summary>
    // <param name="xml">The VectorDrawable XML string.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument FromVectorDrawable(string xml)
    {
        return VectorDrawableConverter.FromXml(xml);
    }

    // <summary>Opens a VectorDrawable document from an XML reader.</summary>
    // <param name="reader">The XML reader.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument OpenVectorDrawable(XmlReader reader)
    {
        return VectorDrawableConverter.Open(reader);
    }

    // <summary>Opens an SVG document from a stream.</summary>
    // <param name="stream">The stream containing SVG content.</param>
    // <param name="parameters">Optional SVG parsing parameters.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument Open(System.IO.Stream stream, SvgParameters? parameters = null)
    {
        return SvgDocumentCompatibilityLoader.Open<SvgDocument>(stream, new SvgOptions(parameters?.Entities, parameters?.Css));
    }

    // <summary>Parses an SVG document from an SVG markup string.</summary>
    // <param name="svg">The SVG markup string.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument FromSvg(string svg)
    {
        return SvgDocumentCompatibilityLoader.FromSvg<SvgDocument>(svg);
    }

    // <summary>Opens an SVG document from an XML reader.</summary>
    // <param name="reader">The XML reader.</param>
    // <returns>The parsed SVG document.</returns>
    public static SvgDocument Open(XmlReader reader)
    {
        return SvgDocumentCompatibilityLoader.Open<SvgDocument>(reader);
    }

    private static bool IsVectorDrawablePath(string path)
    {
        //was previously: DtdProcessing.Prohibit, so an .xml file with the document type of SVG was not loaded
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true
        };

        try
        {
            using var fileStream = System.IO.File.OpenRead(path);
            using var xmlReader = XmlReader.Create(fileStream, settings);
            return VectorDrawableConverter.IsVectorDrawable(xmlReader);
        }
        catch (XmlException)
        {
            // This reader does not know the code pages; the SVG parser does, and says what is wrong with other files.
            return false;
        }
    }
}
