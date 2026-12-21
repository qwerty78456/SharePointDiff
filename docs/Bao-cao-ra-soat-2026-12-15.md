# SharePoint Diff 1.4.0 — Báo cáo rà soát mã nguồn

**Ngày rà soát** 15/12/2026 · **Nhánh** `main` · **Commit** `4c64d6ba40035d841f33366f78ae35ff2c43d814`

> Báo cáo này ghi lại trạng thái 1.4.0 tại commit trên. Số dòng và cách xử lý tạm thời trong báo cáo áp dụng cho mã ở thời điểm rà soát. [Ghi chú phát hành 1.4.1](releases/v1.4.1.md)
>
> **Tình trạng đối chiếu với mã 1.4.1 (cập nhật 16/12/2026):**
> - Mục 6.1 và 6.2: đã sửa trong 1.4.1, có kiểm thử hồi quy (việc số 1 ở mục 7).
> - Mục 6.3 (bộ lọc “Đã sửa trên máy”, việc số 2): chưa sửa trong 1.4.1; **đã sửa trong 1.5.0** (cập nhật 21/12/2026). Kiểm thử: `TargetedCompareReclassifiesLikeAFullScan` và bước `RecheckLeavesLocallyChanged` của smoke khay.
> - Việc số 3 (CI cho pull request) và số 5 (tách tệp lớn): chưa làm.
> - Việc số 4 (mẫu cấu hình): README đã ghi rõ `settings.example.json` là mẫu đời cũ. Chưa có ví dụ cho `preferences.json`, `profiles.json` và `history.json`.

## 1. Kết luận và quyết định đề xuất

SharePoint Diff giúp người dùng Windows so sánh thư viện SharePoint Online với bản sao trên máy, tải tệp thiếu và chọn tệp cần thay thế. Dự án dùng chung một lõi xử lý cho cửa sổ WPF, dòng lệnh và tác vụ ở khay hệ thống. Chiều cập nhật là **SharePoint → máy tính**. Người dùng có thể giữ các thay đổi cục bộ hoặc chủ động chọn ghi đè. Tệp chỉ có trên máy được giữ lại. Phạm vi hiện tại là phiên bản tệp hiện hành, không bao gồm tải lịch sử phiên bản, bình luận, sao chép quyền hay đẩy thay đổi lên SharePoint.

**Ưu tiên trước lần phát hành kế tiếp** là giữ đúng thư mục khi thư viện tạm biến mất và bảo đảm bản kiểm kê tổng hợp được cập nhật lại sau lỗi ghi. Cả hai tình huống đã được tái hiện độc lập với bộ kiểm thử hiện có. Chưa quan sát thấy mất nội dung tệp trong hai thử nghiệm này.

| Hạng mục | Kết quả tại máy rà soát |
|---|---|
| Build Release | 5 project thành công, 0 lỗi, 0 cảnh báo với SDK 10.0.404 |
| Bộ xUnit | 226 đạt, 0 lỗi, 0 bỏ qua, thời gian chạy test 6 giây |
| Gói 1.4.0 có sẵn | SHA-256 của ZIP và EXE khớp tệp kiểm tra đi kèm. EXE trong ZIP khớp EXE đứng riêng |
| Kiểm thử nhanh trên EXE | Cả 3 script CLI, History và Desktop đều đạt |
| Kiểm tra bổ sung | Tái hiện 2 lỗi trạng thái. Ghi nhận thêm 1 rủi ro hiển thị qua đọc mã |
| Giới hạn | Dữ liệu giả, HTTP mô phỏng và tệp thử cục bộ. Chưa thử tenant thật, tải mạng diện rộng, máy không cài .NET hoặc đo độ bao phủ mã |

**Xử lý tạm thời trên 1.4.0.** Kiểm tra thư mục đích khi quyền truy cập hoặc tên thư viện thay đổi. Khi một lần quét báo lỗi ghi, hãy quét lại toàn bộ dữ liệu từ xa trước khi dùng `remote-snapshot.json` để đối soát. Với tác vụ tự động, nên chỉ rõ site, thư mục, hồ sơ và ID thư viện.

## 2. Bản đồ kho mã nguồn

Có **110 tệp được Git theo dõi** tại commit khảo sát. Thống kê đếm dòng vật lý, gồm chú thích và dòng trống, loại trừ mã sinh tự động và đầu ra biên dịch.

