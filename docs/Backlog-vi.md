# Backlog TqkLibrary.Http

### [Vừa] `BaseApi(HttpClient)` dispose luôn `HttpClient` do người gọi truyền vào

- Vấn đề: constructor nhận `HttpClient` bên ngoài nhưng `Dispose(bool)` vẫn gọi `_httpClient.Dispose()`. Người gọi dùng chung một `HttpClient` (DI, `IHttpClientFactory`, nhiều API cùng client) sẽ gặp `ObjectDisposedException` ở các client khác sau khi dispose một API.
- Vị trí: `src/TqkLibrary.Http/BaseApi.cs:38`, `src/TqkLibrary.Http/BaseApi.cs:53`
- Vì sao: quyền sở hữu không rõ; nên thêm cờ `disposeHttpClient` (mặc định false cho ctor nhận `HttpClient`) hoặc ghi rõ trong XML doc.
- Ngày ghi: 2026-11-30

### [Vừa] `RedirectHandler` gửi lại cùng `HttpContent` cho 307/308, hỏng với body dạng stream

- Vấn đề: với 307/308 (và 301/302 không phải POST), body của hop trước được gán thẳng cho request mới. `StreamContent` trên stream không tua lại được chỉ đọc được một lần, hop sau gửi body rỗng hoặc ném lỗi.
- Vị trí: `src/TqkLibrary.Http/HttpClientHandles/RedirectHandler.cs:85`
- Vì sao: redirect giữ method là đường dùng thật (upload qua 307). Cần buffer content (`LoadIntoBufferAsync`) trước lần gửi đầu, hoặc dừng redirect khi content không tua được.
- Ngày ghi: 2026-11-30

### [Vừa] `CookieHandler.CookieChanged` chạy trên ThreadPool, subscriber ném lỗi làm sập process

- Vấn đề: sự kiện được bắn bằng `ThreadPool.QueueUserWorkItem` không có try/catch; exception trong handler của người dùng là unhandled exception trên thread pool, .NET kết thúc process. Sự kiện cũng bắn cả khi mọi `Set-Cookie` đều bị bỏ qua vì sai định dạng.
- Vị trí: `src/TqkLibrary.Http/HttpClientHandles/CookieHandler.cs:75`
- Vì sao: thư viện không nên để lỗi của subscriber giết process; bọc try/catch (log) và chỉ bắn khi có cookie được set thành công.
- Ngày ghi: 2026-11-30

### [Vừa] `ExecuteAsync<Stream>` đọc body lỗi không có timeout trên netstandard/netframework

- Vấn đề: khi `TResult` là `Stream` thì dùng `ResponseHeadersRead`; nếu status không thành công, code rơi xuống `ReadAsStringAsync()` không token (nhánh `NETFRAMEWORK || NETSTANDARD`) và `HttpClient.Timeout` không còn bao phần body. Kết nối nửa sống làm lời gọi treo mãi, đúng lỗi mà comment ở dòng 346 mô tả đã sửa cho đường mặc định.
- Vị trí: `src/TqkLibrary.Http/RequestBuilder.cs:374`, `src/TqkLibrary.Http/RequestBuilder.cs:421`
- Vì sao: cần bọc body lỗi bằng `DeadlineStream`/timeout hoặc `LoadIntoBufferAsync` có hạn trước khi đọc.
- Ngày ghi: 2026-11-30

### [Vừa] `WrapperStream` finalizer dispose object managed và Dispose không idempotent

- Vấn đề: `~WrapperStream()` gọi `Dispose(false)`, mà `Dispose(bool)` dispose `_disposable` (`HttpResponseMessage`) và `_stream` bất kể `disposing`. Trên finalizer thread các object này có thể đã bị finalize/đang dùng ở nơi khác. Không có cờ `_disposed` nên dispose nhiều lần sẽ gọi lặp.
- Vị trí: `src/TqkLibrary.Http/Streams/WrapperStream.cs:29`, `src/TqkLibrary.Http/Streams/WrapperStream.cs:37`
- Vì sao: vi phạm mẫu Dispose chuẩn; bỏ finalizer (class không giữ tài nguyên unmanaged) và chỉ dispose khi `disposing`.
- Ngày ghi: 2026-11-30

### [Thấp] `CookieHandler` thêm header `Cookie` thứ hai khi request đã có sẵn

- Vấn đề: `request.Headers.Add("Cookie", cookie)` cộng thêm giá trị nếu người gọi đã đặt `Cookie` (vd qua `WithHeader`/`ParseHeadersFromChrome`), tạo hai header Cookie.
- Vị trí: `src/TqkLibrary.Http/HttpClientHandles/CookieHandler.cs:51`
- Vì sao: nhiều server chỉ đọc header đầu hoặc từ chối; nên gộp vào header sẵn có.
- Ngày ghi: 2026-11-30

### [Thấp] `SynchronizationRequestHandler` chỉ tuần tự hoá tới lúc nhận header

- Vấn đề: semaphore được nhả ngay khi `SendAsync` trả về; với `ResponseHeadersRead` (vd `ExecuteAsync<Stream>`) phần body vẫn đang tải song song với request kế tiếp.
- Vị trí: `src/TqkLibrary.Http/HttpClientHandles/SynchronizationRequestHandler.cs:8`
- Vì sao: tên lớp gợi ý "mỗi lúc một request"; cần ghi rõ giới hạn trong XML doc hoặc giữ khoá tới khi response bị dispose.
- Ngày ghi: 2026-11-30

### [Thấp] Thiếu test cho `RedirectHandler`, `CookieHandler`, `WrapperStream`

- Vấn đề: `src/TestProject` có test cho `RequestBuilder`, `DeadlineStream`, `UrlBuilder`… nhưng không có test cho đổi method khi redirect, chặn hạ cấp https→http, bỏ `Authorization` khi khác origin, lưu cookie theo URI cuối.
- Vị trí: `src/TqkLibrary.Http/HttpClientHandles/RedirectHandler.cs`, `src/TqkLibrary.Http/HttpClientHandles/CookieHandler.cs`
- Vì sao: đây là logic bảo mật (rò credential khi redirect), dễ hồi quy.
- Ngày ghi: 2026-11-30
