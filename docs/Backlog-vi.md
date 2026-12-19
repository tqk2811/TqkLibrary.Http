# Backlog TqkLibrary.Http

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
