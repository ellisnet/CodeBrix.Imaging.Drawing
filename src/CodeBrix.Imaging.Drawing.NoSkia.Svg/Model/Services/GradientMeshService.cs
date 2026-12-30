// Copyright (c) Wiesław Šoltés. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for details.
using System.Collections.Generic;
using System.Linq;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;

using CodeBrix.SvgParse;
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services; //Was previously: namespace Svg.Model.Services;

// <summary>
// Provides conversion helpers for <see cref="GradientMesh"/> instances.
// </summary>
internal static class GradientMeshService
{
    // <summary>
    // Makes a linear gradient from the first point of the mesh to the last one, in their two colors. It is no mesh:
    // the points between them are not used, because a list of points does not say which of them make a patch.
    // </summary>
    // <param name="mesh">The points.</param>
    // <returns>The shader, or <c>null</c> for less than two points.</returns>
    public static SKShader ToShader(GradientMesh mesh)
    {
        if (mesh.Points.Count < 2)
            return null;

        var first = mesh.Points.First();
        var last = mesh.Points.Last();
        return SKShader.CreateLinearGradient(
            first.Position,
            last.Position,
            new[] { (SKColorF)first.Color, (SKColorF)last.Color },
            SKColorSpace.Srgb,
            new[] { 0f, 1f },
            SKShaderTileMode.Clamp);
    }
}
