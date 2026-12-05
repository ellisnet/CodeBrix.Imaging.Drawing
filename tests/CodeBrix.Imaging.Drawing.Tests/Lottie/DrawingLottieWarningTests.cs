using System.Collections.Generic;
using System.Linq;
using CodeBrix.Imaging.Drawing.Lottie;
using SilverAssertions;
using Xunit;
using static CodeBrix.Imaging.Drawing.Tests.Lottie.LottieTestSupport;

namespace CodeBrix.Imaging.Drawing.Tests.Lottie;

/// <summary>
/// One small document per approximated and not-drawn category: each reports exactly its own
/// warning kind (and still loads and draws); the feature documents, which use only what is drawn
/// as written, report nothing.
/// </summary>
public class DrawingLottieWarningTests
{
    private const string Box = "{\"ty\":\"rc\",\"p\":{\"a\":0,\"k\":[50,50]},\"s\":{\"a\":0,\"k\":[40,40]},\"r\":{\"a\":0,\"k\":0}}";
    private const string Paint = "{\"ty\":\"fl\",\"c\":{\"a\":0,\"k\":[1,0,0,1]},\"o\":{\"a\":0,\"k\":100},\"r\":1}";
    private const string Transform = "\"ks\":{\"a\":{\"a\":0,\"k\":[0,0]},\"p\":{\"a\":0,\"k\":[0,0]},\"s\":{\"a\":0,\"k\":[100,100]},\"r\":{\"a\":0,\"k\":0},\"o\":{\"a\":0,\"k\":100}}";

    private static string ShapeLayer(int index, string extra = "", string shapes = Box + "," + Paint, string transform = Transform)
        => "{\"ty\":4,\"ind\":" + index + ",\"nm\":\"layer " + index + "\",\"ip\":0,\"op\":30,\"st\":0," + transform + extra + ",\"shapes\":[" + shapes + "]}";

    private static string Document(string layers, string assets = "")
        => "{\"v\":\"5.7.0\",\"fr\":30,\"ip\":0,\"op\":30,\"w\":100,\"h\":100,\"assets\":[" + assets + "],\"layers\":[" + layers + "]}";

