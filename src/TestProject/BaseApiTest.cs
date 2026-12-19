using System.Net;
using TqkLibrary.Http;

namespace TestProject
{
    [TestClass]
    public class BaseApiTest
    {
        class ClientApi : BaseApi
        {
            public ClientApi(HttpClient httpClient) : base(httpClient) { }
            public ClientApi(HttpClient httpClient, bool disposeHttpClient) : base(httpClient, disposeHttpClient) { }
        }

        class OkHandler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request });
        }

        [TestMethod]
        public async Task Dispose_ExternalHttpClient_IsNotDisposed()
        {
            using HttpClient client = new HttpClient(new OkHandler());
            new ClientApi(client).Dispose();

            using HttpResponseMessage response = await client.GetAsync("http://localhost/x");

            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        }

        [TestMethod]
        public async Task Dispose_DisposeHttpClientTrue_DisposesClient()
        {
            HttpClient client = new HttpClient(new OkHandler());
            new ClientApi(client, disposeHttpClient: true).Dispose();

            await Assert.ThrowsExceptionAsync<ObjectDisposedException>(() => client.GetAsync("http://localhost/x"));
        }
    }
}
