using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TqkLibrary.Http.Serialization
{
    /// <summary>
    /// Turns request bodies into <see cref="HttpContent"/> and response bodies back into objects for a
    /// <see cref="BaseApi"/> (see <see cref="BaseApi.Serializer"/>).
    /// <para>
    /// Built in: <see cref="NewtonsoftJsonApiSerializer"/> (the default) and, on net8.0,
    /// <c>SystemTextJsonApiSerializer</c>. Implement this interface to plug in another library or format.
    /// Implementations must be thread-safe: one instance serves every request of the api.
    /// </para>
    /// </summary>
    public interface IApiSerializer
    {
        /// <summary>
        /// Media type of the bodies this serializer writes and reads, e.g. <c>application/json</c>. Used as the
        /// default <c>Accept</c> header when the request and the client set none.
        /// </summary>
        string MediaType { get; }

        /// <summary>
        /// Serializes <paramref name="value"/> (by its runtime type) into a request body, with its Content-Type set.
        /// Prefer a buffered content (known Content-Length) so the body can be resent on redirect.
        /// </summary>
        /// <param name="value">Never null.</param>
        /// <param name="encoding">Text encoding of the body.</param>
        HttpContent Serialize(object value, Encoding encoding);

        /// <summary>
        /// Deserializes a success response body. The body is already buffered in memory when this is called.
        /// Trailing content after the value must be rejected. Throw on malformed input: the caller turns the
        /// exception into an <see cref="Exceptions.ApiException"/> of kind <see cref="Enums.ApiErrorKind.DeserializeFailed"/>.
        /// </summary>
        /// <typeparam name="T">Any type, including value types.</typeparam>
        /// <param name="body">The body, positioned at its start. Do not dispose it.</param>
        /// <param name="encoding">Charset of the Content-Type, UTF-8 when missing or unknown. A byte order mark should win.</param>
        /// <param name="cancellationToken"></param>
        Task<T> DeserializeAsync<T>(Stream body, Encoding encoding, CancellationToken cancellationToken);

        /// <summary>
        /// Deserializes an error body (already decoded to text, possibly truncated) into <typeparamref name="T"/>.
        /// Throw when it does not parse: the exception becomes <see cref="Exception.InnerException"/> of the
        /// <see cref="Exceptions.ApiException"/>, whose <see cref="Exceptions.ApiException.RawBody"/> still holds the text.
        /// </summary>
        T? DeserializeError<T>(string body);

        /// <summary>
        /// Rewrites a deserialization exception of a body marked sensitive (see
        /// <see cref="RequestBuilder.WithSensitiveSuccessBody"/>) so that it carries no value from the body:
        /// parser messages often quote the offending value. Keep only the type and the position.
        /// </summary>
        Exception RedactException(Exception exception);
    }
}
