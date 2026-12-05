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

### [Thấp] `SynchronizationRequestHandler` chỉ tuần tự hoá tới lúc nhận header

- Vấn đề: semaphore được nhả ngay khi `SendAsync` trả về; với `ResponseHeadersRead` (vd `ExecuteAsync<Stream>`) phần body vẫn đang tải song song với request kế tiếp.
- Vị trí: `src/TqkLibrary.Http/HttpClientHandles/SynchronizationRequestHandler.cs:8`
- Vì sao: tên lớp gợi ý "mỗi lúc một request"; cần ghi rõ giới hạn trong XML doc hoặc giữ khoá tới khi response bị dispose.
- Ngày ghi: 2026-11-30

### [Thấp] Thiếu test cho `RedirectHandler`, `CookieHandler`

- Vấn đề: `RequestBuilderTest` đã phủ đổi method khi redirect, chặn hạ cấp https→http, lưu cookie theo URI cuối; `CookieHandlerTest`/`WrapperStreamTest` có test hồi quy (2026-12-06). Còn thiếu test bỏ `Authorization` khi redirect khác origin.
- Vị trí: `src/TqkLibrary.Http/HttpClientHandles/RedirectHandler.cs`, `src/TqkLibrary.Http/HttpClientHandles/CookieHandler.cs`
- Vì sao: đây là logic bảo mật (rò credential khi redirect), dễ hồi quy.
- Ngày ghi: 2026-11-30

### [Thấp] `WithJsonBody` ghi toàn bộ JSON request vào log Trace

- Vấn đề: `LogTrace` in nguyên body JSON; body đăng nhập/đổi mật khẩu/token sẽ nằm trong log nếu bật Trace. Header nhạy cảm đã được che (2026-12-06), body thì chưa.
- Vị trí: `src/TqkLibrary.Http/RequestBuilder.cs:197`
- Vì sao: che body cần quyết định API (vd `WithSensitiveRequestBody()` hoặc bỏ log body), không tự sửa.
- Ngày ghi: 2026-12-06