| Project | Tệp C# | Dòng C# | XAML | Vai trò và phụ thuộc trực tiếp trong solution |
|---|---:|---:|---:|---|
| [Core](../src/SharePointDiff.Core/) | 26 | 3.795 | — | Mô hình, truy cập từ xa, đối chiếu, tải, lưu trạng thái. Độc lập với giao diện |
| [Cli](../src/SharePointDiff.Cli/) | 3 | 824 | — | Thư viện xử lý lệnh và kế hoạch lưu sẵn. Tham chiếu Core |
| [App](../src/SharePointDiff.App/) | 17 | 2.262 | 3 tệp, 295 dòng | Tạo EXE, chọn giao diện, quản lý tác vụ nền. Tham chiếu Core và Cli |
| [Tests](../tests/SharePointDiff.Tests/) | 20 | 3.452 | — | 19 tệp kiểm thử và Fixtures.cs. Tham chiếu Core, Cli và yêu cầu build Probe |
| [Probe](../tests/SharePointDiff.Probe/) | 1 | 262 | — | Tiến trình riêng để thử gián đoạn ở các mốc ghi. Tham chiếu Core |
| **Tổng** | **67** | **10.595** | **295 dòng** | 6.881 dòng C# sản phẩm và 3.714 dòng C# phục vụ kiểm thử |

```text
SharePointDiff/
├── SharePointDiff.sln             5 project
├── global.json                    Chọn phiên bản SDK
├── Directory.Build.props          Thiết lập biên dịch và NuGet dùng chung
├── src/                           59 tệp được theo dõi
│   ├── SharePointDiff.App/        WPF, agent, điều phối CLI, tài nguyên VI/EN
│   ├── SharePointDiff.Cli/        Arguments, CommandLine, SavedPlan
│   └── SharePointDiff.Core/       Nghiệp vụ và hạ tầng I/O
├── tests/                         25 tệp được theo dõi
│   ├── SharePointDiff.Tests/      xUnit, dữ liệu thử và HTTP giả lập
│   └── SharePointDiff.Probe/      Mô phỏng dừng tiến trình đột ngột
├── scripts/                       5 script PowerShell, 306 dòng
├── docs/                          Kiểm chứng, thiết kế agent và 8 ghi chú phát hành
├── samples/                       Ví dụ cấu hình kiểu cũ
└── .github/workflows/             Kiểm tra thủ công gói Windows đã phát hành
```

`bin/`, `obj/`, `publish/`, `dist/`, `tmp/` và `TestResults/` là đầu ra hoặc nơi làm việc được bỏ qua theo [.gitignore](../.gitignore). [README](../README.md) có hướng dẫn song ngữ. [Verification.md](Verification.md) chứa lịch sử kiểm chứng.

### Công nghệ và cách đóng gói

- [global.json](../global.json) yêu cầu SDK cơ sở 10.0.302, cho phép `latestFeature` và loại bản thử nghiệm. Máy chọn 10.0.404. [Directory.Build.props](../Directory.Build.props) đặt `net10.0`, nullable, implicit usings, biên dịch xác định và tệp khóa NuGet. Cả 5 project đều có `packages.lock.json`.
- [App.csproj](../src/SharePointDiff.App/SharePointDiff.App.csproj) ghi phiên bản 1.4.0, nhắm `net10.0-windows`, `win-x64`, WPF và WinForms cho biểu tượng khay. Bản publish gom runtime vào một EXE, thư viện native có thể tự giải nén.
- [Core.csproj](../src/SharePointDiff.Core/SharePointDiff.Core.csproj) khai báo trực tiếp `Microsoft.Identity.Client` và `Microsoft.Identity.Client.Extensions.Msal` cùng phiên bản 4.92.0. Mã truy cập Graph và SharePoint REST dùng HTTP trực tiếp. Core nhắm .NET 10 nhưng một số tối ưu phụ thuộc Windows và NTFS.
- [Tests.csproj](../tests/SharePointDiff.Tests/SharePointDiff.Tests.csproj) dùng xUnit 2.9.3, runner 3.1.5, Microsoft.NET.Test.Sdk 18.11.0 và thư viện giả lập thời gian 10.10.0. Tests không tham chiếu App. Các script chạy EXE kiểm tra phần giao diện riêng.
- Dự án dùng [giấy phép MIT](../LICENSE) và có [thông báo thành phần bên thứ ba](../THIRD-PARTY-NOTICES.md).

