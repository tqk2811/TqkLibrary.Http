using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TqkLibrary.Http.Enums;
using TqkLibrary.Http.Exceptions;
using TqkLibrary.Http.Streams;

namespace TqkLibrary.Http
{
    /// <summary>
    /// 
    /// </summary>
    public class RequestBuilder
    {
        readonly BaseApi _baseApi;
        internal RequestBuilder(BaseApi baseApi)
        {
            this._baseApi = baseApi;
            this._httpClient = baseApi._httpClient;
        }
        HttpClient _httpClient { get; }
        HttpContent? _httpContent = null;
        bool _httpContentDispose = true;

        Dictionary<string, string> _headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        HttpMethod? _method = null;
        Uri? _uri = null;
        Uri? _resolvedUri = null;

        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="method"></param>
        /// <returns></returns>
        public RequestBuilder WithUrl(UrlBuilder uri, HttpMethod method)
        {
            return WithUrl((Uri)uri, method);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlGet(UrlBuilder uri)
        {
            return WithUrl((Uri)uri, HttpMethod.Get);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlGet(string uri)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), HttpMethod.Get);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlGet(Uri uri)
        {
            return WithUrl(uri, HttpMethod.Get);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="method"></param>
        /// <returns></returns>
        public RequestBuilder WithUrl(string uri, HttpMethod method)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), method);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="method"></param>
        /// <returns></returns>
        public RequestBuilder WithUrl(Uri uri, HttpMethod method)
        {
            this._uri = uri ?? throw new ArgumentNullException(nameof(uri));
            this._method = method ?? throw new ArgumentNullException(nameof(method));
            return this;
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPost(string uri, HttpContent httpContent, bool dispose = true)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), HttpMethod.Post).WithBody(httpContent, dispose);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPost(Uri uri, HttpContent httpContent, bool dispose = true)
        {
            return WithUrl(uri, HttpMethod.Post).WithBody(httpContent, dispose);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPost(UrlBuilder uri, HttpContent httpContent, bool dispose = true)
        {
            return WithUrl((Uri)uri, HttpMethod.Post).WithBody(httpContent, dispose);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="obj"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPostJson(string uri, object obj)
        {
            return WithUrl(new Uri(uri, UriKind.RelativeOrAbsolute), HttpMethod.Post).WithJsonBody(obj);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="obj"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPostJson(Uri uri, object obj)
        {
            return WithUrl(uri, HttpMethod.Post).WithJsonBody(obj);
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="uri"></param>
        /// <param name="obj"></param>
        /// <returns></returns>
        public RequestBuilder WithUrlPostJson(UrlBuilder uri, object obj)
        {
            return WithUrl((Uri)uri, HttpMethod.Post).WithJsonBody(obj);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="httpContent"></param>
        /// <param name="dispose"></param>
        /// <returns></returns>
        public RequestBuilder WithBody(HttpContent httpContent, bool dispose = true)
        {
            this._httpContent = httpContent ?? throw new ArgumentNullException(nameof(httpContent));
            this._httpContentDispose = dispose;
            return this;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithJsonBody(object obj)
        {
            return WithJsonBody(obj, Encoding.UTF8);
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="obj"></param>
        /// <param name="encoding"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithJsonBody(object obj, Encoding encoding)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            if (encoding == null) throw new ArgumentNullException(nameof(encoding));

            HttpContent content;
            if (encoding.CodePage == Encoding.UTF8.CodePage)
            {
                // Serialize straight to UTF-8 bytes: skips the intermediate string (2 bytes per char) and the
                // copy StringContent makes of it. Still a byte array, so Content-Length is known (no chunked
                // transfer) and the body can be resent on redirect.
                MemoryStream buffer = new MemoryStream();
                using (StreamWriter streamWriter = new StreamWriter(buffer, Utf8NoBom, 1024, leaveOpen: true))
                using (JsonTextWriter jsonWriter = new JsonTextWriter(streamWriter))
                {
                    JsonSerializer serializer = JsonSerializer.CreateDefault(_baseApi.DefaultJsonSerializerSettings);
                    jsonWriter.Formatting = serializer.Formatting;
                    serializer.Serialize(jsonWriter, obj, null);
                }
                content = new ByteArrayContent(buffer.GetBuffer(), 0, (int)buffer.Length);
                // Same header StringContent produces
                content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = encoding.WebName };
            }
            else
            {
                content = new StringContent(JsonConvert.SerializeObject(obj, _baseApi.DefaultJsonSerializerSettings), encoding, "application/json");
            }

            // The body may hold credentials (login, password change, tokens): log its shape only, never its value
            this._baseApi._logger?.LogTrace($"{nameof(WithJsonBody)}: {{type}}, {{length}} bytes", obj.GetType().FullName, content.Headers.ContentLength);
            this._httpContent = content;
            this._httpContentDispose = true;
            return this;
        }
        static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>
        /// 
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        public RequestBuilder WithHeader(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (value is null) throw new ArgumentNullException(nameof(value));
            _headers[key] = value;
            return this;
        }
        public RequestBuilder ParseHeadersFromChrome(string headers)
        {
            if (string.IsNullOrEmpty(headers)) throw new ArgumentNullException(nameof(headers));
            /*
sec-ch-ua:
"Chromium";v="130", "Google Chrome";v="130", "Not?A_Brand";v="99"
sec-ch-ua-arch:
"x86"
sec-ch-ua-bitness:
"64"
sec-ch-ua-form-factors:
"Desktop"
             */
            using StringReader stringReader = new StringReader(headers);
            while (true)
            {
                string? header = stringReader.ReadLine()?.TrimEnd(':');
                if (string.IsNullOrWhiteSpace(header))
                    break;

                string? data = stringReader.ReadLine();
                if (string.IsNullOrWhiteSpace(data))
                    throw new InvalidOperationException($"invalid data format");

                _headers[header!] = data!;
            }
            return this;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <returns></returns>
        /// <exception cref="InvalidOperationException"></exception>
        public Task<HttpResponseMessage> ExecuteAsync(CancellationToken cancellationToken = default)
            => ExecuteAsync(_completionOption, cancellationToken);

        async Task<HttpResponseMessage> ExecuteAsync(HttpCompletionOption completionOption, CancellationToken cancellationToken)
        {
            if (_method == null || _uri == null) throw new InvalidOperationException($"method or uri is null");

            Uri? uri = _uri;
            if (!uri.IsAbsoluteUri)
            {
                if (_httpClient.BaseAddress == null)
                    throw new InvalidOperationException("Relative URI requires HttpClient.BaseAddress.");
                if (!Uri.TryCreate(_httpClient.BaseAddress, _uri, out uri))
                    throw new UriFormatException($"Cannot combine BaseAddress '{_httpClient.BaseAddress}' with relative URI '{_uri}'.");
            }

            // Keep the uri already combined with BaseAddress so ApiException still has the real address
            // when HttpResponseMessage.RequestMessage is null.
            _resolvedUri = uri;

            using HttpRequestMessage httpRequestMessage = new HttpRequestMessage(_method, uri);
            try
            {
                if (_httpContent != null)
                    httpRequestMessage.Content = _httpContent;

                foreach (var header in _headers)
                {
                    this._baseApi._logger?.LogTrace("Header: {key}: {value}", header.Key, IsSecretHeader(header.Key) ? "***" : header.Value);
                    // Content-Type, Content-Length... belong to the content headers, not the request headers
                    if (!httpRequestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value))
                    {
                        // Content-Type is usually already set by StringContent: replace it instead of adding a second value
                        httpRequestMessage.Content?.Headers.Remove(header.Key);
                        if (httpRequestMessage.Content is null || !httpRequestMessage.Content.Headers.TryAddWithoutValidation(header.Key, header.Value))
                            throw new InvalidOperationException($"Cannot add header '{header.Key}' to the request.");
                    }
                }

                if (httpRequestMessage.Headers.Accept.Count == 0 && _httpClient.DefaultRequestHeaders.Accept.Count == 0)
                    httpRequestMessage.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

                var bearer = _baseApi.Bearer;
                if (bearer is not null && httpRequestMessage.Headers.Authorization is null)
                    httpRequestMessage.Headers.Authorization = bearer;

                await _baseApi.OnBeforeRequestAsync(httpRequestMessage).ConfigureAwait(false);

                HttpResponseMessage httpResponseMessage = await _httpClient
                    .SendAsync(
                        httpRequestMessage,
                        completionOption,
                        cancellationToken
                        )
                    .ConfigureAwait(false);

                try
                {
                    await _baseApi.OnAfterRequestAsync(httpResponseMessage).ConfigureAwait(false);
                }
                catch
                {
                    httpResponseMessage.Dispose();
                    throw;
                }

                return httpResponseMessage;
            }
            finally
            {
                // Disposing HttpRequestMessage also disposes its Content: detach it when the caller keeps ownership
                if (!_httpContentDispose) httpRequestMessage.Content = null;
            }
        }
        bool _isCheckStatusCode = true;
        public RequestBuilder WithCheckStatusCode(bool isCheck)
        {
            _isCheckStatusCode = isCheck;
            return this;
        }

        bool _isSuccessBodySensitive;
        /// <summary>
        /// Marks the body of a 2xx response of this call as secret (e.g. an endpoint that returns a freshly
        /// issued token). If that body then fails to deserialize into TResult, the thrown <see cref="ApiException"/>
        /// has <see cref="ApiException.IsBodySensitive"/> set: its Message, ToString, Data and debugger display
        /// omit the body, and the Newtonsoft inner exception is replaced by a summary that keeps no value.
        /// Error bodies (non 2xx) are still printed, they are needed for diagnosis.
        /// </summary>
        /// <returns></returns>
        public RequestBuilder WithSensitiveSuccessBody()
        {
            _isSuccessBodySensitive = true;
            return this;
        }

        // Buffer the whole body inside SendAsync by default so HttpClient.Timeout also covers the download.
        // This used to be hardcoded to ResponseHeadersRead: SendAsync returned as soon as the headers arrived
        // and no timeout protected the body read afterwards -> a half-open connection (a proxy or the network
        // dying midway) made a tokenless ReadAsStringAsync() hang forever.
        // Streaming (large downloads, partial reads) is opt-in through WithCompletionOption.
        HttpCompletionOption _completionOption = HttpCompletionOption.ResponseContentRead;
        public RequestBuilder WithCompletionOption(HttpCompletionOption completionOption)
        {
            _completionOption = completionOption;
            return this;
        }


        static readonly Type typeString = typeof(string);
        static readonly Type typeBuffer = typeof(byte[]);
        static readonly Type typeStream = typeof(Stream);
        /// <summary>
        /// 
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <typeparam name="TException"></typeparam>
        /// <returns></returns>
        /// <exception cref="ApiException"></exception>
        public async Task<TResult> ExecuteAsync<TResult, TException>(CancellationToken cancellationToken = default)
            where TResult : class
            where TException : class
        {
            // Handing the stream to the caller requires ResponseHeadersRead: do not buffer it first.
            HttpCompletionOption completionOption = typeof(TResult).Equals(typeStream)
                ? HttpCompletionOption.ResponseHeadersRead
                : _completionOption;

            HttpResponseMessage rep = await ExecuteAsync(completionOption, cancellationToken).ConfigureAwait(false);
            if (!_isCheckStatusCode || rep.IsSuccessStatusCode)
            {
                if (typeof(TResult).Equals(typeBuffer))
                {
                    try
                    {
#if NETFRAMEWORK || NETSTANDARD
                        return ((await rep.Content.ReadAsByteArrayAsync().ConfigureAwait(false)) as TResult)!;
#else
                        return ((await rep.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)) as TResult)!;
#endif
                    }
                    finally
                    {
                        rep.Dispose();
                    }
                }
                if (typeof(TResult).Equals(typeStream))//not dispose rep
                {
                    try
                    {
#if NETFRAMEWORK || NETSTANDARD
                        Stream stream = await rep.Content.ReadAsStreamAsync().ConfigureAwait(false);
#else
                        Stream stream = await rep.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
#endif
                        return (new HttpResponseStreamWrapper(rep, stream) as TResult)!;
                    }
                    catch
                    {
                        rep.Dispose();
                        throw;
                    }
                }
            }


            // Kept so the ApiException can tell "server returned an error" apart from
            // "server returned 2xx but the body did not match TResult".
            Exception? deserializeError = null;
            try
            {
                // With ResponseHeadersRead (stream result or WithCompletionOption) HttpClient.Timeout no longer
                // covers the body: buffer it under the same deadline so a half-open connection cannot hang here.
                if (completionOption == HttpCompletionOption.ResponseHeadersRead)
                    await BufferBodyWithTimeoutAsync(rep, cancellationToken).ConfigureAwait(false);

                string? content_res = await rep.Content
#if NETFRAMEWORK || NETSTANDARD
                        .ReadAsStringAsync()
#else
                    .ReadAsStringAsync(cancellationToken)
#endif
                        .ConfigureAwait(false);

                if (!_isCheckStatusCode || rep.IsSuccessStatusCode)
                {
                    if (typeof(TResult).Equals(typeString))
                    {
                        return (content_res as TResult)!;
                    }
                    else
                    {
                        try
                        {
                            return JsonConvert.DeserializeObject<TResult>(content_res, _baseApi.DefaultJsonSerializerSettings)!;
                        }
                        catch (Exception ex)
                        {
                            //jump to error, keeping the reason to attach to the ApiException
                            deserializeError = ex;
                        }
                    }
                }

                throw CreateApiException<TException>(rep, content_res, deserializeError);
            }
            finally
            {
                rep.Dispose();
            }
        }

        // Credentials must not reach the log, even at Trace level
        static bool IsSecretHeader(string key)
            => string.Equals(key, "Authorization", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, "Cookie", StringComparison.OrdinalIgnoreCase);

        async Task BufferBodyWithTimeoutAsync(HttpResponseMessage rep, CancellationToken cancellationToken)
        {
            TimeSpan timeout = _baseApi._httpClient.Timeout;
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (timeout != Timeout.InfiniteTimeSpan)
                deadline.CancelAfter(timeout);

            // LoadIntoBufferAsync has no token overload on older targets: race it against the deadline instead
            Task load = rep.Content.LoadIntoBufferAsync();
            Task expired = Task.Delay(Timeout.Infinite, deadline.Token);
            if (await Task.WhenAny(load, expired).ConfigureAwait(false) != load)
            {
                // Disposing the response aborts the pending read on the connection
                rep.Dispose();
                _ = load.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException($"Reading the response body did not finish within HttpClient.Timeout ({timeout}).");
            }
            deadline.Cancel();// release the Task.Delay registration
            await load.ConfigureAwait(false);
        }

        /// <summary>
        /// Builds the <see cref="ApiException"/> for a failed call, with every piece of context the response
        /// still holds. Must run before the response is disposed.
        /// </summary>
        ApiException CreateApiException<TException>(HttpResponseMessage rep, string? content, Exception? deserializeError)
            where TException : class
        {
            ApiErrorKind kind = deserializeError is null ? ApiErrorKind.HttpStatus : ApiErrorKind.DeserializeFailed;
            bool isBodySensitive = _isSuccessBodySensitive && rep.IsSuccessStatusCode;
            if (isBodySensitive && deserializeError is not null) deserializeError = RedactJsonError(deserializeError);
            Uri? requestUri = rep.RequestMessage?.RequestUri ?? _resolvedUri ?? _uri;

            if (typeof(TException).Equals(typeString))
            {
                return new ApiException<string>(rep, content, content, deserializeError)
                {
                    Kind = kind,
                    RequestMethod = _method,
                    RequestUri = requestUri,
                    IsBodySensitive = isBodySensitive,
                };
            }

            TException? body = null;
            Exception? innerException = deserializeError;
            // A secret 2xx body is not an error body: parsing it into TException would only copy the secret
            // into Body.
            if (!isBodySensitive)
            {
                try
                {
                    body = JsonConvert.DeserializeObject<TException>(content!, _baseApi.DefaultJsonSerializerSettings);
                }
                catch (Exception ex)
                {
                    // An error body that is not JSON (an HTML error page, a proxy notice) must NOT leak a raw
                    // JsonReaderException: callers catching ApiException would miss it and the stack trace would
                    // point at the wrong place. Keep it as InnerException, RawBody still carries the evidence.
                    innerException ??= ex;
                }
            }

            return new ApiException<TException>(rep, content, body, innerException)
            {
                Kind = kind,
                RequestMethod = _method,
                RequestUri = requestUri,
                IsBodySensitive = isBodySensitive,
            };
        }

        /// <summary>
        /// Newtonsoft messages quote the offending value (e.g. <c>Could not convert string to integer: sk-...</c>,
        /// <c>Error converting value "sk-..." to type ...</c>), so for a secret body only the exception type and
        /// the position are kept; the original exception, and its own inner chain, are dropped.
        /// </summary>
        static Exception RedactJsonError(Exception error)
        {
            const string omitted = "message omitted: sensitive body";
            switch (error)
            {
                case JsonReaderException reader:
                    return new JsonReaderException(
                        $"{error.GetType().FullName} ({omitted}). Path '{reader.Path}', line {reader.LineNumber}, position {reader.LinePosition}.",
                        reader.Path ?? string.Empty, reader.LineNumber, reader.LinePosition, null);
                case JsonSerializationException serialization:
                    return new JsonSerializationException(
                        $"{error.GetType().FullName} ({omitted}). Path '{serialization.Path}', line {serialization.LineNumber}, position {serialization.LinePosition}.",
                        serialization.Path ?? string.Empty, serialization.LineNumber, serialization.LinePosition, null);
                default:
                    return new Exception($"{error.GetType().FullName} ({omitted}).");
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <typeparam name="TResult"></typeparam>
        /// <returns></returns>
        public Task<TResult> ExecuteAsync<TResult>(CancellationToken cancellationToken = default) where TResult : class
        {
            return ExecuteAsync<TResult, string>(cancellationToken);
        }
    }
}