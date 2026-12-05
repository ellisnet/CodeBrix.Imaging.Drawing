using System;
using System.Linq;
using System.Threading.Tasks;
using CodeBrix.Imaging.PixelFormats;
using CodeBrix.SvgParse;
using SilverAssertions;
using Xunit;
using ReferenceGuard = CodeBrix.Imaging.Drawing.NoSkia.Svg.SvgSceneReferenceGuard;
using PaintingService = CodeBrix.Imaging.Drawing.NoSkia.Svg.SvgScenePaintingService;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Documents whose resources refer to themselves - a pattern filled with itself, a pattern href
/// loop, markers that mark each other through different marker properties, a gradient whose href
/// names itself or closes a loop - load and render in both packages and draw what SVG says: the
/// cyclic reference is invalid (a pattern paint falls back to its fallback colour, else none; the
/// inner marker is not drawn; a gradient ignores the cyclic link and keeps the first value of each
/// attribute and the first stops along its chain).
/// <para>
/// A stack overflow ends the test process and cannot be caught, so nothing recursive is rendered
/// until a precondition shows that the protection is in place: the scene compiler's reference guard
/// refuses re-entry and has a low nesting limit, and the gradient chain walk detects the cycle and
/// hands out an href-free copy. A regression there fails an assertion instead of killing the run.
/// Every render also runs under a time limit: a regression that the stack-headroom backstop
/// still catches can take very long instead of crashing, and a pattern href loop would loop rather
/// than recurse. Linked into both suites.
/// </para>
/// </summary>
public class DrawingSvgReferenceCycleTests
{
    private static readonly TimeSpan RenderLimit = TimeSpan.FromSeconds(30);

    private static string Document(string defs, string body)
        => $@"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""100"" height=""100"" viewBox=""0 0 100 100"">
  <defs>{defs}</defs>
  {body}
</svg>";

    //The guard that stops pattern and marker cycles must refuse re-entry and stop nesting early -
    //  checked before any cyclic pattern or marker document is compiled
    private static void RequireReferenceGuard()
    {
        var resource = new SvgGroup();
        ReferenceGuard.TryEnter(resource).Should().BeTrue();
        try
        {
            ReferenceGuard.TryEnter(resource).Should().BeFalse("a resource already being compiled must be refused");
        }
        finally
        {
            ReferenceGuard.Exit(resource);
        }
        ReferenceGuard.MaxNestingDepth.Should().BeLessThanOrEqualTo(64);
    }

    //The gradient chain walk must detect the cycle and give an href-free copy - checked before a
    //  cyclic gradient document is rendered (CodeBrix.SvgParse's gradient getters recurse on a cycle)
    private static void RequireAcyclicGradient(string markup, string gradientId)
    {
        SvgDocument document = SvgDocument.FromSvg<SvgDocument>(markup);
        var gradient = (SvgGradientServer)document.GetElementById(gradientId);
        SvgVisualElement user = document.Descendants().OfType<SvgRectangle>().First();
        PaintingService.GetGradientChain(gradient, user, out _).Should().BeTrue("the href chain closes a cycle");
        SvgGradientServer copy = PaintingService.GetAcyclicGradient(gradient, user);
        ReferenceEquals(copy, gradient).Should().BeFalse();
        copy.ContainsAttribute("href").Should().BeFalse();
    }

    //Runs a render under the time limit (the work goes on in the background if it is exceeded,
    //  but the test fails instead of hanging the run)
    private static Task<Image<Rgba32>> Limited(Func<Image<Rgba32>> render)
        => Task.Run(render, TestContext.Current.CancellationToken).WaitAsync(RenderLimit, TestContext.Current.CancellationToken);

    private static Image<Rgba32> Render(string markup)
    {
        using var svg = new DrawingSvg();
        svg.FromSvg(markup).Should().BeTrue();
        return Image.Load<Rgba32>(svg.RasterizeToPng(1f));
    }

