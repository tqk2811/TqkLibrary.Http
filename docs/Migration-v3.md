# Migrating to TqkLibrary.Http 3.0

3.0 is a breaking release. Every change below is a compile error in old code, except two that still
compile and change behavior silently, so search for them by hand:

- the header behavior (see [Headers](#headers));
- `await b.ExecuteAsync<T>();` with the result discarded: `T` is now the **error** body type and the success
  body is not read, for any `T` (`MyDto`, `string`, `byte[]`...). See the notes under [Calls](#calls).

## Calls

| 2.x | 3.0 |
|---|---|
| `Build().WithUrlGet(url)` | `Build().Get(url)` |
| `Build().WithUrl(url, HttpMethod.Put)` | `Build().WithUrl(HttpMethod.Put, url)` or `Build().Put(url)` |
| `Build().WithUrlPost(url, content)` | `Build().Post(url).WithBody(content)` |
| `Build().WithUrlPost(url, content, dispose: false)` | `Build().Post(url).WithBody(content, dispose: false)` |
| `Build().WithUrlPostJson(url, obj)` | `Build().Post(url).WithJsonBody(obj)` |
| `url` as `string` / `Uri` / `UrlBuilder` | all three still work: `string` and `Uri` convert implicitly to `UrlBuilder` |
| `.ExecuteAsync<MyDto>()` | `.ExecuteJsonAsync<MyDto>()` |
| `.ExecuteAsync<MyDto, MyError>()` | `.ExecuteJsonAsync<MyDto, MyError>()` |
| `.ExecuteAsync<string>()` (body as text) | `.ExecuteStringAsync()` |
| `.ExecuteAsync<byte[]>()` | `.ExecuteBytesAsync()` |
| `.ExecuteAsync<Stream>()` | `.ExecuteStreamAsync()` (dispose the stream: it owns the response) |
| `using var rep = await ....ExecuteAsync();` (raw response) | `using var rep = await ....SendAsync();` |
| — (call with no response body, e.g. 204) | `await ....ExecuteAsync();` or `ExecuteAsync<MyError>()` |

Notes:

- Do not turn `ExecuteAsync<byte[]>()` or `ExecuteAsync<Stream>()` into `ExecuteJsonAsync<byte[]>()` / `<Stream>()`:
  that parses the body as JSON. Use `ExecuteBytesAsync()` / `ExecuteStreamAsync()`.
- `ExecuteJsonAsync<T>` has no `class` constraint: `ExecuteJsonAsync<int>()`, `<bool>`, `<Guid>`, structs all work.
- `ExecuteJsonAsync<string>()` parses a JSON string (`"ok"` → `ok`); `ExecuteStringAsync()` returns the body text as is.
- In 3.0 the type parameter of `ExecuteAsync<T>()` is the **error** body type, and the call returns no result.
  Old code `var x = await b.ExecuteAsync<MyDto>();` does not compile any more (good: switch to `ExecuteJsonAsync`),
  but `await b.ExecuteAsync<MyDto>();` with the result discarded still compiles and now treats `MyDto` as the error type.
- `ExecuteStringAsync`, `ExecuteBytesAsync` and `ExecuteStreamAsync` also take an optional error type: `ExecuteStringAsync<MyError>()`.
- `SendAsync()` does not check the status; the `Execute*Async` methods do (unless `WithCheckStatusCode(false)`).

## Derived api classes

| 2.x | 3.0 |
|---|---|
| `_httpClient` | `HttpClient` (protected property) |
| `_logger = logger;` | `Logger = logger;` (protected property) |
| `DefaultJsonSerializerSettings = settings;` | `Serializer = new NewtonsoftJsonApiSerializer(settings);` |
| `MaxErrorBodyBytes`, `DefaultRequestVersion`, `DefaultVersionPolicy` (internal protected) | same names, now `public` properties |

`OnBeforeRequestAsync`, `OnAfterRequestAsync` and `SetBearerToken` are unchanged. For cross-cutting concerns
(token refresh, retry, logging) a `DelegatingHandler` registered through `IHttpClientFactory` is the recommended path.

## Serializer

`BaseApi.Serializer` (`IApiSerializer`) builds request bodies and reads success and error bodies.

- Default: `NewtonsoftJsonApiSerializer.Default`, the same behavior as 2.x (trailing content after the JSON value is rejected,
  a sensitive body's parse error is redacted).
- net8.0 only: `SystemTextJsonApiSerializer` (default options `JsonSerializerDefaults.Web`). It is not available on
  netstandard2.0 so that target gets no extra package; implement `IApiSerializer` there if you need System.Text.Json.
- Any other format: implement `IApiSerializer` (`MediaType`, `Serialize`, `DeserializeAsync<T>`, `DeserializeError<T>`, `RedactException`).

## Headers

- `WithHeader(name, value)` now **adds** a value: calling it twice with the same name sends both values
  (2.x kept only the last). Use `SetHeader(name, value)` to replace.
- New: `WithHeader(name, IEnumerable<string>)`, `WithHeaders(IEnumerable<KeyValuePair<string, string>>)`, `SetHeader`.
- Content headers (`Content-Type`, `Content-Language`...) still go to the body; the first value replaces the one the
  content already has. A content header on a request without a body throws `InvalidOperationException`.
- `ParseHeadersFromChrome` replaces (uses `SetHeader`), as before.