## 3. Kiến trúc và điểm bắt đầu đọc mã

```text
SharePointDiff.exe → Program.Main
  ├── WPF → MainViewModel / HistoryViewModel ─────┐
  ├── Khay hệ thống → TrayAgent / AgentCheckRunner ├→ DiffService → SyncPlan → SyncEngine
  └── CLI → Arguments / CommandLine / SavedPlan ──┘       │                       │
                                                        ├─ IRemoteReader ───────┤
                                                        │  SharePointReader     │
                                                        │  Graph + REST + MSAL  │
                                                        └─ Workspace, cache, manifest,
                                                           báo cáo và bản sao lưu
```

Sơ đồ thể hiện các đường gọi chính. Chỉ thao tác áp dụng mới đi đến `SyncEngine`. Lệnh liệt kê, quét và kiểm tra nền có thể kết thúc sớm hơn.

| Câu hỏi khi bảo trì | Nơi đọc trước | Nội dung cần chú ý |
|---|---|---|
| EXE chọn giao diện thế nào? | [Program.cs](../src/SharePointDiff.App/Program.cs), [App.xaml.cs](../src/SharePointDiff.App/App.xaml.cs) | Cờ khởi động, console kế thừa và chuyển hướng đầu ra quyết định chạy CLI hay desktop |
| WPF chọn và duyệt thay đổi ở đâu? | [ViewModels.cs](../src/SharePointDiff.App/ViewModels.cs), [MainWindow.xaml](../src/SharePointDiff.App/MainWindow.xaml), [HistoryViewModel.cs](../src/SharePointDiff.App/HistoryViewModel.cs) | Danh sách, bộ lọc, ước tính, hồ sơ, lịch sử, thao tác kiểm tra lại một tệp |
| Kiểm tra nền có tự ghi đè không? | [Agent.cs](../src/SharePointDiff.App/Agent.cs), [AgentCheck.cs](../src/SharePointDiff.Core/AgentCheck.cs), [IdleVerifier.cs](../src/SharePointDiff.App/IdleVerifier.cs) | Kiểm tra đăng nhập chỉ đối chiếu. Khi người dùng chọn đồng bộ, agent kiểm tra lại nhóm ghim rồi lập kế hoạch cho mọi khác biệt đủ điều kiện |
| Luồng CLI đi qua đâu? | [Arguments.cs](../src/SharePointDiff.Cli/Arguments.cs), [CommandLine.cs](../src/SharePointDiff.Cli/CommandLine.cs), [SavedPlan.cs](../src/SharePointDiff.Cli/SavedPlan.cs) | Phân tích tham số, chọn phạm vi, xác minh kế hoạch, xuất JSON và mã thoát |
| Định nghĩa kết quả và giao diện từ xa? | [Models.cs](../src/SharePointDiff.Core/Models.cs) | `IRemoteReader`, `RemoteInventory`, `ScanResult`, `DiffEntry`, `SyncPlan`, `TransferResult` và chẩn đoán |
| Đăng nhập và đọc dữ liệu ở đâu? | [Authentication.cs](../src/SharePointDiff.Core/Authentication.cs), [SharePointReader.cs](../src/SharePointDiff.Core/SharePointReader.cs), [RemoteDelta.cs](../src/SharePointDiff.Core/RemoteDelta.cs), [HttpTransport.cs](../src/SharePointDiff.Core/HttpTransport.cs) | MSAL, phân trang, delta cho drive và list, metadata, chờ dịch vụ và tải tiếp |
| So sánh nội dung thế nào? | [DiffService.cs](../src/SharePointDiff.Core/DiffService.cs), [Hashing.cs](../src/SharePointDiff.Core/Hashing.cs), [LocalHashCache.cs](../src/SharePointDiff.Core/LocalHashCache.cs), [DirectorySnapshot.cs](../src/SharePointDiff.Core/DirectorySnapshot.cs) | Đọc cây thư mục, dùng lại hash, phân loại, tìm nội dung có thể tái sử dụng |
| Ghi và phục hồi thế nào? | [SyncEngine.cs](../src/SharePointDiff.Core/SyncEngine.cs), [ManifestSession.cs](../src/SharePointDiff.Core/ManifestSession.cs), [Maintenance.cs](../src/SharePointDiff.Core/Maintenance.cs) | Tệp tạm, xác minh, sao lưu, thay tệp, nhật ký, phục hồi và dọn dữ liệu |
| Trạng thái và báo cáo ở đâu? | [JsonFiles.cs](../src/SharePointDiff.Core/JsonFiles.cs), [SchemaStorage.cs](../src/SharePointDiff.Core/SchemaStorage.cs), [Reporting.cs](../src/SharePointDiff.Core/Reporting.cs), [IoMetrics.cs](../src/SharePointDiff.Core/IoMetrics.cs) | Đường dẫn, ghi qua tệp tạm, dùng chung định nghĩa cột, JSON, CSV và số liệu I/O |

