# Phát triển / Development

Dành cho người build và sửa mã nguồn; hướng dẫn sử dụng nằm trong [README](../README.md).

For people who build and change the source, mostly in Vietnamese. The user guide is the [README](../README.md).

## Build, kiểm thử và Git

Mở `SharePointDiff.sln` trong Visual Studio 2026 hoặc dùng .NET SDK 10.0.302 trở lên trong nhánh 10.0 (theo `global.json`):

```powershell
dotnet restore SharePointDiff.sln
dotnet build SharePointDiff.sln -c Release --no-restore
dotnet test tests\SharePointDiff.Tests -c Release --no-build
dotnet publish src\SharePointDiff.App -c Release -r win-x64 --self-contained true -o publish\win-x64
```

Các gói NuGet được ghim phiên bản. Bản publish gom ứng dụng thành một `.exe` có sẵn .NET 10 Desktop Runtime. Không bật trimming cho WPF.

Có thể chạy `scripts\Publish.ps1` bằng PowerShell 7.4 trở lên để restore theo lockfile, build, kiểm thử và publish trong một lượt. Xem [báo cáo kiểm chứng / verification report](Verification.md) để biết kết quả và phạm vi đã thử.

Chạy `scripts\Package.ps1` bằng PowerShell 7.4 trở lên để build, chạy kiểm thử và tạo ZIP, EXE đứng riêng, `SHA256SUMS.txt` (mã của cả ZIP và EXE) cùng `RELEASE.md` trong `dist\v<version>`. Script lấy ghi chú từ `docs/releases/v<version>.md`, kiểm tra số mục trong ZIP và đối chiếu SHA-256 của EXE trong ZIP. Nếu ZIP của phiên bản đó đã có, hoặc phiên bản trong `app.manifest` không khớp, hoặc phần của phiên bản đó trong `docs/Verification.md` còn chữ `PENDING`, script dừng ngay trước khi build. Workflow GitHub **Verify standalone Windows package** kiểm tra mã của ZIP đã phát hành và chạy các bộ smoke trên máy Windows không thấy runtime .NET dùng chung.

Use `scripts/Package.ps1` in PowerShell 7.4 or later to restore from the lockfiles, build, test and create the ZIP, standalone EXE, `SHA256SUMS.txt` (hashes of both) and `RELEASE.md` in `dist/v<version>`. It uses the matching release notes and verifies the executable inside the ZIP. If the ZIP for that version already exists, the version in `app.manifest` does not match, or the section of that version in `docs/Verification.md` still contains `PENDING`, it stops before building anything. The GitHub workflow **Verify standalone Windows package** checks the published ZIP hash and runs the smoke suites on a Windows runner without shared .NET runtimes visible.

Các tài liệu trong **Cài đặt → Hướng dẫn và tài liệu…** (`README.md`, `CHANGELOG.md`, `LICENSE`, `THIRD-PARTY-NOTICES.md`, `docs/Verification.md`, `docs/releases/v*.md`, `samples/settings.example.json` và thông báo của runtime .NET) được nhúng vào EXE. Sửa một trong các tệp này là đổi EXE và mã SHA-256 của nó, nên hãy hoàn tất tài liệu trước khi chạy `scripts\Package.ps1`. Dòng `<!-- lang:vi -->`, `<!-- lang:en -->` hoặc `<!-- lang:all -->` cho biết phần tiếp theo hiện ở ngôn ngữ nào; tệp không có dòng này hiện toàn bộ. `MarkdownTests` kiểm tra các tài liệu chỉ dùng phần Markdown mà ứng dụng hiển thị được và mọi liên kết đều có đích.

The documents under **Settings → Guide and documentation…** are embedded in the EXE. Editing one changes the EXE and its SHA-256, so finish them before running `scripts\Package.ps1`. A line `<!-- lang:vi -->`, `<!-- lang:en -->` or `<!-- lang:all -->` sets the language of what follows; a file without such lines is shown whole.

Bộ kiểm thử có thêm tiến trình thử riêng `SharePointDiff.Probe`, tự kết thúc cưỡng bức tại sáu mốc sao lưu/ghi đè/nhật ký/checkpoint để thử mở lại; không đóng tiến trình của người dùng. Thử nén HTTP dùng máy chủ TCP cục bộ, không tốn data internet.

