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
