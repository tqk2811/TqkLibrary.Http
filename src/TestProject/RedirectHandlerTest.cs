using System.Net;
using TqkLibrary.Http.HttpClientHandles;

namespace TestProject
{
    [TestClass]
    public class RedirectHandlerTest
    {
        class StubHandler : HttpMessageHandler
        {
            readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond;
            public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();
            public StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) => _respond = respond;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request);
                HttpResponseMessage response = await _respond(request);
                response.RequestMessage ??= request;
                return response;
            }
        }

        /// <summary>A stream that can be read once only, like a network or pipe source.</summary>
        class ForwardOnlyStream : MemoryStream
        {
            public ForwardOnlyStream(byte[] data) : base(data) { }
            public override bool CanSeek => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => base.Position; set => throw new NotSupportedException(); }
            public override long Seek(long offset, SeekOrigin loc) => throw new NotSupportedException();
        }

        /// <summary>Writes the content the way a transport does: CopyToAsync, without buffering it.</summary>
        static async Task<string?> SerializeLikeTransportAsync(HttpContent? content)
        {
            if (content is null) return null;
            using MemoryStream target = new MemoryStream();
            await content.CopyToAsync(target);
            return System.Text.Encoding.UTF8.GetString(target.ToArray());
        }

        static HttpResponseMessage Redirect(HttpStatusCode code, string location)
        {
            HttpResponseMessage response = new HttpResponseMessage(code);
            response.Headers.Location = new Uri(location);
            return response;
        }

        [TestMethod]
        public async Task Redirect_307WithForwardOnlyStreamContent_ResendsBody()
        {
            List<string?> bodies = new List<string?>();
            using StubHandler inner = new StubHandler(async request =>
            {
                bodies.Add(await SerializeLikeTransportAsync(request.Content));
                return request.RequestUri!.AbsolutePath == "/start"
                    ? Redirect(HttpStatusCode.TemporaryRedirect, "http://localhost/end")
                    : new HttpResponseMessage(HttpStatusCode.OK);
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);
            StreamContent content = new StreamContent(new ForwardOnlyStream(System.Text.Encoding.UTF8.GetBytes("upload")));

            using HttpResponseMessage response = await client.PostAsync("http://localhost/start", content);

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            CollectionAssert.AreEqual(new[] { "upload", "upload" }, bodies);
        }

        [TestMethod]
        public async Task Redirect_307ForwardOnlyStreamWithoutBuffering_ReturnsRedirect()
        {
            using StubHandler inner = new StubHandler(async request =>
            {
                await SerializeLikeTransportAsync(request.Content);
                return Redirect(HttpStatusCode.TemporaryRedirect, "http://localhost/end");
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner) { BufferUnknownLengthContent = false }, false);
            StreamContent content = new StreamContent(new ForwardOnlyStream(System.Text.Encoding.UTF8.GetBytes("upload")));

            using HttpResponseMessage response = await client.PostAsync("http://localhost/start", content);

            Assert.AreEqual(HttpStatusCode.TemporaryRedirect, response.StatusCode);
            Assert.AreEqual(1, inner.Requests.Count);
        }

        [DataTestMethod]
        [DataRow("http://other.local/end", false, DisplayName = "other host")]
        [DataRow("http://localhost:8080/end", false, DisplayName = "other port")]
        [DataRow("https://localhost/end", false, DisplayName = "other scheme")]
        [DataRow("http://localhost/end", true, DisplayName = "same origin")]
        public async Task Redirect_Authorization_KeptOnlyForSameOrigin(string location, bool expectAuthorization)
        {
            using StubHandler inner = new StubHandler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/start"
                ? Redirect(HttpStatusCode.Redirect, location)
                : new HttpResponseMessage(HttpStatusCode.OK)));
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "http://localhost/start");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "secret");
            request.Headers.TryAddWithoutValidation("X-Custom", "1");

            using HttpResponseMessage response = await client.SendAsync(request);

            Assert.AreEqual(2, inner.Requests.Count);
            HttpRequestMessage second = inner.Requests[1];
            Assert.AreEqual(expectAuthorization, second.Headers.Authorization is not null);
            Assert.AreEqual("1", second.Headers.GetValues("X-Custom").Single(), "other headers must still be copied");
        }

        /// <summary>Forward-only source of <c>length</c> bytes generated on the fly, never held in memory.</summary>
        class GeneratedStream : Stream
        {
            readonly long _length;
            long _position;
            public GeneratedStream(long length) => _length = length;
            public static byte ByteAt(long index) => (byte)(index * 31 + 7);
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                int n = (int)Math.Min(count, _length - _position);
                for (int i = 0; i < n; i++) buffer[offset + i] = ByteAt(_position + i);
                _position += n;
                return n;
            }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        /// <summary>Checks every byte against <see cref="GeneratedStream"/> without storing it.</summary>
        class VerifyingStream : Stream
        {
            public long Count;
            public bool Intact = true;
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => Count;
            public override long Position { get => Count; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count)
            {
                for (int i = 0; i < count; i++)
                    if (buffer[offset + i] != GeneratedStream.ByteAt(Count + i)) Intact = false;
                Count += count;
            }
        }

        [DataTestMethod]
        [DataRow(0L)]
        [DataRow(1000L)]
        [DataRow(1024L * 1024)]
        public async Task Redirect_307UnknownLengthWithinLimit_ResendsBodyIntact(long length)
        {
            List<(long Count, bool Intact)> bodies = new List<(long, bool)>();
            using StubHandler inner = new StubHandler(async request =>
            {
                VerifyingStream target = new VerifyingStream();
                await request.Content!.CopyToAsync(target);
                bodies.Add((target.Count, target.Intact));
                return request.RequestUri!.AbsolutePath == "/start"
                    ? Redirect(HttpStatusCode.TemporaryRedirect, "http://localhost/end")
                    : new HttpResponseMessage(HttpStatusCode.OK);
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);
            StreamContent content = new StreamContent(new GeneratedStream(length));
            content.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");
            content.Headers.TryAddWithoutValidation("X-Content-Custom", "1");

            using HttpResponseMessage response = await client.PostAsync("http://localhost/start", content);

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            CollectionAssert.AreEqual(new[] { (length, true), (length, true) }, bodies);
            HttpContent sent = inner.Requests[1].Content!;
            Assert.AreEqual("application/octet-stream", sent.Headers.ContentType!.MediaType);
            Assert.AreEqual("1", sent.Headers.GetValues("X-Content-Custom").Single());
        }

        [TestMethod]
        public async Task Redirect_307UnknownLengthOverLimit_StreamsBodyOnceAndReturnsRedirect()
        {
            const long length = 64L * 1024 * 1024;
            List<(long Count, bool Intact)> bodies = new List<(long, bool)>();
            using StubHandler inner = new StubHandler(async request =>
            {
                VerifyingStream target = new VerifyingStream();
                await request.Content!.CopyToAsync(target);
                bodies.Add((target.Count, target.Intact));
                Assert.IsNull(request.Content.Headers.ContentLength, "an unknown length must stay unknown");
                Assert.AreEqual("application/octet-stream", request.Content.Headers.ContentType!.MediaType);
                return Redirect(HttpStatusCode.TemporaryRedirect, "http://localhost/end");
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);
            StreamContent content = new StreamContent(new GeneratedStream(length));
            content.Headers.TryAddWithoutValidation("Content-Type", "application/octet-stream");

            long allocatedBefore = GC.GetTotalAllocatedBytes(true);
            using HttpResponseMessage response = await client.PostAsync("http://localhost/start", content);
            long allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;

            Assert.AreEqual(HttpStatusCode.TemporaryRedirect, response.StatusCode);
            Assert.AreEqual(1, inner.Requests.Count);
            CollectionAssert.AreEqual(new[] { (length, true) }, bodies);
            Assert.IsTrue(allocated < 16L * 1024 * 1024, $"body over the limit must not be buffered, allocated {allocated} bytes");
        }

        [TestMethod]
        public async Task Redirect_MaxBufferedContentBytes_IsConfigurable()
        {
            List<long> bodies = new List<long>();
            using StubHandler inner = new StubHandler(async request =>
            {
                VerifyingStream target = new VerifyingStream();
                await request.Content!.CopyToAsync(target);
                bodies.Add(target.Count);
                return Redirect(HttpStatusCode.PermanentRedirect, "http://localhost/end");
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner) { MaxBufferedContentBytes = 10 }, false);

            using HttpResponseMessage response = await client.PostAsync("http://localhost/start", new StreamContent(new GeneratedStream(11)));

            Assert.AreEqual(HttpStatusCode.PermanentRedirect, response.StatusCode);
            CollectionAssert.AreEqual(new[] { 11L }, bodies);
            Assert.ThrowsException<ArgumentOutOfRangeException>(() => new RedirectHandler(inner) { MaxBufferedContentBytes = -1 });
        }

        /// <summary>Body of unknown length whose source never finishes, like a stalled upload pipe.</summary>
        class HangingContent : HttpContent
        {
            protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context)
                => new TaskCompletionSource<bool>().Task;
            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        [TestMethod]
        public async Task Redirect_BufferingUnknownLengthContent_HonorsCancellation()
        {
            using StubHandler inner = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);
            HangingContent content = new HangingContent();
            using CancellationTokenSource cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

            Task<HttpResponseMessage> send = client.PostAsync("http://localhost/start", content, cts.Token);
            Task finished = await Task.WhenAny(send, Task.Delay(TimeSpan.FromSeconds(10)));

            Assert.AreSame(send, finished, "buffering the body must stop when the token is canceled");
            await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => send);
            Assert.AreEqual(0, inner.Requests.Count, "a half-buffered body must not be sent");
        }
    }
}
