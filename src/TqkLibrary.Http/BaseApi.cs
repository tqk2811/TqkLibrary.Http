using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
namespace TqkLibrary.Http
{
    /// <summary>
    /// 
    /// </summary>
    public abstract class BaseApi : IDisposable
    {
        internal protected ILogger? _logger;

        /// <summary>
        ///
        /// </summary>
        internal protected readonly HttpClient _httpClient;

        /// <summary>
        /// Settings used to serialize request bodies and deserialize responses. Null uses <see cref="JsonConvert.DefaultSettings"/>.
        /// </summary>
        internal protected JsonSerializerSettings? DefaultJsonSerializerSettings { get; set; }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="httpMessageHandler"></param>
        /// <param name="disposeHandler"></param>
        /// <exception cref="ArgumentNullException"></exception>
        protected BaseApi(HttpMessageHandler httpMessageHandler, bool disposeHandler = false)
        {
            this._httpClient = new HttpClient(httpMessageHandler ?? throw new ArgumentNullException(nameof(httpMessageHandler)), disposeHandler);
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
            this._httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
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
                _httpClient.Dispose();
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
        /// </summary>
        /// <param name="token"></param>
        public virtual void SetBearerToken(string? token)
        {
            _bearer = string.IsNullOrWhiteSpace(token)
                ? null
                : new AuthenticationHeaderValue("Bearer", token);
        }

        protected internal virtual Task OnBeforeRequestAsync(HttpRequestMessage httpRequestMessage)
        {
            return Task.CompletedTask;
        }
        protected internal virtual Task OnAfterRequestAsync(HttpResponseMessage httpResponseMessage)
        {
            return Task.CompletedTask;
        }
    }
}