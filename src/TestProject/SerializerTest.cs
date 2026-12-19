using System.Net;
using System.Text;
using TqkLibrary.Http;
using TqkLibrary.Http.Enums;
using TqkLibrary.Http.Exceptions;
using TqkLibrary.Http.Serialization;

namespace TestProject
{
    [TestClass]
    public class SerializerTest
    {
        public class Item
        {
            public string? Name { get; set; }
            public int Value { get; set; }
        }

        class Handler : HttpMessageHandler
        {
            readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
            public List<HttpRequestMessage> Requests { get; } = new List<HttpRequestMessage>();
            public List<byte[]?> Bodies { get; } = new List<byte[]?>();
            public Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Requests.Add(request);
                Bodies.Add(request.Content?.ReadAsByteArrayAsync().Result);
                HttpResponseMessage response = _respond(request);
                response.RequestMessage ??= request;
                return Task.FromResult(response);
            }
        }

        class StubApi : BaseApi
        {
            public StubApi(Handler handler) : base(handler, false) { }
            public new RequestBuilder Build() => base.Build();
        }

        static HttpResponseMessage Json(HttpStatusCode code, string body, Encoding? encoding = null)
            => new HttpResponseMessage(code) { Content = new StringContent(body, encoding ?? Encoding.UTF8, "application/json") };

        [TestMethod]
        public async Task Newtonsoft_CustomSettings_AreUsedForBody()
        {
            using Handler handler = new Handler(_ => Json(HttpStatusCode.OK, "{}"));
            using StubApi api = new StubApi(handler)
            {
                Serializer = new NewtonsoftJsonApiSerializer(new Newtonsoft.Json.JsonSerializerSettings
                {
                    ContractResolver = new Newtonsoft.Json.Serialization.CamelCasePropertyNamesContractResolver(),
                }),
            };

            await api.Build().WithUrl("http://localhost/x", HttpMethod.Post).WithJsonBody(new Item { Name = "a", Value = 1 }).ExecuteStringAsync();

            Assert.AreEqual("{\"name\":\"a\",\"value\":1}", Encoding.UTF8.GetString(handler.Bodies[0]!));
        }

        [TestMethod]
        public void Serializer_Null_Throws()
        {
            using Handler handler = new Handler(_ => Json(HttpStatusCode.OK, "{}"));
            using StubApi api = new StubApi(handler);

            Assert.ThrowsException<ArgumentNullException>(() => api.Serializer = null!);
        }

        [DataTestMethod]
        [DataRow("utf-8")]
        [DataRow("utf-16")]
        public async Task SystemTextJson_RoundTrip(string encodingName)
        {
            Encoding encoding = Encoding.GetEncoding(encodingName);
            using Handler handler = new Handler(_ => Json(HttpStatusCode.OK, "{\"name\":\"Tiếng Việt\",\"value\":7}", encoding));
            using StubApi api = new StubApi(handler) { Serializer = new SystemTextJsonApiSerializer() };

            Item item = await api.Build().WithUrl("http://localhost/x", HttpMethod.Post).WithJsonBody(new Item { Name = "e", Value = 2 }, encoding).ExecuteJsonAsync<Item>();

            Assert.AreEqual("Tiếng Việt", item.Name);
            Assert.AreEqual(7, item.Value);
            Assert.AreEqual("{\"name\":\"e\",\"value\":2}", encoding.GetString(handler.Bodies[0]!));
            Assert.AreEqual(encoding.WebName, handler.Requests[0].Content!.Headers.ContentType!.CharSet);
        }

        [TestMethod]
        public async Task SystemTextJson_TrailingContent_ReportsDeserializeFailed()
        {
            using Handler handler = new Handler(_ => Json(HttpStatusCode.OK, "{\"name\":\"a\"} trailing"));
            using StubApi api = new StubApi(handler) { Serializer = new SystemTextJsonApiSerializer() };

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").ExecuteJsonAsync<Item>());

            Assert.AreEqual(ApiErrorKind.DeserializeFailed, exception.Kind);
            Assert.IsInstanceOfType(exception.InnerException, typeof(System.Text.Json.JsonException));
        }

        [TestMethod]
        public async Task SystemTextJson_ErrorBody_IsDeserialized()
        {
            using Handler handler = new Handler(_ => Json(HttpStatusCode.BadRequest, "{\"name\":\"bad\"}"));
            using StubApi api = new StubApi(handler) { Serializer = new SystemTextJsonApiSerializer() };

            ApiException<Item> exception = await Assert.ThrowsExceptionAsync<ApiException<Item>>(
                () => api.Build().WithUrlGet("http://localhost/x").ExecuteJsonAsync<Item, Item>());

            Assert.AreEqual("bad", exception.Body!.Name);
        }

        [TestMethod]
        public async Task SystemTextJson_SensitiveBody_IsRedacted()
        {
            using Handler handler = new Handler(_ => Json(HttpStatusCode.OK, "{\"value\":\"sk-secret\"}"));
            using StubApi api = new StubApi(handler) { Serializer = new SystemTextJsonApiSerializer() };

            ApiException exception = await Assert.ThrowsExceptionAsync<ApiException<string>>(
                () => api.Build().WithUrlGet("http://localhost/x").WithSensitiveSuccessBody().ExecuteJsonAsync<Item>());

            Assert.IsTrue(exception.IsBodySensitive);
            Assert.IsFalse(exception.ToString().Contains("sk-secret"));
        }
    }
}
