using Microsoft.Extensions.Logging;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using TqkLibrary.Http.Serialization;
namespace TqkLibrary.Http
{
    /// <summary>
    /// 
    /// </summary>
    public abstract class BaseApi : IDisposable
    {
        /// <summary>
        /// Logger of the requests built by this api (trace of headers and body shape; secrets are masked). Null logs nothing.
        /// </summary>
        protected internal ILogger? Logger { get; set; }

        /// <summary>
        /// The client every request of this api is sent through.
        /// </summary>
        protected internal HttpClient HttpClient { get; }

        IApiSerializer _serializer = NewtonsoftJsonApiSerializer.Default;
        /// <summary>
        /// Serializes request bodies (<see cref="RequestBuilder.WithJsonBody(object)"/>) and deserializes success and error
        /// bodies. Default <see cref="NewtonsoftJsonApiSerializer.Default"/>; use
        /// <c>new NewtonsoftJsonApiSerializer(settings)</c> for custom Newtonsoft settings, or
        /// <c>SystemTextJsonApiSerializer</c> (net8.0) / your own <see cref="IApiSerializer"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException"></exception>
        public IApiSerializer Serializer
        {
            get => _serializer;
            set => _serializer = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>
        /// HTTP version of every request built by this api. Null (default) keeps the <see cref="HttpRequestMessage"/>
        /// default, HTTP/1.1, on every target.
        /// <para>
        /// HTTP/2 is opt-in: on net5.0+ set this to <see cref="HttpVersion"/>.Version20 together with
        /// <c>DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower</c> (recommended): HTTPS then negotiates
        /// HTTP/2 through ALPN and falls back to 1.1, plain http stays on 1.1. h2c (HTTP/2 over cleartext http)
        /// needs <c>HttpVersionPolicy.RequestVersionExact</c> (or RequestVersionOrHigher with prior knowledge).
        /// With HTTP/2 every request to a host shares one connection; set
        /// <c>SocketsHttpHandler.EnableMultipleHttp2Connections = true</c> on the handler so heavy parallel use is
        /// not limited by the server's concurrent stream limit. .NET Framework's handler rejects 2.0.
        /// </para>
        /// Override per call with <c>RequestBuilder.WithVersion</c>.
        /// </summary>
        public Version? DefaultRequestVersion { get; set; }
#if NET5_0_OR_GREATER

        /// <summary>
        /// Version policy of every request built by this api. Null (default) keeps the <see cref="HttpRequestMessage"/>
        /// default (<see cref="HttpVersionPolicy.RequestVersionOrLower"/>). See <see cref="DefaultRequestVersion"/>.
        /// </summary>
        public HttpVersionPolicy? DefaultVersionPolicy { get; set; }
#endif

        int _maxErrorBodyBytes = 64 * 1024;
        /// <summary>
        /// Most bytes of a non-success response body read into <see cref="Exceptions.ApiException.RawBody"/>
        /// (and deserialized into the error type). The rest is not downloaded; <see cref="Exceptions.ApiException.IsRawBodyTruncated"/>
        /// tells it was cut. Default 64 KiB. Override per call with <see cref="RequestBuilder.WithMaxErrorBodyBytes"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public int MaxErrorBodyBytes
        {
            get => _maxErrorBodyBytes;
            set => _maxErrorBodyBytes = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="httpMessageHandler"></param>
        /// <param name="disposeHandler"></param>
        /// <exception cref="ArgumentNullException"></exception>
        protected BaseApi(HttpMessageHandler httpMessageHandler, bool disposeHandler = false)
        {
            this.HttpClient = new HttpClient(httpMessageHandler ?? throw new ArgumentNullException(nameof(httpMessageHandler)), disposeHandler);
            this._disposeHttpClient = true;
        }

        readonly bool _disposeHttpClient;

        /// <summary>
        /// Uses an <see cref="HttpClient"/> owned by the caller (shared client, DI, <c>IHttpClientFactory</c>).
        /// <see cref="Dispose()"/> does NOT dispose it; use <see cref="BaseApi(HttpClient, bool)"/> to hand over ownership.
        /// </summary>
        /// <param name="httpClient"></param>
        /// <exception cref="ArgumentNullException"></exception>
        protected BaseApi(HttpClient httpClient) : this(httpClient, false)
        {
        }

        /// <summary>
        /// </summary>
        /// <param name="httpClient"></param>
        /// <param name="disposeHttpClient">True to dispose <paramref name="httpClient"/> together with this api.</param>
        /// <exception cref="ArgumentNullException"></exception>
        protected BaseApi(HttpClient httpClient, bool disposeHttpClient)
        {
            this.HttpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
            this._disposeHttpClient = disposeHttpClient;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <exception cref="NotImplementedException"></exception>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing && _disposeHttpClient)
                HttpClient.Dispose();
        }


        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        protected virtual RequestBuilder Build() => new RequestBuilder(this);

        /// <summary>
        /// Read on every send while a token refresh may write it concurrently, hence <c>volatile</c>.
        /// </summary>
        volatile AuthenticationHeaderValue? _bearer;
        internal AuthenticationHeaderValue? Bearer => _bearer;

        /// <summary>
        /// Sets (or clears with null/empty) the bearer token attached to every following request of this client,
        /// unless the request already has an <c>Authorization</c> header.
        /// <para>
        /// Does NOT write <c>DefaultRequestHeaders</c>: <see cref="System.Net.Http.Headers.HttpHeaders"/> is not
        /// thread-safe and <see cref="HttpClient"/> reads the default headers while sending, so refreshing the
        /// token during parallel calls would race with them. The token is attached per request instead.
        /// </para>
        /// For tokens that expire, a <see cref="DelegatingHandler"/> (with <c>IHttpClientFactory</c>) that
        /// refreshes and attaches the token is the recommended path; this method stays for simple cases.
        /// </summary>
        /// <param name="token"></param>
        public virtual void SetBearerToken(string? token)
        {
            _bearer = string.IsNullOrWhiteSpace(token)
                ? null
                : new AuthenticationHeaderValue("Bearer", token);
        }

        /// <summary>
        /// Called with every request right before it is sent (after headers, body and bearer token are set).
        /// <para>
        /// Kept for simple per-api tweaks. For cross-cutting concerns (auth refresh, retry, logging, metrics)
        /// a <see cref="DelegatingHandler"/> in the handler chain, registered through <c>IHttpClientFactory</c>,
        /// is the recommended path: it also covers requests sent without this api.
        /// </para>
        /// </summary>
        /// <param name="httpRequestMessage"></param>
        /// <returns></returns>
        protected internal virtual Task OnBeforeRequestAsync(HttpRequestMessage httpRequestMessage)
        {
            return Task.CompletedTask;
        }
        /// <summary>
        /// Called with every response right after it arrives, before the status is checked or the body read.
        /// If it throws, the response is disposed. See <see cref="OnBeforeRequestAsync"/>: a
        /// <see cref="DelegatingHandler"/> is the recommended path for cross-cutting concerns.
        /// </summary>
        /// <param name="httpResponseMessage"></param>
        /// <returns></returns>
        protected internal virtual Task OnAfterRequestAsync(HttpResponseMessage httpResponseMessage)
        {
            return Task.CompletedTask;
        }
    }
}