Kiểm thử lõi dùng tệp giả lập, HTTP giả lập và đồng hồ giả: hash độc lập, Unicode, chọn từng tệp/tất cả, không tải khi quét, giữ local-only, backup, nguồn/local thay đổi, tải sai, metadata, huỷ/thử lại, HTTP Range và throttling. Bộ thử còn gồm: tải tiếp khi treo hoặc đứt mạng, xoay vòng sao lưu và dọn cache, khoá thư mục, kiểm tra nền, cache đăng nhập DPAPI cùng chặn token có quyền ghi, dòng lệnh và danh sách đã lưu, lịch sử và hồ sơ kết nối, ánh xạ thư viện, kiểm kê delta, cache hash trên máy, nén HTTP và phục hồi sau khi tiến trình bị ngắt. Từ 1.6.1 còn có: xoá báo cáo So sánh cũ, tên tệp trên máy không phải Unicode hợp lệ, phiên đăng nhập sau một lần đăng nhập lỗi, và dòng lệnh khi không ai nhìn thấy console, khi thư mục đang bận hoặc `history.json` bận hoặc hỏng. Các ca thư mục mạng trong `UnattendedCliTests` dùng chia sẻ quản trị `\\localhost\<ổ>$` của chính máy này. Nếu tài khoản chạy kiểm thử không mở được chia sẻ đó, hai ca `NetworkShareMirrorIsUpdatedAndBackedUp` và `FullNetworkShareIsDiskFull` kết thúc ngay, ca `FreeSpaceOfAMissingFolderIsAnExpectedFailure` bỏ qua phần thư mục mạng, và cả ba vẫn được tính là đạt. Không ghi lên SharePoint hoặc hồ sơ dự án thật.

Chạy giao diện với 10.000 tệp giả, không kết nối hay cập nhật dữ liệu:

```powershell
.\publish\win-x64\SharePointDiff.exe --demo
```

Chế độ kiểm tra giao diện dành cho phát triển xuất ảnh và JSON vào thư mục thử đã chỉ định:

```powershell
.\publish\win-x64\SharePointDiff.exe --demo --ui-smoke D:\Temp\SharePointDiff-UI
```

