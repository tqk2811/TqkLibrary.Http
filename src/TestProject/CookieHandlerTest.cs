using System.Net;
using System.Net.Http;
using TqkLibrary.Http.HttpClientHandles;

namespace TestProject
{
    [TestClass]
    public class CookieHandlerTest
    {
        class StubHandler : HttpMessageHandler
        {
            public readonly List<HttpRequestMessage> Requests = new();
            public Func<HttpRequestMessage, HttpResponseMessage> Respond = r => new HttpResponseMessage(HttpStatusCode.OK);
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request);
                HttpResponseMessage response = Respond(request);
                response.RequestMessage ??= request;
                return Task.FromResult(response);
            }
        }

        [TestMethod]
        public async Task Send_RequestAlreadyHasCookie_MergesIntoSingleHeader()
        {
            StubHandler stub = new StubHandler();
            using CookieHandler handler = new CookieHandler(stub);
            handler.CookieContainer.Add(new Uri("http://example.com/"), new Cookie("a", "1"));
            using HttpClient client = new HttpClient(handler);

            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, "http://example.com/");
            request.Headers.TryAddWithoutValidation("Cookie", "b=2");
            using HttpResponseMessage response = await client.SendAsync(request);

            string[] values = stub.Requests[0].Headers.GetValues("Cookie").ToArray();
            Assert.AreEqual(1, values.Length);
            Assert.AreEqual("b=2; a=1", values[0]);
        }
    }
}
