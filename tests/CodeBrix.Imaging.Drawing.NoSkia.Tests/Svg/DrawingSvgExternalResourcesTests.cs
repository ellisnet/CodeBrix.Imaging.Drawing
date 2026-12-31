using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers what a document links to outside itself: <see cref="DrawingSvg.EnableExternalResources"/>,
/// also where a document is compiled a second time (the opted-in additions, animation frames). Every
/// request goes to a server inside the test; no request leaves the machine.
/// </summary>
public sealed class DrawingSvgExternalResourcesTests : IDisposable
{
    private const string OtherDocument = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100""><rect id=""r"" width=""100"" height=""100"" fill=""#008000""/></svg>";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CodeBrix.Imaging.Drawing.Tests-" + Guid.NewGuid().ToString("N"));

    public DrawingSvgExternalResourcesTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void External_resources_are_enabled_by_default()
    {
        //Arrange + Act
        using var svg = new DrawingSvg();

        //Assert
        svg.EnableExternalResources.Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_web_picture_is_drawn_when_enabled_and_not_requested_when_disabled(bool enabled)
    {
        //Arrange
        using var server = new Server();

        //Act
        bool isGreen = IsGreen(svg => svg.FromSvg(Document(Picture(server.Address + "other.svg"))), enabled);

        //Assert
        isGreen.Should().Be(enabled);
        server.Requests.Should().Equal(enabled ? new[] { "/other.svg" } : Array.Empty<string>());
    }

    [Theory]
    [InlineData(@"<image width=""100"" height=""100"" xlink:href=""other.svg""/>", true)]
    [InlineData(@"<image width=""100"" height=""100"" xlink:href=""other.svg""/>", false)]
    [InlineData(@"<use xlink:href=""other.svg#r""/>", true)]
    [InlineData(@"<use xlink:href=""other.svg#r""/>", false)]
    [InlineData(@"<filter id=""f"" filterUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""100"" height=""100""><feImage xlink:href=""other.svg""/></filter><rect width=""100"" height=""100"" filter=""url(#f)""/>", true)]
    [InlineData(@"<filter id=""f"" filterUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""100"" height=""100""><feImage xlink:href=""other.svg""/></filter><rect width=""100"" height=""100"" filter=""url(#f)""/>", false)]
    [InlineData(@"<style>@import url(""other.css"");</style><rect class=""c"" width=""100"" height=""100"" fill=""red""/>", true)]
    [InlineData(@"<style>@import url(""other.css"");</style><rect class=""c"" width=""100"" height=""100"" fill=""red""/>", false)]
    public void A_file_beside_the_document_is_used_when_enabled_and_not_when_disabled(string body, bool enabled)
    {
        //Arrange
        File.WriteAllText(Path.Combine(_folder, "other.svg"), OtherDocument);
        File.WriteAllText(Path.Combine(_folder, "other.css"), ".c { fill: #008000 }");
        string path = Path.Combine(_folder, "document.svg");
        File.WriteAllText(path, Document(body));

        //Act
        bool isGreen = IsGreen(svg => svg.Load(path), enabled);

        //Assert
        isGreen.Should().Be(enabled);
    }

    [Fact]
    public void Links_that_leave_nothing_work_when_disabled()
    {
        //Arrange - a data: link, a link to an element, and one by the address of the document itself
        string data = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(OtherDocument));
        string path = Path.Combine(_folder, "document.svg");
        File.WriteAllText(path, Document(@"<defs><rect id=""r"" width=""100"" height=""100"" fill=""#008000""/></defs><use xlink:href=""document.svg#r""/>"));

        //Act + Assert
        IsGreen(svg => svg.FromSvg(Document(Picture(data))), false).Should().BeTrue();
        IsGreen(svg => svg.FromSvg(Document(@"<defs><rect id=""r"" width=""100"" height=""100"" fill=""#008000""/></defs><use xlink:href=""#r""/>")), false).Should().BeTrue();
        IsGreen(svg => svg.Load(path), false).Should().BeTrue();
    }

    [Fact]
    public void Nothing_is_reported_when_disabled()
    {
        //Arrange
        using var listener = new Listener();
        using var svg = new DrawingSvg { EnableExternalResources = false };

        //Act
        svg.FromSvg(Document(Picture("missing-" + listener.Id + ".svg"))).Should().BeTrue();

        //Assert
        svg.Warnings.Should().BeEmpty();
        listener.Lines.Should().BeEmpty();
    }

    [Fact]
    public void A_link_that_cannot_be_fetched_is_traced_once_and_the_rest_is_drawn()
    {
        //Arrange
        using var listener = new Listener();
        string link = "missing-" + listener.Id + ".svg";

        //Act
        bool isGreen = IsGreen(svg => svg.FromSvg(Document(@"<rect width=""100"" height=""100"" fill=""#008000""/>" + Picture(link) + Picture(link))), true);

        //Assert
        isGreen.Should().BeTrue();
        listener.Lines.Should().HaveCount(1);
    }

