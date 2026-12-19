using System;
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
        /// when this is true (default) such a body is buffered in memory before the first send. Bodies with a
        /// known length (byte array, string, form, seekable stream) are never buffered: they can be re-read.
        /// <para>
        /// Set false for large uploads of unknown length that must not be held in memory; a redirect that
        /// needs to resend such a body is then not followed and the 3xx response is returned.
        /// </para>
        /// </summary>
        public bool BufferUnknownLengthContent { get; set; } = true;
        /// <summary>
        /// LoadIntoBufferAsync has no token overload on older targets: race it against the token. On cancel the
        /// content is disposed, because part of its forward-only source may already be consumed and sending
        /// it later would silently upload a truncated body.
        /// </summary>
        static async Task BufferContentAsync(HttpContent content, CancellationToken cancellationToken)
        {
            Task load = content.LoadIntoBufferAsync();
            if (cancellationToken.CanBeCanceled)
            {
                using CancellationTokenSource release = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                Task canceled = Task.Delay(Timeout.Infinite, release.Token);
                if (await Task.WhenAny(load, canceled).ConfigureAwait(false) != load)
                {
                    content.Dispose();
                    _ = load.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                    // Same exception type HttpClient throws for a canceled request
                    throw new TaskCanceledException(Task.FromCanceled(cancellationToken));
                }
                release.Cancel();// release the Task.Delay registration
            }
            await load.ConfigureAwait(false);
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
                await BufferContentAsync(request.Content!, cancellationToken).ConfigureAwait(false);
                canResendContent = true;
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
