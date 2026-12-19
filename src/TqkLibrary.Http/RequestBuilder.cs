using Microsoft.Extensions.Logging;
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
using TqkLibrary.Http.Serialization;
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
            this._httpClient = baseApi.HttpClient;
        }
        HttpClient _httpClient { get; }
        HttpContent? _httpContent = null;
        bool _httpContentDispose = true;

        // In insertion order; a name may repeat (one entry per value)
        readonly List<KeyValuePair<string, string>> _headers = new List<KeyValuePair<string, string>>();
        HttpMethod? _method = null;
        Uri? _uri = null;
        Uri? _resolvedUri = null;

        /// <summary>
        /// Sets the method and the url of the request. A relative url is resolved against <see cref="HttpClient.BaseAddress"/>.
        /// A <see cref="string"/> or a <see cref="Uri"/> converts implicitly to <see cref="UrlBuilder"/>.
        /// </summary>
        /// <param name="method"></param>
        /// <param name="url"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithUrl(HttpMethod method, UrlBuilder url)
        {
            if (url is null) throw new ArgumentNullException(nameof(url));
            this._method = method ?? throw new ArgumentNullException(nameof(method));
            this._uri = (Uri)url;
            return this;
        }

        /// <summary>
        /// <see cref="WithUrl"/> with <see cref="HttpMethod.Get"/>.
        /// </summary>
        public RequestBuilder Get(UrlBuilder url) => WithUrl(HttpMethod.Get, url);

        /// <summary>
        /// <see cref="WithUrl"/> with <see cref="HttpMethod.Post"/>. Set the body with <see cref="WithJsonBody(object)"/> or <see cref="WithBody"/>.
        /// </summary>
        public RequestBuilder Post(UrlBuilder url) => WithUrl(HttpMethod.Post, url);

        /// <summary>
        /// <see cref="WithUrl"/> with <see cref="HttpMethod.Put"/>.
        /// </summary>
        public RequestBuilder Put(UrlBuilder url) => WithUrl(HttpMethod.Put, url);

        /// <summary>
        /// <see cref="WithUrl"/> with the PATCH method.
        /// </summary>
        public RequestBuilder Patch(UrlBuilder url) => WithUrl(_patch, url);
        static readonly HttpMethod _patch = new HttpMethod("PATCH");

        /// <summary>
        /// <see cref="WithUrl"/> with <see cref="HttpMethod.Delete"/>.
        /// </summary>
        public RequestBuilder Delete(UrlBuilder url) => WithUrl(HttpMethod.Delete, url);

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

            HttpContent content = _baseApi.Serializer.Serialize(obj, encoding);

            // The body may hold credentials (login, password change, tokens): log its shape only, never its value
            this._baseApi.Logger?.LogTrace($"{nameof(WithJsonBody)}: {{type}}, {{length}} bytes", obj.GetType().FullName, content.Headers.ContentLength);
            this._httpContent = content;
            this._httpContentDispose = true;
            return this;
        }

        /// <summary>
        /// Adds a value to the header <paramref name="name"/>; calling it again with the same name adds another value
        /// (use <see cref="SetHeader"/> to replace). Content headers (Content-Type, Content-Language...) go to the body:
        /// the first value set here replaces the one the content already carries (e.g. the Content-Type of a
        /// <see cref="StringContent"/>), and setting one without a body throws when the request is sent.
        /// <para>Values are not validated. Authorization, Proxy-Authorization and Cookie are masked in the trace log.</para>
        /// <para>Content headers are written into the <see cref="HttpContent"/> itself, even one passed with
        /// <c>WithBody(content, dispose: false)</c>: the caller's content keeps those headers after the request.</para>
        /// </summary>
        /// <param name="name"></param>
        /// <param name="value"></param>
        /// <returns></returns>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithHeader(string name, string value)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            if (value is null) throw new ArgumentNullException(nameof(value));
            _headers.Add(new KeyValuePair<string, string>(name, value));
            return this;
        }

        /// <summary>
        /// Adds several values to the header <paramref name="name"/>. See <see cref="WithHeader(string, string)"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithHeader(string name, IEnumerable<string> values)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            if (values is null) throw new ArgumentNullException(nameof(values));
            foreach (string value in values)
                WithHeader(name, value);
            return this;
        }

        /// <summary>
        /// Adds every header of <paramref name="headers"/>. See <see cref="WithHeader(string, string)"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder WithHeaders(IEnumerable<KeyValuePair<string, string>> headers)
        {
            if (headers is null) throw new ArgumentNullException(nameof(headers));
            foreach (KeyValuePair<string, string> header in headers)
                WithHeader(header.Key, header.Value);
            return this;
        }

        /// <summary>
        /// Sets the header <paramref name="name"/> to <paramref name="value"/>, dropping the values added earlier on
        /// this builder under that name (case-insensitive). See <see cref="WithHeader(string, string)"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException"></exception>
        public RequestBuilder SetHeader(string name, string value)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            if (value is null) throw new ArgumentNullException(nameof(value));
            _headers.RemoveAll(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase));
            return WithHeader(name, value);
        }

        /// <summary>
        /// Reads headers copied from the Chrome DevTools "Request Headers" view (name line ending with ':', then the
        /// value line) and sets each with <see cref="SetHeader"/>.
        /// </summary>
        /// <exception cref="ArgumentNullException"></exception>
        /// <exception cref="InvalidOperationException"></exception>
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

                SetHeader(header!, data!);
            }
            return this;
        }

        /// <summary>
        /// Sends the request and returns the raw response WITHOUT checking its status. The caller owns the
        /// response and must dispose it. Honors <see cref="WithCompletionOption"/> (default: body buffered).
        /// Prefer the <c>Execute*Async</c> methods, which check the status and read the body.
        /// </summary>
        /// <exception cref="InvalidOperationException"></exception>
        public Task<HttpResponseMessage> SendAsync(CancellationToken cancellationToken = default)
            => SendCoreAsync(_completionOption, cancellationToken);

        /// <summary>True when <paramref name="name"/> is a valid content header name (Content-Type, Content-Length...).</summary>
        static bool IsContentHeaderName(string name)
        {
            using ByteArrayContent probe = new ByteArrayContent(Array.Empty<byte>());
            return probe.Headers.TryAddWithoutValidation(name, string.Empty);
        }

        async Task<HttpResponseMessage> SendCoreAsync(HttpCompletionOption completionOption, CancellationToken cancellationToken)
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

                // Content headers already replaced once: the following values of the same name are added
                HashSet<string>? replacedContentHeaders = null;
                foreach (KeyValuePair<string, string> header in _headers)
                {
                    this._baseApi.Logger?.LogTrace("Header: {key}: {value}", header.Key, IsSecretHeader(header.Key) ? "***" : header.Value);
                    if (httpRequestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value))
                        continue;

                    // Content-Type, Content-Length... belong to the content headers, not the request headers.
                    // TryAddWithoutValidation also returns false for an invalid name (space, colon...): tell the two apart.
                    if (!IsContentHeaderName(header.Key))
                        throw new InvalidOperationException($"Cannot add header '{header.Key}' to the request: it is not a valid header name.");
                    if (httpRequestMessage.Content is null)
                        throw new InvalidOperationException($"Cannot add header '{header.Key}' to the request: it is a content header and the request has no body.");
                    replacedContentHeaders ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    // Content-Type is usually already set by StringContent: replace it instead of adding a second value
                    if (replacedContentHeaders.Add(header.Key))
                        httpRequestMessage.Content.Headers.Remove(header.Key);
                    if (!httpRequestMessage.Content.Headers.TryAddWithoutValidation(header.Key, header.Value))
                        throw new InvalidOperationException($"Cannot add header '{header.Key}' to the request.");
                }

                if (httpRequestMessage.Headers.Accept.Count == 0 && _httpClient.DefaultRequestHeaders.Accept.Count == 0)
                    httpRequestMessage.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(_baseApi.Serializer.MediaType));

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
        /// issued token). If that body then fails to deserialize (<see cref="ExecuteJsonAsync{T}"/>), the thrown <see cref="ApiException"/>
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


        /// <summary>
        /// Executes the request and expects no body: checks the status (unless <see cref="WithCheckStatusCode"/>
        /// turned it off), throws <see cref="ApiException{T}"/> of <see cref="string"/> on a non-success status,
        /// and disposes the response. For 204 No Content and other calls whose body does not matter.
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task ExecuteAsync(CancellationToken cancellationToken = default)
            => ExecuteAsync<string>(cancellationToken);

        /// <summary>
        /// Same as <see cref="ExecuteAsync(CancellationToken)"/>, with the error body deserialized into
        /// <see cref="ApiException{T}.Body"/> of <typeparamref name="TError"/>.
        /// <para>The type parameter is the ERROR type, not a result type: use <see cref="ExecuteJsonAsync{T, TError}"/> to read a result.</para>
        /// </summary>
        /// <typeparam name="TError">Type of the error body; <see cref="string"/> keeps it as text.</typeparam>
        /// <exception cref="ApiException"></exception>
        public Task ExecuteAsync<TError>(CancellationToken cancellationToken = default)
            => ExecuteCoreAsync<bool, TError>(static (_, _) => Task.FromResult(true), ResponseMode.NoBody, cancellationToken);

        /// <summary>
        /// Executes the request and deserializes the success body with <see cref="BaseApi.Serializer"/>.
        /// Any <typeparamref name="T"/> works, value types included (int, bool, Guid...). A body that does not match
        /// throws <see cref="ApiException"/> of kind <see cref="ApiErrorKind.DeserializeFailed"/> with the raw body.
        /// <para>For a JSON string response use <c>ExecuteJsonAsync&lt;string&gt;</c>; for the body as plain text use <see cref="ExecuteStringAsync(CancellationToken)"/>.</para>
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<T> ExecuteJsonAsync<T>(CancellationToken cancellationToken = default)
            => ExecuteJsonAsync<T, string>(cancellationToken);

        /// <summary>
        /// Same as <see cref="ExecuteJsonAsync{T}(CancellationToken)"/>, with the error body of a non-success status
        /// deserialized into <see cref="ApiException{T}.Body"/> of <typeparamref name="TError"/>.
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<T> ExecuteJsonAsync<T, TError>(CancellationToken cancellationToken = default)
            => ExecuteCoreAsync<T, TError>(ReadJsonAsync<T, TError>, ResponseMode.Buffered, cancellationToken);

        /// <summary>
        /// Executes the request and returns the body as text, decoded with the Content-Type charset (UTF-8 when
        /// missing or unknown; a byte order mark wins).
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<string> ExecuteStringAsync(CancellationToken cancellationToken = default)
            => ExecuteStringAsync<string>(cancellationToken);

        /// <summary>
        /// Same as <see cref="ExecuteStringAsync(CancellationToken)"/>, with a typed error body.
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<string> ExecuteStringAsync<TError>(CancellationToken cancellationToken = default)
            => ExecuteCoreAsync<string, TError>(ReadBodyAsStringAsync, ResponseMode.Buffered, cancellationToken);

        /// <summary>
        /// Executes the request and returns the body as bytes.
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<byte[]> ExecuteBytesAsync(CancellationToken cancellationToken = default)
            => ExecuteBytesAsync<string>(cancellationToken);

        /// <summary>
        /// Same as <see cref="ExecuteBytesAsync(CancellationToken)"/>, with a typed error body.
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<byte[]> ExecuteBytesAsync<TError>(CancellationToken cancellationToken = default)
            => ExecuteCoreAsync<byte[], TError>(ReadBodyAsBytesAsync, ResponseMode.Buffered, cancellationToken);

        /// <summary>
        /// Executes the request with <see cref="HttpCompletionOption.ResponseHeadersRead"/> (whatever
        /// <see cref="WithCompletionOption"/> says) and returns the body as a stream that OWNS the response:
        /// dispose the stream to release the connection.
        /// <para>
        /// <see cref="HttpClient.Timeout"/> does not cover reading this stream; wrap it in
        /// <see cref="DeadlineStream"/> or pass a token to the reads to bound it. An error status is still checked
        /// before the stream is returned.
        /// </para>
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<Stream> ExecuteStreamAsync(CancellationToken cancellationToken = default)
            => ExecuteStreamAsync<string>(cancellationToken);

        /// <summary>
        /// Same as <see cref="ExecuteStreamAsync(CancellationToken)"/>, with a typed error body.
        /// </summary>
        /// <exception cref="ApiException"></exception>
        public Task<Stream> ExecuteStreamAsync<TError>(CancellationToken cancellationToken = default)
            => ExecuteCoreAsync<Stream, TError>(ReadBodyAsResponseStreamAsync, ResponseMode.Stream, cancellationToken);

        enum ResponseMode
        {
            /// <summary>Body buffered (under HttpClient.Timeout) before it is read; response disposed after.</summary>
            Buffered,
            /// <summary>ResponseHeadersRead, success body not read; response disposed.</summary>
            NoBody,
            /// <summary>ResponseHeadersRead; the result owns the response.</summary>
            Stream,
        }

        async Task<T> ExecuteCoreAsync<T, TError>(Func<HttpResponseMessage, CancellationToken, Task<T>> readBody, ResponseMode mode, CancellationToken cancellationToken)
        {
            // Handing the stream to the caller requires ResponseHeadersRead: do not buffer it first.
            // NoBody never reads a success body: do not buffer it either (the error body is still read up to the cap).
            HttpCompletionOption completionOption = mode == ResponseMode.Stream || mode == ResponseMode.NoBody
                ? HttpCompletionOption.ResponseHeadersRead
                : _completionOption;
            bool isStreaming = completionOption == HttpCompletionOption.ResponseHeadersRead;

            HttpResponseMessage rep = await SendCoreAsync(completionOption, cancellationToken).ConfigureAwait(false);
            bool keepResponse = false;
            try
            {
                if (_isCheckStatusCode && !rep.IsSuccessStatusCode)
                {
                    // Error body: read only up to the cap, an error page can be huge and only its start helps
                    (string errorBody, bool isTruncated) = await ReadErrorBodyAsync(rep, isStreaming, cancellationToken).ConfigureAwait(false);
                    throw CreateApiException<TError>(rep, errorBody, null, isTruncated);
                }

                switch (mode)
                {
                    case ResponseMode.NoBody:
                        return await readBody(rep, cancellationToken).ConfigureAwait(false);

                    case ResponseMode.Stream:
                        T stream = await readBody(rep, cancellationToken).ConfigureAwait(false);
                        keepResponse = true;
                        return stream;

                    default:
                        // With ResponseHeadersRead (WithCompletionOption) HttpClient.Timeout no longer covers the body:
                        // buffer it under the same deadline so a half-open connection cannot hang here.
                        if (isStreaming)
                            await BufferBodyWithTimeoutAsync(rep, cancellationToken).ConfigureAwait(false);
                        return await readBody(rep, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                if (!keepResponse) rep.Dispose();
            }
        }

        async Task<T> ReadJsonAsync<T, TError>(HttpResponseMessage rep, CancellationToken cancellationToken)
        {
            // Kept so the ApiException can tell "server returned an error" apart from
            // "server returned 2xx but the body did not match T".
            Exception deserializeError;
            try
            {
                // The body is buffered at this point: deserialize from it directly instead of building a
                // string first, and re-read it as a string only when deserialization fails.
                return await DeserializeBufferedBodyAsync<T>(rep, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                deserializeError = ex;
            }

            // Decoded with the same charset fallback as the deserializer: ReadAsStringAsync throws a raw
            // InvalidOperationException on an unknown charset, losing the deserialize error
            string rawBody = await ReadBodyAsStringAsync(rep, cancellationToken).ConfigureAwait(false);
            throw CreateApiException<TError>(rep, rawBody, deserializeError, false);
        }

        static Task<byte[]> ReadBodyAsBytesAsync(HttpResponseMessage rep, CancellationToken cancellationToken)
        {
#if NETFRAMEWORK || NETSTANDARD
            return rep.Content.ReadAsByteArrayAsync();
#else
            return rep.Content.ReadAsByteArrayAsync(cancellationToken);
#endif
        }

        static async Task<Stream> ReadBodyAsResponseStreamAsync(HttpResponseMessage rep, CancellationToken cancellationToken)
        {
            Stream stream = await ReadBodyAsStreamAsync(rep, cancellationToken).ConfigureAwait(false);
            return new HttpResponseStreamWrapper(rep, stream);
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
            return await _baseApi.Serializer.DeserializeAsync<TResult>(stream, GetBodyEncoding(rep.Content), cancellationToken).ConfigureAwait(false);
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
            TimeSpan timeout = _baseApi.HttpClient.Timeout;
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
            TimeSpan timeout = _baseApi.HttpClient.Timeout;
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
        {
            ApiErrorKind kind = deserializeError is null ? ApiErrorKind.HttpStatus : ApiErrorKind.DeserializeFailed;
            bool isBodySensitive = _isSuccessBodySensitive && rep.IsSuccessStatusCode;
            if (isBodySensitive && deserializeError is not null) deserializeError = _baseApi.Serializer.RedactException(deserializeError);
            Uri? requestUri = rep.RequestMessage?.RequestUri ?? _resolvedUri ?? _uri;

            if (typeof(TException) == typeof(string))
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

            TException? body = default;
            Exception? innerException = deserializeError;
            // A secret 2xx body is not an error body: parsing it into TException would only copy the secret
            // into Body.
            if (!isBodySensitive)
            {
                try
                {
                    body = _baseApi.Serializer.DeserializeError<TException>(content!);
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
    }
}