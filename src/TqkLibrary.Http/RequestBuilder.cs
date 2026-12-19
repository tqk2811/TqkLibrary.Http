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
            Version? version = _version ?? _baseApi.DefaultRequestVersion;
            if (version is not null) httpRequestMessage.Version = version;
#if NET5_0_OR_GREATER
            HttpVersionPolicy? versionPolicy = _versionPolicy ?? _baseApi.DefaultVersionPolicy;
            if (versionPolicy is not null) httpRequestMessage.VersionPolicy = versionPolicy.Value;
#endif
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

        Version? _version;
        /// <summary>
        /// HTTP version of this request, overriding <see cref="BaseApi.DefaultRequestVersion"/>.
        /// </summary>
        /// <param name="version"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithVersion(Version version)
        {
            _version = version ?? throw new ArgumentNullException(nameof(version));
            return this;
        }
#if NET5_0_OR_GREATER
        HttpVersionPolicy? _versionPolicy;
        /// <summary>
        /// HTTP version and version policy of this request, overriding <see cref="BaseApi.DefaultRequestVersion"/>
        /// and <see cref="BaseApi.DefaultVersionPolicy"/>. h2c (HTTP/2 over cleartext http) needs
        /// <see cref="HttpVersionPolicy.RequestVersionExact"/>.
        /// </summary>
        /// <param name="version"></param>
        /// <param name="versionPolicy"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithVersion(Version version, HttpVersionPolicy versionPolicy)
        {
            _version = version ?? throw new ArgumentNullException(nameof(version));
            _versionPolicy = versionPolicy;
            return this;
        }
