# Báo cáo kiểm thử SharePoint Diff 1.4.1

**Ngày phát hành** 15/12/2026 · **Tag** `v1.4.1` (commit `d93d54a`)

Bản vá giữ ánh xạ thư viện theo ID và tự cập nhật `remote-snapshot.json` sau khi một lần quét gặp lỗi ghi hoặc bị hủy. Bản dựng kiểm thử chạy trên Windows x64 với .NET 10.

| Hạng mục | Kết quả |
|---|---|
| Build Release | 0 lỗi, 0 cảnh báo |
| Bộ kiểm thử xUnit | 251 đạt, 0 lỗi, 0 bỏ qua. Có 25 trường hợp mới so với mốc 226 |
| Smoke test CLI | 13 mục đạt, gồm đầu ra JSON, tên Unicode, mã thoát và lỗi đăng nhập |
| Smoke test lịch sử | 7 mục đạt, gồm danh mục thiếu hoặc hỏng và ghi đồng thời |
| Smoke test Windows | Cửa sổ chính, tác vụ khay, hai đường lỗi nghiêm trọng và hai kiểm tra ghi dữ liệu đều đạt |
| Bản phân phối v1.4.0 (mốc so sánh) | SHA-256 của EXE và ZIP khớp với `SHA256SUMS.txt` |
| Bản phân phối v1.4.1 (kiểm tra bổ sung 16/12/2026) | SHA-256 của EXE và ZIP khớp với `SHA256SUMS.txt`. ZIP có 7 mục, EXE trong ZIP khớp EXE đứng riêng |

## Ánh xạ thư viện

Hai tình huống dùng để xác nhận lỗi trước khi sửa đều thất bại trên mã cũ và đạt trên bản vá. Khi danh sách thư viện trống, mã cũ ghi đè tệp ánh xạ bằng `{}`. Khi tệp kiểm kê bị khóa, mã cũ báo lượt quét tiếp theo thành công dù tệp trên đĩa vẫn cũ.

- Các kiểm thử ánh xạ bao phủ thư viện tạm vắng rồi đổi tên, tài khoản có phạm vi hiển thị khác, nhiều kiểu viết GUID, xung đột chữ hoa hoặc Unicode, cấu hình không hợp lệ và thao tác bị hủy. [Kiểm thử ánh xạ](../tests/SharePointDiff.Tests/LibraryMappingTests.cs)
- Các kiểm thử lịch sử lấy bằng chứng từ manifest, trạng thái delta và báo cáo quét. So sánh vẫn lập được kế hoạch đồng bộ khi có cảnh báo. CLI có cảnh báo trong JSON và báo mã lỗi 5 khi hai ID tranh cùng thư mục. Smoke test khay xác nhận thông báo tiếng Việt và tiếng Anh, tên các ID xung đột và việc hủy kế hoạch đang chờ. [Kiểm thử CLI](../tests/SharePointDiff.Tests/CliTests.cs)
- Tệp `library-mapping-warnings.json` lưu kết quả đối chiếu theo ID và thư mục hiện tại. Với ID chưa có bằng chứng khác đích, ứng dụng đọc tối đa 20 báo cáo quét gần nhất làm nguồn bổ sung. [Hướng dẫn khôi phục ánh xạ](../README.md#6-metadata-báo-cáo-và-khôi-phục)

## Bản kiểm kê từ xa

- Giữ tệp kiểm kê ở chế độ chia sẻ chỉ đọc trên Windows khiến hai lượt ghi liên tiếp thất bại. Khi nhả khóa và tạo lại đối tượng đọc, lượt quét thường cập nhật `Revision` từ A sang B. Lượt khôi phục phát sinh **0 yêu cầu lấy metadata** và **0 lượt đọc toàn bộ drive**.
- Kiểm thử hủy ở hai thời điểm, giữa hai thư viện và sau khi đã lưu delta của cả hai. Lượt quét kế tiếp chỉ lấy metadata của thư viện chưa kịp cập nhật, sau đó ghi bản kiểm kê đầy đủ.
- Các kiểm thử còn kiểm tra snapshot bị thiếu hoặc dùng định dạng cũ, snapshot có lỗi một phần, thay đổi phạm vi thư viện hoặc tài khoản, quét toàn bộ theo yêu cầu và dịch vụ thiếu list delta. Với lượt quét tăng dần có dữ liệu giống hệt, ứng dụng chỉ đọc **256 byte** đầu snapshot, ghi **0 lần, 0 byte** vào snapshot và gửi **0 yêu cầu lấy metadata**. [Kiểm thử bản kiểm kê](../tests/SharePointDiff.Tests/RemoteDeltaTests.cs)

## Bản dựng và phạm vi xác minh

Bản dựng phát hành được tạo bằng `scripts/Package.ps1`. Tải ZIP, EXE đứng riêng và mã SHA-256 tương ứng từ [GitHub Releases](https://github.com/qwerty78456/SharePointDiff/releases/tag/v1.4.1).

Kiểm thử dùng dịch vụ SharePoint giả và thư mục thử nghiệm cục bộ. Việc xác minh bản vá trên tenant thực tế vẫn đang chờ. Cảnh báo ánh xạ phụ thuộc vào dấu vết còn lưu. Phần đầu snapshot được kiểm tra theo dấu phiên bản của dữ liệu đã đọc. Thay đổi thủ công ở phần thân JSON có thể nằm ngoài phạm vi phát hiện này.
