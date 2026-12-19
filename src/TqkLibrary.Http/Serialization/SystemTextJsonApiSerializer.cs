#if NET8_0_OR_GREATER
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TqkLibrary.Http.Serialization
{
    /// <summary>
    /// JSON through System.Text.Json. Only on net8.0 and later, where System.Text.Json ships with the runtime
    /// (on netstandard2.0 it would add a package and its dependencies; implement <see cref="IApiSerializer"/>
    /// yourself there if needed). Set it with <c>Serializer = new SystemTextJsonApiSerializer()</c>.
    /// </summary>
    public class SystemTextJsonApiSerializer : IApiSerializer
    {
        /// <summary>
        /// </summary>
        /// <param name="options">Null uses <see cref="JsonSerializerDefaults.Web"/> (camelCase, case-insensitive
        /// property names, numbers allowed as strings), the same defaults as <c>System.Net.Http.Json</c>.</param>
        public SystemTextJsonApiSerializer(JsonSerializerOptions? options = null)
        {
            Options = options ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        }

        /// <summary>
        /// Options used for request bodies, success bodies and error bodies.
        /// </summary>
        public JsonSerializerOptions Options { get; }

        /// <inheritdoc/>
        public virtual string MediaType => "application/json";

        /// <inheritdoc/>
        public virtual HttpContent Serialize(object value, Encoding encoding)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            if (encoding is null) throw new ArgumentNullException(nameof(encoding));

            if (encoding.CodePage != Encoding.UTF8.CodePage)
                return new StringContent(JsonSerializer.Serialize(value, value.GetType(), Options), encoding, MediaType);

            ByteArrayContent content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(value, value.GetType(), Options));
            content.Headers.ContentType = new MediaTypeHeaderValue(MediaType) { CharSet = encoding.WebName };
            return content;
        }

        /// <inheritdoc/>
        public virtual async Task<T> DeserializeAsync<T>(Stream body, Encoding encoding, CancellationToken cancellationToken)
        {
            // System.Text.Json reads UTF-8 only (it skips a UTF-8 BOM): transcode anything else
            encoding = DetectBom(body) ?? encoding;
            if (encoding.CodePage == Encoding.UTF8.CodePage)
                return (await JsonSerializer.DeserializeAsync<T>(body, Options, cancellationToken).ConfigureAwait(false))!;

            await using Stream utf8 = Encoding.CreateTranscodingStream(body, encoding, Encoding.UTF8, leaveOpen: true);
            return (await JsonSerializer.DeserializeAsync<T>(utf8, Options, cancellationToken).ConfigureAwait(false))!;
        }

        static Encoding? DetectBom(Stream body)
        {
            if (!body.CanSeek) return null;
            long start = body.Position;
            Span<byte> head = stackalloc byte[4];
            int read = body.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            head = head.Slice(0, read);
            body.Position = start;
            // UTF-32 LE before UTF-16 LE: its BOM starts with the UTF-16 LE one
            if (head.StartsWith(new byte[] { 0xFF, 0xFE, 0, 0 })) return new UTF32Encoding(false, true);
            if (head.StartsWith(new byte[] { 0, 0, 0xFE, 0xFF })) return new UTF32Encoding(true, true);
            if (head.StartsWith(new byte[] { 0xFF, 0xFE })) return new UnicodeEncoding(false, true);
            if (head.StartsWith(new byte[] { 0xFE, 0xFF })) return new UnicodeEncoding(true, true);
            if (head.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) return Encoding.UTF8;
            return null;
        }

        /// <inheritdoc/>
        public virtual T? DeserializeError<T>(string body)
            => JsonSerializer.Deserialize<T>(body, Options);

        /// <summary>
        /// Keeps only the exception type and, for a <see cref="JsonException"/>, the position.
        /// </summary>
        public virtual Exception RedactException(Exception exception)
        {
            const string omitted = "message omitted: sensitive body";
            if (exception is JsonException json)
                return new JsonException(
                    $"{exception.GetType().FullName} ({omitted}). Path '{json.Path}', line {json.LineNumber}, position {json.BytePositionInLine}.",
                    json.Path, json.LineNumber, json.BytePositionInLine);
            return new Exception($"{exception.GetType().FullName} ({omitted}).");
        }
    }
}
#endif