## 4. Từ kết nối đến ghi tệp

### Kết nối và chọn thư viện

1. [SafePaths.cs](../src/SharePointDiff.Core/SafePaths.cs) kiểm tra URL HTTPS trên miền con `.sharepoint.com`, cổng 443, loại bỏ các đầu vào có query, fragment, thông tin đăng nhập hoặc đường dẫn `/_layouts/`. Đường dẫn tệp được chuẩn hóa Unicode, kiểm tra tên dành riêng, trùng tên, vượt thư mục gốc và liên kết đặc biệt.
2. `BrowserAuthentication` dùng MSAL với trình duyệt hệ thống khi có tương tác. Tác vụ nền dùng đăng nhập im lặng. Trên Windows, cache phiên dùng DPAPI theo tài khoản hiện hành. Khi phạm vi token không chứng minh được quyền chỉ đọc, mã ngừng lưu và xóa cache tương ứng. Token của phiên hiện tại vẫn có thể được sử dụng. Đường đọc dữ liệu trong `SharePointReader` dùng GET.
3. `GetLibrariesAsync` lấy site và drive qua Graph, liệt kê danh sách SharePoint qua REST, chọn thư viện tài liệu hiện có `BaseTemplate == 101` và không ẩn. ID thư viện liên kết với tên thư mục cục bộ qua `library-mappings.json`. Lịch sử phân biệt bộ ba site, thư mục gốc và ID hồ sơ.
4. CLI ưu tiên `--library`, tiếp đến là nhóm trong lịch sử, lựa chọn cũ của thư mục, rồi toàn bộ thư viện hợp lệ nếu chưa có lựa chọn. Khi thiếu site hoặc root, CLI có thể lấy giá trị còn thiếu từ mục gần nhất. Hồ sơ mặc định được chọn riêng ở `ResolveProfile`. Vì vậy tác vụ định kỳ nên ghi rõ cả ba giá trị.

### Kiểm kê và phân loại

`DiffService.ScanAsync` giữ khóa thư mục trong lần quét. Với định danh tài khoản ổn định, `RemoteDelta.cs` dùng hai luồng thay đổi cho tệp và mục danh sách, lấy metadata qua REST. Nó kiểm tra tài khoản, thư viện, drive, thư mục, định dạng và truy vấn trước khi dùng lại trạng thái. Khi con trỏ hết hạn hoặc dữ liệu không nhất quán, mã có nhánh quét đầy đủ. Nếu dịch vụ thiếu khả năng đọc delta, có đường đọc theo cách cũ.

Ở máy cục bộ, `DirectorySnapshot` duyệt các thư mục thư viện đã chọn và các tệp ngay tại gốc. `LocalHashCache` dùng định danh tệp trên ổ NTFS cố định. Khi không đủ điều kiện, chương trình đọc lại nội dung. Lần quét nền dùng một luồng tính hash. Lần quét thủ công có thể dùng 2–4 luồng khi ổ đĩa phù hợp. `CompareFilesAsync` chỉ đối chiếu các đường dẫn chỉ định và đánh dấu kết quả từng phần.

| Trạng thái | Quy tắc trong `ClassifyFile` | Hành động có thể lập kế hoạch |
|---|---|---|
| `Error` | Có lỗi đọc, va chạm đường dẫn hoặc thiếu metadata bắt buộc | Xử lý lỗi và kiểm tra lại |
| `LocalOnly` | Tệp chỉ có ở máy trong phạm vi đã đọc | Giữ nguyên |
| `MissingLocal` | Có nguồn hợp lệ, chưa có tệp đích | Có thể tải mới khi được chọn |
| `Unverified` | Có cả hai tệp nhưng nguồn không có QuickXorHash | Loại khỏi kế hoạch ghi đè |
| `DifferentSize` | Có hash nguồn và kích thước khác nhau | Có thể thay thế theo lựa chọn |
| `DifferentHash` | Cùng kích thước, QuickXorHash khác nhau | Có thể thay thế theo lựa chọn |
| `Match` | Cùng kích thước và QuickXorHash | Cập nhật thông tin đối chiếu, không cần tải |

