using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace TqkLibrary.Http.HttpClientHandles
{
    /// <summary>
    /// Follows 3xx redirects by issuing new requests through base.SendAsync.
    /// Place this OUTSIDE of <see cref="CookieHandler"/> so each redirect hop re-applies cookies
    /// from and captures Set-Cookie into the cookie container.
    /// The inner handler must have AllowAutoRedirect = false, otherwise it follows redirects itself
    /// and this handler never sees a 3xx response.
    /// </summary>
    public class RedirectHandler : DelegatingHandler
    {
        /// <summary>
        ///
        /// </summary>
        public RedirectHandler(HttpMessageHandler innerHandler) : base(innerHandler ?? throw new ArgumentNullException(nameof(innerHandler)))
        {

        }
        /// <summary>
        ///
        /// </summary>
        public int MaxRedirectCount { get; set; } = 50;

        /// <summary>
        /// 307/308 (and 301/302 for methods other than POST) send the request body again. A body whose length
        /// is unknown (e.g. <see cref="StreamContent"/> over a non-seekable stream) can be read only once, so
        /// when this is true (default) up to <see cref="MaxBufferedContentBytes"/> of such a body is buffered in
        /// memory before the first send. Bodies with a known length (byte array, string, form, seekable stream)
        /// are never buffered: they can be re-read.
        /// <para>
        /// Set false to never buffer: a redirect that needs to resend such a body is then not followed and the
        /// 3xx response is returned.
        /// </para>
        /// </summary>
        public bool BufferUnknownLengthContent { get; set; } = true;

        int _maxBufferedContentBytes = 1024 * 1024;
        /// <summary>
        /// Most bytes of an unknown-length request body held in memory so it can be resent on a redirect
        /// (see <see cref="BufferUnknownLengthContent"/>). Default 1 MiB.
        /// <para>
        /// A body within the limit is replaced by an in-memory copy (same content headers) and follows redirects.
        /// A longer body is not loaded into memory: the first request streams it (the bytes read while probing
        /// first, then the rest of the source), still without Content-Length, and a redirect that would resend it
        /// is not followed: the 3xx response is returned.
        /// </para>
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public int MaxBufferedContentBytes
        {
            get => _maxBufferedContentBytes;
            set => _maxBufferedContentBytes = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        /// <summary>
        /// Reads the content into memory up to <paramref name="limit"/> bytes. Returns the content to send and whether
        /// it can be sent again. CopyToAsync has no token overload on older targets: race it against the token. On
        /// cancel the content is disposed, because part of its forward-only source may already be consumed and
        /// sending it later would silently upload a truncated body.
        /// </summary>
        static async Task<(HttpContent Content, bool CanResend)> BufferContentAsync(HttpContent content, int limit, CancellationToken cancellationToken)
        {
            SpillStream spill = new SpillStream(limit);
            Task copy = content.CopyToAsync(spill);
            Task overflow = spill.Overflowed;
            Task first;
            if (cancellationToken.CanBeCanceled)
            {
                using CancellationTokenSource release = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Task canceled = Task.Delay(Timeout.Infinite, release.Token);
                first = await Task.WhenAny(copy, overflow, canceled).ConfigureAwait(false);
                if (first == canceled)
                {
                    spill.Abort();
                    content.Dispose();
                    ObserveFault(copy);
                    // Same exception type HttpClient throws for a canceled request
                    throw new TaskCanceledException(Task.FromCanceled(cancellationToken));
                }
                release.Cancel();// release the Task.Delay registration
            }
            else
            {
                first = await Task.WhenAny(copy, overflow).ConfigureAwait(false);
            }

            if (first == copy)
            {
                await copy.ConfigureAwait(false);
                ByteArrayContent buffered = new ByteArrayContent(spill.Buffer, 0, (int)spill.BufferedLength);
                CopyContentHeaders(content, buffered);
                content.Dispose();
                return (buffered, true);
            }

            // Over the limit: the copy is paused inside SpillStream until the transport stream is handed over
            ObserveFault(copy);
            ReplayContent replay = new ReplayContent(content, spill, copy);
            CopyContentHeaders(content, replay);
            return (replay, false);
        }

        static void ObserveFault(Task task)
            => _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);

        static void CopyContentHeaders(HttpContent src, HttpContent dst)
        {
            foreach (var pair in src.Headers)
            {
                // The buffered copy computes its own length; the replay must stay without one
                if (string.Equals(pair.Key, "Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                dst.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
            }
        }

        /// <summary>
        /// Write target of the probing copy. Keeps up to limit bytes; on the write that crosses it, signals
        /// <see cref="Overflowed"/> and waits until <see cref="ReplayContent"/> has written the kept bytes to the
        /// transport stream, then writes everything after straight to it.
        /// </summary>
        sealed class SpillStream : Stream
        {
            readonly int _limit;
            readonly MemoryStream _buffer = new MemoryStream();
            readonly TaskCompletionSource<bool> _overflowed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            readonly TaskCompletionSource<Stream> _target = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
            Stream? _targetStream;

            public SpillStream(int limit) => _limit = limit;

            public Task Overflowed => _overflowed.Task;
            public byte[] Buffer => _buffer.GetBuffer();
            public long BufferedLength => _buffer.Length;

            /// <summary>Hands over the transport stream, after the buffered bytes were written to it.</summary>
            public void SetTarget(Stream target) => _target.TrySetResult(target);
            /// <summary>The replay will never run (canceled or disposed): fail the paused copy.</summary>
            public void Abort() => _target.TrySetException(new ObjectDisposedException(nameof(HttpContent), "the request body was not sent"));
            /// <summary>Drops the kept bytes once they were written to the transport.</summary>
            public void ReleaseBuffer() => _buffer.Dispose();

            public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                if (_targetStream is not null)
                {
                    await _targetStream.WriteAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
                    return;
                }
                _buffer.Write(buffer, offset, count);
                if (_buffer.Length > _limit)
                {
                    _overflowed.TrySetResult(true);
                    _targetStream = await _target.Task.ConfigureAwait(false);
                }
            }
            public override void Write(byte[] buffer, int offset, int count)
                => WriteAsync(buffer, offset, count, CancellationToken.None).GetAwaiter().GetResult();
            public override Task FlushAsync(CancellationToken cancellationToken)
                => _targetStream?.FlushAsync(cancellationToken) ?? Task.CompletedTask;
            public override void Flush() => _targetStream?.Flush();

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }

        /// <summary>
        /// Single-use body over the limit: writes the bytes read while probing, then lets the paused copy of the
        /// original content continue into the transport stream. Owns the original content.
        /// </summary>
        sealed class ReplayContent : HttpContent
        {
            readonly HttpContent _original;
            readonly SpillStream _spill;
            readonly Task _copy;
            int _serialized;

            public ReplayContent(HttpContent original, SpillStream spill, Task copy)
            {
                _original = original;
                _spill = spill;
                _copy = copy;
            }

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            {
                if (Interlocked.Exchange(ref _serialized, 1) != 0)
                    throw new InvalidOperationException("the request body was streamed already and cannot be sent again");
                try
                {
                    await stream.WriteAsync(_spill.Buffer, 0, (int)_spill.BufferedLength).ConfigureAwait(false);
                }
                catch
                {
                    _spill.Abort();
                    throw;
                }
                _spill.ReleaseBuffer();
                _spill.SetTarget(stream);
                await _copy.ConfigureAwait(false);
            }

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    _spill.Abort();
                    _original.Dispose();
                }
                base.Dispose(disposing);
            }
        }

        /// <summary>
        ///
        /// </summary>
        /// <param name="request"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var currentRequest = request;
            // Must be decided before the first send: afterwards a forward-only body is already consumed
            bool canResendContent = request.Content is null || request.Content.Headers.ContentLength is not null;
            if (!canResendContent && MaxRedirectCount > 0 && BufferUnknownLengthContent)
            {
                // The request owns the replacement, so disposing the request disposes it (and the original)
                (request.Content, canResendContent) = await BufferContentAsync(request.Content!, MaxBufferedContentBytes, cancellationToken).ConfigureAwait(false);
            }
            var response = await base.SendAsync(currentRequest, cancellationToken).ConfigureAwait(false);
            int redirectCount = 0;
            while (true)
            {
                if (response.Headers.Location is null)
                    return response;

                // Same rules as browsers / SocketsHttpHandler:
                //  - 301/302: only POST becomes GET (body dropped), other methods are kept.
                //  - 303: everything except HEAD becomes GET.
                //  - 307/308: keep method and body.
                bool keepMethod;
                switch (response.StatusCode)
                {
                    case HttpStatusCode.Moved: // 301
                    case HttpStatusCode.Redirect: // 302
                        keepMethod = currentRequest.Method != HttpMethod.Post;
                        break;

                    case HttpStatusCode.RedirectMethod: // 303
                        keepMethod = currentRequest.Method == HttpMethod.Head;
                        break;

                    case HttpStatusCode.RedirectKeepVerb: // 307
#if NET5_0_OR_GREATER
                    case HttpStatusCode.PermanentRedirect: // 308
#else
                    case (HttpStatusCode)308:
#endif
                        keepMethod = true;
                        break;

                    default:
                        return response;
                }

                Uri nextUri = ResolveLocation(currentRequest.RequestUri, response.Headers.Location);
                // Do not downgrade https -> http: headers would travel over an unencrypted channel
                if (currentRequest.RequestUri?.Scheme == Uri.UriSchemeHttps && nextUri.Scheme != Uri.UriSchemeHttps)
                    return response;

                redirectCount++;
                if (redirectCount > MaxRedirectCount)
                    return response;

                if (keepMethod && currentRequest.Content != null && !canResendContent)
                    return response;

                HttpRequestMessage nextRequest = new HttpRequestMessage(keepMethod ? currentRequest.Method : HttpMethod.Get, nextUri);
                CopyHeaders(currentRequest, nextRequest);
                if (keepMethod && currentRequest.Content != null)
                {
                    // Move the body to the next hop so disposing the previous hop does not dispose it
                    nextRequest.Content = currentRequest.Content;
                    if (!ReferenceEquals(currentRequest, request))
                        currentRequest.Content = null;
                }

                response.Dispose();
                if (!ReferenceEquals(currentRequest, request))
                    currentRequest.Dispose();
                currentRequest = nextRequest;
                response = await base.SendAsync(currentRequest, cancellationToken).ConfigureAwait(false);
            }
        }

        static Uri ResolveLocation(Uri? baseUri, Uri location)
        {
            if (location.IsAbsoluteUri) return location;
            if (baseUri is null) throw new InvalidOperationException("cannot resolve relative redirect without base uri");
            return new Uri(baseUri, location);
        }

        // Copy request headers to the redirected request, except:
        //  - Host: recomputed from the new URI by HttpClient.
        //  - Cookie: the CookieHandler in the chain will repopulate this from the (now-updated)
        //    cookie container for the new request URI.
        //  - Authorization: drop on cross-origin redirect to avoid leaking credentials.
        static void CopyHeaders(HttpRequestMessage src, HttpRequestMessage dst)
        {
            bool sameOrigin = src.RequestUri != null
                && dst.RequestUri != null
                && string.Equals(src.RequestUri.Host, dst.RequestUri.Host, StringComparison.OrdinalIgnoreCase)
                && src.RequestUri.Scheme.Equals(dst.RequestUri.Scheme, StringComparison.OrdinalIgnoreCase)
                && src.RequestUri.Port == dst.RequestUri.Port;

            foreach (var pair in src.Headers)
            {
                if (string.Equals(pair.Key, "Host", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(pair.Key, "Cookie", StringComparison.OrdinalIgnoreCase)) continue;
                if (!sameOrigin && string.Equals(pair.Key, "Authorization", StringComparison.OrdinalIgnoreCase)) continue;
                dst.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
            }
        }
    }
}
