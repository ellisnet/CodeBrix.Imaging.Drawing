using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using CodeBrix.SvgParse;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;

// <summary>
// An asset loader that says whether documents may fetch what they link to outside themselves. A loader that does not
// implement it allows it. Internal: the setting is <see cref="SKSvgSettings.EnableExternalResources" />.
// </summary>
internal interface ISvgExternalResourceOptions
{
    // <summary>Whether web addresses and files that a document names are fetched.</summary>
    bool EnableExternalResources { get; }
}

// <summary>
// Everything that is fetched because the content of a document names it goes through this class: pictures, SVG
// documents, elements of other documents. It holds the state of a load for each document, so two instances of
// <see cref="SKSvg" /> never see each other's setting.
// </summary>
internal static class SvgExternalResources
{
    // <summary>
    // The time for one resource: looking up the name, connecting, redirects and reading to the end. A lost packet while
    // connecting is sent again after 1, 3 and 7 seconds; the load waits for the fetch, so more would look like a hang.
    // </summary>
    internal static readonly TimeSpan FetchTimeLimit = TimeSpan.FromSeconds(15);

    // <summary>Replaces <see cref="FetchTimeLimit" /> on this thread, for the tests.</summary>
    [ThreadStatic]
    internal static TimeSpan? TestTimeLimit;

    private const int MaxTracedDataLinkLength = 60;

    private static readonly ConditionalWeakTable<SvgDocument, LoadState> States = new();

    // The handler is named, so that no platform puts its own in place: a cookie of one document must not reach the
    // next one, and a server that moves is found again after two minutes.
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    // <summary>Starts a load of the document: nothing failed yet, nothing is kept.</summary>
    internal static void Begin(SvgDocument document)
    {
        if (document is not null)
        {
            States.AddOrUpdate(document, new LoadState());
        }
    }

    // <summary>
    // Lets addresses that failed be tried again, because the application changed the document. What was written to the
    // trace is not written again.
    // </summary>
    internal static void Retry(SvgDocument document)
    {
        if (document is not null)
        {
            GetState(document).ClearFailures();
        }
    }

    // <summary>
    // Takes the setting for the document from the loader it is drawn with. A document that is drawn with another setting
    // than before starts again, with nothing of what the other one fetched.
    // </summary>
    internal static void Use(SvgDocument document, ISvgAssetLoader assetLoader)
    {
        if (document is not null && GetState(document).IsEnabled != IsEnabled(assetLoader))
        {
            States.AddOrUpdate(document, new LoadState { IsEnabled = IsEnabled(assetLoader) });
        }
    }

    // <summary>An object that lives as long as the load, for what others keep of it.</summary>
    internal static object GetLoad(SvgDocument document)
    {
        return GetState(document);
    }

    // <summary>Lets a copy of a document, or one that was fetched for it, take part in the same load.</summary>
    internal static void Share(SvgDocument from, SvgDocument to)
    {
        if (from is not null && to is not null)
        {
            States.AddOrUpdate(to, GetState(from));
        }
    }

    // <summary>Whether documents that are drawn with the loader may fetch what they link to.</summary>
    internal static bool IsEnabled(ISvgAssetLoader assetLoader)
    {
        return assetLoader is not ISvgExternalResourceOptions { EnableExternalResources: false };
    }