    [Fact]
    public void Two_renderers_do_not_share_the_setting()
    {
        //Arrange
        using var server = new Server();
        string document = Document(Picture(server.Address + "other.svg"));
        using var disabled = new DrawingSvg { EnableExternalResources = false };
        using var enabled = new DrawingSvg();

        //Act
        disabled.FromSvg(document).Should().BeTrue();
        int requestsOfDisabled = server.Requests.Length;
        enabled.FromSvg(document).Should().BeTrue();

        //Assert
        requestsOfDisabled.Should().Be(0);
        server.Requests.Should().HaveCount(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_animated_document_with_additions_and_its_frames_request_nothing_when_disabled(bool incremental)
    {
        //Arrange
        using var server = new Server();
        using var svg = new DrawingSvg { EnableExternalResources = false, Features = DrawingSvgFeatures.All };

        //Act
        svg.FromSvg(AnimatedDocument(server.Address + "other.svg")).Should().BeTrue();
        svg.AnimationIncremental = incremental;
        DrawFrames(svg);

        //Assert
        server.Requests.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_address_that_failed_is_not_requested_again_by_the_frames_of_an_animation(bool incremental)
    {
        //Arrange - the group with the dead link is what the animation changes, so every frame compiles it anew
        using var server = new Server();
        using var svg = new DrawingSvg();
        svg.FromSvg(AnimatedDocument(server.Address + "missing.svg")).Should().BeTrue();
        svg.AnimationIncremental = incremental;
        int requestsOfLoad = server.Requests.Length;

        //Act
        DrawFrames(svg);

        //Assert
        requestsOfLoad.Should().BeGreaterThan(0);
        server.Requests.Should().HaveCount(requestsOfLoad);
    }

    private static void DrawFrames(DrawingSvg svg)
    {
        for (int i = 1; i <= 5; i++)
        {
            lock (svg.RenderLock)
            {
                svg.TryRecordFrame(i * 0.1, null, null, out DrawingPicture frame, out _).Should().BeTrue();
                frame.Should().NotBeNull();
            }
        }
    }

    private static string AnimatedDocument(string link) => Document(
        @"<g id=""g"" opacity=""1""><animate attributeName=""opacity"" from=""0.2"" to=""0.9"" dur=""1s"" fill=""freeze""/>"
        + Picture(link) + @"<rect width=""10"" height=""10""/></g>");

    private static string Picture(string link) => $@"<image width=""100"" height=""100"" xlink:href=""{link}""/>";

    private static string Document(string body) =>
        @"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""100"" height=""100"">" + body + "</svg>";

    private static bool IsGreen(Func<DrawingSvg, bool> load, bool enabled)
    {
        using var svg = new DrawingSvg { EnableExternalResources = enabled };
        load(svg).Should().BeTrue();
        using DrawingBitmap bitmap = svg.RasterizeToBitmap();
        return new[] { (10, 10), (50, 50), (90, 90) }.All(p => bitmap.GetPixel(p.Item1, p.Item2) == new DrawingColor(0, 128, 0));
    }

    //The lines about one test's own address (the listeners of a process are shared by all tests)
    private sealed class Listener : TraceListener
    {
        private readonly ConcurrentQueue<string> _lines = new ConcurrentQueue<string>();

        public Listener() => Trace.Listeners.Add(this);

        public string Id { get; } = Guid.NewGuid().ToString("N");

        public string[] Lines => _lines.ToArray();

        public override void Write(string message) { }

        public override void WriteLine(string message)
        {
            if (message != null && message.Contains(Id, StringComparison.Ordinal)) { _lines.Enqueue(message); }
        }

        protected override void Dispose(bool disposing)
        {
            Trace.Listeners.Remove(this);
            base.Dispose(disposing);
        }
    }

    //A small web server on 127.0.0.1 and any free port: it has /other.svg, answers 404 for the rest, and keeps the
    //  paths that were asked for
    private sealed class Server : IDisposable
    {
        private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly ConcurrentQueue<string> _requests = new ConcurrentQueue<string>();

        public Server()
        {
            _listener.Start();
            _ = AcceptAsync();
        }

        public string Address => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/";

        public string[] Requests => _requests.ToArray();

        public void Dispose()
        {
            _stop.Cancel();
            _listener.Stop();
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (!_stop.IsCancellationRequested) { _ = AnswerAsync(await _listener.AcceptTcpClientAsync(_stop.Token)); }
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is SocketException || ex is ObjectDisposedException)
            {
                //The test is over
            }
        }

        private async Task AnswerAsync(TcpClient client)
        {
            try
            {
                using (client)
                {
                    NetworkStream stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                    string path = (await reader.ReadLineAsync(_stop.Token))?.Split(' ')[1];
                    while (!String.IsNullOrEmpty(await reader.ReadLineAsync(_stop.Token))) { }
                    if (path == null) { return; }

                    _requests.Enqueue(path);
                    bool found = path == "/other.svg";
                    string content = found ? OtherDocument : String.Empty;
                    string head = $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: image/svg+xml\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head + content), _stop.Token);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is IOException || ex is ObjectDisposedException)
            {
                //The client went away, or the test is over
            }
        }
    }
}
