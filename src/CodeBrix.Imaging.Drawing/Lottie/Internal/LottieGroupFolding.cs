using System;
using System.Collections.Generic;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//Folding of one-draw groups, a data-level simplification of the evaluation's output: every faded
//  repeater copy comes in a group of its own (as do a matte and a top-level blend mode). A NORMAL
//  group holding exactly ONE draw composites the same as that draw with the group's alpha
//  multiplied into it - a single fill or stroke never covers a pixel twice - so it is replaced by
//  the draw, its area kept as a clip only when the draw could reach outside it. Empty groups and
//  clips are removed (but not an empty matte group: SourceIn and SourceOut clear what is below
//  them); a normal group of alpha 0 holding one draw is removed with it. Groups of any other blend
//  mode are kept as they are
internal static class LottieGroupFolding
{
    public static (List<LottieDrawCommand> Commands, int Folded) Fold(List<LottieDrawCommand> commands)
    {
        var output = new List<LottieDrawCommand>(commands.Count);
        var open = new List<int>();
        int folded = 0;
        foreach (LottieDrawCommand command in commands)
        {
            switch (command.Kind)
            {
                case LottieDrawCommandKind.PushGroup:
                case LottieDrawCommandKind.PushClip:
                    open.Add(output.Count);
                    output.Add(command);
                    break;
                case LottieDrawCommandKind.Pop:
                {
                    if (open.Count == 0)
                    {
                        output.Add(command);
                        break;
                    }
                    int start = open[open.Count - 1];
                    open.RemoveAt(open.Count - 1);
                    int content = output.Count - start - 1;
                    bool clears = output[start] is LottieGroupCommand g
                        && (g.BlendMode == LottieBlendMode.SourceIn || g.BlendMode == LottieBlendMode.SourceOut);
                    if (content == 0 && !clears)
                    {
                        output.RemoveRange(start, output.Count - start);
                        break;
                    }
                    bool foldable = output[start] is LottieGroupCommand normal && normal.BlendMode == LottieBlendMode.Normal
                        && content == 1 && output[start + 1].IsDraw;
                    if (!foldable)
                    {
                        output.Add(command);
                        break;
                    }
                    LottieDrawCommand draw = output[output.Count - 1];
                    var group = (LottieGroupCommand)output[start];
                    output.RemoveRange(start, 2);
                    folded++;
                    if (group.Alpha <= 0f) { break; }
                    draw = WithAlpha(draw, group.Alpha);
                    if (Inside(draw, group))
                    {
                        output.Add(draw);
                    }
                    else
                    {
                        output.Add(new LottieClipCommand(group.AreaData, group.TransformData));
                        output.Add(draw);
                        output.Add(LottiePopCommand.Instance);
                    }
                    break;
                }
                default:
                    output.Add(command);
                    break;
            }
        }
        return (output, folded);
    }

    private static LottieDrawCommand WithAlpha(LottieDrawCommand draw, float alpha) => draw switch
    {
        LottieFillCommand fill => fill.WithOpacity(fill.Opacity * alpha),
        LottieStrokeCommand stroke => stroke.WithOpacity(stroke.Stroke.Opacity * alpha),
        LottieImageCommand image => image.WithOpacity(image.Opacity * alpha),
        _ => draw,
    };

    //True when the draw cannot reach outside the group's area (a rectangle under a transform that
    //  keeps it axis-aligned)
    private static bool Inside(LottieDrawCommand draw, LottieGroupCommand group)
    {
        if (!group.AreaData.HasRect) { return false; }
        LottieAffine t = group.TransformData;
        if (t.B != 0d || t.C != 0d) { return false; }
        LottieRect area = t.TransformRectBounds(group.AreaData.Rect);
        LottieRect bounds;
        switch (draw)
        {
            case LottieFillCommand fill:
                bounds = fill.TransformData.TransformRectBounds(LottiePathMath.ControlBounds(fill.Elements));
                break;
            case LottieStrokeCommand stroke:
            {
                double reach = stroke.Stroke.Reach;
                bounds = stroke.TransformData.TransformRectBounds(LottiePathMath.ControlBounds(stroke.Elements).Inflate(reach, reach));
                break;
            }
            case LottieImageCommand image when image.Size is SizeF s:
                bounds = image.TransformData.TransformRectBounds(new LottieRect(0d, 0d, s.Width, s.Height));
                break;
            default:
                return false;
        }
        return bounds.X0 >= area.X0 && bounds.Y0 >= area.Y0 && bounds.X1 <= area.X1 && bounds.Y1 <= area.Y1;
    }
}
