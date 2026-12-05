using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Lottie.Velato;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//Reads a Lottie document's JSON into the evaluated model, TOLERANTLY: what the reference crate's
//  pass over the JSON reports and repairs before its reader runs is reported and handled here
//  directly (text and other layer types kept as null layers, solid layers as rectangles, hidden
//  items, masks of mode "none", unknown and unapplied shape items removed, old-format keyframes
//  completed, per-dimension easing reduced to the first curve, whole numbers written as floats,
//  repeaters limited), and the model is built as the reference's importer builds it (its defaults:
//  a stroke's joins bevel and caps butt, a gradient stroke's round; a colour's alpha 1; a fill's
//  opacity percent). Beyond the reference: stroke dashes, a gradient's own opacity, the even-odd
//  fill rule and a split position on a shape group's transform are read and drawn
internal static class LottieReader
{
    private const string DocumentShape = "an object with \"v\", \"fr\", \"ip\", \"op\", \"w\", \"h\" and \"layers\"";

    public static LottieReading Read(string json, DrawingLottieOptions options)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 512 });
        }
        catch (JsonException e)
        {
            throw new FormatException($"The Lottie document is not valid JSON ({e.Message}): pass the animation's JSON text as it was exported.", e);
        }
        using (document)
        {
            var reading = new LottieReading();
            try
            {
                ReadRoot(document.RootElement, options, reading);
                return reading;
            }
            catch
            {
                foreach (ImageSource image in reading.EmbeddedImages.Values) { image.Dispose(); }
                throw;
            }
        }
    }

    private static void ReadRoot(JsonElement root, DrawingLottieOptions options, LottieReading reading)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException($"The Lottie document's JSON is not an object: pass the animation JSON itself ({DocumentShape}).");
        }
        double fr = RequiredNumber(root, "fr", "the frame rate");
        double ip = RequiredNumber(root, "ip", "the in point");
        double op = RequiredNumber(root, "op", "the out point");
        double w = RequiredNumber(root, "w", "the width");
        double h = RequiredNumber(root, "h", "the height");
        if (double.IsNaN(fr) || fr <= 0d || !double.IsFinite(fr))
        {
            throw new FormatException($"The Lottie document's frame rate \"fr\" is {Number(fr)}: it must be greater than 0.");
        }
        if (double.IsNaN(op) || double.IsNaN(ip) || op <= ip)
        {
            throw new FormatException($"The Lottie document's out point \"op\" ({Number(op)}) is not after its in point \"ip\" ({Number(ip)}): there is nothing to play.");
        }
        if (!(w >= 0d && h >= 0d) || w != Math.Floor(w) || h != Math.Floor(h) || !double.IsFinite(w) || !double.IsFinite(h))
        {
            throw new FormatException($"The Lottie document's size \"w\" x \"h\" ({Number(w)} x {Number(h)}) must be whole numbers of 0 or more.");
        }
        if (!root.TryGetProperty("layers", out JsonElement layers) || layers.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("The Lottie document has no \"layers\" array: it is not a Lottie animation, or it is damaged.");
        }

        var composition = new LottieComposition { FrameStart = ip, FrameEnd = op, FrameRate = fr, Width = w, Height = h };
        reading.Composition = composition;

        if (root.TryGetProperty("markers", out JsonElement markers) && markers.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement m in markers.EnumerateArray())
            {
                if (m.ValueKind != JsonValueKind.Object) { continue; }
                string name = m.TryGetProperty("cm", out JsonElement cm)
                    ? (cm.ValueKind == JsonValueKind.String ? cm.GetString() : cm.GetRawText())
                    : string.Empty;
                double frame = NumberOr(m, "tm", 0d);
                double duration = Math.Max(NumberOr(m, "dr", 0d), 0d);
                reading.Markers.Add(new LottieMarker(name, frame, duration));
            }
        }

        if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            //Image assets first, so precompositions' image layers find them
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object || asset.TryGetProperty("layers", out _)) { continue; }
                if (!asset.TryGetProperty("p", out JsonElement p) || p.ValueKind != JsonValueKind.String) { continue; }
                string id = StringOr(asset, "id", string.Empty);
                string file = p.GetString();
                string directory = StringOr(asset, "u", string.Empty);
                bool isDataUrl = file.StartsWith("data:", StringComparison.Ordinal);
                double? aw = TryNumber(asset, "w");
                double? ah = TryNumber(asset, "h");
                reading.Images.Add(new LottieImageAsset(id, aw.HasValue && ah.HasValue ? new SizeF((float)aw.Value, (float)ah.Value) : (SizeF?)null,
                    isDataUrl ? file : directory + file, isDataUrl));
                composition.Images[id] = new LottieImageAssetModel { Id = id, Width = aw, Height = ah };
                if (isDataUrl && !reading.EmbeddedImages.ContainsKey(id) && LottieImageData.TryDecode(file) is ImageSource embedded)
                {
                    reading.EmbeddedImages[id] = embedded;
                }
            }
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                if (asset.ValueKind != JsonValueKind.Object) { continue; }
                if (!asset.TryGetProperty("layers", out JsonElement assetLayers) || assetLayers.ValueKind != JsonValueKind.Array) { continue; }
                string id = StringOr(asset, "id", string.Empty);
                composition.Assets[id] = ReadLayers(assetLayers, id, options, reading, composition);
            }
        }

        composition.Layers = ReadLayers(layers, null, options, reading, composition);
    }

    //A list of layers: each checked, converted, its parent and matte resolved by "ind" within the list
    private static LottieLayer[] ReadLayers(JsonElement layers, string precomp, DrawingLottieOptions options,
        LottieReading reading, LottieComposition composition)
    {
        var converted = new List<(LottieLayer Layer, long Index, LottieMatteBlend? Matte, long? MatteIndex)>();
        foreach (JsonElement layerJson in layers.EnumerateArray())
        {
            if (layerJson.ValueKind != JsonValueKind.Object) { continue; }
            var result = ReadLayer(layerJson, precomp, options, reading, composition);
            if (result.Layer != null) { converted.Add(result); }
        }

        var idMap = new Dictionary<long, int>();
        for (int i = 0; i < converted.Count; i++) { idMap[converted[i].Index] = i; }

        var list = new LottieLayer[converted.Count];
        int? previousMatte = null;
        for (int i = 0; i < converted.Count; i++)
        {
            (LottieLayer layer, _, LottieMatteBlend? matte, long? matteIndex) = converted[i];
            if (layer.Parent is int parent)
            {
                layer.Parent = idMap.TryGetValue(parent, out int mapped) ? mapped : null;
            }
            if (matte.HasValue)
            {
                int? matteLayer = matteIndex.HasValue
                    ? (idMap.TryGetValue(matteIndex.Value, out int explicitIndex) ? explicitIndex : null)
                    : previousMatte;
                if (matteLayer.HasValue)
                {
                    layer.HasMatte = true;
                    layer.MatteBlend = matte.Value;
                    layer.MatteIndex = matteLayer.Value;
                }
            }
            if (layer.IsMask)
            {
                previousMatte = i;
            }
            else if (matte.HasValue)
            {
                previousMatte = null;
            }
            list[i] = layer;
        }
        return list;
    }

    private static string Label(JsonElement layer, string precomp)
    {
        string name = StringOr(layer, "nm", "(unnamed)");
        return precomp != null ? $"layer '{name}' of precomposition '{precomp}'" : $"layer '{name}'";
    }

    private static string LayerTypeName(long type) => type switch
    {
        6 => "audio",
        7 => "video placeholder",
        8 => "image sequence",
        9 => "video",
        10 => "image placeholder",
        11 => "guide",
        12 => "adjustment",
        13 => "camera",
        14 => "light",
        15 => "data",
        _ => "unknown",
    };

    private static (LottieLayer Layer, long Index, LottieMatteBlend? Matte, long? MatteIndex) ReadLayer(JsonElement json, string precomp,
        DrawingLottieOptions options, LottieReading reading, LottieComposition composition)
    {
        string label = Label(json, precomp);
        long? typeValue = TryInteger(json, "ty");
        if (!typeValue.HasValue || !json.TryGetProperty("ip", out JsonElement ipJson) || ipJson.ValueKind != JsonValueKind.Number
            || !json.TryGetProperty("op", out JsonElement opJson) || opJson.ValueKind != JsonValueKind.Number)
        {
            throw new FormatException($"The Lottie document could not be read ({label} has no number \"ty\", \"ip\" or \"op\"): a property it needs is missing or has the wrong type.");
        }
        long type = typeValue.Value;
        bool asNull = false;
        bool solid = false;
        switch (type)
        {
            case 5:
                reading.Warn(DrawingLottieWarningKind.TextLayerNotDrawn, $"{label} is a text layer: Lottie text is not drawn (it is kept as a null layer so that its children still move).");
                asNull = true;
                break;
            case 1:
                if (options.DrawSolidLayers)
                {
                    if (TrySolidColor(json, out _, out _, out _, out _, out _)) { solid = true; }
                    else
                    {
                        reading.Warn(DrawingLottieWarningKind.LayerTypeNotDrawn, $"{label} is a solid-colour layer whose size or colour (\"sw\", \"sh\", \"sc\") cannot be read: it is not drawn.");
                    }
                }
                else
                {
                    reading.Warn(DrawingLottieWarningKind.LayerTypeNotDrawn, $"{label} is a solid-colour layer: not drawn (the load option DrawSolidLayers is off).");
                }
                break;
            case 2:
            {
                string id = StringOr(json, "refId", string.Empty);
                if (!reading.EmbeddedImages.ContainsKey(id))
                {
                    reading.Warn(DrawingLottieWarningKind.ImageNeedsPixels, $"{label} draws the image asset '{id}': the application supplies its decoded pixels, or it is not drawn.");
                }
                break;
            }
            case 0:
            case 3:
            case 4:
                break;
            default:
            {
                string what = LayerTypeName(type);
                if (json.TryGetProperty("ks", out _))
                {
                    reading.Warn(DrawingLottieWarningKind.LayerTypeNotDrawn, $"{label} is a layer of type {type} ({what}): not drawn (kept as a null layer so that its children still move).");
                    asNull = true;
                }
                else
                {
                    reading.Warn(DrawingLottieWarningKind.LayerTypeNotDrawn, $"{label} is a layer of type {type} ({what}) without a transform: removed.");
                    return (null, 0, null, null);
                }
                break;
            }
        }

        var layer = new LottieLayer
        {
            Name = StringOr(json, "nm", string.Empty),
            FrameStart = ipJson.GetDouble(),
            FrameEnd = opJson.GetDouble(),
            Stretch = NumberOr(json, "sr", 1d),
            StartFrame = NumberOr(json, "st", 0d),
            Width = NumberOr(json, "w", 0d),
            Height = NumberOr(json, "h", 0d),
        };
        if (TryInteger(json, "parent") is long parent) { layer.Parent = (int)Math.Clamp(parent, int.MinValue, int.MaxValue); }
        long index = TryInteger(json, "ind") ?? 0;
        bool hidden = Bool(json, "hd");
        layer.IsMask = !hidden && Bool(json, "td");

        if (!asNull && type == 0 && json.TryGetProperty("tm", out JsonElement remap) && remap.ValueKind != JsonValueKind.Null)
        {
            reading.Warn(DrawingLottieWarningKind.TimeRemapIgnored, $"{label} remaps its precomposition's time (\"tm\"): the precomposition plays at its own time.");
        }

        ReadLayerTransform(json, label, layer, reading);

        LottieMatteBlend? matte = null;
        long? matteIndex = null;
        if (!asNull)
        {
            layer.BlendMode = ReadLayerBlend(json, label, precomp != null, reading);
            long tt = TryInteger(json, "tt") ?? -1;
            if (tt == 3 || tt == 4)
            {
                reading.Warn(DrawingLottieWarningKind.LumaMatteApproximated, $"{label} uses a luma track matte: applied by the matte's alpha.");
            }
            if (tt >= 0 && tt <= 4)
            {
                matte = tt switch
                {
                    1 or 3 => LottieMatteBlend.SourceIn,
                    2 or 4 => LottieMatteBlend.SourceOut,
                    _ => LottieMatteBlend.Normal,
                };
            }
            if (json.TryGetProperty("tp", out JsonElement tp) && tp.ValueKind == JsonValueKind.Number) { matteIndex = (long)tp.GetDouble(); }
            ReadMasks(json, label, layer, reading);
            if (json.TryGetProperty("ef", out JsonElement effects) && effects.ValueKind == JsonValueKind.Array && effects.GetArrayLength() > 0)
            {
                string names = string.Join(", ", effects.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Object ? StringOr(e, "nm", "(unnamed)") : "(unnamed)"));
                reading.Warn(DrawingLottieWarningKind.EffectIgnored, $"{label} has effects ({names}): not applied.");
            }
            if (json.TryGetProperty("sy", out JsonElement styles) && styles.ValueKind == JsonValueKind.Array && styles.GetArrayLength() > 0)
            {
                reading.Warn(DrawingLottieWarningKind.LayerStyleIgnored, $"{label} has layer styles (\"sy\"): not applied.");
            }
            if (json.TryGetProperty("mb", out JsonElement mb) && mb.ValueKind == JsonValueKind.True)
            {
                reading.Warn(DrawingLottieWarningKind.MotionBlurIgnored, $"{label} asks for motion blur: not applied.");
            }
            if (TryInteger(json, "ao") == 1)
            {
                reading.Warn(DrawingLottieWarningKind.AutoOrientIgnored, $"{label} auto-orients along its motion path: not applied.");
            }
        }

        if (asNull)
        {
            //A null layer keeps its transform, place in the hierarchy and time span
            layer.Content = LottieContentKind.None;
            CheckProperties(json, "ks", label, reading);
        }
        else
        {
            if (!hidden)
            {
                switch (type)
                {
                    case 0:
                        layer.Content = LottieContentKind.Instance;
                        layer.ContentName = StringOr(json, "refId", string.Empty);
                        break;
                    case 2:
                        layer.Content = LottieContentKind.Image;
                        layer.ContentName = StringOr(json, "refId", string.Empty);
                        break;
                    case 1:
                        if (solid)
                        {
                            TrySolidColor(json, out double sw, out double sh, out double r, out double g, out double b);
                            layer.Content = LottieContentKind.Shapes;
                            layer.Shapes = SolidShapes(sw, sh, r, g, b);
                        }
                        break;
                    case 4:
                        layer.Content = LottieContentKind.Shapes;
                        layer.Shapes = json.TryGetProperty("shapes", out JsonElement shapes) && shapes.ValueKind == JsonValueKind.Array
                            ? ReadShapes(shapes, label, options, reading)
                            : new List<LottieShape>();
                        break;
                }
            }
            else if (type == 4 && json.TryGetProperty("shapes", out JsonElement hiddenShapes) && hiddenShapes.ValueKind == JsonValueKind.Array)
            {
                //Hidden: nothing drawn, but what it holds is still checked (as the reference checks it)
                ReadShapes(hiddenShapes, label, options, reading);
            }
            CheckProperties(json, null, label, reading);
        }
        return (layer, index, matte, matteIndex);
    }

    private static bool TrySolidColor(JsonElement json, out double w, out double h, out double r, out double g, out double b)
    {
        r = g = b = 0d;
        w = NumberOr(json, "sw", double.NaN);
        h = NumberOr(json, "sh", double.NaN);
        string c = StringOr(json, "sc", null);
        if (double.IsNaN(w) || double.IsNaN(h) || c == null) { return false; }
        string hex = c.TrimStart('#');
        double? Channel(int i)
        {
            if (hex.Length == 6)
            {
                return int.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v) ? v / 255d : null;
            }
            if (hex.Length == 3)
            {
                return int.TryParse(hex.AsSpan(i, 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v) ? (v * 17) / 255d : null;
            }
            return null;
        }
        if (Channel(0) is not double cr || Channel(1) is not double cg || Channel(2) is not double cb) { return false; }
        r = cr;
        g = cg;
        b = cb;
        return true;
    }

    //A solid layer as a shape layer holding a rectangle of its size and colour
    private static List<LottieShape> SolidShapes(double w, double h, double r, double g, double b) => new List<LottieShape>
    {
        new LottieShape
        {
            Kind = LottieShapeKind.Geometry,
            Geometry = new LottieGeometry
            {
                Kind = LottieGeometryKind.Rect,
                Position = LottieValue.FromFixed(w / 2d, h / 2d),
                Size = LottieValue.FromFixed(w, h),
                CornerRadius = LottieValue.FromFixed(0d),
            },
        },
        new LottieShape
        {
            Kind = LottieShapeKind.Draw,
            Draw = new LottieDraw
            {
                Brush = new LottieBrushModel { Color = LottieValue.FromFixed(r, g, b, 1d) },
                Opacity = LottieValue.FromFixed(100d),
            },
        },
    };

    //A layer transform: position (or split X / Y), rotation (3D: Z only), anchor, scale, skew, opacity
    private static void ReadLayerTransform(JsonElement json, string label, LottieLayer layer, LottieReading reading)
    {
        if (TryInteger(json, "ddd") == 1)
        {
            reading.Warn(DrawingLottieWarningKind.ThreeDimensionalIgnored, $"{label} is a 3D layer: drawn flat.");
        }
        if (!json.TryGetProperty("ks", out JsonElement ks) || ks.ValueKind != JsonValueKind.Object)
        {
            layer.Transform = LottieTransformModel.Default;
            return;
        }
        if (ks.TryGetProperty("rx", out _) || ks.TryGetProperty("ry", out _) || ks.TryGetProperty("or", out _))
        {
            reading.Warn(DrawingLottieWarningKind.ThreeDimensionalIgnored, $"{label} rotates in 3D: only its Z rotation is applied.");
        }
        layer.Transform = ReadTransform(ks, true);
        layer.Opacity = Scalar(ks, "o", 100d);
    }

    //A transform object (layer "ks", group "tr", repeater "tr")
    private static LottieTransformModel ReadTransform(JsonElement ks, bool layer)
    {
        var transform = new LottieTransformModel
        {
            Anchor = Multi(ks, "a", 0d, 0d),
            Position = ReadPosition(ks, "p"),
            Scale = Multi(ks, "s", 100d, 100d),
            Skew = Scalar(ks, "sk", 0d),
            SkewAngle = Scalar(ks, "sa", 0d),
        };
        JsonElement rotation = default;
        bool hasRotation = ks.TryGetProperty("r", out rotation) && rotation.ValueKind == JsonValueKind.Object && rotation.TryGetProperty("k", out _);
        if (hasRotation)
        {
            transform.Rotation = Scalar(ks, "r", 0d);
        }
        else if (ks.TryGetProperty("rz", out JsonElement rz) && rz.ValueKind == JsonValueKind.Object)
        {
            transform.Rotation = ReadScalarProperty(rz, 0d);
        }
        else if (ks.TryGetProperty("r", out JsonElement split) && split.ValueKind == JsonValueKind.Object
            && split.TryGetProperty("z", out JsonElement z) && z.ValueKind == JsonValueKind.Object)
        {
            transform.Rotation = ReadScalarProperty(z, 0d);
        }
        return transform;
    }

    //A position: one point value, or separate X and Y values ("s": true, or "x" / "y" without "k")
    private static LottiePosition ReadPosition(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement p) || p.ValueKind != JsonValueKind.Object)
        {
            return LottiePosition.Of(LottieValue.FromFixed(0d, 0d));
        }
        bool split = (p.TryGetProperty("s", out JsonElement s) && (s.ValueKind == JsonValueKind.True || (s.ValueKind == JsonValueKind.Number && s.GetDouble() != 0d)))
            || (!p.TryGetProperty("k", out _) && p.TryGetProperty("x", out JsonElement px) && px.ValueKind == JsonValueKind.Object);
        if (split)
        {
            return LottiePosition.Split(Scalar(p, "x", 0d), Scalar(p, "y", 0d));
        }
        return LottiePosition.Of(ReadMultiProperty(p, new[] { 0d, 0d }));
    }

    //A layer's blend mode: applied for a top-level layer; reported inside a precomposition and for
    //  hard mix (17) or numbers Lottie does not define
    private static LottieBlendMode? ReadLayerBlend(JsonElement json, string label, bool nested, LottieReading reading)
    {
        long bm = TryInteger(json, "bm") ?? 0;
        if (bm == 0) { return null; }
        LottieBlendMode? mode = bm >= 1 && bm <= 16 ? (LottieBlendMode)bm : (LottieBlendMode?)null;
        if (mode.HasValue && !nested) { return mode; }
        if (mode.HasValue)
        {
            reading.Warn(DrawingLottieWarningKind.BlendModeIgnored, $"{label} uses the blend mode {mode.Value}: blend modes are applied to top-level layers only; drawn as normal.");
        }
        else
        {
            reading.Warn(DrawingLottieWarningKind.BlendModeIgnored, $"{label} uses the blend mode {bm} (hard mix or unknown): drawn as normal.");
        }
        return null;
    }

    private static bool IsStatic(JsonElement parent, string name, double value)
    {
        if (!parent.TryGetProperty(name, out JsonElement v)) { return true; }
        if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty("k", out JsonElement k)) { return false; }
        if (k.ValueKind == JsonValueKind.Number) { return k.GetDouble() == value; }
        if (k.ValueKind == JsonValueKind.Array && k.GetArrayLength() == 1 && k[0].ValueKind == JsonValueKind.Number) { return k[0].GetDouble() == value; }
        return false;
    }

    //Masks: "none" removed (exact); every other mask a clip to the inside of its path, several to
    //  their intersection; what that does not apply as written reported
    private static void ReadMasks(JsonElement json, string label, LottieLayer layer, LottieReading reading)
    {
        if (!json.TryGetProperty("masksProperties", out JsonElement masks) || masks.ValueKind != JsonValueKind.Array) { return; }
        var reasons = new List<string>();
        int i = 0;
        foreach (JsonElement m in masks.EnumerateArray())
        {
            if (m.ValueKind != JsonValueKind.Object) { continue; }
            string mode = StringOr(m, "mode", "a");
            if (mode == "n") { continue; }
            bool exact = i == 0 ? mode == "a" || mode == "i" : mode == "i";
            if (!exact)
            {
                string what = mode switch
                {
                    "a" => "add (a union with the masks before it)",
                    "s" => "subtract",
                    "i" => "intersect",
                    "l" => "lighten",
                    "d" => "darken",
                    "f" => "difference",
                    _ => "unknown",
                };
                AddReason(reasons, $"mode {what}");
            }
            if (m.TryGetProperty("inv", out JsonElement inv) && inv.ValueKind == JsonValueKind.True) { AddReason(reasons, "inverted"); }
            if (!IsStatic(m, "o", 100d)) { AddReason(reasons, "opacity"); }
            if (!IsStatic(m, "x", 0d)) { AddReason(reasons, "expansion"); }
            if (m.TryGetProperty("pt", out JsonElement pt) && pt.ValueKind == JsonValueKind.Object && ReadShapeProperty(pt) is LottieGeometry geometry)
            {
                layer.Masks.Add(geometry);
            }
            i++;
        }
        if (reasons.Count > 0)
        {
            reading.Warn(DrawingLottieWarningKind.MaskApproximated, $"{label} has masks drawn as plain clips to the inside of their paths (their intersection); not applied: {string.Join(", ", reasons)}.");
        }
    }

    private static void AddReason(List<string> reasons, string reason)
    {
        if (reasons.Count == 0 || reasons[reasons.Count - 1] != reason) { reasons.Add(reason); }
    }

    //Shape items (the reference importer's order and rules): unknown and unapplied items removed,
    //  hidden items removed, groups holding nothing left out
    private static List<LottieShape> ReadShapes(JsonElement items, string label, DrawingLottieOptions options, LottieReading reading)
    {
        var shapes = new List<LottieShape>();
        foreach (JsonElement item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) { continue; }
            if (Bool(item, "hd")) { continue; }
            string ty = StringOr(item, "ty", string.Empty);
            LottieShape shape = null;
            switch (ty)
            {
                case "gr":
                {
                    var children = new List<LottieShape>();
                    LottieGroupTransform groupTransform = null;
                    if (item.TryGetProperty("it", out JsonElement it) && it.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement child in it.EnumerateArray())
                        {
                            if (child.ValueKind == JsonValueKind.Object && !Bool(child, "hd") && StringOr(child, "ty", string.Empty) == "tr")
                            {
                                groupTransform = new LottieGroupTransform { Transform = ReadTransform(child, false), Opacity = Scalar(child, "o", 100d) };
                            }
                        }
                        foreach (LottieShape child in ReadShapes(it, label, options, reading)) { children.Add(child); }
                    }
                    if (children.Count > 0)
                    {
                        shape = new LottieShape { Kind = LottieShapeKind.Group, Children = children, GroupTransform = groupTransform };
                    }
                    break;
                }
                case "rc":
                    shape = Geometry(new LottieGeometry
                    {
                        Kind = LottieGeometryKind.Rect,
                        Position = Multi(item, "p", 0d, 0d),
                        Size = Multi(item, "s", 0d, 0d),
                        CornerRadius = Scalar(item, "r", 0d),
                    });
                    break;
                case "el":
                    shape = Geometry(new LottieGeometry
                    {
                        Kind = LottieGeometryKind.Ellipse,
                        Position = Multi(item, "p", 0d, 0d),
                        Size = Multi(item, "s", 0d, 0d),
                    });
                    break;
                case "sh":
                    if (item.TryGetProperty("ks", out JsonElement shapeProperty) && shapeProperty.ValueKind == JsonValueKind.Object
                        && ReadShapeProperty(shapeProperty) is LottieGeometry path)
                    {
                        shape = Geometry(path);
                    }
                    break;
                case "sr":
                {
                    bool polygon = TryInteger(item, "sy") == 2;
                    shape = Geometry(new LottieGeometry
                    {
                        Kind = LottieGeometryKind.Star,
                        IsPolygon = polygon,
                        Position = Multi(item, "p", 0d, 0d),
                        OuterRadius = Scalar(item, "or", 0d),
                        OuterRoundness = Scalar(item, "os", 0d),
                        Rotation = Scalar(item, "r", 0d),
                        Points = Scalar(item, "pt", 0d),
                        InnerRadius = polygon ? LottieValue.FromFixed(0d) : Scalar(item, "ir", 0d),
                        InnerRoundness = polygon ? LottieValue.FromFixed(0d) : Scalar(item, "is", 0d),
                    });
                    break;
                }
                case "fl":
                    shape = new LottieShape
                    {
                        Kind = LottieShapeKind.Draw,
                        Draw = new LottieDraw
                        {
                            Brush = new LottieBrushModel { Color = ReadColor(item, "c") },
                            Opacity = Scalar(item, "o", 100d),
                            EvenOdd = TryInteger(item, "r") == 2,
                        },
                    };
                    break;
                case "st":
                    shape = new LottieShape
                    {
                        Kind = LottieShapeKind.Draw,
                        Draw = new LottieDraw
                        {
                            Stroke = ReadStroke(item, LottieLineJoin.Bevel, LottieLineCap.Butt),
                            Brush = new LottieBrushModel { Color = ReadColor(item, "c") },
                            Opacity = Scalar(item, "o", 100d),
                        },
                    };
                    break;
                case "gf":
                case "gs":
                {
                    if (ty == "gf" && TryInteger(item, "t") == 2 && !IsStatic(item, "h", 0d))
                    {
                        reading.Warn(DrawingLottieWarningKind.GradientHighlightIgnored, $"{label} has a radial gradient with a highlight: drawn centred.");
                    }
                    else if (ty == "gs" && TryInteger(item, "t") == 2 && !IsStatic(item, "h", 0d))
                    {
                        reading.Warn(DrawingLottieWarningKind.GradientHighlightIgnored, $"{label} has a radial gradient with a highlight: drawn centred.");
                    }
                    var brush = new LottieBrushModel
                    {
                        IsGradient = true,
                        IsRadial = TryInteger(item, "t") == 2,
                        StartPoint = Multi(item, "s", 0d, 0d),
                        EndPoint = Multi(item, "e", 0d, 0d),
                        Stops = ReadGradientColors(item),
                    };
                    shape = new LottieShape
                    {
                        Kind = LottieShapeKind.Draw,
                        Draw = new LottieDraw
                        {
                            Stroke = ty == "gs" ? ReadStroke(item, LottieLineJoin.Round, LottieLineCap.Round) : null,
                            Brush = brush,
                            Opacity = Scalar(item, "o", 100d),
                            EvenOdd = ty == "gf" && TryInteger(item, "r") == 2,
                        },
                    };
                    break;
                }
                case "tm":
                    if (TryInteger(item, "m") == 2)
                    {
                        reading.Warn(DrawingLottieWarningKind.TrimIndividuallyApproximated, $"{label} trims its paths individually: each path is trimmed on its own.");
                    }
                    shape = new LottieShape
                    {
                        Kind = LottieShapeKind.Trim,
                        Trim = new LottieTrimModel { Start = Scalar(item, "s", 0d), End = Scalar(item, "e", 0d), Offset = Scalar(item, "o", 0d) },
                    };
                    break;
                case "tr":
                    //A group's transform (read by the group)
                    break;
                case "rp":
                    shape = new LottieShape { Kind = LottieShapeKind.Repeater, Repeater = ReadRepeater(item, label, options, reading) };
                    break;
                case "pb":
                case "mm":
                case "op":
                case "tw":
                case "rd":
                case "zz":
                {
                    string what = ty switch
                    {
                        "pb" => "pucker/bloat",
                        "mm" => "merge paths",
                        "op" => "offset path",
                        "tw" => "twist",
                        "rd" => "rounded corners",
                        _ => "zig zag",
                    };
                    reading.Warn(DrawingLottieWarningKind.ShapeModifierIgnored, $"{label} uses the shape modifier {what}: not applied; the shapes are drawn unmodified.");
                    break;
                }
                case "no":
                    break;
                default:
                    reading.Warn(DrawingLottieWarningKind.UnknownShapeRemoved, $"{label} has a shape item of the unknown type '{ty}': removed.");
                    break;
            }
            if (shape != null) { shapes.Add(shape); }
        }
        return shapes;
    }

    private static LottieShape Geometry(LottieGeometry geometry) => new LottieShape { Kind = LottieShapeKind.Geometry, Geometry = geometry };

    //A stroke's width, caps, joins, miter limit and (beyond the reference) dashes
    private static LottieStrokeModel ReadStroke(JsonElement item, LottieLineJoin defaultJoin, LottieLineCap defaultCap)
    {
        var stroke = new LottieStrokeModel
        {
            Width = Scalar(item, "w", 0d),
            Join = TryInteger(item, "lj") switch
            {
                1 => LottieLineJoin.Miter,
                2 => LottieLineJoin.Round,
                3 => LottieLineJoin.Bevel,
                _ => defaultJoin,
            },
            Cap = TryInteger(item, "lc") switch
            {
                1 => LottieLineCap.Butt,
                2 => LottieLineCap.Round,
                3 => LottieLineCap.Square,
                _ => defaultCap,
            },
        };
        if (TryNumber(item, "ml") is double miter) { stroke.MiterLimit = miter; }
        if (item.TryGetProperty("d", out JsonElement dashes) && dashes.ValueKind == JsonValueKind.Array)
        {
            var lengths = new List<LottieValue>();
            foreach (JsonElement d in dashes.EnumerateArray())
            {
                if (d.ValueKind != JsonValueKind.Object) { continue; }
                string n = StringOr(d, "n", string.Empty);
                if (n == "o")
                {
                    stroke.DashOffset = Scalar(d, "v", 0d);
                }
                else if (n == "d" || n == "g")
                {
                    lengths.Add(Scalar(d, "v", 0d));
                }
            }
            if (lengths.Count > 0) { stroke.Dashes = lengths.ToArray(); }
        }
        return stroke;
    }

    private static LottieRepeaterModel ReadRepeater(JsonElement item, string label, DrawingLottieOptions options, LottieReading reading)
    {
        JsonElement tr = item.TryGetProperty("tr", out JsonElement t) && t.ValueKind == JsonValueKind.Object ? t : default;
        LottieValue copies = Scalar(item, "c", 0d);
        double max = options.MaxRepeaterCopies;
        bool limited = false;
        if (copies.IsFixed)
        {
            if (copies.Fixed.Length > 0 && copies.Fixed[0] > max)
            {
                copies = LottieValue.FromFixed(max);
                limited = true;
            }
        }
        else
        {
            var values = new double[copies.Values.Length][];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = (double[])copies.Values[i].Clone();
                if (values[i].Length > 0 && values[i][0] > max)
                {
                    values[i][0] = max;
                    limited = true;
                }
            }
            copies = LottieValue.FromKeyframes(copies.Times, values);
        }
        if (limited)
        {
            reading.Warn(DrawingLottieWarningKind.RepeaterCopiesLimited, $"{label} has a repeater with more than {Number(max)} copies: limited to {Number(max)}.");
        }
        bool hasTransform = tr.ValueKind == JsonValueKind.Object;
        LottieValue rotation = LottieValue.FromFixed(0d);
        if (hasTransform)
        {
            if (tr.TryGetProperty("r", out JsonElement r) && r.ValueKind == JsonValueKind.Object && r.TryGetProperty("k", out _)) { rotation = ReadScalarProperty(r, 0d); }
            else if (tr.TryGetProperty("rz", out JsonElement rz) && rz.ValueKind == JsonValueKind.Object) { rotation = ReadScalarProperty(rz, 0d); }
            else if (tr.TryGetProperty("r", out JsonElement split) && split.ValueKind == JsonValueKind.Object && split.TryGetProperty("z", out JsonElement z)) { rotation = ReadScalarProperty(z, 0d); }
        }
        return new LottieRepeaterModel
        {
            Copies = copies,
            Offset = Scalar(item, "o", 0d),
            Anchor = hasTransform ? Multi(tr, "a", 0d, 0d) : LottieValue.FromFixed(0d, 0d),
            Position = hasTransform ? ReadPosition(tr, "p") : LottiePosition.Of(LottieValue.FromFixed(0d, 0d)),
            Rotation = rotation,
            Scale = hasTransform ? Multi(tr, "s", 100d, 100d) : LottieValue.FromFixed(100d, 100d),
            StartOpacity = hasTransform ? Scalar(tr, "so", 100d) : LottieValue.FromFixed(100d),
            EndOpacity = hasTransform ? Scalar(tr, "eo", 100d) : LottieValue.FromFixed(100d),
            Above = TryInteger(item, "m") == 2,
        };
    }

    //A gradient's colours ("g": count "p" and the values "k"): stops of offset, r, g, b, then an
    //  alpha merged in from the (offset, alpha) pairs that follow the colour values
    private static LottieColorStops ReadGradientColors(JsonElement item)
    {
        var stops = new LottieColorStops { Fixed = Array.Empty<LottieStopValue>() };
        if (!item.TryGetProperty("g", out JsonElement g) || g.ValueKind != JsonValueKind.Object) { return stops; }
        int count = (int)Math.Max(0, Math.Min(TryInteger(g, "p") ?? 0, 100000));
        if (!g.TryGetProperty("k", out JsonElement colors) || colors.ValueKind != JsonValueKind.Object) { return stops; }
        LottieValue value = ReadMultiProperty(colors, Array.Empty<double>());
        if (value.IsFixed)
        {
            var list = new List<LottieStopValue>();
            foreach (double[] s in ConvertStops(value.Fixed, count))
            {
                list.Add(new LottieStopValue((float)s[0], (float)s[1], (float)s[2], (float)s[3], (float)s[4]));
            }
            stops.Fixed = list.ToArray();
            return stops;
        }
        var flattened = new double[value.Values.Length][];
        for (int i = 0; i < flattened.Length; i++)
        {
            flattened[i] = ConvertStops(value.Values[i], count).SelectMany(s => s).ToArray();
        }
        return new LottieColorStops { Frames = value.Times, Values = flattened, Count = count };
    }

    //Translated from velato 0.12.0's conv_stops (import/converters.rs; Copyright 2024 the Velato
    //  Authors, Apache-2.0 OR MIT - see THIRD-PARTY-NOTICES.txt).
    //The reference's conversion of a gradient's numbers into (offset, r, g, b, alpha) stops: the
    //  alpha of each colour stop is the smallest of the alpha pairs' interpolations around it, with
    //  the reference's snapping near the ends (what its renderer draws, to look like other players)
    internal static List<double[]> ConvertStops(double[] value, int count)
    {
        var stops = new List<double[]>();
        var alphaStops = new List<(double Offset, double Alpha)>();
        for (int c = 0; c + 4 <= value.Length; c += 4)
        {
            stops.Add(new[] { value[c], value[c + 1], value[c + 2], value[c + 3], 1d });
            if (stops.Count >= count)
            {
                for (int a = count * 4; a + 2 <= value.Length; a += 2)
                {
                    alphaStops.Add((value[a], value[a + 1]));
                }
                foreach (double[] stop in stops)
                {
                    bool hasLast = false;
                    double la = 0d, lalpha = 0d;
                    foreach ((double b, double alphaB) in alphaStops)
                    {
                        if (hasLast)
                        {
                            double x = stop[0];
                            double t = la == b ? 0d : (x - la) / (b - la);
                            double interpolated = LottieTween.Tween(lalpha, alphaB, t, LottieEasing.Lerp);
                            if (x >= la && x <= b && t <= 0.25d && x <= 0.1d) { interpolated = lalpha; }
                            if (x >= la && x <= b && t >= 0.75d && x >= 0.9d) { interpolated = alphaB; }
                            stop[4] = Math.Min(stop[4], interpolated);
                        }
                        hasLast = true;
                        la = b;
                        lalpha = alphaB;
                    }
                }
                break;
            }
        }
        return stops;
    }

    //A path property ("ks" of a path, "pt" of a mask): a fixed path, or keyframes of paths
    private static LottieGeometry ReadShapeProperty(JsonElement property)
    {
        if (!property.TryGetProperty("k", out JsonElement k)) { return null; }
        if (k.ValueKind == JsonValueKind.Object)
        {
            (LottiePoint[] points, bool closed) = ReadBezier(k);
            var path = new List<LottiePathElement>();
            LottieGeometry.SplineToPath(points, closed, path);
            return new LottieGeometry { Kind = LottieGeometryKind.Fixed, FixedPath = path.ToArray() };
        }
        if (k.ValueKind != JsonValueKind.Array) { return null; }
        if (k.GetArrayLength() > 0 && k[0].ValueKind == JsonValueKind.Object && !k[0].TryGetProperty("t", out _))
        {
            //A fixed path written inside an array
            (LottiePoint[] points, bool closed) = ReadBezier(k[0]);
            var path = new List<LottiePathElement>();
            LottieGeometry.SplineToPath(points, closed, path);
            return new LottieGeometry { Kind = LottieGeometryKind.Fixed, FixedPath = path.ToArray() };
        }
        var times = new List<LottieTime>();
        var values = new List<LottieSplineKeyframe>();
        bool isClosed = false;
        JsonElement previous = default;
        bool hasPrevious = false;
        foreach (JsonElement kf in k.EnumerateArray())
        {
            if (kf.ValueKind != JsonValueKind.Object) { continue; }
            JsonElement start;
            if (FirstBezier(kf, "s", out JsonElement s))
            {
                start = s;
            }
            else if (hasPrevious && (FirstBezier(previous, "e", out JsonElement pe) || FirstBezier(previous, "s", out pe)))
            {
                start = pe;
            }
            else
            {
                continue;
            }
            (LottiePoint[] startPoints, bool startClosed) = ReadBezier(start);
            LottiePoint[] endPoints = null;
            if (FirstBezier(kf, "e", out JsonElement e))
            {
                (endPoints, bool endClosed) = ReadBezier(e);
                isClosed |= endClosed;
            }
            isClosed |= startClosed;
            times.Add(ReadTime(kf));
            values.Add(new LottieSplineKeyframe { Start = startPoints, End = endPoints });
            previous = kf;
            hasPrevious = true;
        }
        if (times.Count == 0) { return null; }
        return new LottieGeometry { Kind = LottieGeometryKind.Spline, IsClosed = isClosed, SplineTimes = times.ToArray(), SplineValues = values.ToArray() };
    }

    private static bool FirstBezier(JsonElement kf, string name, out JsonElement bezier)
    {
        bezier = default;
        if (!kf.TryGetProperty(name, out JsonElement v)) { return false; }
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 && v[0].ValueKind == JsonValueKind.Object)
        {
            bezier = v[0];
            return true;
        }
        if (v.ValueKind == JsonValueKind.Object)
        {
            bezier = v;
            return true;
        }
        return false;
    }

    //A bezier ("v" vertices, "i" / "o" tangents, "c" closed) as the reference's point triples
    private static (LottiePoint[] Points, bool Closed) ReadBezier(JsonElement bezier)
    {
        bool closed = bezier.TryGetProperty("c", out JsonElement c) && (c.ValueKind == JsonValueKind.True || (c.ValueKind == JsonValueKind.Number && c.GetDouble() != 0d));
        LottiePoint[] vertices = Points(bezier, "v");
        LottiePoint[] ins = Points(bezier, "i");
        LottiePoint[] outs = Points(bezier, "o");
        var points = new LottiePoint[vertices.Length * 3];
        for (int i = 0; i < vertices.Length; i++)
        {
            points[i * 3] = vertices[i];
            points[(i * 3) + 1] = i < ins.Length ? ins[i] : new LottiePoint(0d, 0d);
            points[(i * 3) + 2] = i < outs.Length ? outs[i] : new LottiePoint(0d, 0d);
        }
        return (points, closed);
    }

    private static LottiePoint[] Points(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement list) || list.ValueKind != JsonValueKind.Array) { return Array.Empty<LottiePoint>(); }
        var points = new List<LottiePoint>();
        foreach (JsonElement p in list.EnumerateArray())
        {
            double x = p.ValueKind == JsonValueKind.Array && p.GetArrayLength() > 0 && p[0].ValueKind == JsonValueKind.Number ? p[0].GetDouble() : 0d;
            double y = p.ValueKind == JsonValueKind.Array && p.GetArrayLength() > 1 && p[1].ValueKind == JsonValueKind.Number ? p[1].GetDouble() : 0d;
            points.Add(new LottiePoint(x, y));
        }
        return points.ToArray();
    }

    //A colour: three components from the value (its fourth is not read - alpha 1, as the reference)
    private static LottieValue ReadColor(JsonElement parent, string name)
    {
        LottieValue value = Multi(parent, name, 0d, 0d, 0d);
        if (value.IsFixed)
        {
            double[] f = value.Fixed;
            return LottieValue.FromFixed(At(f, 0), At(f, 1), At(f, 2), 1d);
        }
        var values = new double[value.Values.Length][];
        for (int i = 0; i < values.Length; i++)
        {
            double[] v = value.Values[i];
            values[i] = new[] { At(v, 0), At(v, 1), At(v, 2), 1d };
        }
        return LottieValue.FromKeyframes(value.Times, values);
    }

    private static double At(double[] values, int i) => i < values.Length ? values[i] : 0d;

    //A one-component property
    private static LottieValue Scalar(JsonElement parent, string name, double fallback)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out JsonElement property) || property.ValueKind != JsonValueKind.Object)
        {
            return LottieValue.FromFixed(fallback);
        }
        return ReadScalarProperty(property, fallback);
    }

    private static LottieValue ReadScalarProperty(JsonElement property, double fallback)
    {
        LottieValue value = ReadMultiProperty(property, new[] { fallback });
        if (value.IsFixed)
        {
            return LottieValue.FromFixed(value.Fixed.Length > 0 ? value.Fixed[0] : fallback);
        }
        return value;
    }

    //A several-component property (a point, a size, a colour, a gradient's numbers)
    private static LottieValue Multi(JsonElement parent, string name, params double[] fallback)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out JsonElement property) || property.ValueKind != JsonValueKind.Object)
        {
            return LottieValue.FromFixed(fallback);
        }
        return ReadMultiProperty(property, fallback);
    }

    //An animatable property's "k": a number, an array of numbers, or keyframes ({"t", "s", "e",
    //  "h", "i", "o"}). Old-format keyframes without "s" take the previous keyframe's "e" (or "s");
    //  a keyframe with an empty value and nothing before it is dropped
    private static LottieValue ReadMultiProperty(JsonElement property, double[] fallback)
    {
        if (!property.TryGetProperty("k", out JsonElement k)) { return LottieValue.FromFixed(fallback); }
        if (k.ValueKind == JsonValueKind.Number) { return LottieValue.FromFixed(k.GetDouble()); }
        if (k.ValueKind != JsonValueKind.Array) { return LottieValue.FromFixed(fallback); }
        bool keyframed = k.GetArrayLength() > 0 && k[0].ValueKind == JsonValueKind.Object && k[0].TryGetProperty("t", out _);
        if (!keyframed) { return LottieValue.FromFixed(Numbers(k)); }
        var times = new List<LottieTime>();
        var values = new List<double[]>();
        double[] previousEnd = null;
        double[] previousStart = null;
        foreach (JsonElement kf in k.EnumerateArray())
        {
            if (kf.ValueKind != JsonValueKind.Object) { continue; }
            double[] s = kf.TryGetProperty("s", out JsonElement sJson) ? Numbers(sJson) : null;
            double[] e = kf.TryGetProperty("e", out JsonElement eJson) ? Numbers(eJson) : null;
            if (s == null || s.Length == 0)
            {
                double[] completed = previousEnd != null && previousEnd.Length > 0 ? previousEnd : previousStart;
                if (completed == null || completed.Length == 0)
                {
                    continue;
                }
                s = completed;
            }
            times.Add(ReadTime(kf));
            values.Add(s);
            previousEnd = e;
            previousStart = s;
        }
        if (times.Count == 0) { return LottieValue.FromKeyframes(Array.Empty<LottieTime>(), Array.Empty<double[]>()); }
        return LottieValue.FromKeyframes(times.ToArray(), values.ToArray());
    }

    private static double[] Numbers(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Number) { return new[] { v.GetDouble() }; }
        if (v.ValueKind != JsonValueKind.Array) { return Array.Empty<double>(); }
        var list = new List<double>(v.GetArrayLength());
        foreach (JsonElement n in v.EnumerateArray())
        {
            if (n.ValueKind == JsonValueKind.Number) { list.Add(n.GetDouble()); }
        }
        return list.ToArray();
    }

    //A keyframe's time, hold flag and easing handles (the first of per-dimension handles)
    private static LottieTime ReadTime(JsonElement kf)
    {
        double t = NumberOr(kf, "t", 0d);
        bool hold = kf.TryGetProperty("h", out JsonElement h) && (h.ValueKind == JsonValueKind.True || (h.ValueKind == JsonValueKind.Number && h.GetDouble() != 0d));
        bool hasIn = Handle(kf, "i", 1d, out double ix, out double iy);
        bool hasOut = Handle(kf, "o", 0d, out double ox, out double oy);
        return new LottieTime(t, hasIn, ix, iy, hasOut, ox, oy, hold);
    }

    private static bool Handle(JsonElement kf, string name, double emptyValue, out double x, out double y)
    {
        x = y = emptyValue;
        if (!kf.TryGetProperty(name, out JsonElement handle) || handle.ValueKind != JsonValueKind.Object) { return false; }
        if (!handle.TryGetProperty("x", out JsonElement hx) || !handle.TryGetProperty("y", out JsonElement hy)) { return false; }
        x = FirstNumber(hx, emptyValue);
        y = FirstNumber(hy, emptyValue);
        return true;
    }

    private static double FirstNumber(JsonElement v, double emptyValue)
    {
        if (v.ValueKind == JsonValueKind.Number) { return v.GetDouble(); }
        if (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 && v[0].ValueKind == JsonValueKind.Number) { return v[0].GetDouble(); }
        return emptyValue;
    }

    //Walks a layer's properties for what is reported wherever it appears: expressions, easing
    //  that differs per dimension, curved motion paths (spatial tangents)
    private static void CheckProperties(JsonElement json, string only, string label, LottieReading reading)
    {
        if (only != null)
        {
            if (json.TryGetProperty(only, out JsonElement part)) { Walk(part, label, reading); }
            return;
        }
        Walk(json, label, reading);
    }

    private static void Walk(JsonElement v, string label, LottieReading reading)
    {
        switch (v.ValueKind)
        {
            case JsonValueKind.Object:
            {
                if (v.TryGetProperty("x", out JsonElement x) && x.ValueKind == JsonValueKind.String && v.TryGetProperty("k", out _))
                {
                    reading.Warn(DrawingLottieWarningKind.ExpressionIgnored, $"{label} has expressions: their keyframes or values are used instead.");
                }
                bool keyframes = v.TryGetProperty("k", out JsonElement k) && k.ValueKind == JsonValueKind.Array && k.GetArrayLength() > 0
                    && k[0].ValueKind == JsonValueKind.Object && k[0].TryGetProperty("t", out _);
                foreach (JsonProperty p in v.EnumerateObject())
                {
                    if (keyframes && p.NameEquals("k"))
                    {
                        CheckKeyframes(p.Value, label, reading);
                        continue;
                    }
                    Walk(p.Value, label, reading);
                }
                break;
            }
            case JsonValueKind.Array:
                foreach (JsonElement item in v.EnumerateArray()) { Walk(item, label, reading); }
                break;
        }
    }

    private static void CheckKeyframes(JsonElement frames, string label, LottieReading reading)
    {
        foreach (JsonElement kf in frames.EnumerateArray())
        {
            if (kf.ValueKind != JsonValueKind.Object) { continue; }
            foreach (string handle in new[] { "i", "o" })
            {
                if (!kf.TryGetProperty(handle, out JsonElement h) || h.ValueKind != JsonValueKind.Object) { continue; }
                foreach (string axis in new[] { "x", "y" })
                {
                    if (h.TryGetProperty(axis, out JsonElement a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 1)
                    {
                        JsonElement first = a[0];
                        foreach (JsonElement c in a.EnumerateArray())
                        {
                            if (c.ValueKind != first.ValueKind || (c.ValueKind == JsonValueKind.Number && c.GetDouble() != first.GetDouble()))
                            {
                                reading.Warn(DrawingLottieWarningKind.EasingApproximated, $"{label} eases the dimensions of a property with different curves: the first curve is used for all.");
                                break;
                            }
                        }
                    }
                }
            }
            if (Tangent(kf, "ti") || Tangent(kf, "to"))
            {
                reading.Warn(DrawingLottieWarningKind.MotionPathApproximated, $"{label} moves along a curved motion path: it moves in straight lines between its keyframes.");
            }
        }
    }

    private static bool Tangent(JsonElement kf, string name)
    {
        if (!kf.TryGetProperty(name, out JsonElement t) || t.ValueKind != JsonValueKind.Array) { return false; }
        foreach (JsonElement c in t.EnumerateArray())
        {
            if (c.ValueKind == JsonValueKind.Number && c.GetDouble() != 0d) { return true; }
        }
        return false;
    }

    private static double RequiredNumber(JsonElement root, string name, string what)
    {
        if (root.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number) { return v.GetDouble(); }
        throw new FormatException($"The Lottie document has no number \"{name}\" ({what}): it is not a Lottie animation, or it is damaged.");
    }

    private static double NumberOr(JsonElement parent, string name, double fallback)
        => parent.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : fallback;

    private static double? TryNumber(JsonElement parent, string name)
        => parent.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    //A whole number written as an integer or as a float ("4" or "4.0"); null otherwise
    private static long? TryInteger(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement v)) { return null; }
        if (v.ValueKind == JsonValueKind.True) { return 1; }
        if (v.ValueKind == JsonValueKind.False) { return 0; }
        if (v.ValueKind != JsonValueKind.Number) { return null; }
        double d = v.GetDouble();
        if (d != Math.Floor(d) || Math.Abs(d) >= 9.0e15) { return null; }
        return (long)d;
    }

    private static string StringOr(JsonElement parent, string name, string fallback)
        => parent.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : fallback;

    private static bool Bool(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out JsonElement v)) { return false; }
        return v.ValueKind == JsonValueKind.True || (v.ValueKind == JsonValueKind.Number && v.GetDouble() != 0d);
    }

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);
}