#endif

        int? _maxErrorBodyBytes;
        /// <summary>
        /// Overrides <see cref="BaseApi.MaxErrorBodyBytes"/> for this call.
        /// </summary>
        /// <param name="maxBytes">At least 0.</param>
        /// <returns></returns>
        /// <exception cref="ArgumentOutOfRangeException"></exception>
        public RequestBuilder WithMaxErrorBodyBytes(int maxBytes)
        {
            if (maxBytes < 0) throw new ArgumentOutOfRangeException(nameof(maxBytes));
            _maxErrorBodyBytes = maxBytes;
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


            try
            {
                if (_isCheckStatusCode && !rep.IsSuccessStatusCode)
                {
                    // Error body: read only up to the cap, an error page can be huge and only its start helps
                    bool isTruncated;
                    string errorBody;
                    (errorBody, isTruncated) = await ReadErrorBodyAsync(rep, completionOption == HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                    throw CreateApiException<TException>(rep, errorBody, null, isTruncated);
                }

                // With ResponseHeadersRead (WithCompletionOption) HttpClient.Timeout no longer covers the body:
                // buffer it under the same deadline so a half-open connection cannot hang here.
                if (completionOption == HttpCompletionOption.ResponseHeadersRead)
                    await BufferBodyWithTimeoutAsync(rep, cancellationToken).ConfigureAwait(false);

                if (typeof(TResult).Equals(typeString))
                    return ((await ReadBodyAsStringAsync(rep, cancellationToken).ConfigureAwait(false)) as TResult)!;

                // Kept so the ApiException can tell "server returned an error" apart from
                // "server returned 2xx but the body did not match TResult".
                Exception deserializeError;
                try
                {
                    // The body is buffered at this point: deserialize from it directly instead of building a
                    // string first, and re-read it as a string only when deserialization fails.
                    return await DeserializeBufferedBodyAsync<TResult>(rep, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    //jump to error, keeping the reason to attach to the ApiException
                    deserializeError = ex;
                }

                // Decoded with the same charset fallback as the deserializer: ReadAsStringAsync throws a raw
                // InvalidOperationException on an unknown charset, losing the deserialize error
                string rawBody = await ReadBodyAsStringAsync(rep, cancellationToken).ConfigureAwait(false);
                throw CreateApiException<TException>(rep, rawBody, deserializeError, false);
            }
            finally
            {
                rep.Dispose();
            }
        }

        /// <summary>
        /// Same charset fallback as the deserializer (see <see cref="GetBodyEncoding"/>): ReadAsStringAsync throws a
        /// raw InvalidOperationException on an unknown charset.
        /// </summary>
        static async Task<string> ReadBodyAsStringAsync(HttpResponseMessage rep, CancellationToken cancellationToken)
        {
#if NETFRAMEWORK || NETSTANDARD
            byte[] bytes = await rep.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
#else
            byte[] bytes = await rep.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
#endif
            return DecodeBody(bytes, bytes.Length, rep.Content, false);
        }

        static Task<Stream> ReadBodyAsStreamAsync(HttpResponseMessage rep, CancellationToken cancellationToken)
        {
#if NETFRAMEWORK || NETSTANDARD
            return rep.Content.ReadAsStreamAsync();
#else
            return rep.Content.ReadAsStreamAsync(cancellationToken);
#endif
        }

        async Task<TResult> DeserializeBufferedBodyAsync<TResult>(HttpResponseMessage rep, CancellationToken cancellationToken)
        {
            Stream stream = await ReadBodyAsStreamAsync(rep, cancellationToken).ConfigureAwait(false);
            using StreamReader streamReader = new StreamReader(stream, GetBodyEncoding(rep.Content), detectEncodingFromByteOrderMarks: true);
            using JsonTextReader jsonReader = new JsonTextReader(streamReader);
            JsonSerializer serializer = JsonSerializer.CreateDefault(_baseApi.DefaultJsonSerializerSettings);
            // JsonConvert.DeserializeObject(string) rejects trailing content after the JSON value: keep that
            serializer.CheckAdditionalContent = true;
            return serializer.Deserialize<TResult>(jsonReader)!;
        }

        /// <summary>
        /// Charset of the Content-Type, falling back to UTF-8 like <c>ReadAsStringAsync</c> does when it is
        /// missing. A byte order mark still wins (StreamReader detects it).
        /// </summary>
        static Encoding GetBodyEncoding(HttpContent content)
        {
            string? charset = content.Headers.ContentType?.CharSet;
            if (!string.IsNullOrWhiteSpace(charset))
            {
                try
                {
                    return Encoding.GetEncoding(charset!.Trim('"', '\'', ' '));
                }
                catch (ArgumentException)
                {
                }
            }
            return Encoding.UTF8;
        }

        /// <summary>
        /// Decodes a body with its charset (see <see cref="GetBodyEncoding"/>); a byte order mark wins.
        /// When <paramref name="isTruncated"/> the bytes were cut at an arbitrary point: an incomplete
        /// multi-byte sequence at the end is dropped instead of turning into U+FFFD.
        /// </summary>
        static string DecodeBody(byte[] bytes, int count, HttpContent content, bool isTruncated)
        {
            Encoding encoding = GetBodyEncoding(content);
            int offset = 0;
            foreach (Encoding bomEncoding in _bomEncodings)
            {
                byte[] preamble = bomEncoding.GetPreamble();
                if (StartsWith(bytes, count, preamble))
                {
                    encoding = bomEncoding;
                    offset = preamble.Length;
                    break;
                }
            }
            Decoder decoder = encoding.GetDecoder();
            char[] chars = new char[encoding.GetMaxCharCount(count - offset)];
            // flush: false keeps a trailing partial sequence inside the decoder rather than emitting U+FFFD
            int charCount = decoder.GetChars(bytes, offset, count - offset, chars, 0, flush: !isTruncated);
            return new string(chars, 0, charCount);
        }
        static bool StartsWith(byte[] bytes, int count, byte[] prefix)
        {
            if (count < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++)
                if (bytes[i] != prefix[i]) return false;
            return true;
        }
        // UTF-32 LE before UTF-16 LE: its BOM starts with the UTF-16 LE one
        static readonly Encoding[] _bomEncodings = new Encoding[]
        {
            new UTF8Encoding(true),
            new UTF32Encoding(false, true),
            new UTF32Encoding(true, true),
            new UnicodeEncoding(false, true),
            new UnicodeEncoding(true, true),
        };

        /// <summary>
        /// Reads at most <see cref="BaseApi.MaxErrorBodyBytes"/> bytes of an error body. With ResponseHeadersRead the read
        /// is bounded by HttpClient.Timeout, like the rest of the body.
        /// </summary>
        async Task<(string body, bool isTruncated)> ReadErrorBodyAsync(HttpResponseMessage rep, bool isStreaming, CancellationToken cancellationToken)
        {
            int maxBytes = _maxErrorBodyBytes ?? _baseApi.MaxErrorBodyBytes;
            TimeSpan timeout = _baseApi._httpClient.Timeout;
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            if (isStreaming && timeout != Timeout.InfiniteTimeSpan)
                deadline.CancelAfter(timeout);
            // Not every stream honours the token: disposing the response aborts the pending read on the connection
            CancellationTokenRegistration abort = isStreaming ? deadline.Token.Register(rep.Dispose) : default;

            MemoryStream buffer = new MemoryStream();
            try
            {
                Stream stream = await ReadBodyAsStreamAsync(rep, deadline.Token).ConfigureAwait(false);
                byte[] chunk = new byte[(int)Math.Min(16 * 1024, (long)maxBytes + 1)];
                // One byte past the cap tells "exactly at the cap" apart from "cut"
                long remaining = (long)maxBytes + 1;
                while (remaining > 0)
                {
                    int read = await stream.ReadAsync(chunk, 0, (int)Math.Min(chunk.Length, remaining), deadline.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    buffer.Write(chunk, 0, read);
                    remaining -= read;
                }
            }
            catch (Exception) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Reading the response body did not finish within HttpClient.Timeout ({timeout}).");
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw;
            }
            finally
            {
                // Disposed right after the read, not at the end of the method: a timeout firing later must not
                // dispose the response while its headers are still used to decode the body.
                // Dispose waits for a callback already running.
                abort.Dispose();
            }

            bool isTruncated = buffer.Length > maxBytes;
            int length = (int)Math.Min(buffer.Length, maxBytes);
            return (DecodeBody(buffer.GetBuffer(), length, rep.Content, isTruncated), isTruncated);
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
        ApiException CreateApiException<TException>(HttpResponseMessage rep, string? content, Exception? deserializeError, bool isRawBodyTruncated)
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
                    IsRawBodyTruncated = isRawBodyTruncated,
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
                    IsRawBodyTruncated = isRawBodyTruncated,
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