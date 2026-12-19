using Newtonsoft.Json;
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TqkLibrary.Http.Serialization
{
    /// <summary>
    /// JSON through Newtonsoft.Json: the default <see cref="BaseApi.Serializer"/>.
    /// </summary>
    public class NewtonsoftJsonApiSerializer : IApiSerializer
    {
        /// <summary>
        /// Instance with null settings (<see cref="JsonConvert.DefaultSettings"/> applies).
        /// </summary>
        public static NewtonsoftJsonApiSerializer Default { get; } = new NewtonsoftJsonApiSerializer();

        /// <summary>
        /// </summary>
        /// <param name="settings">Null uses <see cref="JsonConvert.DefaultSettings"/>. Do not change it after the serializer is in use.</param>
        public NewtonsoftJsonApiSerializer(JsonSerializerSettings? settings = null)
        {
            Settings = settings;
        }

        /// <summary>
        /// Settings used for request bodies, success bodies and error bodies.
        /// </summary>
        public JsonSerializerSettings? Settings { get; }

        /// <inheritdoc/>
        public virtual string MediaType => "application/json";

        static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <inheritdoc/>
        public virtual HttpContent Serialize(object value, Encoding encoding)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            if (encoding is null) throw new ArgumentNullException(nameof(encoding));

            if (encoding.CodePage != Encoding.UTF8.CodePage)
                return new StringContent(JsonConvert.SerializeObject(value, Settings), encoding, MediaType);

            // Serialize straight to UTF-8 bytes: skips the intermediate string (2 bytes per char) and the
            // copy StringContent makes of it. Still a byte array, so Content-Length is known (no chunked
            // transfer) and the body can be resent on redirect.
            MemoryStream buffer = new MemoryStream();
            using (StreamWriter streamWriter = new StreamWriter(buffer, Utf8NoBom, 1024, leaveOpen: true))
            using (JsonTextWriter jsonWriter = new JsonTextWriter(streamWriter))
            {
                JsonSerializer serializer = JsonSerializer.CreateDefault(Settings);
                jsonWriter.Formatting = serializer.Formatting;
                serializer.Serialize(jsonWriter, value, null);
            }
            ByteArrayContent content = new ByteArrayContent(buffer.GetBuffer(), 0, (int)buffer.Length);
            // Same header StringContent produces
            content.Headers.ContentType = new MediaTypeHeaderValue(MediaType) { CharSet = encoding.WebName };
            return content;
        }

        /// <inheritdoc/>
        public virtual Task<T> DeserializeAsync<T>(Stream body, Encoding encoding, CancellationToken cancellationToken)
        {
            // The body is buffered: a synchronous read does not block on the network
            using StreamReader streamReader = new StreamReader(body, encoding, detectEncodingFromByteOrderMarks: true, 1024, leaveOpen: true);
            using JsonTextReader jsonReader = new JsonTextReader(streamReader);
            JsonSerializer serializer = JsonSerializer.CreateDefault(Settings);
            // JsonConvert.DeserializeObject(string) rejects trailing content after the JSON value: keep that
            serializer.CheckAdditionalContent = true;
            return Task.FromResult(serializer.Deserialize<T>(jsonReader)!);
        }

        /// <inheritdoc/>
        public virtual T? DeserializeError<T>(string body)
            => JsonConvert.DeserializeObject<T>(body, Settings);

        /// <summary>
        /// Newtonsoft messages quote the offending value (e.g. <c>Could not convert string to integer: sk-...</c>,
        /// <c>Error converting value "sk-..." to type ...</c>), so only the exception type and the position are
        /// kept; the original exception, and its own inner chain, are dropped.
        /// </summary>
        public virtual Exception RedactException(Exception exception)
        {
            const string omitted = "message omitted: sensitive body";
            switch (exception)
            {
                case JsonReaderException reader:
                    return new JsonReaderException(
                        $"{exception.GetType().FullName} ({omitted}). Path '{reader.Path}', line {reader.LineNumber}, position {reader.LinePosition}.",
                        reader.Path ?? string.Empty, reader.LineNumber, reader.LinePosition, null);
                case JsonSerializationException serialization:
                    return new JsonSerializationException(
                        $"{exception.GetType().FullName} ({omitted}). Path '{serialization.Path}', line {serialization.LineNumber}, position {serialization.LinePosition}.",
                        serialization.Path ?? string.Empty, serialization.LineNumber, serialization.LinePosition, null);
                default:
                    return new Exception($"{exception.GetType().FullName} ({omitted}).");
            }
        }
    }
}