Thứ tự kiểm tra có ý nghĩa. Tệp **thiếu trên máy** có thể được tải ngay cả khi nguồn chưa có hash. Nếu sau kiểm tra vẫn thiếu hash nguồn thì kết quả là `DownloadedUnverified`. Với tệp đã có trên máy, trường hợp thiếu hash nguồn không đủ điều kiện ghi đè. SHA-256 được dùng để kiểm chứng các bản sao và đối chiếu lịch sử cục bộ. Trạng thái `Match` không phải là kết quả so sánh hai SHA-256 do hai phía cung cấp.

Khi có khác biệt, `DiffService.Classify` dùng manifest để phân biệt bản cục bộ còn nguyên (`Pristine`), chỉ máy đã sửa so với bản nguồn ghi nhận (`Revert`), cả hai phía khác bản đã biết (`Conflict`) hoặc chưa đủ lịch sử (`Unknown`). Đây là thông tin để người dùng duyệt. Chế độ ghi đè tất cả vẫn có thể thay thế những tệp có chỉnh sửa cục bộ.

### Áp dụng và phục hồi

- `Plan` áp dụng lựa chọn và chế độ ghi đè. `Estimate` nhóm nội dung theo dung lượng và QuickXorHash, hoặc định danh drive, item và ETag nếu thiếu hash. Số byte tải là ước tính vì nội dung dự kiến tái sử dụng có thể thay đổi.
- `SyncEngine.ApplyAsync` lấy lại khóa, kiểm tra dung lượng cho cache, tệp tạm và sao lưu. Tối đa hai tác vụ truyền tệp hoạt động đồng thời, với khóa riêng theo tệp cache. Luồng tải có thể tiếp tục qua HTTP Range và phát hiện trường hợp phản hồi sai kích thước.
- Trước khi thay tệp, mã đọc lại tệp tạm, kiểm tra phiên bản nguồn, sao lưu nội dung đích và xác minh bản sao. Sau khi ghi ý định, mã dùng `File.Replace` cho tệp cũ hoặc `File.Move` không ghi đè cho tệp mới, đặt mốc thời gian rồi đọc lại đích. Sau thời điểm thay tệp, việc xác minh và ghi nhật ký tiếp tục kể cả khi người dùng yêu cầu dừng.
- `ManifestSession` lưu nhật ký theo tệp, ghi gộp trạng thái sau 50 cập nhật commit hoặc theo nhịp 5 giây khi có thay đổi, và khi kết thúc. Khi mở lại, mã phát lại commit chưa gộp, đối chiếu ý định dang dở và báo `InterruptedCommit`. Một lô có thể thành công một phần. Người vận hành cần kiểm tra từng kết quả trước khi khôi phục.
- Chính sách dọn bản sao lưu giữ mặc định 3 phiên bản nội dung khác nhau gần nhất cho mỗi đường dẫn **đủ điều kiện**, bảo vệ bản thuộc lượt hiện tại, bản đã sửa cục bộ và bản chưa rõ nguồn. Điều kiện chạy dọn là quét không giới hạn theo tệp, không bị hủy và không có lý do dừng toàn lượt. Một lỗi riêng lẻ chưa chắc chặn dọn. Có kế hoạch dọn trước khi xóa và đối chiếu lại byte bản sao lưu.

## 5. Vị trí dữ liệu và cách tra cứu