    // <summary>
    // The document that an address with a fragment names: the owner itself for its own address, otherwise a fetched
    // one, which is kept for the load. Null when it is not allowed or cannot be fetched.
    // </summary>
    internal static SvgDocument GetDocument(SvgDocument owner, Uri uri)
    {
        if (owner is null)
        {
            return null;
        }

        var state = GetState(owner);
        var baseUri = owner.BaseUri;
        if (!uri.IsAbsoluteUri && baseUri is null)
        {
            if (state.IsEnabled)
            {
                ReportFailure(state, uri.OriginalString, FailureKind.Fetch, CreateNoAddressException());
            }

            return null;
        }

        try
        {
            var address = SvgService.GetImageDocumentUri(uri.IsAbsoluteUri ? uri : SvgService.ResolveLink(baseUri, uri));
            if (IsAddressOf(address, owner))
            {
                return owner;
            }

            if (!state.IsEnabled)
            {
                return null;
            }

            if (state.TryGetDocument(address, out var document))
            {
                return document;
            }

            var traceAddress = GetTraceAddress(address);
            if (state.HasFailed(traceAddress, FailureKind.Document))
            {
                return null;
            }

            var kind = FailureKind.Document;
            try
            {
                if (!SvgDocument.ResolveExternalElements.AllowsResolving(address))
                {
                    throw new InvalidOperationException("SvgDocument.ResolveExternalElements does not allow it.");
                }

                kind = FailureKind.Fetch;
                using var stream = Fetch(address, out _);
                kind = FailureKind.Document;
                document = SvgService.LoadSvg(Unpack(stream), address);
                if (document is null)
                {
                    throw new InvalidDataException("The data is not an SVG document.");
                }

                Share(owner, document);
                state.AddDocument(address, document);
                return document;
            }
            catch (Exception exception)
            {
                ReportFailure(state, traceAddress, kind, exception);
                return null;
            }
        }
        catch (UriFormatException exception)
        {
            if (state.IsEnabled)
            {
                ReportFailure(state, uri.OriginalString, FailureKind.Fetch, exception);
            }

            return null;
        }
    }

    // <summary>
    // What an <c>image</c> or <c>feImage</c> links to: a picture or an SVG document. Null when it is not allowed or
    // cannot be fetched.
    // </summary>
    internal static object GetImage(string uriString, SvgElement owner, ISvgAssetLoader assetLoader)
    {
        if (string.IsNullOrWhiteSpace(uriString))
        {
            return null;
        }

        var ownerDocument = owner as SvgDocument ?? owner?.OwnerDocument;
        var state = ownerDocument is null ? new LoadState() : GetState(ownerDocument);
        var address = GetTraceAddress(uriString);
        var kind = FailureKind.Picture;
        try
        {
            var uri = SvgService.GetImageUri(uriString, owner);
            object image;
            if (uri.IsAbsoluteUri && uri.Scheme == "data")
            {
                image = SvgService.GetImageFromDataUri(uriString, owner, assetLoader);
            }
            else
            {
                if (!IsEnabled(assetLoader))
                {
                    return null;
                }

                if (!uri.IsAbsoluteUri)
                {
                    throw CreateNoAddressException();
                }

                address = GetTraceAddress(uri);
                if (state.HasFailed(address, FailureKind.Picture))
                {
                    return null;
                }

                if (!SvgDocument.ResolveExternalImages.AllowsResolving(uri))
                {
                    throw new InvalidOperationException("SvgDocument.ResolveExternalImages does not allow it.");
                }

                kind = FailureKind.Fetch;
                using var stream = Fetch(uri, out var contentType);
                kind = FailureKind.Picture;
                image = ReadImage(uri, contentType, stream, assetLoader);
            }

            if (image is SvgDocument document && ownerDocument is not null)
            {
                Share(ownerDocument, document);
            }

            return image;
        }
        catch (Exception exception)
        {
            ReportFailure(state, address, kind, exception);
            return null;
        }
    }

    // <summary>Whether the address, without its fragment, is the one of the document itself.</summary>
    internal static bool IsAddressOf(Uri address, SvgDocument document)
    {
        return address.IsAbsoluteUri &&
               document?.BaseUri is { IsAbsoluteUri: true } baseUri &&
               string.Equals(GetTraceAddress(address), GetTraceAddress(baseUri), StringComparison.Ordinal);
    }

    private static object ReadImage(Uri uri, string contentType, MemoryStream stream, ISvgAssetLoader assetLoader)
    {
        var isSvg = contentType.StartsWith(SvgService.MimeTypeSvg, StringComparison.OrdinalIgnoreCase) ||
                    uri.LocalPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
                    uri.LocalPath.EndsWith(".svgz", StringComparison.OrdinalIgnoreCase);
        return isSvg
            ? SvgService.LoadSvg(Unpack(stream), uri)
            : assetLoader.LoadImage(Unpack(stream));
    }

    // Servers send an .svgz file with the media type of SVG, with "Content-Encoding: gzip" or without it, so the first
    // two bytes decide and neither the header nor the name.
    //was previously: only an address ending in .svgz that did not come as image/svg+xml was unpacked
    private static MemoryStream Unpack(MemoryStream stream)
    {
        if (stream.Length < 2 || stream.GetBuffer()[0] != 0x1f || stream.GetBuffer()[1] != 0x8b)
        {
            return stream;
        }

        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        var content = new MemoryStream();
        gzip.CopyTo(content);
        content.Position = 0;
        return content;
    }

