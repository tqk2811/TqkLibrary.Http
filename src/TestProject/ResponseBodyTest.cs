using System.Net;
using System.Text;
using TqkLibrary.Http;
using TqkLibrary.Http.Enums;
using TqkLibrary.Http.Exceptions;

namespace TestProject
{
    [TestClass]
    public class ResponseBodyTest
    {
        public class Item
        {
            public string? Name { get; set; }
            public int Value { get; set; }
        }

        class StubApi : BaseApi
        {
            public StubApi(Func<HttpRequestMessage, HttpResponseMessage> respond) : base(new Handler(respond), true) { }
            public new RequestBuilder Build() => base.Build();
            public int MaxErrorBytes { set => MaxErrorBodyBytes = value; }
            public TimeSpan Timeout { set => _httpClient.Timeout = value; }

            class Handler : HttpMessageHandler
            {
                readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
                public Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
                protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                {
                    HttpResponseMessage response = _respond(request);
                    response.RequestMessage ??= request;
                    return Task.FromResult(response);
                }
            }
        }

        /// <summary>Endless body, counting what was read from it.</summary>
        class EndlessStream : Stream
        {
            public long ReadBytes;
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                buffer.AsSpan(offset, count).Fill((byte)'x');
                ReadBytes += count;
                return count;
            }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        static HttpResponseMessage Response(HttpStatusCode code, string body, Encoding? encoding = null, string mediaType = "application/json")
            => new HttpResponseMessage(code) { Content = new StringContent(body, encoding ?? Encoding.UTF8, mediaType) };

        [TestMethod]
        public async Task Execute_Json_DeserializesFromBody()
        {
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.OK, "{\"Name\":\"Tiếng Việt\",\"Value\":7}", Encoding.Unicode));

            Item item = await api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<Item>();

            Assert.AreEqual("Tiếng Việt", item.Name);
            Assert.AreEqual(7, item.Value);
        }

        [TestMethod]
        public async Task Execute_JsonWithTrailingContent_ReportsDeserializeFailedWithRawBody()
        {
            const string body = "{\"Name\":\"a\"} trailing";
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.OK, body));

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<Item>());

            Assert.AreEqual(ApiErrorKind.DeserializeFailed, exception.Kind);
            Assert.AreEqual(body, exception.RawBody);
            Assert.IsFalse(exception.IsRawBodyTruncated);
        }

        [TestMethod]
        public async Task Execute_BadJsonWithUnknownCharset_KeepsDeserializeErrorAndRawBody()
        {
            const string body = "not json";
            using StubApi api = new StubApi(_ =>
            {
                ByteArrayContent content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
                content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=no-such-charset");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            });

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<Item>());

            Assert.AreEqual(ApiErrorKind.DeserializeFailed, exception.Kind);
            Assert.AreEqual(body, exception.RawBody);
            Assert.IsInstanceOfType(exception.InnerException, typeof(Newtonsoft.Json.JsonException));
        }

        [TestMethod]
        public async Task Execute_StringWithUnknownCharset_DecodesWithUtf8Fallback()
        {
            const string body = "Tiếng Việt";
            using StubApi api = new StubApi(_ =>
            {
                ByteArrayContent content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
                content.Headers.TryAddWithoutValidation("Content-Type", "text/plain; charset=no-such-charset");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            });

            string result = await api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<string>();

            Assert.AreEqual(body, result);
        }

        [TestMethod]
        public async Task Execute_StringWithBom_UsesBomEncoding()
        {
            const string body = "Tiếng Việt";
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.OK, body, Encoding.Unicode, "text/plain"));

            string result = await api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<string>();

            Assert.AreEqual(body, result);
        }

        [TestMethod]
        public async Task Execute_ErrorBodyCutInsideMultiByteChar_DropsPartialChar()
        {
            // "é" is 2 bytes in UTF-8: a 3 byte cap ends in the middle of the second one
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.InternalServerError, "ééé", mediaType: "text/plain"));

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").WithMaxErrorBodyBytes(3).ExecuteAsync<string>());

            Assert.AreEqual("é", exception.RawBody);
            Assert.IsTrue(exception.IsRawBodyTruncated);
        }

        [TestMethod]
        public async Task Execute_ErrorBodyUnderCap_IsNotTruncatedAndDeserialized()
        {
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.BadRequest, "{\"Name\":\"bad\",\"Value\":1}"));

            ApiException<Item> exception = await Assert.ThrowsExceptionAsync<ApiException<Item>>(
                () => api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<Item, Item>());

            Assert.IsFalse(exception.IsRawBodyTruncated);
            Assert.AreEqual("bad", exception.Body!.Name);
        }

        [TestMethod]
        public async Task Execute_ErrorBodyOverCap_IsCutAndFlagged()
        {
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.InternalServerError, new string('a', 100_000), mediaType: "text/plain"));

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<string>());

            Assert.AreEqual(64 * 1024, exception.RawBody!.Length);
            Assert.IsTrue(exception.IsRawBodyTruncated);
            StringAssert.Contains(exception.Message, "truncated");
        }

        [TestMethod]
        public async Task Execute_ErrorBodyExactlyAtCap_IsNotTruncated()
        {
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.InternalServerError, "0123456789", mediaType: "text/plain"));
            api.MaxErrorBytes = 10;

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<string>());

            Assert.AreEqual("0123456789", exception.RawBody);
            Assert.IsFalse(exception.IsRawBodyTruncated);
        }

        [TestMethod]
        public async Task Execute_WithMaxErrorBodyBytes_OverridesApiCap()
        {
            using StubApi api = new StubApi(_ => Response(HttpStatusCode.InternalServerError, "0123456789", mediaType: "text/plain"));

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").WithMaxErrorBodyBytes(4).ExecuteAsync<string>());

            Assert.AreEqual("0123", exception.RawBody);
            Assert.IsTrue(exception.IsRawBodyTruncated);
        }

        [TestMethod]
        public async Task Execute_EndlessErrorBodyWithHeadersRead_StopsAtCap()
        {
            EndlessStream source = new EndlessStream();
            using StubApi api = new StubApi(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StreamContent(source) });
            api.MaxErrorBytes = 1000;
            api.Timeout = TimeSpan.FromSeconds(5);

            Task<string> call = api.Build()
                .WithUrlGet("http://localhost/x")
                .WithCompletionOption(HttpCompletionOption.ResponseHeadersRead)
                .ExecuteAsync<string>();

            Assert.AreSame(call, await Task.WhenAny(call, Task.Delay(10_000)), "an endless error body must not be read to the end");
            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(() => call);
            Assert.AreEqual(1000, exception.RawBody!.Length);
            Assert.IsTrue(exception.IsRawBodyTruncated);
            Assert.IsTrue(source.ReadBytes < 64 * 1024, $"read {source.ReadBytes} bytes");
        }
    }
}
