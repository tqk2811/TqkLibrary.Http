# Backlog TqkLibrary.Http

### [Thấp] `WithJsonBody` ghi toàn bộ JSON request vào log Trace

- Vấn đề: `LogTrace` in nguyên body JSON; body đăng nhập/đổi mật khẩu/token sẽ nằm trong log nếu bật Trace. Header nhạy cảm đã được che (2026-12-06), body thì chưa.
- Vị trí: `src/TqkLibrary.Http/RequestBuilder.cs:197`
- Vì sao: che body cần quyết định API (vd `WithSensitiveRequestBody()` hoặc bỏ log body), không tự sửa.
- Ngày ghi: 2026-12-06