    // Waits for the whole content. The work is on another thread, so that the time limit holds where the operating
    // system cannot interrupt a call (a file on a drive that is gone), and so that nothing waits for this thread.
    private static MemoryStream Fetch(Uri uri, out string contentType)
    {
        if (!uri.IsFile && uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new NotSupportedException("Only http, https and file addresses are fetched.");
        }

        var limit = TestTimeLimit ?? FetchTimeLimit;
        var cancellation = new CancellationTokenSource();
        var task = Task.Run(() => FetchAsync(uri, cancellation.Token));
        try
        {
            if (!task.Wait(limit))
            {
                cancellation.Cancel();
                _ = task.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
                throw new TimeoutException(FormattableString.Invariant($"No complete answer in {limit.TotalSeconds} seconds."));
            }
        }
        catch (AggregateException exception) when (exception.InnerException is { } inner)
        {
            ExceptionDispatchInfo.Throw(inner);
        }

        (var content, contentType) = task.Result;
        return content;
    }

    private static async Task<(MemoryStream Content, string ContentType)> FetchAsync(Uri uri, CancellationToken cancellationToken)
    {
        var content = new MemoryStream();
        if (uri.IsFile)
        {
            using var file = File.OpenRead(uri.LocalPath);
            await file.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
            content.Position = 0;
            return (content, string.Empty);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
        content.Position = 0;
        return (content, response.Content.Headers.ContentType?.ToString() ?? string.Empty);
    }

    private static LoadState GetState(SvgDocument document)
    {
        return States.GetValue(document, static _ => new LoadState());
    }

    private static InvalidOperationException CreateNoAddressException()
    {
        return new InvalidOperationException("The link is relative, and the document has no address.");
    }

    // The absolute address without its fragment, and without a user name and password.
    private static string GetTraceAddress(Uri uri)
    {
        return uri.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.UserInfo & ~UriComponents.Fragment, UriFormat.UriEscaped);
    }

    private static string GetTraceAddress(string link)
    {
        var trimmed = link.Trim();
        return trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && trimmed.Length > MaxTracedDataLinkLength
            ? trimmed.Substring(0, MaxTracedDataLinkLength) + "..."
            : trimmed;
    }

    private static void ReportFailure(LoadState state, string address, FailureKind kind, Exception exception)
    {
        try
        {
            if (!state.AddFailed(address, kind))
            {
                return;
            }

            var message = exception.Message?.Replace("\r", string.Empty).Replace('\n', ' ');
            Trace.TraceWarning("{0}", $"CodeBrix.Imaging.Drawing.NoSkia.Svg: a link of the document could not be fetched, and what uses it is left out: {address} ({exception.GetType().FullName}: {message})");
        }
        catch (Exception)
        {
            // An exception of a trace listener must not stop the load.
        }
    }

    // What failed: the fetch, so nobody can use the address, or only its use as a document or as a picture.
    private enum FailureKind
    {
        Fetch,
        Document,
        Picture
    }

    private sealed class LoadState
    {
        private readonly object _sync = new();
        private readonly HashSet<(string Address, FailureKind Kind)> _failed = new();
        private readonly HashSet<string> _traced = new(StringComparer.Ordinal);
        private readonly Dictionary<Uri, SvgDocument> _documents = new();

        public bool IsEnabled { get; init; } = true;

        public bool HasFailed(string address, FailureKind kind)
        {
            lock (_sync)
            {
                return _failed.Contains((address, FailureKind.Fetch)) || _failed.Contains((address, kind));
            }
        }

        // True for the first failure of the address, which is the one that is traced.
        public bool AddFailed(string address, FailureKind kind)
        {
            lock (_sync)
            {
                _failed.Add((address, kind));
                return _traced.Add(address);
            }
        }

        public void ClearFailures()
        {
            lock (_sync)
            {
                _failed.Clear();
            }
        }

        public bool TryGetDocument(Uri address, out SvgDocument document)
        {
            lock (_sync)
            {
                return _documents.TryGetValue(address, out document);
            }
        }

        public void AddDocument(Uri address, SvgDocument document)
        {
            lock (_sync)
            {
                _documents[address] = document;
            }
        }
    }
}
