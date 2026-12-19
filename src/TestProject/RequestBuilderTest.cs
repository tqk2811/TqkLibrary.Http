using System.Net;
using System.Text;
using TqkLibrary.Http;
using TqkLibrary.Http.HttpClientHandles;

namespace TestProject
{
    [TestClass]
    public class RequestBuilderTest
    {
        [TestMethod]
        public async Task WithBody_DisposeFalse_KeepsContentUsable()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);
            using StringContent content = new StringContent("body");

            await api.Build().Post("http://localhost/x").WithBody(content, dispose: false).ExecuteStringAsync();

            Assert.AreEqual("body", await content.ReadAsStringAsync());
        }

        [TestMethod]
        public async Task WithHeader_SameName_AddsEveryValue()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);

            await api.Build()
                .Post("http://localhost/x").WithBody(new StringContent("body"))
                .WithHeader("X-A", "1")
                .WithHeader("x-a", "2")
                .WithHeader("Content-Language", "vi")
                .WithHeader("Content-Language", new[] { "en" })
                .ExecuteStringAsync();

            CollectionAssert.AreEqual(new[] { "1", "2" }, handler.Requests[0].Headers.GetValues("X-A").ToArray());
            CollectionAssert.AreEqual(new[] { "vi", "en" }, handler.Requests[0].Content!.Headers.GetValues("Content-Language").ToArray());
        }

        [TestMethod]
        public async Task SetHeader_ReplacesEarlierValues()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);

            await api.Build()
                .Get("http://localhost/x")
                .WithHeaders(new[] { new KeyValuePair<string, string>("X-A", "1"), new KeyValuePair<string, string>("X-A", "2") })
                .SetHeader("x-a", "3")
                .ExecuteStringAsync();

            Assert.AreEqual("3", handler.Requests[0].Headers.GetValues("X-A").Single());
        }

        [TestMethod]
        public async Task ParseHeadersFromChrome_SetsEachHeader()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);

            await api.Build()
                .Get("http://localhost/x")
                .WithHeader("sec-ch-ua-arch", "\"arm\"")
                .ParseHeadersFromChrome("sec-ch-ua-arch:\n\"x86\"\nsec-ch-ua-bitness:\n\"64\"\n")
                .ExecuteStringAsync();

            Assert.AreEqual("\"x86\"", handler.Requests[0].Headers.GetValues("sec-ch-ua-arch").Single());
            Assert.AreEqual("\"64\"", handler.Requests[0].Headers.GetValues("sec-ch-ua-bitness").Single());
        }

        [TestMethod]
        public async Task WithHeader_ContentHeaderWithoutBody_Throws()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);

            await Assert.ThrowsExceptionAsync<InvalidOperationException>(
                () => api.Build().Get("http://localhost/x").WithHeader("Content-Type", "text/plain").ExecuteStringAsync());
            Assert.AreEqual(0, handler.Requests.Count);
        }

        [TestMethod]
        public async Task WithHeader_InvalidName_ThrowsInvalidNameNotContentHeader()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);

            InvalidOperationException exception = await Assert.ThrowsExceptionAsync<InvalidOperationException>(
                () => api.Build().Get("http://localhost/x").WithHeader("Bad Header", "v").ExecuteStringAsync());
            StringAssert.Contains(exception.Message, "not a valid header name");
            Assert.IsFalse(exception.Message.Contains("content header"), exception.Message);
            Assert.AreEqual(0, handler.Requests.Count);
        }

        [TestMethod]
        public async Task WithHeader_ContentType_ReplacesInsteadOfAppending()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);

            await api.Build()
                .Post("http://localhost/x").WithBody(new StringContent("body", Encoding.UTF8, "text/plain"))
                .WithHeader("content-type", "application/json")
                .ExecuteStringAsync();

            Assert.AreEqual("application/json", handler.Requests[0].Content!.Headers.GetValues("Content-Type").Single());
        }

        [TestMethod]
        public async Task Redirect_307TwoHops_ResendsBody()
        {
            List<string?> bodies = new List<string?>();
            int hop = 0;
            using StubHandler inner = new StubHandler(request =>
            {
                bodies.Add(request.Content?.ReadAsStringAsync().Result);
                if (hop++ < 2)
                {
                    HttpResponseMessage redirect = new HttpResponseMessage(HttpStatusCode.TemporaryRedirect);
                    redirect.Headers.Location = new Uri($"http://localhost/hop{hop}");
                    return redirect;
                }
                return Ok();
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);

            using HttpResponseMessage response = await client.PostAsync("http://localhost/x", new StringContent("body"));

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
            CollectionAssert.AreEqual(new[] { "body", "body", "body" }, bodies);
        }

        [TestMethod]
        public async Task Redirect_302_KeepsPutAnd303KeepsHead()
        {
            List<HttpMethod> methods = new List<HttpMethod>();
            using StubHandler inner = new StubHandler(request =>
            {
                methods.Add(request.Method);
                if (request.RequestUri!.AbsolutePath == "/start")
                {
                    HttpResponseMessage redirect = new HttpResponseMessage(request.Method == HttpMethod.Head ? HttpStatusCode.SeeOther : HttpStatusCode.Redirect);
                    redirect.Headers.Location = new Uri("http://localhost/end");
                    return redirect;
                }
                return Ok();
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);

            (await client.PutAsync("http://localhost/start", new StringContent("body"))).Dispose();
            (await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "http://localhost/start"))).Dispose();

            CollectionAssert.AreEqual(new[] { HttpMethod.Put, HttpMethod.Put, HttpMethod.Head, HttpMethod.Head }, methods);
        }

        [TestMethod]
        public async Task Redirect_HttpsToHttp_IsNotFollowed()
        {
            using StubHandler inner = new StubHandler(_ =>
            {
                HttpResponseMessage redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("http://localhost/end");
                return redirect;
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner), false);

            using HttpResponseMessage response = await client.GetAsync("https://localhost/start");

            Assert.AreEqual(HttpStatusCode.Redirect, response.StatusCode);
            Assert.AreEqual(1, inner.Requests.Count);
        }

        [TestMethod]
        public async Task Redirect_MaxRedirectCount_FollowsExactlyThatMany()
        {
            using StubHandler inner = new StubHandler(_ =>
            {
                HttpResponseMessage redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                redirect.Headers.Location = new Uri("http://localhost/loop");
                return redirect;
            });
            using HttpClient client = new HttpClient(new RedirectHandler(inner) { MaxRedirectCount = 3 }, false);

            using HttpResponseMessage response = await client.GetAsync("http://localhost/start");

            Assert.AreEqual(4, inner.Requests.Count);
        }

        [TestMethod]
        public async Task CookieHandler_StoresCookieForFinalUri()
        {
            using StubHandler inner = new StubHandler(request =>
            {
                HttpResponseMessage response = Ok();
                response.Headers.Add("Set-Cookie", "sid=abc; Path=/");
                response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://other.local/final");
                return response;
            });
            CookieHandler cookieHandler = new CookieHandler(inner);
            using HttpClient client = new HttpClient(cookieHandler, false);

            (await client.GetAsync("http://start.local/x")).Dispose();

            Assert.AreEqual("sid=abc", cookieHandler.CookieContainer.GetCookieHeader(new Uri("http://other.local/")));
            Assert.AreEqual(string.Empty, cookieHandler.CookieContainer.GetCookieHeader(new Uri("http://start.local/")));
        }

        [TestMethod]
        public async Task ExecuteAsync_ErrorBodyHangsWithHeadersRead_ThrowsTimeoutAfterClientTimeout()
        {
            using StubHandler handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StreamContent(new HangingStream()),
            });
            using StubApi api = new StubApi(handler);
            api.Timeout = TimeSpan.FromMilliseconds(200);

            Task<string> call = api.Build()
                .Get("http://localhost/x")
                .WithCompletionOption(HttpCompletionOption.ResponseHeadersRead)
                .ExecuteStringAsync();

            Assert.AreSame(call, await Task.WhenAny(call, Task.Delay(5000)), "error body read is not bounded by HttpClient.Timeout");
            await Assert.ThrowsExceptionAsync<TimeoutException>(() => call);
        }

        /// <summary>Never completes a read until its token is cancelled, like a half-open connection.</summary>
        class HangingStream : MemoryStream
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return 0;
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
                => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        }

        [TestMethod]
        public async Task WithJsonBody_TraceLog_DoesNotContainBody()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);
            ListLogger logger = new ListLogger();
            api.Logger = logger;

            await api.Build()
                .Post("http://localhost/x").WithJsonBody(new { password = "secret-password" })
                .ExecuteStringAsync();

            Assert.IsTrue(logger.Messages.Any(x => x.Contains("WithJsonBody")));
            Assert.IsFalse(logger.Messages.Any(x => x.Contains("secret-password")));
        }

        [DataTestMethod]
        [DataRow("utf-8")]
        [DataRow("utf-16")]
        public async Task WithJsonBody_SameBodyAndContentTypeAsStringContent(string encodingName)
        {
            Encoding encoding = Encoding.GetEncoding(encodingName);
            var payload = new { name = "Tiếng Việt \u2603 \"q\"", n = 1.5, list = new[] { 1, 2 } };
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);
            using StringContent expected = new StringContent(Newtonsoft.Json.JsonConvert.SerializeObject(payload), encoding, "application/json");

            await api.Build()
                .Post("http://localhost/x")
                .WithJsonBody(payload, encoding)
                .ExecuteStringAsync();

            HttpContent sent = handler.Requests[0].Content!;
            Assert.AreEqual(expected.Headers.ContentType!.ToString(), sent.Headers.ContentType!.ToString());
            Assert.AreEqual(expected.Headers.ContentLength, sent.Headers.ContentLength);
            CollectionAssert.AreEqual(await expected.ReadAsByteArrayAsync(), handler.Bodies[0]);
        }

        [TestMethod]
        public async Task ExecuteAsync_TraceLog_MasksAuthorizationHeader()
        {
            using StubHandler handler = new StubHandler(_ => Ok());
            using StubApi api = new StubApi(handler);
            ListLogger logger = new ListLogger();
            api.Logger = logger;

            await api.Build()
                .Get("http://localhost/x")
                .WithHeader("Authorization", "Bearer secret-token")
                .ExecuteStringAsync();

            Assert.IsTrue(logger.Messages.Any(x => x.Contains("Authorization")));
            Assert.IsFalse(logger.Messages.Any(x => x.Contains("secret-token")));
        }

        class ListLogger : Microsoft.Extensions.Logging.ILogger
        {
            public List<string> Messages { get; } = new List<string>();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
            public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => Messages.Add(formatter(state, exception));
        }

        static HttpResponseMessage Ok() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("\"ok\"", Encoding.UTF8, "application/json"),
        };

        class StubApi : BaseApi
        {
            public StubApi(HttpMessageHandler handler) : base(handler, false)
            {
            }

            public new RequestBuilder Build() => base.Build();

            public TimeSpan Timeout { set => HttpClient.Timeout = value; }

            public new Microsoft.Extensions.Logging.ILogger? Logger { get => base.Logger; set => base.Logger = value; }
        }

        class StubHandler : HttpMessageHandler
        {
            readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
            public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();
            public List<byte[]?> Bodies { get; } = new List<byte[]?>();

            public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
            {
                _respond = respond;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request);
                Bodies.Add(request.Content?.ReadAsByteArrayAsync().Result);
                HttpResponseMessage response = _respond(request);
                response.RequestMessage ??= request;
                return Task.FromResult(response);
            }
        }
    }
}