    /// <summary>Each category's document, as xUnit theory data: the kind and the JSON.</summary>
    public static IEnumerable<object[]> Categories()
    {
        yield return new object[] { DrawingLottieWarningKind.TextLayerNotDrawn, Document("{\"ty\":5,\"ind\":1,\"nm\":\"title\",\"ip\":0,\"op\":30,\"st\":0," + Transform + ",\"t\":{}}," + ShapeLayer(2, ",\"parent\":1")) };
        yield return new object[] { DrawingLottieWarningKind.LayerTypeNotDrawn, Document("{\"ty\":13,\"ind\":1,\"nm\":\"camera\",\"ip\":0,\"op\":30,\"st\":0," + Transform + "}," + ShapeLayer(2)) };
        yield return new object[] { DrawingLottieWarningKind.ImageNeedsPixels, Document("{\"ty\":2,\"ind\":1,\"nm\":\"photo\",\"refId\":\"img\",\"ip\":0,\"op\":30,\"st\":0," + Transform + "}",
            "{\"id\":\"img\",\"w\":10,\"h\":10,\"u\":\"\",\"p\":\"photo.png\",\"e\":0}") };
        yield return new object[] { DrawingLottieWarningKind.BlendModeIgnored, Document(ShapeLayer(1, ",\"bm\":17")) };
        yield return new object[] { DrawingLottieWarningKind.LumaMatteApproximated, Document(ShapeLayer(1, ",\"td\":1") + "," + ShapeLayer(2, ",\"tt\":3")) };
        yield return new object[] { DrawingLottieWarningKind.MaskApproximated, Document(ShapeLayer(1,
            ",\"masksProperties\":[{\"mode\":\"s\",\"pt\":{\"a\":0,\"k\":{\"c\":true,\"v\":[[0,0],[50,0],[50,50]],\"i\":[[0,0],[0,0],[0,0]],\"o\":[[0,0],[0,0],[0,0]]}}}]")) };
        yield return new object[] { DrawingLottieWarningKind.GradientHighlightIgnored, Document(ShapeLayer(1, "", Box + ",{\"ty\":\"gf\",\"t\":2,\"s\":{\"a\":0,\"k\":[50,50]},\"e\":{\"a\":0,\"k\":[70,50]},\"h\":{\"a\":0,\"k\":40},\"a\":{\"a\":0,\"k\":30},\"o\":{\"a\":0,\"k\":100},\"r\":1,\"g\":{\"p\":2,\"k\":{\"a\":0,\"k\":[0,1,1,1,1,0,0,0]}}}")) };
        yield return new object[] { DrawingLottieWarningKind.ShapeModifierIgnored, Document(ShapeLayer(1, "", Box + ",{\"ty\":\"rd\",\"r\":{\"a\":0,\"k\":5}}," + Paint)) };
        yield return new object[] { DrawingLottieWarningKind.UnknownShapeRemoved, Document(ShapeLayer(1, "", Box + ",{\"ty\":\"qq\"}," + Paint)) };
        yield return new object[] { DrawingLottieWarningKind.TrimIndividuallyApproximated, Document(ShapeLayer(1, "", Box + ",{\"ty\":\"tm\",\"s\":{\"a\":0,\"k\":0},\"e\":{\"a\":0,\"k\":50},\"o\":{\"a\":0,\"k\":0},\"m\":2}," + Paint)) };
        yield return new object[] { DrawingLottieWarningKind.ExpressionIgnored, Document(ShapeLayer(1, "", Box + ",{\"ty\":\"fl\",\"c\":{\"a\":0,\"k\":[1,0,0,1]},\"o\":{\"a\":0,\"k\":100,\"x\":\"loopOut()\"},\"r\":1}")) };
        yield return new object[] { DrawingLottieWarningKind.EffectIgnored, Document(ShapeLayer(1, ",\"ef\":[{\"ty\":29,\"nm\":\"Blur\"}]")) };
        yield return new object[] { DrawingLottieWarningKind.LayerStyleIgnored, Document(ShapeLayer(1, ",\"sy\":[{\"ty\":1,\"nm\":\"Shadow\"}]")) };
        yield return new object[] { DrawingLottieWarningKind.TimeRemapIgnored, Document("{\"ty\":0,\"ind\":1,\"nm\":\"pre\",\"refId\":\"pre\",\"w\":100,\"h\":100,\"ip\":0,\"op\":30,\"st\":0,\"tm\":{\"a\":0,\"k\":0.5}," + Transform + "}",
            "{\"id\":\"pre\",\"layers\":[" + ShapeLayer(1) + "]}") };
        yield return new object[] { DrawingLottieWarningKind.MotionPathApproximated, Document(ShapeLayer(1, "", Box + "," + Paint,
            "\"ks\":{\"p\":{\"a\":1,\"k\":[{\"t\":0,\"s\":[0,0],\"to\":[10,0],\"ti\":[-10,0]},{\"t\":30,\"s\":[40,40]}]},\"r\":{\"a\":0,\"k\":0}}")) };
        yield return new object[] { DrawingLottieWarningKind.AutoOrientIgnored, Document(ShapeLayer(1, ",\"ao\":1")) };
        yield return new object[] { DrawingLottieWarningKind.ThreeDimensionalIgnored, Document(ShapeLayer(1, ",\"ddd\":1")) };
        yield return new object[] { DrawingLottieWarningKind.MotionBlurIgnored, Document(ShapeLayer(1, ",\"mb\":true")) };
        yield return new object[] { DrawingLottieWarningKind.EasingApproximated, Document(ShapeLayer(1, "", Box + "," + Paint,
            "\"ks\":{\"p\":{\"a\":1,\"k\":[{\"t\":0,\"s\":[0,0],\"o\":{\"x\":[0.1,0.6],\"y\":[0,0]},\"i\":{\"x\":[0.9,0.4],\"y\":[1,1]}},{\"t\":30,\"s\":[40,40]}]},\"r\":{\"a\":0,\"k\":0}}")) };
        yield return new object[] { DrawingLottieWarningKind.RepeaterCopiesLimited, Document(ShapeLayer(1, "", Box + "," + Paint + ",{\"ty\":\"rp\",\"c\":{\"a\":0,\"k\":5000},\"o\":{\"a\":0,\"k\":0},\"m\":1,\"tr\":{\"ty\":\"tr\",\"p\":{\"a\":0,\"k\":[1,0]}}}")) };
    }

    [Theory]
    [MemberData(nameof(Categories))]
    public void Each_category_reports_exactly_its_own_warning_and_still_draws(DrawingLottieWarningKind kind, string json)
    {
        //Act
        DrawingLottie lottie = DrawingLottie.FromJson(json);
        LottieDrawList list = List(lottie, 10d);

        //Assert
        lottie.Warnings.Select(w => w.Kind).Distinct().Should().Equal(new[] { kind });
        list.Commands.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("features-transforms")]
    [InlineData("features-shapes")]
    [InlineData("features-gradients")]
    [InlineData("features-trim-repeater")]
    [InlineData("features-masks-mattes")]
    [InlineData("basics")]
    [InlineData("repeater")]
    public void A_document_with_nothing_unsupported_reports_nothing(string name)
    {
        //Act
        DrawingLottie lottie = Load(name);

        //Assert
        lottie.Warnings.Should().BeEmpty();
        List(lottie, 12d).Unsupported.Should().Be(0);
    }

    [Fact]
    public void A_document_whose_image_the_application_supplies_reports_only_that()
    {
        //Act
        DrawingLottie lottie = Load("features-keyframes-image");

        //Assert
        lottie.Warnings.Select(w => w.Kind).Should().Equal(new[] { DrawingLottieWarningKind.ImageNeedsPixels });
        lottie.Markers.Select(m => m.Name).Should().Equal(new[] { "start", "middle", "end" });
    }
}