Các cờ khác:
- `--demo --agent` chạy agent khay với dữ liệu giả (không đọc cấu hình, registry hay mạng).
- `--demo --agent --ui-smoke <thư-mục>` kiểm tra agent và thẻ thông báo.
- Hai lệnh smoke thoát `0` khi đạt, `3` khi không đạt.
- `--demo --agent --fatal-smoke tray` kiểm tra lỗi phát sinh từ menu khay.
- `scripts\Smoke.ps1 -Exe <đường-dẫn-exe>` chạy cả bốn lượt với cấu hình cách ly, xác nhận thư mục cấu hình cách ly chỉ có nhật ký lỗi của hai lượt lỗi có chủ đích, rồi xác nhận thư mục `%LOCALAPPDATA%\SharePointDiff`, các thư mục `*_SPDiff` được theo dõi, thư mục demo và mục Run không đổi. Chỉ chạy khi ứng dụng thật và biểu tượng khay đã đóng. Để con trỏ chuột ở góc màn hình trong lúc chạy: nếu con trỏ nằm trên một nút chính của cửa sổ thử, nút đổi sang màu khi rê chuột và lượt "main window" báo `Primary button label is not white`.
- `scripts\CliSmoke.ps1 -Exe <đường-dẫn-exe>` kiểm tra dòng lệnh: trợ giúp, hồ sơ Unicode, JSON, mã thoát, lỗi cần đăng nhập và phiên bản nhúng trong manifest của EXE. Script còn chạy EXE không có console, với console ẩn và trong một cửa sổ thu nhỏ: khi không ai nhìn thấy, `--overwrite ask` phải bị từ chối với mã `2` và kết quả phải được chép vào `logs\cli-*.out.txt`. Lượt cửa sổ thu nhỏ chỉ chạy trong phiên có màn hình; nếu không, script in `SKIP` và có 16 mục thay vì 17.
- `scripts\HistorySmoke.ps1 -Exe <đường-dẫn-exe>` mở cửa sổ thật (kèm các cửa sổ Thông số kỹ thuật, Bỏ qua thư mục và tài liệu) với danh mục cấu hình có, thiếu hoặc hỏng, xác nhận không tệp cấu hình nào bị tạo hay ghi lại, và thử WPF cùng CLI lưu hồ sơ đồng thời. Script chạy `--gui --ui-smoke` không kèm `--demo` và tự đặt `SPDIFF_SETTINGS_PATH`; nếu thiếu biến này, chế độ đó thoát với mã `3`.
- Cả ba script cần PowerShell 7.4 trở lên và ghi kết quả vào `tmp\`.

`--demo --fatal-smoke` chủ động tạo lỗi để kiểm tra log và mã thoát `1`, không hiện hộp lỗi tương tác. Không dùng các cờ kiểm thử này cho quy trình sử dụng thông thường. Biến môi trường `SPDIFF_SETTINGS_PATH` đổi nơi lưu cấu hình, log và phiên đăng nhập sang một thư mục thử riêng. Giá trị phải là đường dẫn tệp, ví dụ `D:\Temp\spdiff\settings.json`: ứng dụng chỉ dùng thư mục cha (`D:\Temp\spdiff`) và bỏ qua tên tệp.

### Quy ước xuống dòng

- `.gitattributes` chỉ định **CRLF trong working tree** cho C#, XAML, RESX, project/solution, Markdown, JSON và PowerShell.
- Git chuẩn hoá nội dung text trong object database về LF; đó là hành vi bình thường. `git ls-files --eol` thường hiện `i/lf w/crlf`.
- `.editorconfig` quy định UTF-8, CRLF, khoảng trắng và newline cuối tệp. Ảnh/icon được đánh dấu binary.
- Không phụ thuộc cấu hình `core.autocrlf` toàn máy. Repo dùng cấu hình local và attributes rõ ràng; không đổi Git config toàn cục.
- `bin`, `obj`, `.vs`, `publish`, `dist`, `tmp`, test results và dữ liệu người dùng không được đưa vào commit. Repo chỉ chứa mã ứng dụng, kiểm thử, script, tài liệu và tài nguyên giao diện.

## Kiến trúc và nguồn tham khảo

| Thành phần | Trách nhiệm |
|---|---|
| `SharePointDiff.App` | WPF/MVVM, Fluent light theme, tài nguyên VI/EN, hồ sơ và lỗi chi tiết; agent khay (`--agent`) |
| `SharePointDiff.Cli` | Phân tích lệnh, duyệt tệp, lưu danh sách, xuất JSON và mã thoát. Được gói trong cùng EXE với WPF. |
| `SharePointDiff.Core` | MSAL (cache DPAPI), Graph/REST chỉ đọc, kiểm kê, hash, kế hoạch cập nhật, cache/backup/manifest, xoay vòng, kiểm tra nền |
| `SharePointDiff.Tests` | Kiểm thử Core và CLI bằng dữ liệu thử và HTTP giả lập. Giao diện được kiểm tra bằng các script smoke. |
| `SharePointDiff.Probe` | Tiến trình phụ cho thử ngắt đột ngột. Các chế độ `--live*` chạy thủ công, đăng nhập và đọc một site thật (có thể tải một tệp nhỏ); bộ kiểm thử không gọi chúng. |

Nguồn kỹ thuật:

- [WPF trên .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100)
- [MSAL system browser và localhost redirect](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/using-web-browsers)
- [Microsoft QuickXorHash algorithm](https://learn.microsoft.com/en-us/onedrive/developer/code-snippets/quickxorhash?view=odsp-graph-online)
- [Graph hashes và giới hạn hash được cung cấp](https://learn.microsoft.com/en-us/graph/api/resources/hashes?view=graph-rest-1.0)
- [Graph delta và phân trang](https://learn.microsoft.com/en-us/graph/api/driveitem-delta?view=graph-rest-1.0)
- [Graph delta của mục thư viện](https://learn.microsoft.com/en-us/graph/api/listitem-delta?view=graph-rest-1.0)
- [Graph content download và Range](https://learn.microsoft.com/en-us/graph/api/driveitem-get-content?view=graph-rest-1.0)
- [Graph throttling](https://learn.microsoft.com/en-us/graph/throttling)