| Vị trí | Công dụng |
|---|---|
| `%LOCALAPPDATA%\SharePointDiff\preferences.json` | Ngôn ngữ, độ trễ, kiểm tra khi rảnh, nhóm thư viện ghim theo ID |
| `profiles.json`, `history.json` cùng thư mục | Hồ sơ đăng nhập và lịch sử kết nối tách riêng. Mỗi tệp có khóa ghi và kiểm tra phiên bản |
| `msal\`, `logs\` | Cache đăng nhập và nhật ký lỗi thuộc tài khoản Windows |
| `<thư mục gốc>_SPDiff\mirror.lock` | Khóa dùng chung cho các site sử dụng cùng thư mục gốc |
| `<thư mục gốc>_SPDiff\<mã site>\` | Thư mục trạng thái đặt cạnh thư mục dữ liệu. Các đường dẫn dưới đây tính từ đây |
| `library-mappings.json`, `library-selection.json` | Ghép ID với thư mục và lưu phạm vi lựa chọn tương thích phiên bản cũ |
| `remote-state\`, `remote-selection.json`, `schemas\` | Trạng thái tăng dần theo thư viện, nhóm được đọc và định nghĩa cột |
| `remote-snapshot.json`, `installed-manifest.json` | Bản kiểm kê nguồn tổng hợp và thông tin gắn với nội dung đã ghi nhận trên máy. Hai tệp có thể khác nhau khi người dùng giữ bản cục bộ |
| `local-hash-cache.json`, `cache\` | Hash, định danh, khối kiểm tra, nội dung đã tải, dấu xác minh và tệp tải dở |
| `runs\<lượt quét>\` | `scan.json`, `diff.csv`, `metadata.csv` của lần so sánh có xuất báo cáo |
| `runs\<lượt áp dụng>\` | `plan.json`, `results.json`, `results.csv`, `remote-metadata.csv`, `io.json`, bản sao lưu, ý định ghi, commit và lỗi nếu có |

**Ví dụ** với thư mục `D:\Mirrors\Engineering`, trạng thái nằm dưới `D:\Mirrors\Engineering_SPDiff\<mã site>\`. Nếu cần tra cứu một lần ghi đè, tìm dòng theo đường dẫn trong `results.csv`, kiểm tra `BackupPath`, `OldSha256` và `NewSha256`, rồi đối chiếu `backup-meta\` và bản sao trong `backups\`. Khi có `InterruptedCommit`, kiểm tra thêm `recovery-reviewed.json`, `intents\` và `committed\` trước khi quyết định khôi phục.

Cache đăng nhập được xử lý riêng. Các bản sao nội dung, CSV, JSON và log có thể chứa tên tệp, URL, metadata và dữ liệu công việc. Khi chia sẻ chẩn đoán, chỉ trích phần cần thiết. Dung lượng `runs\` có thể tiếp tục tăng vì giới hạn 3 phiên bản chỉ áp dụng cho một nhóm bản sao lưu.

## 6. Phát hiện cần xử lý

Mức ưu tiên dưới đây dựa trên ảnh hưởng đến thư mục đích, tính chính xác khi đối soát và khả năng người dùng tự phát hiện. Các thử nghiệm bổ sung dùng DLL Release vừa build, fixture riêng và dữ liệu tổng hợp. Không sửa mã sản phẩm để chạy thử.

### 6.1. Ưu tiên cao — Có thể mất ánh xạ thư mục khi thư viện tạm vắng

**Đã tái hiện.** [DiffService.cs](../src/SharePointDiff.Core/DiffService.cs) dòng 192–201 đọc ánh xạ cũ để kết nối rồi thay toàn bộ tệp bằng những thư viện vừa liệt kê. [SharePointReader.cs](../src/SharePointDiff.Core/SharePointReader.cs) dòng 169–196 dùng tên mặc định khi không tìm thấy ID đã lưu. Nhiều thư viện tùy chỉnh lấy tên hiển thị làm mặc định.

| Lượt kết nối qua `FakeRemote` | Dữ liệu quan sát được |
|---|---|
| 1. Thư viện ID `list` có thư mục `Docs` | Ánh xạ `list → Docs` |
| 2. Cùng site và thư mục gốc, danh sách chỉ còn ID `other` | Tệp ánh xạ chỉ còn `other → Other` |
| 3. ID `list` xuất hiện lại, tên thư mục mặc định mới là `Renamed` | Kết quả `list → Renamed`, mất liên hệ với `Docs` |

**Ảnh hưởng.** Đổi tài khoản, phạm vi hiển thị hoặc quyền truy cập có thể làm danh sách thay đổi. Nếu thư viện trở lại với tên mặc định khác, ứng dụng có thể báo thiếu tệp tại vị trí mới dù người dùng đã có dữ liệu ở vị trí cũ. Thử nghiệm dừng ở kết nối, chưa áp dụng thay đổi vào dữ liệu.

**Đề xuất.** Hợp nhất ánh xạ theo ID chuẩn hóa, giữ ID tạm vắng và phát hiện tên đã dành cho ID khác. Chỉ bỏ ánh xạ khi có thao tác xác nhận rõ ràng. Bổ sung kiểm thử ba lượt ở trên, thêm trường hợp ID mới đòi dùng tên của ID vắng mặt. Tiêu chí đạt là ID cũ vẫn về `Docs` và không có hai thư viện dùng chung đích ngoài ý muốn.

### 6.2. Ưu tiên cao — Bản kiểm kê tổng hợp có thể cũ sau lỗi ghi

**Đã tái hiện** bằng máy chủ HTTP giả của [RemoteDeltaTests.cs](../tests/SharePointDiff.Tests/RemoteDeltaTests.cs). [RemoteDelta.cs](../src/SharePointDiff.Core/RemoteDelta.cs) dòng 76–81 và 264–282 cập nhật trạng thái từng thư viện trước khi [DiffService.cs](../src/SharePointDiff.Core/DiffService.cs) dòng 117–118 ghi `remote-snapshot.json`. Lần sau, nếu delta không đổi và tệp vẫn tồn tại, bước ghi có thể bị bỏ qua.

1. Quét lần đầu với trường `Revision = A`.
2. Đổi riêng metadata thành `B`. Giữ tệp tổng hợp ở chế độ đọc chia sẻ `FileShare.Read` để chặn thao tác thay thế trên Windows. Lần quét thứ hai báo lỗi truy cập.
3. Nhả khóa và quét lại theo delta. Kết quả trả về `B`, số lỗi bằng 0, nhưng đọc JSON trên đĩa vẫn thấy `A`.
4. Gọi lại với `ScanOptions.ReadAllRemote = true`, tương ứng `compare --full-remote`. Tệp tổng hợp trở về `B`.

**Ảnh hưởng.** Người hoặc công cụ đọc trực tiếp tệp tổng hợp có thể dùng metadata cũ. Kết quả quét trong bộ nhớ ở bước 3 đúng. Thử nghiệm không cho thấy `SyncEngine` dùng bản cũ này để thay tệp.

**Đề xuất.** Gắn phiên bản của bản tổng hợp với tập thế hệ dữ liệu từng thư viện và phạm vi hiện hành, hoặc lưu dấu yêu cầu ghi lại trước khi cập nhật trạng thái. Chỉ xóa dấu sau khi thay tệp tổng hợp thành công. Kiểm thử thêm tình huống hủy giữa hai bước. Lần quét thường kế tiếp phải tự sửa tệp cũ trong khi các lần quét không có thay đổi vẫn tránh ghi thừa.

### 6.3. Ưu tiên trung bình — Bộ lọc “Đã sửa trên máy” có thể giữ kết quả cũ

**Nhận định qua đọc mã, chưa tái hiện trên giao diện.** [ViewModels.cs](../src/SharePointDiff.App/ViewModels.cs) dòng 197 lọc theo `locallyChanged`. Tập này được tính ở dòng 324–325, còn `RecheckFileAsync` dòng 338–365 thay hàng và cập nhật `scan` mà không phân loại lại đường dẫn vừa kiểm tra. Dòng 396 chỉ loại các tệp đã áp dụng thành công.

**Cách kiểm tra đề xuất.** Tạo khác biệt cục bộ, làm lần áp dụng gặp lỗi có thể kiểm tra lại, sau đó đưa nội dung về giống nguồn và bấm kiểm tra lại tệp. Dòng trở thành `Match` phải biến mất khỏi bộ lọc “Đã sửa trên máy”. Thử cả chiều ngược lại khi một tệp lỗi trở thành khác biệt mới. Cập nhật tập khóa theo manifest hiện hành rồi làm mới bộ lọc.

## 7. Kiểm thử và quy trình phát hành

### Đã thực hiện trong đợt rà soát

```powershell
dotnet build SharePointDiff.sln -c Release --no-restore -v:minimal
dotnet test tests/SharePointDiff.Tests -c Release --no-build --no-restore
pwsh -NoProfile -File ./scripts/CliSmoke.ps1 -Exe ./dist/v1.4.0/SharePointDiff.exe
pwsh -NoProfile -File ./scripts/HistorySmoke.ps1 -Exe ./dist/v1.4.0/SharePointDiff.exe
pwsh -NoProfile -File ./scripts/Smoke.ps1 -Exe ./dist/v1.4.0/SharePointDiff.exe -WatchFolder .
```

Build dùng các gói đã có trên máy. Ba script chạy trên **EXE đã có trong dist**, tách biệt với kiểm thử xUnit chạy trên mã vừa build. Chưa thực hiện restore sạch, publish lại hay so sánh nhị phân giữa commit hiện tại và gói phát hành.

| Nhóm | Bằng chứng |
|---|---|
| Kiểm thử lõi | 226/226 đạt. Có nhóm xác thực, lịch sử, CLI, phân trang, delta, hash, bộ nhớ đệm, truyền tệp, dọn bản sao, khôi phục sau gián đoạn và agent |
| [CliSmoke.ps1](../scripts/CliSmoke.ps1) | 13 kiểm tra đạt, gồm PowerShell, CMD, Unicode, JSON, mã thoát và lỗi thiếu phiên đăng nhập khi chạy không tương tác |
| [HistorySmoke.ps1](../scripts/HistorySmoke.ps1) | 6 trạng thái có, thiếu hoặc hỏng danh mục và 1 tình huống desktop cùng CLI lưu hồ sơ đồng thời đều đạt |
| [Smoke.ps1](../scripts/Smoke.ps1) | 4 lượt chạy cửa sổ chính, agent và lỗi chủ đích ở cả hai chế độ đều cho mã thoát mong đợi. Hai kiểm tra cách ly của script đạt trong phạm vi theo dõi |
| `dist/v1.4.0` | ZIP 69.923.491 byte, 7 mục. EXE 175.317.880 byte. Cả hai khớp `SHA256SUMS.txt` cục bộ và EXE trong ZIP khớp EXE ngoài ZIP |

### Cách phát hành đang được định nghĩa

[Publish.ps1](../scripts/Publish.ps1) restore theo lockfile, build, chạy test trừ khi dùng `-SkipTests`, publish và sao chép tài liệu. [Package.ps1](../scripts/Package.ps1) chọn danh sách 7 tệp, kiểm tra EXE trong ZIP và sinh SHA-256. [Workflow Windows](../.github/workflows/verify-windows-package.yml) chạy thủ công qua `workflow_dispatch` với tag và hash ZIP. Workflow tải bản phát hành và chạy thử khi các runtime dùng chung bị tạm ẩn trên runner GitHub. Đợt rà soát này không chạy workflow đó.

### Cải tiến cấu trúc và quy trình theo thứ tự đề xuất

| Thứ tự | Công việc | Tiêu chí hoàn thành |
|---|---|---|
| 1 | Viết kiểm thử hồi quy cho hai lỗi ở mục 6.1–6.2 trước khi sửa Core | Thử nghiệm thất bại trên mã hiện tại, đạt sau khi sửa, giữ nguyên các kiểm thử sẵn có |
| 2 | Kiểm tra lại bộ lọc WPF ở mục 6.3 và bổ sung bài thử giao diện | Kết quả lọc sau kiểm tra từng tệp khớp với quét lại toàn bộ |
| 3 | Thêm CI cho pull request trên Windows | Tự chạy restore theo lockfile, build Release và xUnit. Giữ bước kiểm tra gói phát hành riêng |
| 4 | Làm rõ mẫu cấu hình | Gắn nhãn [settings.example.json](../samples/settings.example.json) là mẫu nhập từ đời cũ. Bổ sung ví dụ `preferences.json`, `profiles.json`, `history.json` tương thích [ConnectionCatalog.cs](../src/SharePointDiff.Core/ConnectionCatalog.cs) và được kiểm tra bằng mã đọc thực tế |
| 5 | Tách dần những tệp có nhiều trách nhiệm | Ưu tiên tách chọn phạm vi khỏi `CommandLine.cs` (649 dòng), trạng thái kết quả khỏi `ViewModels.cs` (621 dòng), truyền nội dung khỏi `SharePointReader.cs` (620 dòng, còn có phần delta riêng). Giữ nguyên hợp đồng JSON, mã thoát và `IRemoteReader` |

**Kết luận bảo trì.** Nên giữ mô hình 5 project hiện tại. Ranh giới giữa giao diện và lõi đã cho phép thử độc lập các tình huống lỗi mà không cần tài khoản thật. Phần có giá trị cải thiện lớn nhất là tính nhất quán giữa các tệp trạng thái khi một thao tác thất bại hoặc khi tài khoản nhìn thấy danh sách thư viện khác đi.