    //Also through a session, the way an application draws a document
    private static Image<Rgba32> RenderInSession(string markup)
    {
        var svg = new DrawingSvg();
        svg.FromSvg(markup).Should().BeTrue();
        var size = new Size(100, 100);
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = size, LayerOpacity = 255 });
        session.AddLayer("Svg", Color.Transparent);
        session.DrawSvg(svg, new RectangleF(0, 0, 100, 100));
        return Image.Load<Rgba32>(session.ExportPng(size, includeBackground: false));
    }

    [Fact]
    public async Task A_pattern_whose_content_is_filled_with_the_same_pattern_draws_its_other_content_and_no_inner_paint()
    {
        //Arrange - a red square and a square painted with the pattern itself in every tile
        RequireReferenceGuard();
        string markup = Document(
            @"<pattern id=""p"" width=""20"" height=""20"" patternUnits=""userSpaceOnUse"">
                <rect width=""10"" height=""10"" fill=""#ff0000""/>
                <rect x=""10"" y=""10"" width=""10"" height=""10"" fill=""url(#p)""/>
              </pattern>",
            @"<rect width=""100"" height=""100"" fill=""url(#p)""/>");

        //Act
        using Image<Rgba32> image = await Limited(() => Render(markup));
        using Image<Rgba32> session = await Limited(() => RenderInSession(markup));

        //Assert - the cyclic paint is none: only the red squares
        foreach (Image<Rgba32> drawn in new[] { image, session })
        {
            drawn[5, 5].Should().Be(new Rgba32(255, 0, 0, 255));
            drawn[45, 25].Should().Be(new Rgba32(255, 0, 0, 255));
            drawn[15, 15].A.Should().Be(0);
            drawn[55, 35].A.Should().Be(0);
        }
    }

    [Fact]
    public async Task A_cyclic_pattern_paint_falls_back_to_its_fallback_colour()
    {
        //Arrange
        RequireReferenceGuard();
        string markup = Document(
            @"<pattern id=""p"" width=""20"" height=""20"" patternUnits=""userSpaceOnUse"">
                <rect width=""10"" height=""10"" fill=""#ff0000""/>
                <rect x=""10"" y=""10"" width=""10"" height=""10"" fill=""url(#p) #00ff00""/>
              </pattern>",
            @"<rect width=""100"" height=""100"" fill=""url(#p)""/>");

        //Act
        using Image<Rgba32> image = await Limited(() => Render(markup));

        //Assert
        image[5, 5].Should().Be(new Rgba32(255, 0, 0, 255));
        image[15, 15].Should().Be(new Rgba32(0, 255, 0, 255));
    }

    [Fact]
    public async Task Two_patterns_that_fill_each_other_draw_without_recursing()
    {
        //Arrange - A holds a square painted with B, B a square painted with A
        RequireReferenceGuard();
        string markup = Document(
            @"<pattern id=""a"" width=""20"" height=""20"" patternUnits=""userSpaceOnUse"">
                <rect width=""10"" height=""10"" fill=""#0000ff""/>
                <rect x=""10"" y=""10"" width=""10"" height=""10"" fill=""url(#b)""/>
              </pattern>
              <pattern id=""b"" width=""20"" height=""20"" patternUnits=""userSpaceOnUse"">
                <rect width=""20"" height=""20"" fill=""url(#a)""/>
              </pattern>",
            @"<rect width=""100"" height=""100"" fill=""url(#a)""/>");

        //Act
        using Image<Rgba32> image = await Limited(() => Render(markup));

        //Assert - A's own square is drawn in every tile
        image[5, 5].Should().Be(new Rgba32(0, 0, 255, 255));
        image[65, 45].Should().Be(new Rgba32(0, 0, 255, 255));
    }

    [Fact]
    public async Task A_pattern_href_loop_ends_at_the_repeat_and_draws_the_content_of_its_chain()
    {
        //Arrange - A -> B -> C -> B; only C has content
        string markup = Document(
            @"<pattern id=""a"" xlink:href=""#b""/>
              <pattern id=""b"" xlink:href=""#c""/>
              <pattern id=""c"" xlink:href=""#b"" width=""20"" height=""20"" patternUnits=""userSpaceOnUse"">
                <rect width=""10"" height=""20"" fill=""#ff8000""/>
              </pattern>",
            @"<rect width=""100"" height=""100"" fill=""url(#a)""/>");

        //Act
        Image<Rgba32> image = await Limited(() => Render(markup));

        //Assert
        using (image)
        {
            image[5, 50].Should().Be(new Rgba32(255, 128, 0, 255));
            image[15, 50].A.Should().Be(0);
        }
    }

    [Fact]
    public async Task Markers_that_mark_each_other_through_different_properties_stop_where_the_cycle_closes()
    {
        //Arrange - m1's content carries m2 at its end, m2's content carries m1 at its start
        RequireReferenceGuard();
        string markup = Document(
            @"<marker id=""m1"" markerWidth=""20"" markerHeight=""20"" refX=""0"" refY=""10"" markerUnits=""userSpaceOnUse"">
                <path d=""M0 10 L10 10"" stroke=""#ff0000"" stroke-width=""6"" marker-end=""url(#m2)""/>
              </marker>
              <marker id=""m2"" markerWidth=""20"" markerHeight=""20"" refX=""10"" refY=""0"" markerUnits=""userSpaceOnUse"">
                <path d=""M10 0 L10 10"" stroke=""#0000ff"" stroke-width=""6"" marker-start=""url(#m1)""/>
              </marker>",
            @"<path d=""M20 50 L80 50"" stroke=""#000000"" stroke-width=""2"" marker-start=""url(#m1)""/>");

        //Act
        using Image<Rgba32> image = await Limited(() => Render(markup));
        using Image<Rgba32> session = await Limited(() => RenderInSession(markup));

        //Assert - the line, m1 at its start and m2 at m1's end are drawn; the m1 inside m2 that
        //  would close the cycle (red from x 30 to 40) is not
        foreach (Image<Rgba32> drawn in new[] { image, session })
        {
            drawn[60, 50].Should().Be(new Rgba32(0, 0, 0, 255));
            drawn[25, 48].Should().Be(new Rgba32(255, 0, 0, 255));
            drawn[28, 56].Should().Be(new Rgba32(0, 0, 255, 255));
            drawn[35, 47].A.Should().Be(0);
        }
    }

    [Fact]
    public async Task A_gradient_whose_href_names_itself_draws_with_its_own_stops()
    {
        //Arrange
        string markup = Document(
            @"<linearGradient id=""g"" xlink:href=""#g"" x1=""0"" y1=""0"" x2=""1"" y2=""0"">
                <stop offset=""0"" stop-color=""#ff0000""/>
                <stop offset=""1"" stop-color=""#0000ff""/>
              </linearGradient>",
            @"<rect width=""100"" height=""100"" fill=""url(#g)""/>");
        RequireAcyclicGradient(markup, "g");

        //Act
        using Image<Rgba32> image = await Limited(() => Render(markup));
        using Image<Rgba32> session = await Limited(() => RenderInSession(markup));

        //Assert - red on the left, blue on the right
        foreach (Image<Rgba32> drawn in new[] { image, session })
        {
            drawn[1, 50].R.Should().BeGreaterThan(240);
            drawn[1, 50].B.Should().BeLessThan(15);
            drawn[98, 50].B.Should().BeGreaterThan(240);
            drawn[98, 50].R.Should().BeLessThan(15);
        }
    }

    [Fact]
    public async Task Two_gradients_whose_hrefs_name_each_other_take_the_first_stops_along_the_chain()
    {
        //Arrange - A has no stops and names B; B has the stops and names A
        string markup = Document(
            @"<radialGradient id=""a"" xlink:href=""#b""/>
              <radialGradient id=""b"" xlink:href=""#a"" cx=""0.5"" cy=""0.5"" r=""0.5"">
                <stop offset=""0"" stop-color=""#00ff00""/>
                <stop offset=""1"" stop-color=""#ffff00""/>
              </radialGradient>",
            @"<rect width=""100"" height=""100"" fill=""url(#a)""/>");
        RequireAcyclicGradient(markup, "a");

        //Act
        using Image<Rgba32> image = await Limited(() => Render(markup));

        //Assert - green in the middle, yellow at the rim
        image[50, 50].G.Should().BeGreaterThan(240);
        image[50, 50].R.Should().BeLessThan(20);
        image[50, 1].R.Should().BeGreaterThan(230);
        image[50, 1].G.Should().BeGreaterThan(230);
    }
}
