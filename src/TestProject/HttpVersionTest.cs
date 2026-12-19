using System.Net;
using TqkLibrary.Http;

namespace TestProject
{
    [TestClass]
    public class HttpVersionTest
    {
        class StubApi : BaseApi
        {
            public List<HttpRequestMessage> Requests { get; }
            public StubApi(Handler handler) : base(handler, true) => Requests = handler.Requests;
            public new RequestBuilder Build() => base.Build();
            public Version? Version { set => DefaultRequestVersion = value; }
            public HttpVersionPolicy? Policy { set => DefaultVersionPolicy = value; }
        }

        class Handler : HttpMessageHandler
        {
            public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request, Content = new StringContent("") });
            }
        }

        [TestMethod]
        public async Task Request_DefaultsToHttp11()
        {
            using StubApi api = new StubApi(new Handler());

            await api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<string>();

            Assert.AreEqual(HttpVersion.Version11, api.Requests[0].Version);
            Assert.AreEqual(HttpVersionPolicy.RequestVersionOrLower, api.Requests[0].VersionPolicy);
        }

        [TestMethod]
        public async Task Request_Http2OptIn_SendsVersion20OrLower()
        {
            using StubApi api = new StubApi(new Handler()) { Version = HttpVersion.Version20, Policy = HttpVersionPolicy.RequestVersionOrLower };

            await api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<string>();

            Assert.AreEqual(HttpVersion.Version20, api.Requests[0].Version);
            Assert.AreEqual(HttpVersionPolicy.RequestVersionOrLower, api.Requests[0].VersionPolicy);
        }

        [TestMethod]
        public async Task Request_ApiDefaultsAreUsed()
        {
            using StubApi api = new StubApi(new Handler()) { Version = HttpVersion.Version11, Policy = HttpVersionPolicy.RequestVersionExact };

            await api.Build().WithUrlGet("http://localhost/x").ExecuteAsync<string>();

            Assert.AreEqual(HttpVersion.Version11, api.Requests[0].Version);
            Assert.AreEqual(HttpVersionPolicy.RequestVersionExact, api.Requests[0].VersionPolicy);
        }

        [TestMethod]
        public async Task Request_WithVersion_OverridesApiDefaults()
        {
            using StubApi api = new StubApi(new Handler());

            await api.Build().WithUrlGet("http://localhost/x").WithVersion(HttpVersion.Version20, HttpVersionPolicy.RequestVersionExact).ExecuteAsync<string>();
            await api.Build().WithUrlGet("http://localhost/x").WithVersion(HttpVersion.Version11).ExecuteAsync<string>();

            Assert.AreEqual(HttpVersion.Version20, api.Requests[0].Version);
            Assert.AreEqual(HttpVersionPolicy.RequestVersionExact, api.Requests[0].VersionPolicy);
            Assert.AreEqual(HttpVersion.Version11, api.Requests[1].Version);
            Assert.AreEqual(HttpVersionPolicy.RequestVersionOrLower, api.Requests[1].VersionPolicy);
        }
    }
}
