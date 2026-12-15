# SharePoint Diff

**ENGLISH BELOW**

**Tác giả / Authors:** Vũ Mạnh Quân (taladinhcao@gmail.com) & Trong-Nghia Be (benghia1st@gmail.com)

**Giấy phép / License:** [MIT](LICENSE)

Thư viện đi kèm / Bundled dependencies: [Third-party notices](THIRD-PARTY-NOTICES.md).

Bản vá 1.4.1 / Patch 1.4.1: [Ghi chú song ngữ / Bilingual release notes](docs/releases/v1.4.1.md) · [Changelog](https://github.com/qwerty78456/SharePointDiff/blob/main/CHANGELOG.md).

Ứng dụng Windows **C# / WPF / .NET 10**, giao diện **Tiếng Việt và English**, để đối chiếu thư mục local với SharePoint Online bằng hash, tải tệp thiếu và thay các bản khác biệt theo lựa chọn của người dùng.

**Chỉ đọc SharePoint. Không upload, sửa metadata trên site, xoá hoặc di chuyển tệp chỉ có ở local. Mọi lần ghi đè local đều có bản sao lưu đã kiểm tra SHA-256.**

- [Hướng dẫn tiếng Việt](#hướng-dẫn-tiếng-việt)
- [Kiểm tra khi đăng nhập Windows](#8-kiểm-tra-khi-đăng-nhập-windows)
- [Dùng dòng lệnh](#9-dùng-dòng-lệnh)
- [English guide](#english-guide)
- [Build, kiểm thử và Git](#build-kiểm-thử-và-git)
- [Kiến trúc và nguồn tham khảo](#kiến-trúc-và-nguồn-tham-khảo)

## Hướng dẫn tiếng Việt

### 1. Chạy ứng dụng

Chạy trên Windows x64. Từ 1.4.0, EXE đã có sẵn .NET 10 Desktop Runtime. Bạn có thể chép riêng EXE sang máy mới để mở giao diện hoặc dùng CLI.

Tải ZIP Windows x64 hoặc EXE đứng riêng từ [GitHub Releases](https://github.com/qwerty78456/SharePointDiff/releases). Nếu tải ZIP, giải nén rồi mở `SharePointDiff.exe`. Trong PowerShell, chạy `Get-FileHash -Algorithm SHA256 -LiteralPath .\SharePointDiff.exe` và đối chiếu mã trong `SHA256SUMS.txt`. Với ZIP, dùng tên ZIP trong lệnh. Nếu build từ mã nguồn, EXE nằm ở `publish\win-x64\SharePointDiff.exe`.

Tệp `SHA256SUMS.txt` cạnh bản tải ghi SHA-256 của ZIP. Có thể đối chiếu bằng `Get-FileHash -Algorithm SHA256 <đường-dẫn-ZIP>`; thao tác kiểm tra này là tuỳ chọn và không cần thiết để chạy ứng dụng.

Ứng dụng mặc định tiếng Việt. Bộ chọn **Tiếng Việt / English** ở góc trên phải đổi ngôn ngữ ngay, không mất lựa chọn tệp hoặc dừng tác vụ. Tên tệp, hash, tên cột và giá trị gốc SharePoint không bị dịch.

### 2. Chuẩn bị đăng nhập

Mỗi tenant cần một ứng dụng Entra ID đã được quản trị viên cấu hình:

| Thiết lập | Giá trị |
|---|---|
| Loại ứng dụng | Public client / Mobile and desktop application |
| Redirect URI | `http://localhost` |
| Microsoft Graph, delegated | `Sites.Read.All` |
| SharePoint, delegated | `AllSites.Read` |
| Consent | Được quản trị viên cấp theo chính sách tổ chức |
| Secret / certificate | Không cần cho đăng nhập tương tác này |

Để ứng dụng nhớ đăng nhập và tự kiểm tra khi bạn đăng nhập Windows, hãy dùng một app Entra riêng với hai quyền đọc trong bảng trên. Ứng dụng kiểm tra quyền Microsoft thực sự cấp cho lần đăng nhập này, cho cả Microsoft Graph và SharePoint.

Nếu app đang có `AllSites.FullControl` (toàn quyền, có thể thêm/sửa/xoá dữ liệu), bạn vẫn có thể tự kết nối để xem và tải tệp. SharePoint Diff không sửa dữ liệu trên SharePoint, **không lưu đăng nhập** của app đó và không bật tự kiểm tra khi đăng nhập Windows. Thông báo sẽ liệt kê ngay quyền đang có, quyền đọc cần dùng và quyền phải bỏ. Các quyền chưa xác định được mức truy cập, như `Sites.Selected`, cũng chưa được chấp nhận để lưu đăng nhập. Nhật ký chỉ ghi tên quyền; không ghi nội dung dùng để đăng nhập.

Ứng dụng dùng MSAL.NET và trình duyệt hệ thống, hỗ trợ MFA. Không dùng device-code login, không yêu cầu tắt Security Defaults và không tự đăng ký ứng dụng hay cấp quyền. Một Client ID chỉ dùng được tại tenant nơi nó được đăng ký hoặc chấp thuận phù hợp.

Để lấy cấu hình từ 1.3.2, mở **Lịch sử → Nhập cấu hình cũ**, chọn tệp (thường là %LOCALAPPDATA%\SharePointDiff\settings.json), xem trước các hồ sơ, site và thư mục rồi xác nhận. Cũng có thể chọn trực tiếp sp_chuanhoa\cauhinh\cauhinh.json. Bản 1.3.2 lưu được một kết nối gần nhất. Nếu còn danh sách thư viện trong thư mục dữ liệu của kết nối, chương trình nhập cả các ID đã chọn. Nhập lại cùng tệp sẽ giữ một mục cho mỗi kết nối.

### 3. Kết nối một site

1. Mở **Kết nối & thư mục**.
2. Dán URL của **site**, ví dụ `https://contoso.sharepoint.com/sites/Engineering`. Không dùng link chia sẻ của một tệp, trang `Forms/AllItems.aspx` hoặc link có query string.
3. Chọn thư mục local tương ứng. Thư mục phải tồn tại; chọn thư mục thông thường thay vì gốc ổ đĩa hay symbolic link/junction.
4. Chọn hồ sơ có sẵn; hoặc bấm **Thêm**, mở **Chỉnh hồ sơ đăng nhập**, nhập tên hồ sơ, Tenant ID/tên miền và Entra Client ID, rồi **Lưu hồ sơ**.
5. Bấm **Kết nối** và hoàn tất đăng nhập Microsoft. Tài khoản phải có quyền vào site; có thể cần hai lượt cấp token cho Graph và SharePoint, dùng cùng phiên đăng nhập.
6. Chọn các thư viện cần đối chiếu. Thư viện tài liệu không ẩn được chọn mặc định. Sau kết nối, phần cấu hình thu gọn để nhường chỗ cho bảng.

### Lịch sử, hồ sơ và chuyển máy

Mở **Lịch sử** cạnh ô site. Chọn một kết nối rồi bấm **Mở kết nối** để lấy lại cả nhóm thư viện. Hoặc mở rộng dòng, chọn một thư viện rồi bấm **Mở riêng thư viện này**. Kiểm tra site, thư mục và hồ sơ, sau đó bấm **Kết nối**. Nếu mất quyền truy cập, giao diện hiện tên thư viện cần chọn lại. **Xóa khỏi lịch sử** chỉ xóa dòng kết nối.

Trong File Explorer, nhập **%LOCALAPPDATA%\SharePointDiff**. Các bản EXE dùng chung thư mục này theo tài khoản Windows.

| Tệp cần sao lưu | Công dụng | Khi mất tệp |
|---|---|---|
| history.json | Site, thư mục, mã hồ sơ và nhóm thư viện | Nhập kết nối mới hoặc phục hồi tệp. Hồ sơ vẫn chọn được. |
| profiles.json | Mã hồ sơ, tên, Tenant ID, Client ID và hồ sơ mặc định cho CLI | Lịch sử vẫn mở được. Khôi phục tệp để giữ đúng mã hồ sơ, hoặc tạo hồ sơ rồi chọn lại. |
| preferences.json | Ngôn ngữ, tùy chọn và kết nối đã ghim cho tác vụ nền | Chọn lại các tùy chọn và bật lại tác vụ nền khi cần. |

Để chuyển máy, đóng ứng dụng ở hai máy (kể cả biểu tượng dưới khay), sao lưu các tệp hiện có ở máy đích rồi chép history.json và profiles.json vào thư mục trên. Mở EXE, chọn lại đường dẫn nếu thư mục đã chuyển chỗ và đăng nhập Microsoft trên máy mới. Để bắt đầu trống, chuyển cả hai tệp ra chỗ khác khi ứng dụng đã đóng. Nếu JSON hỏng, mở **Lịch sử → Tạo lại** ở tệp báo lỗi. Sau khi xác nhận, ứng dụng lưu bản .bak trước khi ghi tệp trống. Nếu lỗi do quyền truy cập, sửa quyền cho đường dẫn hiển thị rồi mở lại ứng dụng.

Phiên đăng nhập Microsoft (token cache của MSAL) được lưu **mã hoá DPAPI theo tài khoản Windows hiện tại** trong `%LOCALAPPDATA%\SharePointDiff\msal\`, để lần sau và khi kiểm tra nền không phải đăng nhập lại. Tài khoản Windows khác không giải mã được; chương trình nào chạy dưới chính tài khoản Windows của bạn thì giải mã được. Mật khẩu không bao giờ được lưu. Bấm **Quên đăng nhập** để xoá phiên đã lưu của hồ sơ đang chọn. Token có quyền ghi không bao giờ được giữ trên đĩa.

Có thể dùng [mẫu cấu hình đời cũ](samples/settings.example.json) để thử chức năng nhập hai hồ sơ. Với workspace mới, tạo hồ sơ trong **Lịch sử** hoặc bằng lệnh `profile add`. Thay các giá trị mẫu trước khi kết nối.

### 4. So sánh

Bấm **So sánh**. Ứng dụng cập nhật danh sách và thông tin SharePoint, rồi đối chiếu bằng QuickXorHash và SHA-256. Từ bản **1.2.0**, hash trên máy được dùng lại khi thông tin nhận dạng tệp còn khớp; tệp mới hoặc đã đổi được đọc để tính hash. Bước này **không tải nội dung tệp SharePoint**.

Ứng dụng chỉ đọc các thư mục local ứng với thư viện đã chọn cùng các tệp rời ở gốc; thư mục khác ở gốc (ví dụ thư mục sao lưu riêng của bạn) không bị đọc hay băm. Bản cùng hash trong phạm vi đó được tái dùng. Tệp trong thư viện không chọn không bị cập nhật. Tệp tạm `*.spdiff-<guid>.tmp` còn sót sau một lần bị ngắt được báo lỗi `StaleInstallTemp`, không bị so sánh hay tự xoá.

Nếu đăng nhập hết hạn giữa chừng, lượt So sánh dừng ngay thay vì băm toàn bộ thư mục rồi báo lỗi từng thư viện. Bộ lọc **Đã sửa ở local** hiện các tệp khác biệt mà bản local khác bản đã đồng bộ lần trước.

| Trạng thái | Ý nghĩa |
|---|---|
| Khớp hash | Cùng đường dẫn, dung lượng và QuickXorHash |
| Thiếu ở máy | Chưa có tệp tại đường dẫn SharePoint tương ứng |
| Khác dung lượng | Tệp cùng đường dẫn nhưng số byte khác nhau |
| Khác hash | Dung lượng bằng nhau nhưng QuickXorHash khác |
| Chỉ có ở local | Có đường dẫn local nhưng không có trong thư viện đã đọc thành công |
| Chưa xác minh hash | Cùng dung lượng nhưng SharePoint không cung cấp hash |
| Lỗi / xung đột | Không đọc được, metadata chưa đủ, tên không hợp lệ hoặc xung đột đường dẫn |

QuickXorHash là hash đối chiếu của Microsoft, **không phải hash mật mã**. SHA-256 dùng để kiểm tra sao lưu và tệp vừa ghi. Hash không cho biết đoạn văn nào thay đổi; ứng dụng không mở Word/Excel/PDF để phân tích nội dung.

Lọc tên/đường dẫn và trạng thái ở thanh công cụ. Chọn một hàng để xem metadata dễ đọc; mở **Hash & bản ghi gốc** để xem hash và JSON chi tiết. **Chọn đang hiển thị** chỉ thay đổi những hàng đang lọc và đủ điều kiện chọn.

### 4.1. Giảm data và đọc/ghi từ bản 1.2.0

Mở **Tùy chọn kiểm tra** dưới danh sách thư viện:

| Lựa chọn | Cách dùng |
|---|---|
| Không tích hai ô đọc lại | Cách dùng hằng ngày: đọc các thay đổi SharePoint, dùng hash đã lưu cho tệp trên máy chưa đổi thông tin nhận dạng |
| **Đọc lại toàn bộ tệp để kiểm tra** | Đọc nội dung trên máy để tính lại hash, kể cả tệp không đổi. Không tải nội dung từ SharePoint |
| **Đọc lại toàn bộ danh sách và thông tin SharePoint** | Lấy lại toàn bộ danh sách và cột dữ liệu thay vì dùng mốc thay đổi đã lưu. Có thể tốn nhiều JSON, dù không tải tài liệu |
| **Kiểm tra sâu khi máy rảnh** | Đọc từng phần khi ứng dụng còn mở và máy không thao tác trong 5 phút. Tạm dừng khi bạn dùng máy hoặc bắt đầu So sánh/Thực hiện |

Hai ô đọc lại chỉ áp dụng cho lần **So sánh** kế tiếp và tự bỏ tích sau khi quét xong. Khi cần kiểm tra đầy đủ trước nghiệm thu, tích cả hai. Đổi ngôn ngữ không làm mất các lựa chọn.

Trong ngăn **Thông tin tệp**, xem **Hash lấy từ đâu**, **Lần cuối đọc toàn bộ tệp để tính hash** và **Thông tin SharePoint được đọc lúc**. “Dùng hash đã lưu” không có nghĩa vừa đọc lại nội dung. Bộ nhớ hash dùng mã nhận dạng tệp, ổ đĩa, dung lượng và các thời điểm NTFS; thiếu thông tin hoặc có khác biệt thì tính lại. Đây là cách kiểm tra nhanh, không bảo đảm phát hiện ngay mọi dạng hỏng dữ liệu. Trước ghi đè và trước xoá bản sao lưu, ứng dụng vẫn kiểm tra nội dung thật.

Kiểm tra khi máy rảnh dùng các khối 8 MiB, ưu tiên khối lâu chưa kiểm tra; ngân sách mỗi ngày là 2% dữ liệu đã lưu hash, tối đa 1 GiB. Thư mục nhỏ làm tròn lên tối thiểu một khối. Lần tính hash toàn tệp không bị đổi thành ngày mới chỉ vì đã kiểm tra một khối. **Dừng** cũng dừng lượt kiểm tra nền; tắt rồi bật lại tùy chọn để tiếp tục. Đóng ứng dụng thì không còn lượt kiểm tra này; không tạo thêm lịch Windows. `IdleVerification` trong cấu hình mặc định là `true`.

Ứng dụng dùng mốc thay đổi của cả tệp và mục thư viện, gắn với tài khoản/site đang dùng. **Không tự đọc đầy đủ lại theo ngày hoặc tuần.** Tên người dùng, tên tham chiếu hoặc taxonomy có thể đổi ở nơi khác mà không xuất hiện trong mốc thay đổi của thư viện; khi cần làm mới toàn bộ chữ hiển thị, dùng ô đọc lại SharePoint. Trước cài đặt mỗi tệp, metadata vẫn được đọc mới. Nếu mốc cũ không dùng được hoặc kết quả thiếu nhất quán, chỉ thử đọc đầy đủ lại một lần cho mỗi thư viện trong lượt quét, rồi báo lỗi nếu vẫn chưa đủ. Dịch vụ không hỗ trợ delta thì dùng cách đọc đầy đủ.

Số liệu ở cuối cửa sổ và `last-scan-io.json` / `runs/<run>/io.json` là số byte ứng dụng yêu cầu đọc/ghi, không phải số byte SSD thực sự xử lý. `Network.JsonDecodedBytes` là JSON sau giải nén; không được coi là data mạng. Dự toán tải tài liệu không bao gồm đăng nhập, JSON kiểm kê, header HTTP hoặc lần thử lại. Bản báo cáo đầy đủ của mỗi lượt So sánh vẫn có chi phí ghi JSON/CSV; lượt kiểm tra nền không xuất cả bộ báo cáo này.

### 5. Tải tệp thiếu và ghi đè

Các tệp thiếu được chọn sẵn. Bỏ chọn video hoặc tệp lớn nếu không muốn tải chúng. Cột **Tái dùng** báo có bản cùng dung lượng/hash trong local hoặc cache; bản nguồn được giữ nguyên.

| Chế độ | Kết quả khi bấm Thực hiện |
|---|---|
| Không ghi đè — mặc định | Chỉ bổ sung các tệp thiếu đã chọn |
| Chọn từng tệp | Bổ sung tệp thiếu đã chọn và thay các tệp khác biệt được tích chọn |
| Ghi đè tất cả tệp khác biệt | Thay tất cả tệp khác dung lượng/hash trong phạm vi quét, kể cả hàng đang bị bộ lọc che đi; vẫn chỉ bổ sung các tệp thiếu đã chọn |

**Chưa xác minh hash**, **chỉ local** và **lỗi** không tự đưa vào “ghi đè tất cả”. Nếu thiếu tệp và API không có hash, vẫn có thể tải tệp đó; báo cáo ghi rõ chưa đối chiếu được hash SharePoint.

Trước khi bấm **Thực hiện**, xem số tệp tải mới, số tệp ghi đè, số bản tái dùng, MB mạng dự kiến và dung lượng sao lưu. Ước tính mạng là mức dự kiến; cache được kiểm tra lại với bản SharePoint hiện hành trước khi dùng.

Quy trình mỗi tệp:

1. Kiểm tra lại bản SharePoint và metadata.
2. Dùng lại bản hợp lệ đã có hoặc tải vào vùng tạm; tối đa hai lượt tải đồng thời.
3. Kiểm tra dung lượng/hash và xác nhận nguồn không đổi trong lúc lấy dữ liệu.
4. Nếu ghi đè: xác nhận local chưa bị sửa sau lúc quét, sao lưu và kiểm tra SHA-256 của sao lưu.
5. Kiểm tra local lần cuối, thay tệp nguyên tử trên Windows, kiểm tra SHA-256 sau ghi và lưu metadata gắn với đúng bản đã cài đặt.

Ứng dụng không nhúng metadata vào Word/Excel, vì việc đó làm thay đổi bytes/hash. Ngày tạo và ngày sửa local được đặt theo SharePoint sau khi cài đặt tệp thành công.

### 6. Metadata, báo cáo và khôi phục

Với thư mục local `D:\Mirror`, dữ liệu đi kèm mặc định nằm ở thư mục anh em `D:\Mirror_SPDiff\<site-id-hash>`. Không tạo các tệp báo cáo lẫn vào thư mục đang đối chiếu.

```text
Mirror_SPDiff/<site-id-hash>/
  library-mappings.json         # ID thư viện -> tên thư mục local ổn định
  library-mapping-warnings.json # Dấu vết thư mục cũ đã tìm thấy cho các ánh xạ hiện tại
  library-selection.json        # Thư viện đã thấy/đã chọn ở lần So sánh gần nhất cho workspace
  backup-sequence.json          # Bộ đếm thứ tự sao lưu
  remote-snapshot.json          # Metadata SharePoint ở lần quét
  installed-manifest.json       # Phiên bản 2; cập nhật từ nhật ký hoàn tất
  installed-manifest.json.v1.backup # Bản nguyên vẹn trước khi chuyển định dạng cũ
  schemas/                      # Sơ đồ cột bất biến theo SHA-256; giữ cùng metadata
  local-hash-cache.json          # Hash đã lưu và SHA-256 của từng khối kiểm tra sâu
  remote-state/                 # Cây theo ID và các con trỏ delta nhỏ
  last-scan-io.json, last-idle-check.json
  cache/                        # Bản tải hợp lệ và tệp .partial để chạy tiếp
  runs/<ngày-giờ-id>/
    scan.json, diff.csv, metadata.csv
    plan.json
    backups/<cây đường dẫn cũ>   # Bản local trước khi ghi đè
    backup-meta/<id>.json        # Hash, nguồn gốc và số thứ tự của từng bản sao lưu
    prune-plan.json, pruned.json # Những gì quy tắc xoay vòng sắp xoá / đã xoá
    intents/, committed/        # Dấu vết bền trước/sau thao tác ghi
    replaced/                   # Bản bị thay thật sự, giữ khi có lỗi/xung đột
    recovery-reviewed.json      # Kiểm tra lần cập nhật bị gián đoạn; không tự phục hồi đè tệp
    io.json                     # Số đo đọc/ghi và yêu cầu mạng của lượt cập nhật
    results.json, results.csv
    remote-metadata.csv, summary.txt
    errors/                     # Lỗi cụ thể theo tệp
```

Các tệp trong `runs/` xuất hiện tuỳ loại tác vụ: quét tạo bộ `scan`, cập nhật tạo bộ `plan/results/backups`. Tệp `Mirror_SPDiff/mirror.lock` ngăn hai lượt quét/đồng bộ chạy cùng lúc trên một thư mục (lỗi `WorkspaceBusy`).

**Kiểm tra ánh xạ thư mục sau khi nâng cấp lên 1.4.1.** Mỗi ID thư viện giữ thư mục đã lưu, kể cả khi thư viện tạm vắng hoặc đổi tên. Nếu hai ID cùng yêu cầu một thư mục, kết nối dừng với lỗi `LibraryFolderCollision` và nêu hai ID. Cảnh báo thư mục cũ xuất hiện khi có dấu vết cùng site và cùng ID trong manifest, trạng thái delta hoặc báo cáo quét gần đây. Cảnh báo vẫn cho phép So sánh và Đồng bộ. Xem chi tiết trên giao diện, trong `library-mapping-warnings.json` hoặc trường `mappingWarnings` của kết quả CLI JSON.

1. Nếu có cảnh báo hoặc xung đột, xác nhận ID thư viện trên SharePoint và kiểm tra nội dung trong các thư mục được nêu. Đóng ứng dụng và tác vụ khay, rồi sao lưu `library-mappings.json` trước khi sửa.
2. Trong tệp ánh xạ ở workspace của site đó, đặt giá trị của đúng ID thành tên thư mục đã xác nhận. Mỗi giá trị là một tên thư mục ngay dưới thư mục gốc, chẳng hạn `"Documents"`. Mỗi thư mục chỉ thuộc về một ID. Có thể chạy lệnh `libraries` để đối chiếu tên, ID và thư mục sau khi sửa.
3. Kết nối lại, chạy **So sánh** và kiểm tra đường dẫn đích trước khi áp dụng thay đổi. Nếu không còn dấu vết, hãy đối chiếu với bản sao lưu hoặc kiểm tra trực tiếp trên SharePoint trước khi quyết định.

**Bản kiểm kê từ xa.** Nếu lỗi ghi hoặc hủy quét làm trạng thái delta mới hơn `remote-snapshot.json`, lần quét thường tiếp theo sẽ cập nhật tệp từ dữ liệu delta. Bản kiểm kê của lượt quét chưa đầy đủ vẫn lưu lỗi đã gặp. Lần quét đầy đủ thành công sẽ thay thế bản đó, kể cả khi delta trả về danh sách thay đổi trống.

Quy tắc dọn (chỉ chạy cuối một lượt Thực hiện/Đồng bộ hoàn tất, không bị huỷ hay dừng):

- **Sao lưu là phiên bản SharePoint cũ** (bản local trước khi thay đúng bằng bản đã đồng bộ và xác minh trước đó): mỗi tệp giữ **3 phiên bản khác nhau mới nhất**, bản cũ hơn và bản trùng bị xoá vĩnh viễn. Phiên bản đó vẫn có thể lấy lại từ version history của SharePoint khi còn tồn tại. Việc so khớp dựa trên QuickXorHash (không phải hash mật mã).
- **Sao lưu chứa chỉnh sửa local, không rõ nguồn gốc, hoặc không có hash SharePoint được giữ vĩnh viễn.** Sao lưu của lượt chưa hoàn tất hoặc lượt thay bị ngắt cũng được giữ.
- Trước khi xoá, `prune-plan.json` ghi đầy đủ dấu vết (đường dẫn, hash, ItemId, ETag, WebUrl, ngày sửa); mỗi bản được băm lại và chỉ bị xoá khi khớp đúng bản ghi. `pruned.json` ghi kết quả.
- **Cache:** giữ bản của các phiên bản đang cài (khôi phục được khi không có mạng nếu lỡ xoá tệp local); xoá bản của phiên bản đã bị thay, chỉ với thư viện được đọc đầy đủ ở lần quét đó. Tệp `.invalid_*` và tệp lạ không bị đụng tới.

Từ 1.2.0, sơ đồ cột được tham chiếu qua `SchemaRef` đến `schemas/<sha256>.json`, không lặp trong từng tệp. Khi chuyển máy hoặc sao lưu thông tin, giữ toàn bộ thư mục `_SPDiff`, đặc biệt `schemas/`, nhật ký và bản sao lưu; không chép riêng manifest rồi xoá các sơ đồ. Dữ liệu v1.1.1 vẫn đọc được. Manifest ghi theo đợt 50 tệp hoặc 5 giây có thay đổi; bản ghi hoàn tất từng tệp luôn được ghi bền trước. Khi mở lại, ứng dụng nhập các bản ghi chưa gộp từ mọi lượt chạy liên quan.

JSON giữ kiểu dữ liệu và các giá trị gốc; CSV metadata có tên nội bộ, tên hiển thị, loại, giá trị gốc và giá trị hiển thị của cột. Bao gồm lookup/người dùng, taxonomy và đa giá trị mà tài khoản đọc được. Cột lỗi hoặc thiếu không bị âm thầm bỏ qua.

Nếu giữ một bản local khác biệt, metadata SharePoint mới chỉ là **snapshot remote**, không bị gán nhầm là metadata của bản local đó.

Để khôi phục một tệp, đóng tài liệu đang mở, tìm hàng tương ứng trong `results.csv`, lấy bản ở `BackupPath` và sao chép về đường dẫn cũ sau khi tự kiểm tra. Bản ghi `runs/<run>/backup-meta/<id>.json` chứa hash và thông tin cần đối chiếu (bản v1.0 để `.metadata.json` ngay cạnh sao lưu). Nếu không thấy bản cần tìm, xem `pruned.json` rồi lấy lại từ version history của SharePoint. Đường dẫn sao lưu có thể dài hơn 260 ký tự: dùng PowerShell 7 `Copy-Item -LiteralPath` hoặc `robocopy` thay vì Explorer.

### 7. Dừng, thử lại và đọc lỗi

- **Dừng** huỷ công việc chưa hoàn tất. Các tệp đã cài đặt hợp lệ vẫn được giữ và có báo cáo; không hoàn tác âm thầm các kết quả đã hoàn tất.
- Chạy so sánh/thực hiện lại để thử lại tệp lỗi. Bản tải hoàn chỉnh đã xác minh được dùng lại. Tệp dở chỉ tiếp tục khi nội dung nguồn không đổi (cùng dung lượng và hash; sửa cột metadata không làm mất phần đã tải) và máy chủ hỗ trợ Range; nếu không, lượt tải đó bắt đầu lại.
- Khi mạng chập chờn: lượt tải không nhận được byte nào trong 60 giây được coi là treo; kết nối bị ngắt, URL tải hết hạn hay máy chủ bận cũng được thử lại. Mỗi lần thử lấy URL tải mới và tải tiếp bằng Range từ phần đã có, tối đa 8 lần (chờ 5 s, nhân đôi, tối đa 60 s). `results.csv` có cột `Attempts` và `Stalls`. Lỗi ghi đĩa local không bao giờ bị thử lại. Hết lượt thử thì phần đã tải vẫn được giữ để lần sau tải tiếp.
- Hết thời gian chờ được báo là lỗi (`RequestTimeout`), không phải huỷ.
- Khi bị giới hạn truy cập, ứng dụng chờ theo `Retry-After`. Không tạo thêm lượt tải cho tệp chưa chọn chỉ để kiểm tra hash.
- Mở **Chi tiết kỹ thuật & nguyên nhân** và **Sao chép lỗi** để lấy thao tác, tệp/tài nguyên, nguyên nhân, mã HTTP/request ID khi có, đường dẫn log và stack trace.
- Lỗi vận hành dự kiến như tệp bị khoá, hết dung lượng hoặc mất quyền được ghi theo từng tệp. Bản gốc chưa được phép thay vẫn được giữ; nếu đã có sao lưu thì đường dẫn sao lưu được ghi trong báo cáo.
- **Lỗi lập trình ngoài dự kiến không bị nuốt để chạy tiếp**: ứng dụng dừng tác vụ, ghi log, hiện lỗi chi tiết, rồi thoát với mã `1` sau khi đóng hộp lỗi. Log UI nằm tại `%LOCALAPPDATA%\SharePointDiff\logs`.

| Lỗi | Cách xử lý |
|---|---|
| AuthenticationFailed / AADSTS | Kiểm tra tenant, Client ID, redirect URI, tài khoản, MFA và quyền được cấp; không tắt chính sách bảo mật |
| LibraryFolderCollision / LibraryMappingsInvalid | Kiểm tra ID và thư mục được báo. Sao lưu rồi sửa `library-mappings.json` theo mục 6 |
| AccessDenied | Kiểm tra cả quyền tài khoản và delegated permissions của ứng dụng |
| MetadataIncomplete | Xem cột nào chưa đọc được; chưa cập nhật tệp đó |
| FileChanged | Local đã đổi hoặc tệp mới xuất hiện sau lúc quét; so sánh lại |
| RemoteChanged | Xem thông tin cũ và mới trong chi tiết lỗi, rồi chọn **So sánh lại tệp này** |
| DownloadSizeMismatch | Dung lượng bản tải lệch so với thông tin SharePoint. Giữ tệp đang có và xem số byte trong báo cáo |
| HashMismatch | Không dùng bản tải sai; bản sai được giữ tách biệt khỏi cache hợp lệ |
| FileIoError | Đóng tài liệu đang mở; kiểm tra quyền ghi và dung lượng |
| PathCollision / InvalidPath | Kiểm tra tên Unicode, tệp/thư mục trùng tên và tên không hợp lệ trên Windows; công cụ không tự đổi tên |
| SignInRequired | Phiên đăng nhập đã lưu không còn hoặc hết hạn; bấm Đăng nhập/Kết nối |
| WriteScopedApp | Client ID không chỉ có quyền đọc; dùng app chỉ đọc riêng (mục 2) |
| WorkspaceBusy | Một lượt quét/đồng bộ khác đang dùng thư mục; chờ rồi thử lại |
| RequestTimeout / ServiceUnavailable | Mạng chậm hoặc SharePoint bận; thử lại sau |
| DownloadStalled / DownloadInterrupted | Mạng treo hoặc đứt khi tải; phần đã tải được giữ, chạy lại để tải tiếp |
| StaleInstallTemp | Tệp tạm còn sót sau lần bị ngắt; kiểm tra rồi tự xoá |
| AgentNotReady / NoLibrariesSelected | Bấm So sánh một lần cho site và thư mục này, với ít nhất một thư viện được chọn |

Phạm vi v1: SharePoint Online thương mại và bản tệp hiện hành. Không đồng bộ ngược, không tải lịch sử phiên bản/quyền/chú thích, không diễn giải nội dung tài liệu. Trước khi dùng “ghi đè tất cả” trên một thư mục mới, thử quy trình trên thư mục thử riêng.

### 8. Kiểm tra khi đăng nhập Windows

Tuỳ chọn **Kiểm tra thay đổi khi đăng nhập Windows** trong phần Kết nối giúp có sẵn bản local khi M365 online chậm. Mỗi lần đăng nhập Windows, biểu tượng SharePoint Diff ở khay hệ thống sẽ kiểm tra nền rồi **hỏi trước khi ghi bất cứ thứ gì** vào thư mục.

- **Điều kiện bật:** đã bấm So sánh ít nhất một lần cho đúng site và thư mục đang chọn; dùng app Entra chỉ đọc; không đặt `SPDIFF_SETTINGS_PATH`; không chạy ở chế độ demo. Tuỳ chọn có hiệu lực từ lần đăng nhập Windows sau.
- **Cách chạy:**
  1. Ứng dụng tự đăng ký mục `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`"<exe>" --agent`); không cần quyền admin, không dùng Windows Service.
  2. Sau khoảng 60 giây, agent chờ mạng (tối đa 15 phút) và lấy token đã lưu.
  3. Agent quét **chỉ các thư viện đã ghim khi bật kiểm tra nền**, ưu tiên thấp. Để đổi site hoặc nhóm thư viện đã ghim, tắt tùy chọn, so sánh nhóm mới rồi bật lại.
  4. Lỗi tạm thời được thử lại trong 60 phút. Agent không kiểm tra lại khi mở khoá hay thức dậy từ Sleep; dùng **Kiểm tra ngay** trong menu khay.
- **Thẻ thông báo** (góc dưới phải) hiện:
  - số tệp mới và tệp cập nhật kèm dung lượng;
  - **các tệp khác bản đồng bộ lần trước**: sửa ở cả hai phía, chỉ sửa ở máy này, hoặc chưa từng đồng bộ. Có tên tối đa 5 tệp;
  - mục cần xem, thư viện mới hoặc lỗi, ước tính tải và sao lưu.

  Nút **Đồng bộ** tải mọi tệp thiếu và **thay mọi tệp khác biệt, kể cả tệp bạn đã sửa ở local**, luôn sao lưu và kiểm tra trước. **Chi tiết** mở cửa sổ chính ở chế độ Không ghi đè để bạn tự chọn. **Để sau** không làm gì. Nếu không có thay đổi, chỉ tooltip cập nhật.
- **Đăng nhập:** khi phiên đã lưu hết hạn, biểu tượng chuyển màu cam và thẻ "Cần đăng nhập" hiện ra. Trình duyệt **chỉ mở khi bạn bấm** Đăng nhập.
- **Nên làm:**
  - Ghim biểu tượng (Settings > Personalization > Taskbar > Other system tray icons).
  - Đặt `SharePointDiff.exe` ở thư mục cố định như `%LOCALAPPDATA%\Programs\SharePointDiff`. Sau khi chuyển thư mục, mở bản mới và bấm **Dùng bản này**.
  - Thoát agent trước khi publish lại, và gỡ các bản v1.0 (chúng không lấy khoá thư mục).
  - Nếu tải ZIP từ Internet, chọn Unblock trước khi giải nén.
- **Tắt:** bỏ chọn tuỳ chọn (luôn bỏ chọn được, kể cả khi điều kiện bật không còn đúng; mục Run bị gỡ), hoặc chọn Thoát trong menu khay. Nếu tắt trong Task Manager, cửa sổ chính sẽ báo đang bị tắt.
- **Kiểm tra ngay** dừng lượt kiểm tra khi đăng nhập đang chờ mạng hoặc chờ thử lại, rồi kiểm tra ngay. So sánh hoặc Thực hiện trong cửa sổ chính sẽ huỷ thẻ thông báo cũ của agent. Một lượt Đồng bộ bị dừng hoặc còn lỗi được báo "Đồng bộ chưa xong", không báo "Đã khớp".

### 9. Dùng dòng lệnh

Cùng một tệp SharePointDiff.exe mở WPF khi nháy đúp và chạy lệnh trong CMD hoặc PowerShell. Gõ SharePointDiff.exe --help để xem hướng dẫn, hoặc dùng --gui để mở WPF từ terminal. Trên Windows 11 24H2 trở lên, nháy đúp chỉ mở WPF. Trên Windows cũ hơn, console có thể lóe lên khi khởi động.

Trợ giúp, câu hỏi và thông báo trong terminal dùng tiếng Anh ASCII. Tên tệp có dấu có thể hiện dưới dạng \uXXXX trong terminal. Tên trên đĩa, báo cáo và giá trị sau khi đọc JSON giữ nguyên Unicode. WPF vẫn có hướng dẫn Tiếng Việt và English.

Mở terminal trong thư mục giải nén. Dùng hồ sơ có sẵn từ WPF hoặc thêm hồ sơ bằng Tenant ID và Client ID được cấp theo mục 2.

~~~powershell
.\SharePointDiff.exe profile add Contoso --tenant contoso.onmicrosoft.com --client-id 11111111-1111-1111-1111-111111111111
.\SharePointDiff.exe profile use Contoso
.\SharePointDiff.exe profile list

$site = 'https://contoso.sharepoint.com/sites/Engineering'
$root = 'D:\Mirrors\Engineering'
.\SharePointDiff.exe libraries --site $site --root $root
.\SharePointDiff.exe compare --site $site --root $root
.\SharePointDiff.exe apply --site $site --root $root --overwrite ask
~~~

- Có thể bỏ qua site, thư mục gốc hoặc hồ sơ nếu đã lưu cấu hình dùng chung. Các giá trị truyền trực tiếp chỉ có hiệu lực cho lệnh hiện tại. Có thể dùng cặp --tenant và --client-id thay cho --profile.
- Lặp --library với ID lấy từ lệnh libraries để chọn thư viện. Mặc định dùng phạm vi đã lưu cho site/thư mục đó hoặc các thư viện tài liệu không ẩn nếu chưa có lựa chọn.
- Lặp --file hoặc dùng --files-from với tệp UTF-8, mỗi dòng một đường dẫn tương đối có tên thư mục thư viện, ví dụ Docs/Ho so ban giao.pdf. Phạm vi tệp áp dụng cả khi ghi đè tất cả. CLI chỉ kiểm tra các đường dẫn đã chỉ định. Thêm --full-remote nếu cần kiểm kê đầy đủ các thư viện đã chọn.
- keep là mặc định và chỉ thêm tệp thiếu. ask hỏi từng tệp khác biệt. selected ghi đè các tệp chỉ định bằng --file hoặc --files-from. all ghi đè mọi khác biệt đủ điều kiện trong phạm vi đã chọn. Tệp chỉ có trên máy được giữ nguyên và mọi bản ghi đè đều được sao lưu trước.
- compare không tải nội dung tệp. Dùng --rehash-all để đọc lại toàn bộ nội dung trên máy hoặc --full-remote để đọc lại toàn bộ danh sách và metadata SharePoint.

Lưu danh sách đã duyệt vào đường dẫn mới bên ngoài thư mục đối chiếu. Khi thực hiện, ứng dụng kiểm tra lại tài khoản và thư mục. Mục đã thay đổi được báo để duyệt lại, các mục còn khớp tiếp tục chạy.

~~~powershell
$plan = 'D:\Plans\engineering.json'
.\SharePointDiff.exe compare --site $site --root $root --overwrite ask --save-plan $plan
.\SharePointDiff.exe apply --plan $plan
~~~

Khi dùng --non-interactive hoặc chuyển hướng đầu vào/đầu ra, CLI không hỏi và không mở trình duyệt. Dùng hồ sơ có phiên hợp lệ. Hồ sơ FullControl chỉ giữ phiên trong tiến trình đang chạy. Có thể dùng apply không kèm --plan để so sánh và cập nhật cùng lần đăng nhập.

~~~powershell
$diff = .\SharePointDiff.exe compare --site $site --root $root --non-interactive --format json --exit-code | ConvertFrom-Json
$code = $LASTEXITCODE
$diff.data.counts
$diff.reportDirectory
~~~

JSON gồm một kết quả trên stdout, có schemaVersion, exitCode, data, error và reportDirectory. Tiến độ xuất ở stderr. Đọc mã thoát bằng %ERRORLEVEL% trong CMD hoặc $LASTEXITCODE trong PowerShell. Ctrl+C dừng tác vụ và để lõi hoàn tất xác minh, ghi nhật ký cho tệp vừa thay.

| Mã thoát | Ý nghĩa |
|---|---|
| 0 | Hoàn tất. |
| 1 | Lỗi ngoài dự kiến. Xem công đoạn và nhật ký. |
| 2 | Sai tham số, cấu hình hoặc danh sách đã lưu. |
| 3 | Cần đăng nhập hoặc thiếu quyền. |
| 4 | Có mục lỗi, chưa xác minh hoặc cần duyệt lại. |
| 5 | Không thể chạy tác vụ, chẳng hạn do khóa thư mục, hết chỗ hoặc dịch vụ tạm thời. |
| 10 | compare --exit-code hoàn tất và phát hiện khác biệt. Nếu có lỗi hoặc mục chưa xác minh thì trả 4. |
| 130 | Đã hủy. Xem báo cáo để biết tệp nào đã hoàn tất. |

## English guide

### Requirements and launch

Windows x64. The EXE includes the .NET 10 Desktop Runtime. Download the ZIP or standalone EXE from [GitHub Releases](https://github.com/qwerty78456/SharePointDiff/releases). If you downloaded the ZIP, extract it and open `SharePointDiff.exe`. To verify the download in PowerShell, run `Get-FileHash -Algorithm SHA256 -LiteralPath .\SharePointDiff.exe` and compare it with `SHA256SUMS.txt`. Use the ZIP filename to verify the archive. Source builds place the EXE in `publish\win-x64`. The language selector switches between Vietnamese and English and remembers the choice.

`SHA256SUMS.txt` contains the ZIP checksum. Optionally verify it with `Get-FileHash -Algorithm SHA256 <ZIP-path>`; this is not required to run the app.

### Connect

1. Enter an HTTPS SharePoint **site URL**, not a file-sharing or library-view URL.
2. Choose an existing local folder; drive roots, symlinks and junctions are not accepted as a mirror root.
3. Select or save a profile with its tenant ID/domain and Entra application/client ID.
4. The registered public desktop application needs `http://localhost` redirect, delegated Graph `Sites.Read.All` and SharePoint `AllSites.Read`, with consent according to your organization. No client secret is used.
5. Click **Connect**, complete Microsoft browser sign-in/MFA, then select document libraries.

### History, profiles and moving to another PC

Open **History** beside the site address. Choose **Open connection** to restore a group or expand a connection and choose **Open this library only**. Click **Connect** when ready. Library IDs survive renames. If a selected library is unavailable, review the selection before comparing. Removing a history entry affects only the list.

Open **%LOCALAPPDATA%\SharePointDiff** in Explorer. All copies of the EXE under this Windows account share these files. **history.json** stores connections and library selections. **profiles.json** stores profile IDs, names, tenant/client IDs and the CLI default. **preferences.json** stores language and the pinned background check. A missing history starts with a blank site and folder. A missing profile file leaves history available and prompts for a profile. With both missing, the desktop opens empty and CLI help works.

To move PCs, close the application and tray process, back up existing files on the destination, then copy history.json and profiles.json into the new account's configuration folder. Choose the current mirror path and sign in on the new PC. For a damaged JSON file, **History → Recreate** saves a .bak copy first. For access errors, check the displayed path and permissions. To migrate from 1.3.2, use **History → Import old settings**, select settings.json or cauhinh.json, review the preview, then confirm. The importer can recover the last connection and its library selection. Repeating the import preserves existing entries.

The Microsoft sign-in (MSAL token cache) is saved **encrypted with DPAPI for the current Windows user** in `%LOCALAPPDATA%\SharePointDiff\msal\`, so later runs and the background check need no new sign-in; other Windows accounts cannot decrypt it, programs running as your own account can. **Forget sign-in** removes it. Use a dedicated **read-only** Entra app. A sign-in is saved only when **every** scope in the token is a known read-only scope (such as `Sites.Read.All`, `AllSites.Read`, `User.Read`). Anything else means the sign-in is never kept on disk, checking at Windows sign-in is unavailable and the app shows `WriteScopedApp`. Examples are write scopes (a PnP app with `AllSites.FullControl`) and per-site grants such as `Sites.Selected` whose level the token does not show. Connect checks both the Graph and the SharePoint token first and keeps nothing on disk unless both pass. A compatible existing `sp_chuanhoa` configuration can be imported without modifying it. Each tenant uses its own connection profile. No security policy or application permission is changed by this program.

The [two-profile sample](samples/settings.example.json) uses the legacy import format. For a new workspace, create a profile from **History** or with `profile add`. Replace the example values before connecting.

Permission warnings list the actual granted scopes for Graph and SharePoint, the required read permissions and every rejected scope. Opaque tokens are reported as unverified, not incorrectly labelled as write permissions. The audit records permission names only, never access or refresh tokens. Changing the UI language also updates an error that is already displayed.

### Compare and select actions

**Compare** refreshes remote inventory/metadata and compares hashes in the selected library folders plus loose root files (other root folders are not read). Since **1.2.0**, unchanged NTFS identities can reuse saved local hashes; new, changed or unsupported files are read again. It never downloads remote file content. A sign-in failure stops the scan at once. Leftover `*.spdiff-<guid>.tmp` files from an interrupted run are reported as `StaleInstallTemp`, never compared or deleted. The **Locally changed** filter lists differences whose local copy is not the last synced version. The statuses are Hash match, Missing locally, Different size/hash, Local only, Hash unverified and Error/conflict.

QuickXorHash plus size is used for SharePoint comparison; SHA-256 verifies backups and installed bytes. QuickXorHash is non-cryptographic. Equal size alone does not prove equal content. The tool does not open documents or explain textual changes.

Missing files are selected by default. Uncheck large files before applying. Matching local or verified cached bytes are reused without moving the source. The filter affects **Select visible**, but **Replace all differences** covers the entire scanned library scope, including rows hidden by filters.

- **Keep local:** add selected missing files only.
- **Select files:** add selected missing files and replace selected known differences. Use **Compare this file again** on an error row to refresh it before reviewing the next apply.
- **Replace all differences:** replace every known size/hash difference and add selected missing files.

Unverified equal-size files, local-only files and errors are excluded from automatic replacement. **Local-only files are never moved or deleted.** Review estimated network and backup sizes, then click **Apply**. Remote writes are never performed.

### Backups, metadata and reports

For `D:\Mirror`, application data is placed in the sibling `D:\Mirror_SPDiff\<site-hash>`; `D:\Mirror_SPDiff\mirror.lock` keeps two scans/syncs off the same folder (`WorkspaceBusy`). Each run has JSON/CSV reports. Every replacement requires a verified backup under `runs/<run>/backups/<original-path>`, described by `runs/<run>/backup-meta/<id>.json`.

**Library folders in 1.4.1.** Each library ID keeps its saved folder while it is unavailable or after its title changes. If two IDs claim a folder, Connect stops with `LibraryFolderCollision` and names both IDs. `LibraryMappingsInvalid` means the existing mapping file needs examination. If the app finds evidence of a different previous folder, it shows a warning and still allows Compare and Sync. The warning is also recorded in `library-mapping-warnings.json` and reported in CLI JSON as `mappingWarnings`.

1. Confirm the library ID on SharePoint and compare the folders named in the warning. Close the main window and tray agent, then back up the workspace's `library-mappings.json`.
2. Set the value for that ID to the confirmed folder name, such as `"Documents"`. A value is a single folder name beneath the mirror root. Each folder can belong to one ID. Run `libraries` to check the mapping.
3. Reconnect and run **Compare**. Review the destination paths before applying changes.

**Remote inventory in 1.4.1.** A regular Compare repairs `remote-snapshot.json` after a write failure or cancellation leaves it behind the saved delta state. Partial scans record the inventory they read and any issues. The next successful scan replaces that file even when the delta feeds report no new changes.

Retention runs only at the end of a complete, uncancelled Apply or Sync:

- **Backups that are earlier SharePoint versions** (the replaced bytes equal a previously synced and verified version): the **3 newest distinct versions per file** are kept; older and duplicate copies are deleted permanently. They may still be recovered from SharePoint version history while it exists. Matching relies on QuickXorHash, which is not cryptographic.
- **Backups of local edits, of unknown origin or without a SharePoint hash are kept forever**, as are backups from unfinished runs or interrupted replacements.
- `prune-plan.json` records full tombstones (path, hashes, ItemId, ETag, WebUrl, modified date) before anything is deleted; each backup is re-hashed and deleted only if it matches its record; `pruned.json` records the outcome.
- **Cache:** entries of installed versions are kept (offline restore); entries of superseded versions are deleted, only for libraries read completely in that scan. `.invalid_*` and foreign files are left alone.

Downloads are staged and checked against current remote metadata/hash. Local changes since the scan prevent replacement. The final Windows replacement is atomic and the installed bytes are verified. File creation/modification dates follow SharePoint.

Full readable column values, schema, lookups, taxonomy and multivalues are saved separately as typed JSON and readable CSV. File bytes are not modified to embed metadata. `remote-snapshot.json` describes remote observations; `installed-manifest.json` associates metadata with verified local content, so skipped local differences are not labelled with the wrong remote version.

Use **Reports** to find `results.csv`, backup locations, SHA-256 values, downloaded byte counts and per-file diagnostics. To restore, close the affected document and manually copy the verified backup to its original path after reviewing the report; check `pruned.json` if a version is missing. Backup paths can exceed 260 characters: use PowerShell 7 `Copy-Item -LiteralPath` or `robocopy` rather than Explorer.

### Data and disk use in 1.2.0

Open **Check options** below the library selection. **Read all local file contents again** forces a full local hash; **Read the full SharePoint inventory and metadata again** bypasses saved delta cursors. They apply to the next Compare only and reset afterwards. Select both for an audit. File details show the hash source, last full hash date and metadata observation date; reusing a saved hash does not mean contents were read now.

Account-bound drive and list-item delta feeds detect changes. There is **no scheduled full remote refresh**. Lookup, taxonomy or user display values may change outside the library; use the full remote option when those labels need refreshing. Invalid cursors or inconsistent trees fall back to one full read per library per scan; unresolved errors do not become empty libraries. Services without list delta use full inventory instead. Every installation still obtains fresh metadata and checks the current remote version.

**Check file contents while the computer is idle** defaults to on (`IdleVerification: true`). It runs only while the app is open, after 5 minutes without input, using 8 MiB SHA-256 blocks. The daily budget is 2% of cached data, at most 1 GiB, rounded to a minimum block for small folders. It pauses for user activity or foreground operations, and never refreshes the full-hash date merely after checking a block. Stop pauses it; toggle the option off/on to resume. No extra scheduled task is registered. Saved identities are an optimization, not an absolute integrity proof; replacement and backup deletion still verify actual bytes.

The footer and I/O JSON files report **logical application I/O**, not physical SSD traffic. `Network.JsonDecodedBytes` counts decompressed JSON, not wire bytes. Download estimates exclude authentication, inventory JSON, HTTP overhead and retries. Manual Compare still writes its complete JSON/CSV reports; the logon check omits that report set.

Schemas are stored once in `schemas/<sha256>.json` and referenced by `SchemaRef`. Keep the whole `_SPDiff` tree when moving metadata. The v2 manifest checkpoints after 50 updates or 5 seconds with changes, after durable per-file commit journals. Unmerged commits from all relevant runs are replayed on open; interrupted intents are inspected, never blindly restored over user files. Legacy manifests are preserved byte-for-byte as `.v1.backup` before migration. A raced replacement keeps the actually displaced file in `replaced/` for review.

### Cancellation and failures

**Stop** cancels outstanding work but preserves completed installations and their audit records. Verified downloads are reused on retry. Partial content resumes when the source bytes are unchanged (same size and hash; a metadata-only edit keeps the partial) and the server supports Range. Up to two transfers run concurrently; throttling honors `Retry-After`.

On an unreliable line a download that receives no byte for 60 s is treated as stalled; dropped connections, expired download URLs and busy servers are retried too. Every attempt asks for a fresh download URL and resumes with Range, up to 8 attempts (5 s, doubling, at most 60 s apart). `results.csv` reports `Attempts` and `Stalls`. Local write failures are never retried. A partial file left after the last attempt resumes next time. Timeouts are reported as errors (`RequestTimeout`), not as cancellations.

Expected operational errors are reported per file. Expand **Technical details & cause** and use **Copy error** for the exact operation, path, root cause, HTTP status/request ID, log and stack trace. Unexpected programming exceptions stop processing and terminate the application with exit code `1` after the diagnostic dialog is closed; they are not swallowed to continue running.

New error codes: `SignInRequired`, `WriteScopedApp`, `WorkspaceBusy`, `RequestTimeout`, `ServiceUnavailable`, `DownloadStalled`, `DownloadInterrupted`, `StaleInstallTemp`, `AgentNotReady`, `NoLibrariesSelected` (see the Vietnamese table for the action to take).

### Check at Windows sign-in

The **Check for changes when I sign in to Windows** option keeps a local copy ready for when M365 online is slow. It needs a completed Compare for the current site and folder, a read-only app, no `SPDIFF_SETTINGS_PATH` and non-demo mode. It takes effect at the next Windows sign-in.

1. The app registers its own `HKCU\...\CurrentVersion\Run` entry (`"<exe>" --agent`): no admin rights, no Windows service.
2. About 60 s after sign-in the tray agent waits for the network (up to 15 min) and uses the saved sign-in.
3. It scans, at low priority, only the libraries pinned when you enabled the check. To change the target, turn the check off, compare the new group, then enable it again. Transient failures are retried for up to 60 min.
4. It does not re-check on unlock or resume from Sleep; use **Check now** in the tray menu.

The card (bottom-right) shows:
- new and updated files with sizes;
- **files that differ from the last synced copy** (changed on both sides, changed only on this computer, never synced), naming up to 5;
- items to review, new or unreadable libraries, and the download and backup estimate.

**Sync** downloads every missing file and **replaces every differing file, including your local edits**, always after a verified backup. **Details** opens the main window in Keep-local mode. **Later** does nothing.

Nothing is written to the folder before you click Sync. When the saved sign-in has expired the icon turns amber and a Sign-in card appears; the browser opens **only when you click**.

Keep the exe in a stable folder such as `%LOCALAPPDATA%\Programs\SharePointDiff`, and use **Use this copy** after moving it. Before using the option:
- pin the tray icon;
- exit the agent before republishing;
- remove v1.0 copies, which ignore the folder lock;
- unblock a downloaded ZIP.

Untick the option (always possible, even when the conditions for turning it on no longer hold), or choose Exit in the tray menu, to stop it. **Check now** stops a logon check that is waiting for the network or a retry and checks at once. A Compare or Apply in the main window drops the agent's out-of-date prompt. A stopped or partly failed Sync is reported as incomplete, never as up to date.

Version 1 supports commercial SharePoint Online and current file versions only. It does not upload, synchronize permissions or download version history/comments. Validate replacement on a separate test folder before using a new production mirror.

### Command line

Double-click SharePointDiff.exe to open WPF or run it in CMD or PowerShell. On Windows 11 24H2 or later, Explorer starts WPF without a console window. Older versions may briefly display a console. Run SharePointDiff.exe --help for ASCII English instructions or --gui to open WPF from a terminal.

~~~powershell
.\SharePointDiff.exe profile list
$site = 'https://contoso.sharepoint.com/sites/Engineering'
$root = 'D:\Mirrors\Engineering'
.\SharePointDiff.exe libraries --site $site --root $root
.\SharePointDiff.exe compare --site $site --root $root --overwrite ask --save-plan 'D:\Plans\engineering.json'
.\SharePointDiff.exe apply --plan 'D:\Plans\engineering.json'
~~~

Use profile add NAME --tenant ID --client-id GUID to create an Entra profile and profile use NAME to select it. Omit site, root or profile to use saved settings. Repeat --library to choose libraries. --file and --files-from compare the listed mirror-relative paths directly. Use --full-remote to request a complete inventory. The default keep mode adds missing files only. ask reviews differences one at a time, selected replaces explicit differences, and all replaces all eligible differences in scope. Use apply without --plan to compare and apply in the same sign-in session. The CLI skips saved-plan entries that changed and reports them for review.

Use --non-interactive --format json with a valid saved sign-in for scripts. Redirected input or output also disables prompts and browser sign-in. A FullControl profile is available interactively for one process only. JSON uses stdout and progress uses stderr. Unicode filenames and metadata remain intact. See the exit-code table above. Ctrl+C stops the operation and allows an active commit to finish verification and journaling.

## Build, kiểm thử và Git

Mở `SharePointDiff.sln` trong Visual Studio 2026 hoặc dùng .NET SDK 10:

```powershell
dotnet restore SharePointDiff.sln
dotnet build SharePointDiff.sln -c Release --no-restore
dotnet test tests\SharePointDiff.Tests -c Release --no-build
dotnet publish src\SharePointDiff.App -c Release -r win-x64 --self-contained true -o publish\win-x64
```

Các gói NuGet được ghim phiên bản. Bản publish gom ứng dụng thành một `.exe` có sẵn .NET 10 Desktop Runtime. Không bật trimming cho WPF.

Có thể chạy `scripts\Publish.ps1` bằng PowerShell 7 để restore theo lockfile, build, kiểm thử và publish trong một lượt. Xem [báo cáo kiểm chứng / verification report](docs/Verification.md) để biết kết quả và phạm vi đã thử.

Chạy `scripts\Package.ps1` bằng PowerShell 7 để build, chạy kiểm thử và tạo ZIP, EXE đứng riêng cùng `SHA256SUMS.txt` trong `dist\v<version>`. Script lấy ghi chú từ `docs/releases/v<version>.md`, kiểm tra số mục trong ZIP và đối chiếu SHA-256 của EXE trong ZIP. Tệp trong `dist` là đầu ra phát hành.

Use `scripts/Package.ps1` in PowerShell 7 to restore from the lockfiles, build, test and create the ZIP, standalone EXE and checksum file in `dist/v<version>`. It uses the matching release notes and verifies the executable inside the ZIP. The GitHub workflow **Verify standalone Windows package** checks the published ZIP hash and runs the smoke suites on a Windows runner without shared .NET runtimes visible.

Bộ kiểm thử có thêm tiến trình thử riêng `SharePointDiff.Probe`, tự kết thúc cưỡng bức tại sáu mốc sao lưu/ghi đè/nhật ký/checkpoint để thử mở lại; không đóng tiến trình của người dùng. Thử nén HTTP dùng máy chủ TCP cục bộ, không tốn data internet.

Kiểm thử lõi dùng tệp giả lập, HTTP giả lập và đồng hồ giả: hash độc lập, Unicode, chọn từng tệp/tất cả, không tải khi quét, giữ local-only, backup, nguồn/local thay đổi, tải sai, metadata, huỷ/thử lại, HTTP Range và throttling. Phần mới gồm: tải tiếp khi treo hoặc đứt mạng, xoay vòng sao lưu và dọn cache, khoá thư mục, kiểm tra nền, và cache đăng nhập DPAPI cùng chặn token có quyền ghi. Không ghi lên SharePoint hoặc hồ sơ dự án thật.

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
- `scripts\Smoke.ps1 -Exe <đường-dẫn-exe>` (PowerShell 7) chạy cả bốn lượt với cấu hình cách ly và xác nhận không đụng gì ngoài `tmp\`.

`--demo --fatal-smoke` chủ động tạo lỗi để kiểm tra log và mã thoát `1`, không hiện hộp lỗi tương tác. Không dùng các cờ kiểm thử này cho quy trình sử dụng thông thường. Biến môi trường `SPDIFF_SETTINGS_PATH` có thể chuyển cấu hình/log sang thư mục thử riêng.

### Quy ước xuống dòng

- `.gitattributes` chỉ định **CRLF trong working tree** cho C#, XAML, RESX, project/solution, Markdown, JSON và PowerShell.
- Git chuẩn hoá nội dung text trong object database về LF; đó là hành vi bình thường. `git ls-files --eol` thường hiện `i/lf w/crlf`.
- `.editorconfig` quy định UTF-8, CRLF, khoảng trắng và newline cuối tệp. Ảnh/icon được đánh dấu binary.
- Không phụ thuộc cấu hình `core.autocrlf` toàn máy. Repo dùng cấu hình local và attributes rõ ràng; không đổi Git config toàn cục.
- `bin`, `obj`, `.vs`, `publish`, test results và dữ liệu người dùng không được đưa vào commit. Repo chỉ chứa mã ứng dụng, kiểm thử, tài liệu và tài nguyên giao diện.

## Kiến trúc và nguồn tham khảo

| Thành phần | Trách nhiệm |
|---|---|
| `SharePointDiff.App` | WPF/MVVM, Fluent light theme, tài nguyên VI/EN, hồ sơ và lỗi chi tiết; agent khay (`--agent`) |
| `SharePointDiff.Cli` | Phân tích lệnh, duyệt tệp, lưu danh sách, xuất JSON và mã thoát. Được gói trong cùng EXE với WPF. |
| `SharePointDiff.Core` | MSAL (cache DPAPI), Graph/REST chỉ đọc, kiểm kê, hash, kế hoạch cập nhật, cache/backup/manifest, xoay vòng, kiểm tra nền |
| `SharePointDiff.Tests` | Kiểm thử dữ liệu thử và HTTP giả lập |

Nguồn kỹ thuật:

- [WPF trên .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100)
- [MSAL system browser và localhost redirect](https://learn.microsoft.com/en-us/entra/msal/dotnet/acquiring-tokens/using-web-browsers)
- [Microsoft QuickXorHash algorithm](https://learn.microsoft.com/en-us/onedrive/developer/code-snippets/quickxorhash?view=odsp-graph-online)
- [Graph hashes và giới hạn hash được cung cấp](https://learn.microsoft.com/en-us/graph/api/resources/hashes?view=graph-rest-1.0)
- [Graph delta và phân trang](https://learn.microsoft.com/en-us/graph/api/driveitem-delta?view=graph-rest-1.0)
- [Graph delta của mục thư viện](https://learn.microsoft.com/en-us/graph/api/listitem-delta?view=graph-rest-1.0)
- [Graph content download và Range](https://learn.microsoft.com/en-us/graph/api/driveitem-get-content?view=graph-rest-1.0)
- [Graph throttling](https://learn.microsoft.com/en-us/graph/throttling)
