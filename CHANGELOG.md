# Changelog / Nhật ký thay đổi

Chi tiết cho từng phiên bản có tiếng Việt và tiếng Anh. Bản tải xuống và mã kiểm tra SHA-256 nằm trên [GitHub Releases](https://github.com/qwerty78456/SharePointDiff/releases).

Each version has Vietnamese and English notes. Downloads and SHA-256 checksums are available on [GitHub Releases](https://github.com/qwerty78456/SharePointDiff/releases).

| Phiên bản / Version | Thay đổi chính / Highlights |
|---|---|
| [1.6.1](docs/releases/v1.6.1.md) | Tự xoá báo cáo So sánh cũ (giữ 3 báo cáo mới nhất), nói rõ khi tệp được chép từ bản có sẵn trên máy thay vì ghi “khoảng 0 B”, không còn thoát khi tên tệp trên máy có ký tự hỏng, giữ phiên đăng nhập khi mất mạng, thư mục đồng bộ có thể nằm trên thư mục mạng, và dòng lệnh chạy tự động ổn định hơn. Old Compare reports are deleted automatically (the newest 3 stay), the estimate says when files are copied from this computer instead of “about 0 B”, a local file name with a damaged character no longer closes the app, the saved sign-in survives a lost network, the sync folder can be on a network share, and unattended command-line runs are more reliable. |
| [1.6.0](docs/releases/v1.6.0.md) | Tên hiển thị mới, cửa sổ chính gọn hơn, bỏ qua thư mục (có sẵn quy tắc cho Recordings), tài liệu ngay trong ứng dụng và dùng ít bộ nhớ hơn. New display name, a simpler main window, folder skipping (with a built-in rule for Recordings), documentation inside the app and lower memory use. |
| [1.5.0](docs/releases/v1.5.0.md) | Giảm mạnh RAM và ghi đĩa khi đồng bộ lớn, thêm cửa sổ Thông số kỹ thuật, sửa sắp xếp dung lượng, bộ lọc Đã sửa trên máy và cách báo dữ liệu đã lưu bị hỏng. Much lower memory use and disk writes on large syncs, a technical information window, and fixes to size sorting, the Locally changed filter and how damaged saved data is reported. |
| [1.4.1](docs/releases/v1.4.1.md) | Giữ ánh xạ thư viện và tự phục hồi bản kiểm kê sau lỗi ghi. Preserve library mappings and repair stale inventory on the next compare. |
| [1.4.0](docs/releases/v1.4.0.md) | Lịch sử kết nối, nhóm thư viện và EXE Windows độc lập. Connection history, library groups and a standalone Windows EXE. |
| [1.3.2](docs/releases/v1.3.2.md) | Kiểm tra dung lượng tải và so sánh riêng từng tệp. Download size validation and targeted comparison. |
| [1.3.1](docs/releases/v1.3.1.md) | Sửa phân trang metadata SharePoint. Fix SharePoint metadata pagination. |
| [1.3.0](docs/releases/v1.3.0.md) | Thêm CLI vào cùng EXE với giao diện Windows. Add the CLI to the Windows desktop executable. |
| [1.2.0](docs/releases/v1.2.0.md) | Giảm đọc/ghi và lượng dữ liệu khi quét hoặc đồng bộ. Reduce disk and network I/O during comparison and sync. |
| [1.1.1](docs/releases/v1.1.1.md) | Giải thích quyền đăng nhập và cập nhật thông báo theo ngôn ngữ. Clarify sign-in permissions and update visible messages when switching languages. |
| [1.1.0](docs/releases/v1.1.0.md) | Tác vụ khay, tải tiếp, quản lý bản sao lưu và bộ nhớ đệm. Tray agent, resumable downloads, backup retention and cache cleanup. |
| [1.0.0](docs/releases/v1.0.0.md) | Bản Windows đầu tiên để so sánh và tải tệp từ SharePoint. First Windows release for comparing and downloading SharePoint files. |
