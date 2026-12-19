using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace TqkLibrary.Http.HttpClientHandles
{
    /// <summary>
    /// Lets only one request at a time through to the inner handler.
    /// <para>
    /// The lock is held until the inner handler returns the response, i.e. until the headers arrive (or the
    /// whole body when the inner chain buffers it). With <see cref="HttpCompletionOption.ResponseHeadersRead"/>
    /// (e.g. <c>ExecuteAsync&lt;Stream&gt;</c>) the body is still downloading while the next request is sent.
    /// The lock is deliberately not held until the response is disposed: a caller that forgets to dispose a
    /// response would block every later request forever. Read the body to the end before starting the next
    /// call if strict one-at-a-time transfer is required.
    /// </para>
    /// </summary>
    public class SynchronizationRequestHandler : DelegatingHandler
    {
        readonly SemaphoreSlim _semaphore = new SemaphoreSlim(1, 1);
        public SynchronizationRequestHandler(HttpMessageHandler innerHandler) : base(innerHandler ?? throw new ArgumentNullException(nameof(innerHandler)))
        {

        }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _semaphore.Release();
            }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _semaphore.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
