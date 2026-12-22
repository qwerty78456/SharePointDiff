# Đồng bộ thư viện SharePoint · SharePoint Library Sync

<!-- lang:vi -->

## Hướng dẫn tiếng Việt

### Bắt đầu nhanh

1. Mở **Kết nối & thư mục**: dán link site SharePoint, bấm **Chọn thư mục** để chọn nơi lưu trên máy, bấm **Đăng nhập & kết nối** rồi đăng nhập tài khoản Microsoft trong trình duyệt.
2. Bấm **So sánh** để xem tệp nào thiếu hoặc khác với SharePoint.
3. Bấm **Tải về máy**.

Nếu ứng dụng báo chưa có hồ sơ đăng nhập, bấm **Thiết lập đăng nhập…** và nhập Tenant ID, Client ID do bộ phận IT cấp. Việc này chỉ làm một lần.

**Ứng dụng chỉ đọc SharePoint:** không tải lên, không sửa, không xoá gì trên site. Tệp chỉ có trên máy không bị xoá hay di chuyển. Trước khi thay một tệp trên máy, ứng dụng luôn sao lưu bản cũ và kiểm tra bản sao lưu bằng SHA-256.

Hướng dẫn này có sẵn trong ứng dụng: **⚙ Cài đặt → Hướng dẫn và tài liệu…** (phím F1). Tệp chạy, thư mục dữ liệu và dòng lệnh dùng tên `SharePointDiff`.

### Bỏ qua thư mục

Ô **Bỏ qua thư mục** nằm cạnh danh sách **Xử lý tệp khác biệt**. Khi ô được tích, tệp trong các thư mục khớp quy tắc không được liệt kê, không được đếm, không được tải về và không bị thay, kể cả khi chọn **Ghi đè tất cả tệp khác biệt**. Số tệp đang bỏ qua hiện ngay trên ô.

- **Quy tắc có sẵn:** thư mục tên `Recordings` (nơi Teams lưu bản ghi cuộc họp) trong mọi thư viện, không phân biệt chữ hoa/thường hay dấu.
- **Xem lại các tệp đó:** bỏ dấu tích. Tệp hiện ra ngay, không cần **So sánh** lại. Mỗi lần mở ứng dụng, ô được tích sẵn.
- **Sửa quy tắc:** mở **⚙ Cài đặt → Bỏ qua thư mục**. Mỗi quy tắc bạn thêm áp dụng cho một thư viện của site đang mở. Chọn **Đúng tên** (có thể phân biệt chữ hoa/thường hoặc dấu), hoặc **Biểu thức chính quy (regex)**. Biểu thức phải khớp toàn bộ tên thư mục, ví dụ `Bản ghi.*`.
- **Thư mục con:** một tệp bị bỏ qua khi bất kỳ thư mục nào chứa nó trong thư viện khớp quy tắc.
- **Dữ liệu không đổi:** So sánh vẫn đọc cả các thư mục này. Tệp đã có trên máy, bản sao lưu và bản tải dở của chúng được giữ như trước; việc dọn dẹp ở mục 6 không phụ thuộc vào quy tắc.
- **Kiểm tra khi đăng nhập Windows** và nút **Đồng bộ** trên thẻ thông báo theo quy tắc đã lưu, không theo dấu tích trong cửa sổ. Để ngừng bỏ qua ở cả hai nơi, bỏ chọn **Bật bỏ qua thư mục** trong cửa sổ quy tắc.
- **Dòng lệnh không áp dụng các quy tắc này.** Dùng `--file` hoặc `--files-from` để giới hạn tệp (mục 9).

Quy tắc được lưu trong `skip-folders.json`; tệp này chỉ có sau khi bạn bấm **Lưu** trong cửa sổ quy tắc. Nếu tệp hỏng, cửa sổ chính báo lỗi và tạm dùng quy tắc có sẵn, cửa sổ quy tắc không lưu, còn kiểm tra khi đăng nhập Windows báo lỗi và không tải gì. Tạo lại tệp trong **Lịch sử**.

### Menu ⚙ Cài đặt

| Mục | Công dụng |
|---|---|
| **Bỏ qua thư mục…** | Bật, tắt và sửa quy tắc bỏ qua thư mục |
| **Đăng nhập và hồ sơ…** | Thêm, sửa hồ sơ đăng nhập; **Đăng xuất khỏi máy này** |
| **Kiểm tra thay đổi khi đăng nhập Windows** | Tự kiểm tra và hỏi trước khi tải (mục 8) |
| **Ngôn ngữ / Language** | Tiếng Việt hoặc English |
| **Hướng dẫn và tài liệu…** (F1) | Hướng dẫn này, nội dung mới của từng phiên bản, báo cáo kiểm chứng và giấy phép |
| **Thông số kỹ thuật…** | Bộ nhớ, số liệu đọc/ghi, thư mục dữ liệu; dùng khi báo lỗi (mục 4.1) |
| **Nâng cao** | Ba tùy chọn kiểm tra (mục 4.1) và **Mở thư mục báo cáo** |

Khi ứng dụng đang làm việc, bạn vẫn đổi được ngôn ngữ và mở được tài liệu, thông số kỹ thuật và thư mục báo cáo. Thư mục báo cáo mở được sau lần kết nối đầu tiên và có báo cáo sau lần **So sánh** đầu tiên.

### 1. Chạy ứng dụng

Chạy trên Windows x64. Từ 1.4.0, EXE đã có sẵn .NET 10 Desktop Runtime. Bạn có thể chép riêng EXE sang máy mới để mở giao diện hoặc dùng CLI.

Tải ZIP Windows x64 hoặc EXE đứng riêng từ [GitHub Releases](https://github.com/qwerty78456/SharePointDiff/releases). Nếu tải ZIP, giải nén rồi mở `SharePointDiff.exe`. Trong PowerShell, chạy `Get-FileHash -Algorithm SHA256 -LiteralPath .\SharePointDiff.exe` và đối chiếu mã trong `SHA256SUMS.txt`. Với ZIP, dùng tên ZIP trong lệnh. Nếu build từ mã nguồn, EXE nằm ở `publish\win-x64\SharePointDiff.exe`.

Tệp `SHA256SUMS.txt` ghi SHA-256 của cả ZIP và `SharePointDiff.exe` (EXE đứng riêng và EXE trong ZIP là cùng một tệp). Thao tác kiểm tra này là tuỳ chọn và không cần thiết để chạy ứng dụng.

Ứng dụng mặc định tiếng Việt. **⚙ Cài đặt → Ngôn ngữ / Language** đổi ngôn ngữ ngay, không mất lựa chọn tệp hoặc dừng tác vụ. Tên tệp, hash, tên cột và giá trị gốc SharePoint không bị dịch.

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

Nếu app đang có `AllSites.FullControl` (toàn quyền, có thể thêm/sửa/xoá dữ liệu), bạn vẫn có thể tự kết nối để xem và tải tệp. Ứng dụng không sửa dữ liệu trên SharePoint, **không lưu đăng nhập** của app đó và không bật tự kiểm tra khi đăng nhập Windows. Thông báo sẽ liệt kê ngay quyền đang có, quyền đọc cần dùng và quyền phải bỏ. Các quyền chưa xác định được mức truy cập, như `Sites.Selected`, cũng chưa được chấp nhận để lưu đăng nhập. Nhật ký chỉ ghi tên quyền; không ghi nội dung dùng để đăng nhập.

Ứng dụng dùng MSAL.NET và trình duyệt hệ thống, hỗ trợ MFA. Không dùng device-code login, không yêu cầu tắt Security Defaults và không tự đăng ký ứng dụng hay cấp quyền. Một Client ID chỉ dùng được tại tenant nơi nó được đăng ký hoặc chấp thuận phù hợp.

Để lấy cấu hình từ 1.3.2, mở **Lịch sử → Nhập cấu hình cũ**, chọn tệp (thường là %LOCALAPPDATA%\SharePointDiff\settings.json), xem trước các hồ sơ, site và thư mục rồi xác nhận. Cũng có thể chọn trực tiếp sp_chuanhoa\cauhinh\cauhinh.json. Bản 1.3.2 lưu được một kết nối gần nhất. Nếu còn danh sách thư viện trong thư mục dữ liệu của kết nối, chương trình nhập cả các ID đã chọn. Nhập lại cùng tệp sẽ giữ một mục cho mỗi kết nối. Ngôn ngữ, các tùy chọn và **Kiểm tra thay đổi khi đăng nhập Windows** không được nhập theo: hãy chọn lại, rồi So sánh một lần và bật lại kiểm tra nếu cần.

### 3. Kết nối một site

1. Mở **Kết nối & thư mục**.
2. Dán URL của **site**, ví dụ `https://contoso.sharepoint.com/sites/Engineering`. Không dùng link chia sẻ của một tệp, trang `Forms/AllItems.aspx` hoặc link có query string.
3. Chọn thư mục local tương ứng. Thư mục phải tồn tại; chọn thư mục thông thường thay vì gốc ổ đĩa hay symbolic link/junction. Với thư mục mạng, nhập đường dẫn dạng `\\máy-chủ\chia-sẻ\thư-mục` (một thư mục bên trong phần chia sẻ). Không chọn qua chữ cái của ổ mạng đã ánh xạ (như Z:): tệp có sẵn ở đó sẽ bị báo lỗi `OutsideRoot`.
4. Nếu có nhiều hồ sơ đăng nhập, chọn hồ sơ cần dùng cạnh nút **Đăng nhập & kết nối**. Nếu chưa có, bấm **Thiết lập đăng nhập…**, nhập tên hồ sơ, Tenant ID/tên miền và Entra Client ID rồi bấm **Lưu hồ sơ**. Về sau, sửa hồ sơ trong **⚙ Cài đặt → Đăng nhập và hồ sơ**.
5. Bấm **Đăng nhập & kết nối** và hoàn tất đăng nhập Microsoft. Tài khoản phải có quyền vào site; có thể cần hai lượt cấp token cho Graph và SharePoint, dùng cùng phiên đăng nhập.
6. Chọn các thư viện cần đối chiếu. Nếu kết nối chưa lưu nhóm thư viện, mọi thư viện tài liệu không ẩn được chọn sẵn; nếu đã lưu, chỉ nhóm đó được chọn, nên thư viện mới trên site cần tự tích. Sau khi kết nối, phần **Kết nối & thư mục** thu gọn còn một dòng, trừ khi có thư viện cần chọn lại; danh sách thư viện vẫn hiện bên dưới.

### Lịch sử, hồ sơ và chuyển máy

Mở **Lịch sử** cạnh ô site. Chọn một kết nối rồi bấm **Mở kết nối** để lấy lại cả nhóm thư viện. Hoặc mở rộng dòng, chọn một thư viện rồi bấm **Mở riêng thư viện này**. Nhóm thư viện được lưu sau mỗi lượt **So sánh** hoàn tất mà không báo vấn đề nào; mở riêng một thư viện không làm thay đổi nhóm đã lưu. Kiểm tra site, thư mục và hồ sơ, sau đó bấm **Đăng nhập & kết nối**. Nếu mất quyền truy cập, giao diện hiện tên thư viện cần chọn lại. **Xóa khỏi lịch sử** không xoá tệp, báo cáo hay bản sao lưu. Nếu kết nối đó đang được ghim cho kiểm tra khi đăng nhập Windows, việc kiểm tra sẽ báo lỗi cho tới khi bạn kết nối và so sánh lại, rồi tắt và bật lại tuỳ chọn.

Trong File Explorer, nhập **%LOCALAPPDATA%\SharePointDiff**. Các bản EXE dùng chung thư mục này theo tài khoản Windows.

| Tệp cần sao lưu | Công dụng | Khi mất tệp |
|---|---|---|
| history.json | Site, thư mục, mã hồ sơ và nhóm thư viện | Nhập kết nối mới hoặc phục hồi tệp. Hồ sơ vẫn chọn được. |
| profiles.json | Mã hồ sơ, tên, Tenant ID, Client ID và hồ sơ mặc định cho CLI | Lịch sử vẫn mở được. Khôi phục tệp để giữ đúng mã hồ sơ, hoặc tạo hồ sơ rồi chọn lại. |
| preferences.json | Ngôn ngữ, kiểm tra khi máy rảnh và kết nối đã ghim cho tác vụ nền | Chọn lại các tùy chọn và bật lại tác vụ nền khi cần. |
| skip-folders.json | Quy tắc bỏ qua thư mục | Quy tắc có sẵn (`Recordings`) được dùng lại. Thêm lại quy tắc riêng nếu có. |

Đổi tên hồ sơ không ảnh hưởng lịch sử. Đổi Tenant ID hoặc Client ID tạo mã hồ sơ mới: các dòng lịch sử cũ sẽ yêu cầu chọn lại hồ sơ, và kiểm tra khi đăng nhập Windows cần bật lại.

Để chuyển máy, đóng ứng dụng ở hai máy (kể cả biểu tượng dưới khay), sao lưu các tệp hiện có ở máy đích rồi chép history.json, profiles.json và skip-folders.json (nếu có) vào thư mục trên. Mở EXE, chọn lại đường dẫn nếu thư mục đã chuyển chỗ và đăng nhập Microsoft trên máy mới. Để bắt đầu trống, chuyển history.json và profiles.json ra chỗ khác khi ứng dụng đã đóng. Nếu JSON hỏng, mở **Lịch sử** rồi bấm **Tạo lại** ở tệp báo lỗi. Sau khi xác nhận, ứng dụng lưu bản .bak trước khi ghi tệp mới. Nếu lỗi do quyền truy cập, sửa quyền cho đường dẫn hiển thị rồi mở lại ứng dụng.

Phiên đăng nhập Microsoft (token cache của MSAL) được lưu **mã hoá DPAPI theo tài khoản Windows hiện tại** trong `%LOCALAPPDATA%\SharePointDiff\msal\`, để lần sau và khi kiểm tra nền không phải đăng nhập lại. Tài khoản Windows khác không giải mã được; chương trình nào chạy dưới chính tài khoản Windows của bạn thì giải mã được. Mật khẩu không bao giờ được lưu. Để xoá phiên đã lưu, mở **⚙ Cài đặt → Đăng nhập và hồ sơ…**, chọn hồ sơ và bấm **Đăng xuất khỏi máy này**. Token có quyền ghi không bao giờ được giữ trên đĩa. Mất mạng, dịch vụ Microsoft tạm lỗi hoặc bạn huỷ giữa chừng không làm mất phiên đã được xác nhận là chỉ đọc.

Có thể dùng [mẫu cấu hình đời cũ](samples/settings.example.json) để thử chức năng nhập hai hồ sơ. Với workspace mới, tạo hồ sơ trong **⚙ Cài đặt → Đăng nhập và hồ sơ…** (bấm **Thêm**) hoặc bằng lệnh `profile add`. Thay các giá trị mẫu trước khi kết nối.

### 4. So sánh

Bấm **So sánh**. Ứng dụng cập nhật danh sách và thông tin SharePoint, rồi đối chiếu bằng dung lượng và QuickXorHash. SHA-256 của tệp trên máy được tính cùng lúc, dùng để kiểm tra bản sao lưu và tệp vừa ghi. Từ bản **1.2.0**, hash trên máy được dùng lại khi thông tin nhận dạng tệp còn khớp; tệp mới hoặc đã đổi được đọc để tính hash. Bước này **không tải nội dung tệp SharePoint**. Dòng **Kiểm tra gần nhất** cho biết lần kiểm tra hoàn tất gần nhất của site và thư mục này, kể cả sau khi mở lại ứng dụng.

Ứng dụng chỉ đọc các thư mục local ứng với thư viện đã chọn cùng các tệp rời ở gốc; thư mục khác ở gốc (ví dụ thư mục sao lưu riêng của bạn) không bị đọc hay băm. Thư mục bị bỏ qua theo quy tắc vẫn được đọc. Bản cùng hash trong phạm vi đó được tái dùng. Tệp trong thư viện không chọn không bị cập nhật. Tệp tạm `*.spdiff-<guid>.tmp` còn sót sau một lần bị ngắt được báo lỗi `StaleInstallTemp`, không bị so sánh hay tự xoá.

Nếu phiên đăng nhập hết hạn giữa chừng, cửa sổ chính mở lại trang đăng nhập Microsoft trong trình duyệt. Nếu đăng nhập không thành công (hoặc để quá 5 phút), lượt So sánh dừng ngay thay vì băm toàn bộ thư mục rồi báo lỗi từng thư viện. Bộ lọc **Đã sửa trên máy** hiện các tệp khác biệt mà bản trên máy khác bản đã đồng bộ lần trước, hoặc chưa có bản ghi đồng bộ nào để đối chiếu.

| Trạng thái | Ý nghĩa |
|---|---|
| Giống SharePoint | Cùng đường dẫn, dung lượng và QuickXorHash |
| Thiếu ở máy | Chưa có tệp tại đường dẫn SharePoint tương ứng |
| Khác dung lượng | SharePoint có hash; tệp cùng đường dẫn nhưng số byte khác nhau |
| Khác nội dung | Dung lượng bằng nhau nhưng QuickXorHash khác |
| Chỉ có trên máy | Có đường dẫn trên máy nhưng không có trong thư viện đã đọc thành công |
| Chưa xác minh | Đã có tệp ở máy nhưng SharePoint không cung cấp hash, kể cả khi dung lượng khác nhau; ứng dụng không ghi đè tệp này |
| Lỗi / xung đột | Không đọc được, metadata chưa đủ, tên không hợp lệ hoặc xung đột đường dẫn |

QuickXorHash là hash đối chiếu của Microsoft, **không phải hash mật mã**. SHA-256 dùng để kiểm tra sao lưu và tệp vừa ghi. Hash không cho biết đoạn văn nào thay đổi; ứng dụng không mở Word/Excel/PDF để phân tích nội dung.

Lọc tên/đường dẫn và trạng thái ở thanh công cụ. Bấm vào một hàng để mở ngăn **Thông tin tệp**; nút đóng ở góc ngăn trả lại chỗ cho danh sách. Trong ngăn, mở **Chi tiết kỹ thuật** để xem hash và JSON. Tích ô ở đầu hàng chỉ chọn tệp, không mở ngăn này. **Chọn đang hiển thị** chỉ thay đổi những hàng đang lọc và đủ điều kiện chọn. Bấm tiêu đề cột để sắp xếp: hai cột dung lượng sắp theo số byte, cột Trạng thái theo mức cần chú ý (lỗi trước).

### 4.1. Tùy chọn kiểm tra, dữ liệu và đọc/ghi

Mở **⚙ Cài đặt → Nâng cao**:

| Lựa chọn | Cách dùng |
|---|---|
| Không chọn hai mục đọc lại | Cách dùng hằng ngày: đọc các thay đổi SharePoint, dùng hash đã lưu cho tệp trên máy chưa đổi thông tin nhận dạng |
| **Đọc lại toàn bộ tệp để kiểm tra** | Đọc nội dung trên máy để tính lại hash, kể cả tệp không đổi. Không tải nội dung từ SharePoint |
| **Đọc lại toàn bộ danh sách và thông tin SharePoint** | Lấy lại toàn bộ danh sách và cột dữ liệu thay vì dùng mốc thay đổi đã lưu. Có thể tốn nhiều JSON, dù không tải tài liệu |
| **Kiểm tra sâu khi máy rảnh** | Đọc từng phần khi ứng dụng còn mở và máy không thao tác trong 5 phút. Tạm dừng khi bạn dùng máy hoặc bắt đầu So sánh/Tải về máy |

Hai mục đọc lại chỉ áp dụng cho lần **So sánh** kế tiếp và tự bỏ chọn sau khi quét xong. Khi cần kiểm tra đầy đủ trước nghiệm thu, chọn cả hai. Đổi ngôn ngữ không làm mất các lựa chọn.

Trong ngăn **Thông tin tệp**, mở **Chi tiết kỹ thuật** để xem **Hash lấy từ đâu**, **Lần cuối đọc toàn bộ tệp để tính hash** và **Thông tin SharePoint được đọc lúc**. “Dùng hash đã lưu” không có nghĩa vừa đọc lại nội dung. Bộ nhớ hash dùng mã nhận dạng tệp, ổ đĩa, dung lượng và các thời điểm NTFS; thiếu thông tin hoặc có khác biệt thì tính lại. Đây là cách kiểm tra nhanh, không bảo đảm phát hiện ngay mọi dạng hỏng dữ liệu. Trước ghi đè và trước xoá bản sao lưu, ứng dụng vẫn kiểm tra nội dung thật.

Kiểm tra khi máy rảnh dùng các khối 8 MiB, ưu tiên khối lâu chưa kiểm tra; ngân sách mỗi ngày là 2% dữ liệu đã lưu hash, tối đa 1 GiB. Thư mục nhỏ làm tròn lên tối thiểu một khối. Lần tính hash toàn tệp không bị đổi thành ngày mới chỉ vì đã kiểm tra một khối. **Dừng** cũng dừng lượt kiểm tra nền; tắt rồi bật lại tùy chọn để tiếp tục. Lượt kiểm tra này chỉ áp dụng cho kết nối mở gần nhất trong lịch sử và chạy cả khi ứng dụng chỉ còn biểu tượng dưới khay; thoát hẳn ứng dụng (kể cả khay) thì dừng. Không tạo thêm lịch Windows. `IdleVerification` trong cấu hình mặc định là `true`.

Ứng dụng dùng mốc thay đổi của cả tệp và mục thư viện, gắn với tài khoản/site đang dùng. **Không tự đọc đầy đủ lại theo ngày hoặc tuần.** Tên người dùng, tên tham chiếu hoặc taxonomy có thể đổi ở nơi khác mà không xuất hiện trong mốc thay đổi của thư viện; khi cần làm mới toàn bộ chữ hiển thị, dùng mục đọc lại SharePoint. Trước cài đặt mỗi tệp, metadata vẫn được đọc mới. Nếu mốc cũ không dùng được hoặc kết quả thiếu nhất quán, chỉ thử đọc đầy đủ lại một lần cho mỗi thư viện trong lượt quét, rồi báo lỗi nếu vẫn chưa đủ. Dịch vụ không hỗ trợ delta thì dùng cách đọc đầy đủ.

**⚙ Cài đặt → Thông số kỹ thuật…** mở một cửa sổ chỉ đọc, dùng được cả khi đang So sánh hoặc Tải về máy. Cửa sổ hiện RAM của ứng dụng (cập nhật mỗi giây), số hash đã lưu/vừa tính, số liệu đọc/ghi và yêu cầu API của thao tác gần nhất và của thao tác đang chạy, dung lượng các tệp dữ liệu lớn trong `_SPDiff`, số tệp trong thư mục bị bỏ qua, thư mục cấu hình/dữ liệu và quy tắc sao lưu. **Sao chép thông số** chép toàn bộ ra bộ nhớ tạm để gửi kèm khi báo lỗi; nội dung có đường dẫn thư mục trên máy. Cửa sổ không kết nối SharePoint và không thay đổi tệp nào.

Số liệu đọc/ghi trong cửa sổ này và `last-scan-io.json` / `runs/<run>/io.json` là số byte ứng dụng yêu cầu đọc/ghi, không phải số byte SSD thực sự xử lý. `Network.JsonDecodedBytes` là JSON sau giải nén; không được coi là data mạng. Dự toán tải tài liệu không bao gồm đăng nhập, JSON kiểm kê, header HTTP hoặc lần thử lại. Bản báo cáo đầy đủ của mỗi lượt So sánh vẫn có chi phí ghi JSON/CSV; lượt kiểm tra nền không xuất cả bộ báo cáo này.

### 5. Tải tệp thiếu và ghi đè

Các tệp thiếu được chọn sẵn. Bỏ chọn video hoặc tệp lớn nếu không muốn tải chúng. Nếu đã có bản cùng dung lượng/hash trong thư mục đang đối chiếu, trong bản sao lưu cũ hoặc trong cache, ứng dụng dùng lại bản đó thay vì tải; bản nguồn được giữ nguyên.

| Chế độ | Kết quả khi bấm Tải về máy |
|---|---|
| **Không ghi đè** — mặc định | Chỉ bổ sung các tệp thiếu đã chọn |
| **Chọn từng tệp** | Bổ sung tệp thiếu đã chọn và thay các tệp khác biệt được tích chọn |
| **Ghi đè tất cả tệp khác biệt** | Thay tất cả tệp khác dung lượng/hash trong phạm vi quét, kể cả hàng đang bị bộ lọc che đi, nhưng không gồm tệp trong thư mục bị bỏ qua; vẫn chỉ bổ sung các tệp thiếu đã chọn |

**Chưa xác minh**, **Chỉ có trên máy** và **Lỗi / xung đột** không tự đưa vào “ghi đè tất cả”. Nếu thiếu tệp và API không có hash, vẫn có thể tải tệp đó; báo cáo ghi rõ chưa đối chiếu được hash SharePoint.

Trước khi bấm **Tải về máy**, xem dòng ước tính cạnh nút: số tệp thêm mới, số tệp thay và dung lượng cần tải. Nếu một số tệp đã có bản giống hệt trên máy, dòng này ghi thêm số tệp đó; nếu mọi tệp đều có sẵn, dòng ghi là chép từ bản có sẵn trên máy, không cần tải. Rê chuột lên dòng đó để xem số bản dùng lại và dung lượng sao lưu. Ước tính mạng là mức dự kiến; cache được kiểm tra lại với bản SharePoint hiện hành trước khi dùng.

Chế độ ghi đè trở về **Không ghi đè** sau mỗi lượt So sánh và Tải về máy, nên hãy chọn chế độ sau khi so sánh. Ổ đĩa chứa thư mục cần trống tối đa khoảng hai lần tổng dung lượng các tệp sẽ tải mới hoặc thay, cộng với dung lượng sao lưu; nếu thiếu, ứng dụng dừng trước khi tải và báo lỗi thiếu dung lượng (`DiskFull`).

Quy trình mỗi tệp:

1. Nếu cache chưa có bản đã xác minh, kiểm tra tệp trên SharePoint vẫn là bản đã so sánh (đường dẫn, dung lượng, ETag, hash).
2. Dùng lại bản hợp lệ đã có hoặc tải vào vùng tạm; tối đa hai lượt tải đồng thời.
3. Kiểm tra dung lượng/hash, rồi đọc lại metadata và xác nhận nguồn không đổi trong lúc lấy dữ liệu.
4. Nếu ghi đè: xác nhận local chưa bị sửa sau lúc quét, sao lưu và kiểm tra SHA-256 của sao lưu.
5. Kiểm tra local lần cuối, thay tệp nguyên tử trên Windows, kiểm tra SHA-256 sau ghi và lưu metadata gắn với đúng bản đã cài đặt.

Ứng dụng không nhúng metadata vào Word/Excel, vì việc đó làm thay đổi bytes/hash. Ngày tạo và ngày sửa local được đặt theo SharePoint sau khi cài đặt tệp thành công.

### 6. Metadata, báo cáo và khôi phục

Với thư mục local `D:\Mirror`, dữ liệu đi kèm mặc định nằm ở thư mục anh em `D:\Mirror_SPDiff\<site-hash>` (16 ký tự hex tính từ URL site). Không tạo các tệp báo cáo lẫn vào thư mục đang đối chiếu.

```text
Mirror_SPDiff/<site-hash>/
  library-mappings.json         # ID thư viện -> tên thư mục local ổn định
  library-mapping-warnings.json # Dấu vết thư mục cũ đã tìm thấy cho các ánh xạ hiện tại
  library-selection.json        # Nhóm thư viện của lần So sánh gần nhất không báo vấn đề
  backup-sequence.json          # Bộ đếm thứ tự sao lưu
  remote-snapshot.json          # Metadata SharePoint ở lần quét
  installed-manifest.json       # Phiên bản 2; cập nhật từ nhật ký hoàn tất
  installed-manifest.json.v1.backup # Bản nguyên vẹn trước khi chuyển định dạng cũ
  schemas/                      # Sơ đồ cột bất biến theo SHA-256; giữ cùng metadata
  local-hash-cache.json          # Hash đã lưu và SHA-256 của từng khối kiểm tra sâu
  remote-state/                 # Cây theo ID và các con trỏ delta nhỏ
  remote-selection.json         # Tài khoản và nhóm thư viện của lần đọc SharePoint gần nhất
  commit-sequence.json          # Bộ đếm thứ tự nhật ký hoàn tất
  last-scan-io.json, last-idle-check.json
  cache/                        # Bản tải hợp lệ và tệp .partial để chạy tiếp
  runs/<ngày-giờ-id>/
    scan.json, diff.csv, metadata.csv
    plan.json
    backups/<cây đường dẫn cũ>   # Bản local trước khi ghi đè
    backup-meta/<id>.json        # Hash, nguồn gốc và số thứ tự của từng bản sao lưu
    prune-plan.json, pruned.json # Những gì quy tắc xoay vòng sắp xoá / đã xoá
    intents/, committed/        # Dấu vết bền trước/sau thao tác ghi
    journal-range.json          # Khoảng số thứ tự nhật ký của lượt này
    replaced/                   # Bản bị thay thật sự, giữ khi có lỗi/xung đột
    recovery-reviewed.json      # Kiểm tra lần cập nhật bị gián đoạn; không tự phục hồi đè tệp
    io.json                     # Số đo đọc/ghi và yêu cầu mạng của lượt cập nhật
    results.json, results.csv
    remote-metadata.csv
    summary.txt                 # Chỉ khi chạy từ cửa sổ chính hoặc agent khay
    cli-skipped.json            # Mục trong danh sách đã lưu bị CLI bỏ qua, cần duyệt lại
    errors/                     # Lỗi cụ thể theo tệp
```

Mở nhanh các báo cáo: **⚙ Cài đặt → Nâng cao → Mở thư mục báo cáo**. Các tệp trong `runs/` xuất hiện tuỳ loại tác vụ: quét tạo bộ `scan`, cập nhật tạo bộ `plan/results/backups`. Tệp `Mirror_SPDiff/mirror.lock` ngăn hai lượt quét/đồng bộ chạy cùng lúc trên một thư mục (lỗi `WorkspaceBusy`).

**Báo cáo So sánh cũ được tự xoá.** Bộ `scan.json`, `diff.csv`, `metadata.csv` của một thư viện lớn có thể chiếm hàng trăm MB, có khi hơn 1 GB. Ở mỗi lượt **So sánh**, **Tải về máy** hay **Đồng bộ**, ứng dụng giữ **3 báo cáo So sánh đầy đủ mới nhất** và xoá các báo cáo cũ hơn. Lượt tải về, bản sao lưu và thư mục có tệp lạ không bị đụng tới. Muốn giữ lâu một báo cáo, chép nó ra ngoài thư mục `_SPDiff`. Báo cáo đang mở trong chương trình khác được giữ nguyên và xoá ở lần sau.

**Kiểm tra ánh xạ thư mục sau khi nâng cấp lên 1.4.1.** Mỗi ID thư viện giữ thư mục đã lưu, kể cả khi thư viện tạm vắng hoặc đổi tên. Nếu hai ID cùng yêu cầu một thư mục, kết nối dừng với lỗi `LibraryFolderCollision` và nêu hai ID. Cảnh báo thư mục cũ xuất hiện khi có dấu vết cùng site và cùng ID trong manifest, trạng thái delta hoặc báo cáo quét gần đây. Cảnh báo vẫn cho phép So sánh và Đồng bộ. Xem chi tiết trên giao diện, trong `library-mapping-warnings.json` hoặc trường `mappingWarnings` của kết quả CLI JSON.

1. Nếu có cảnh báo hoặc xung đột, xác nhận ID thư viện trên SharePoint và kiểm tra nội dung trong các thư mục được nêu. Đóng ứng dụng và tác vụ khay, rồi sao lưu `library-mappings.json` trước khi sửa.
2. Trong tệp ánh xạ ở workspace của site đó, đặt giá trị của đúng ID thành tên thư mục đã xác nhận. Mỗi giá trị là một tên thư mục ngay dưới thư mục gốc, chẳng hạn `"Documents"`. Mỗi thư mục chỉ thuộc về một ID. Có thể chạy lệnh `libraries` để đối chiếu tên, ID và thư mục sau khi sửa.
3. Kết nối lại, chạy **So sánh** và kiểm tra đường dẫn đích trước khi áp dụng thay đổi. Nếu không còn dấu vết, hãy đối chiếu với bản sao lưu hoặc kiểm tra trực tiếp trên SharePoint trước khi quyết định.

Cảnh báo thư mục cũ có thể vẫn hiện lại ở các lần kết nối sau, kể cả khi ánh xạ đã đúng, vì dấu vết cũ còn trong workspace. Khi đã xác nhận đúng ID và thư mục, có thể bỏ qua cảnh báo đó.

**Bản kiểm kê từ xa.** Nếu lỗi ghi hoặc hủy quét làm trạng thái delta mới hơn `remote-snapshot.json`, lần quét thường tiếp theo sẽ cập nhật tệp từ dữ liệu delta. Bản kiểm kê của lượt quét chưa đầy đủ vẫn lưu lỗi đã gặp. Lần quét thành công tiếp theo (không cần bật đọc lại toàn bộ) sẽ thay thế bản đó, kể cả khi delta trả về danh sách thay đổi trống.

Quy tắc dọn (chỉ chạy cuối một lượt Tải về máy/Đồng bộ hoàn tất, không bị huỷ hay dừng, và dựa trên một lượt So sánh đầy đủ; không chạy sau **So sánh lại tệp này**, ở lượt Tải về máy tiếp theo trong cửa sổ chính khi chưa So sánh lại, hoặc lệnh CLI giới hạn bằng `--file`/`--files-from` mà không có `--full-remote`):

- **Sao lưu là phiên bản SharePoint cũ** (bản local trước khi thay đúng bằng bản đã đồng bộ và xác minh trước đó): mỗi tệp giữ **3 phiên bản khác nhau mới nhất**, bản cũ hơn và bản trùng bị xoá vĩnh viễn. Phiên bản đó vẫn có thể lấy lại từ version history của SharePoint khi còn tồn tại. Việc so khớp dựa trên QuickXorHash (không phải hash mật mã).
- **Sao lưu chứa chỉnh sửa local, không rõ nguồn gốc, hoặc không có hash SharePoint được giữ vĩnh viễn.** Sao lưu của lượt bị ngắt đột ngột (chưa kịp ghi `results.json`) hoặc của tệp bị ngắt giữa lúc thay cũng được giữ. Với lượt bạn tự bấm **Dừng**, bản sao lưu là phiên bản SharePoint cũ vẫn theo quy tắc 3 phiên bản ở các lượt sau.
- Trước khi xoá, `prune-plan.json` ghi đầy đủ dấu vết (đường dẫn, hash, ItemId, ETag, WebUrl, ngày sửa); mỗi bản được băm lại và chỉ bị xoá khi khớp đúng bản ghi. `pruned.json` ghi kết quả.
- **Cache:** giữ bản của các phiên bản đang cài và các phiên bản thấy trên SharePoint ở lần quét đó. Nếu lỡ xoá tệp local mà SharePoint vẫn là phiên bản ấy, So sánh rồi Tải về máy sẽ dùng lại bản này mà không tải lại nội dung, nhưng vẫn cần mạng để kiểm tra SharePoint. Khi không có mạng, chỉ có thể tự chép tay tệp `cache/<id>.bin` có SHA-256 (trong `<id>.bin.verified.json`) trùng với `installed-manifest.json`. Bản của phiên bản đã bị thay bị xoá, chỉ với thư viện được đọc đầy đủ ở lần quét đó; tệp `.partial` mất thông tin tải tiếp cũng bị xoá. Tệp `.invalid_*` và tệp lạ không bị đụng tới.

Từ 1.2.0, sơ đồ cột được tham chiếu qua `SchemaRef` đến `schemas/<sha256>.json`, không lặp trong từng tệp. Khi chuyển máy hoặc sao lưu thông tin, giữ toàn bộ thư mục `_SPDiff`, đặc biệt `schemas/`, nhật ký và bản sao lưu; không chép riêng manifest rồi xoá các sơ đồ. Dữ liệu v1.1.1 vẫn đọc được. Bản ghi hoàn tất của từng tệp luôn được ghi bền ngay. Từ 1.5.0, manifest tổng hợp chỉ được ghi lại tối đa mỗi phút (hoặc sau 2.000 tệp) và khi kết thúc, nên một lượt đồng bộ lớn không còn liên tục ghi lại tệp hàng trăm MB. Các tệp dữ liệu lớn (`installed-manifest.json`, `remote-snapshot.json`, `remote-state/`, `local-hash-cache.json`, `committed/`, `intents/`) được ghi dạng JSON gọn, không thụt lề; bản 1.4.x vẫn đọc được. Khi mở lại, ứng dụng nhập các bản ghi chưa gộp từ mọi lượt chạy liên quan.

JSON giữ kiểu dữ liệu và các giá trị gốc; CSV metadata có tên nội bộ, tên hiển thị, loại, giá trị gốc và giá trị hiển thị của cột. Bao gồm lookup/người dùng, taxonomy và đa giá trị mà tài khoản đọc được. Cột lỗi hoặc thiếu không bị âm thầm bỏ qua.

Nếu giữ một bản local khác biệt, metadata SharePoint mới chỉ là **snapshot remote**, không bị gán nhầm là metadata của bản local đó.

Để khôi phục một tệp, đóng tài liệu đang mở, tìm hàng tương ứng trong `results.csv`, lấy bản ở `BackupPath` và sao chép về đường dẫn cũ sau khi tự kiểm tra. Bản ghi `runs/<run>/backup-meta/<id>.json` chứa hash và thông tin cần đối chiếu (bản v1.0 để `.metadata.json` ngay cạnh sao lưu). Nếu không thấy bản cần tìm, xem `pruned.json` rồi lấy lại từ version history của SharePoint. Đường dẫn sao lưu có thể dài hơn 260 ký tự: dùng PowerShell 7 `Copy-Item -LiteralPath` hoặc `robocopy` thay vì Explorer.

### 7. Dừng, thử lại và đọc lỗi

- **Dừng** huỷ công việc chưa hoàn tất. Các tệp đã cài đặt hợp lệ vẫn được giữ và có báo cáo; không hoàn tác âm thầm các kết quả đã hoàn tất.
- So sánh và tải lại để thử lại tệp lỗi. Bản tải hoàn chỉnh đã xác minh được dùng lại. Tệp dở chỉ tiếp tục khi nội dung nguồn không đổi (cùng dung lượng và hash; sửa cột metadata không làm mất phần đã tải) và máy chủ hỗ trợ Range; nếu không, lượt tải đó bắt đầu lại.
- Khi mạng chập chờn: lượt tải không nhận được byte nào trong 60 giây được coi là treo; kết nối bị ngắt, URL tải hết hạn hay máy chủ bận cũng được thử lại. Mỗi lần thử lấy URL tải mới và tải tiếp bằng Range từ phần đã có, tối đa 8 lần (chờ 5 s, nhân đôi, tối đa 60 s). `results.csv` có cột `Attempts` và `Stalls`. Lỗi ghi đĩa local không bao giờ bị thử lại. Hết lượt thử thì phần đã tải vẫn được giữ để lần sau tải tiếp.
- Hết thời gian chờ được báo là lỗi (`RequestTimeout`), không phải huỷ.
- Khi bị giới hạn truy cập, ứng dụng chờ theo `Retry-After`. Không tạo thêm lượt tải cho tệp chưa chọn chỉ để kiểm tra hash.
- Mở **Chi tiết kỹ thuật & nguyên nhân** và **Sao chép lỗi** để lấy thao tác, tệp/tài nguyên, nguyên nhân, mã HTTP/request ID khi có, đường dẫn log và stack trace.
- Phần lớn lỗi vận hành dự kiến, như tệp bị khoá hoặc mất quyền, được ghi theo từng tệp. Bản gốc chưa được phép thay vẫn được giữ; nếu đã có sao lưu thì đường dẫn sao lưu được ghi trong báo cáo.
- Dung lượng đĩa được kiểm tra trước khi bắt đầu. Nếu thiếu chỗ, cả lượt bị từ chối với lỗi `DiskFull` và chưa tệp nào bị thay. Các lỗi `SignInRequired`, `RetryLater`, `ManifestWriteFailed` và `MetadataStoreCorrupt` dừng cả lượt: các tệp đã xong được giữ và, nếu báo cáo ghi được, tệp chưa xử lý có trạng thái `Cancelled`.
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
| PathCollision / InvalidPath | Kiểm tra tên Unicode, tệp/thư mục trùng tên và tên không hợp lệ trên Windows; công cụ không tự đổi tên. Ký tự hỏng trong tên tệp trên máy hiện dạng `[U+D800]`: tệp hoặc thư mục đó không được đọc, các tệp khác vẫn được so sánh. Đổi tên rồi so sánh lại |
| SignInRequired | Phiên đăng nhập đã lưu không còn hoặc hết hạn; bấm **Đăng nhập & kết nối**, hoặc **Đăng nhập** trên thẻ thông báo |
| WriteScopedApp | Client ID không chỉ có quyền đọc; dùng app chỉ đọc riêng (mục 2) |
| WorkspaceBusy | Một lượt quét/đồng bộ khác đang dùng thư mục; chờ rồi thử lại. Dòng lệnh tự chờ tối đa 2 phút trước khi báo lỗi này |
| RequestTimeout / ServiceUnavailable | Mạng chậm hoặc SharePoint bận; thử lại sau |
| DownloadStalled / DownloadInterrupted | Mạng treo hoặc đứt khi tải; phần đã tải được giữ, chạy lại để tải tiếp |
| StaleInstallTemp | Tệp tạm còn sót sau lần bị ngắt; kiểm tra rồi tự xoá |
| DiskFull | Ổ đĩa không đủ chỗ cho bản tạm, tệp cài đặt và sao lưu. Chưa tệp nào bị thay; giải phóng chỗ hoặc chọn ít tệp hơn |
| RetryLater | SharePoint yêu cầu chờ lâu hơn mức ứng dụng cho phép (15 phút trong cửa sổ chính); thử lại vào thời điểm ghi trong chi tiết lỗi |
| AuthNetworkFailed | Không tới được máy chủ đăng nhập Microsoft; kiểm tra mạng rồi thử lại |
| TokenCacheUnavailable | Không đọc/ghi được phiên đăng nhập đã lưu; đăng nhập lại, nếu vẫn lỗi bấm **Đăng xuất khỏi máy này** trong **⚙ Cài đặt → Đăng nhập và hồ sơ…** rồi thử lại |
| SignInAccountChanged | Graph và SharePoint dùng hai tài khoản khác nhau; đăng nhập cả hai bằng cùng một tài khoản |
| InvalidSite / InvalidRoot / InvalidProfile | Kiểm tra URL site, thư mục local và hồ sơ đăng nhập (mục 2 và 3) |
| ReadLibraryFailed / IncompleteInventory / CountChanged / UnscannedLibrary | Thư viện chưa được đọc đủ hoặc thay đổi trong lúc quét. So sánh lại; nếu vẫn lỗi, chọn **⚙ Cài đặt → Nâng cao → Đọc lại toàn bộ danh sách và thông tin SharePoint** |
| LocalReadFailed / LinkBlocked | Không đọc được tệp/thư mục trên máy, hoặc gặp symbolic link/junction; ứng dụng không đi theo liên kết |
| RemoteMissing | Tệp không còn trên SharePoint hoặc tài khoản không còn thấy; so sánh lại |
| InterruptedCommit | Lần cập nhật trước bị ngắt. Xem `recovery-reviewed.json` trong lượt chạy đó, đối chiếu tệp hiện có với `backups/` và `replaced/` |
| CommitPathConflict | Chương trình khác đổi tệp đích đúng lúc thay. Xem bản được giữ trong `replaced/` và bản sao lưu trước khi khôi phục |
| ManifestWriteFailed / MetadataStoreCorrupt | Không ghi/đọc được dữ liệu trong `_SPDiff`. Kiểm tra quyền ghi và dung lượng; giữ nguyên thư mục và xem tệp được nêu trong chi tiết lỗi |
| HashCacheInvalid | Hash đã lưu không dùng được (cũng gặp sau khi đổi đường dẫn thư mục); ứng dụng tự đọc lại tệp để tính hash |
| HashCacheMismatch | Kiểm tra khi máy rảnh thấy nội dung không khớp hash đã lưu; so sánh lại trước khi cập nhật |
| SettingsRead / SettingsWrite / SettingsBusy | Không đọc/ghi được cấu hình trong `%LOCALAPPDATA%\SharePointDiff`; xem phần Lịch sử, hồ sơ và chuyển máy. Nếu lỗi `SettingsWrite` nêu tệp `library-selection.json` trong `_SPDiff`, kết quả So sánh vẫn dùng được; chỉ nhóm thư viện trong tệp đó chưa được lưu. Đóng chương trình đang giữ tệp hoặc kiểm tra quyền ghi, rồi so sánh lại |
| AgentNotReady | Danh sách thư viện đã lưu cho site và thư mục bị thiếu hoặc hỏng. Bấm **So sánh** trong cửa sổ chính để lưu lại; với CLI, truyền `--library` |
| BackgroundCheckOff | Kiểm tra khi đăng nhập Windows đang tắt nhưng biểu tượng khay vẫn chạy. So sánh xong không có vấn đề rồi bật lại tuỳ chọn, hoặc chọn **Thoát** trong menu khay |
| PinnedTargetChanged | Kết nối hoặc nhóm thư viện đã ghim đổi sau lần kiểm tra; chưa tệp nào được tải. Bấm **Thử lại** trên thẻ |
| PinnedHistoryMissing / PinnedProfileMissing / PinnedLibraryMissing | Kết nối, hồ sơ hoặc thư viện đã ghim không còn. Kết nối lại, chọn lại hồ sơ/thư viện, tắt tuỳ chọn, So sánh rồi bật lại |
| NoLibrariesSelected | Không có thư viện nào để đối chiếu. Chọn ít nhất một thư viện; với CLI, chạy `libraries` rồi truyền `--library` |

Phạm vi v1: SharePoint Online thương mại và bản tệp hiện hành. Không đồng bộ ngược, không tải lịch sử phiên bản/quyền/chú thích, không diễn giải nội dung tài liệu. Trước khi dùng “ghi đè tất cả” trên một thư mục mới, thử quy trình trên thư mục thử riêng.

### 8. Kiểm tra khi đăng nhập Windows

Tuỳ chọn **Kiểm tra thay đổi khi đăng nhập Windows** trong **⚙ Cài đặt** giúp có sẵn bản local khi M365 online chậm. Mỗi lần đăng nhập Windows, biểu tượng của ứng dụng ở khay hệ thống sẽ kiểm tra nền rồi **hỏi trước khi ghi bất cứ thứ gì** vào thư mục.

- **Điều kiện bật:** đã kết nối và vừa So sánh xong, **không báo vấn đề nào**, cho đúng site, thư mục và nhóm thư viện đang chọn (mở lại ứng dụng hoặc đổi thư viện thì phải So sánh lại); dùng app Entra chỉ đọc; không đặt `SPDIFF_SETTINGS_PATH`; không chạy ở chế độ demo. Tuỳ chọn có hiệu lực từ lần đăng nhập Windows sau.
- **Cách chạy:**
  1. Ứng dụng tự đăng ký mục `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`"<exe>" --agent`); không cần quyền admin, không dùng Windows Service.
  2. Sau khoảng 60 giây, agent chờ mạng (tối đa 15 phút) và lấy token đã lưu.
  3. Agent quét **chỉ các thư viện đã ghim khi bật kiểm tra nền**, ưu tiên thấp. Để đổi site hoặc nhóm thư viện đã ghim, tắt tùy chọn, so sánh nhóm mới rồi bật lại.
  4. Lỗi tạm thời được thử lại tối đa 5 lần (chờ lần lượt 1, 2, 5, 10 và 15 phút) trong giới hạn 60 phút. Agent không kiểm tra lại khi mở khoá hay thức dậy từ Sleep; dùng **Kiểm tra ngay** trong menu khay.
- **Thẻ thông báo** (góc dưới phải) hiện:
  - số tệp mới và tệp cập nhật kèm dung lượng;
  - **các tệp khác bản đồng bộ lần trước**: sửa ở cả hai phía, chỉ sửa ở máy này, hoặc chưa từng đồng bộ. Có tên tối đa 5 tệp;
  - số tệp bị bỏ qua theo quy tắc thư mục, nếu có;
  - mục cần xem, thư viện mới hoặc lỗi, ước tính tải và sao lưu.

  Nút **Đồng bộ** tải mọi tệp thiếu và **thay mọi tệp khác biệt, kể cả tệp bạn đã sửa ở local**, trừ tệp trong các thư mục bị bỏ qua, luôn sao lưu và kiểm tra trước. **Chi tiết** mở cửa sổ chính ở chế độ Không ghi đè để bạn tự chọn. **Để sau** không làm gì. Nếu không có thay đổi, chỉ tooltip cập nhật; riêng khi lần quét có vấn đề (chẳng hạn thư viện không đọc được), agent hiện thẻ báo lỗi, và khi phát hiện thư mục cũ của thư viện (mục 6), agent hiện thông báo Windows. Nếu có thay đổi, cảnh báo thư mục cũ nằm ngay trên thẻ.
- **Đăng nhập:** khi phiên đã lưu hết hạn, biểu tượng chuyển màu cam và thẻ "Cần đăng nhập Microsoft" hiện ra. Trình duyệt **chỉ mở khi bạn bấm**: nút Đăng nhập trên thẻ, biểu tượng ở khay, mục Đăng nhập… trong menu khay hoặc thông báo của Windows.
- **Nên làm:**
  - Ghim biểu tượng (Settings > Personalization > Taskbar > Other system tray icons).
  - Đặt `SharePointDiff.exe` ở thư mục cố định như `%LOCALAPPDATA%\Programs\SharePointDiff`. Sau khi chuyển thư mục, chọn **Thoát** trong menu khay của bản cũ, mở bản mới, bấm **Đăng nhập & kết nối** và **So sánh**; khi So sánh xong không báo vấn đề nào, bấm **Dùng bản này**.
  - Thoát agent trước khi publish lại, và gỡ các bản v1.0 (chúng không lấy khoá thư mục).
  - Nếu tải ZIP từ Internet, chọn Unblock trước khi giải nén.
- **Tắt:** bỏ chọn tuỳ chọn (luôn bỏ chọn được, kể cả khi điều kiện bật không còn đúng; mục Run bị gỡ). **Thoát** trong menu khay chỉ dừng agent của phiên Windows này; lần đăng nhập Windows sau agent vẫn chạy lại. Nếu tắt trong Task Manager, cửa sổ chính sẽ báo đang bị tắt.
- **Kiểm tra ngay** dừng lượt kiểm tra khi đăng nhập đang chờ mạng hoặc chờ thử lại, rồi kiểm tra ngay. So sánh, Tải về máy hoặc đổi quy tắc bỏ qua thư mục trong cửa sổ chính sẽ huỷ thẻ thông báo cũ của agent. Khi một lượt Đồng bộ bị dừng hoặc còn lỗi, tooltip của biểu tượng ghi "Đồng bộ chưa xong" (hoặc yêu cầu đăng nhập nếu phiên hết hạn), không ghi "Đã khớp". Nếu lượt đó dừng vì phiên đăng nhập hết hạn, thông báo Windows có tiêu đề "Cần đăng nhập Microsoft"; trong các trường hợp khác, tiêu đề vẫn là "Đã đồng bộ xong", nên hãy đọc nội dung thông báo để biết lượt đó đã dừng hay có bao nhiêu lỗi.

### 9. Dùng dòng lệnh

Cùng một tệp SharePointDiff.exe mở WPF khi nháy đúp và chạy lệnh trong CMD hoặc PowerShell. Gõ SharePointDiff.exe --help để xem hướng dẫn, hoặc dùng --gui để mở WPF từ terminal. Trên Windows 11 24H2 trở lên, nháy đúp chỉ mở WPF. Trên Windows cũ hơn, console có thể lóe lên khi khởi động.

Trợ giúp, câu hỏi và thông báo trong terminal dùng tiếng Anh ASCII. Tên tệp có dấu có thể hiện dưới dạng \uXXXX trong terminal. Tên trên đĩa, báo cáo và giá trị sau khi đọc JSON giữ nguyên Unicode. WPF vẫn có hướng dẫn Tiếng Việt và English.

Mở terminal trong thư mục giải nén. Dùng hồ sơ có sẵn từ WPF hoặc thêm hồ sơ bằng Tenant ID và Client ID được cấp theo mục 2.

~~~powershell
$tenant = 'contoso.onmicrosoft.com'
$client = '11111111-1111-1111-1111-111111111111'
.\SharePointDiff.exe profile add Contoso --tenant $tenant --client-id $client
.\SharePointDiff.exe profile use Contoso
.\SharePointDiff.exe profile list

$site = 'https://contoso.sharepoint.com/sites/Engineering'
$root = 'D:\Mirrors\Engineering'
.\SharePointDiff.exe libraries --site $site --root $root
.\SharePointDiff.exe compare --site $site --root $root
.\SharePointDiff.exe apply --site $site --root $root --overwrite ask
~~~

- Có thể bỏ qua --site, --root hoặc --profile. Site và thư mục khi đó lấy từ kết nối mới nhất trong history.json, còn hồ sơ lấy từ hồ sơ mặc định (đặt bằng profile use hoặc khi bấm **Lưu hồ sơ** trong ứng dụng). **Nên truyền --site và --root cùng nhau:** nếu chỉ truyền một, giá trị còn lại lấy từ kết nối mới nhất, kể cả khi kết nối đó thuộc site khác. Thư mục gốc phải tồn tại sẵn.
- Khi dùng hồ sơ đã lưu, lệnh libraries, compare và apply không kèm --plan ghi site và thư mục vừa dùng thành kết nối mới nhất. Lệnh compare hoàn tất không báo vấn đề nào và không giới hạn tệp còn lưu cả phạm vi thư viện, gồm phạm vi chọn bằng --library. Có thể dùng cặp --tenant và --client-id thay cho --profile; khi đó lệnh không ghi lịch sử.
- Nếu history.json đang bận hoặc hỏng, lệnh đã có đủ --site và --root vẫn chạy, giữ kết quả và ghi một cảnh báo. Tệp hỏng không bị ghi đè. Riêng apply và compare --save-plan dừng với mã 2 khi tệp hỏng làm ứng dụng không biết phạm vi thư viện đã lưu và lệnh không kèm --library, --file hay --files-from; hãy thêm --library. Các lệnh compare khác khi đó đọc mọi thư viện.
- Nếu một tác vụ khác đang dùng thư mục, lệnh chờ tối đa 2 phút rồi mới báo WorkspaceBusy. Lệnh apply giữ khoá từ lúc so sánh đến khi tải xong, kể cả trong lúc hỏi từng tệp.
- Thư mục gốc có thể nằm trên thư mục mạng, ghi dạng `\\máy-chủ\chia-sẻ\thư-mục`. Không dùng chữ cái của ổ mạng đã ánh xạ (như Z:): tệp có sẵn ở đó sẽ bị báo lỗi `OutsideRoot`. Trên thư mục mạng, hash đã lưu không được dùng: mỗi lượt so sánh đầy đủ đọc lại qua mạng nội dung của mọi tệp trong các thư viện đã chọn, nên chậm hơn so với ổ NTFS cố định trong máy.
- Lặp --library với ID lấy từ lệnh libraries để chọn thư viện. Mặc định dùng phạm vi đã lưu cho site/thư mục đó hoặc các thư viện tài liệu không ẩn nếu chưa có lựa chọn.
- Lặp --file hoặc dùng --files-from với tệp UTF-8, mỗi dòng một đường dẫn tương đối có tên thư mục thư viện, ví dụ Docs/Ho so ban giao.pdf. Phạm vi tệp áp dụng cả khi ghi đè tất cả. CLI chỉ kiểm tra các đường dẫn đã chỉ định. Thêm --full-remote nếu cần kiểm kê đầy đủ các thư viện đã chọn.
- keep là mặc định và chỉ thêm tệp thiếu. ask hỏi từng tệp khác biệt. selected ghi đè các tệp chỉ định bằng --file hoặc --files-from. all ghi đè mọi khác biệt đủ điều kiện trong phạm vi đã chọn. **CLI không áp dụng quy tắc bỏ qua thư mục**, nên all và keep gồm cả tệp trong các thư mục đó. Tệp chỉ có trên máy được giữ nguyên và mọi bản ghi đè đều được sao lưu trước.
- compare không tải nội dung tệp. Dùng --rehash-all để đọc lại toàn bộ nội dung trên máy hoặc --full-remote để đọc lại toàn bộ danh sách và metadata SharePoint.

Lưu danh sách đã duyệt vào đường dẫn mới bên ngoài thư mục đối chiếu. Khi thực hiện, ứng dụng kiểm tra lại tài khoản và thư mục. Mục đã thay đổi được báo để duyệt lại, các mục còn khớp tiếp tục chạy.

~~~powershell
$plan = 'D:\Plans\engineering.json'
.\SharePointDiff.exe compare --site $site --root $root --overwrite ask --save-plan $plan
.\SharePointDiff.exe apply --plan $plan
~~~

Khi dùng --non-interactive hoặc chuyển hướng đầu vào/đầu ra, CLI không hỏi và không mở trình duyệt. --overwrite ask khi đó bị từ chối với mã 2; hãy dùng keep, selected (kèm --file hoặc --files-from) hoặc all. Dùng hồ sơ có phiên hợp lệ. Hồ sơ FullControl chỉ giữ phiên trong tiến trình đang chạy. Có thể dùng apply không kèm --plan để so sánh và cập nhật cùng lần đăng nhập.

CLI cũng không hỏi và không mở trình duyệt khi không ai nhìn thấy cửa sổ dòng lệnh: chương trình chạy không có console, console bị ẩn, hoặc tác vụ chạy nền ngoài phiên của người dùng. Khi máy đang khoá hoặc bạn dùng SSH, CLI vẫn có thể hỏi nhưng không mở trình duyệt. Với tác vụ định kỳ, hãy luôn thêm --non-interactive, vì một cửa sổ dòng lệnh đang hiện được coi là có người dùng.

Khi không có console, console bị ẩn, hoặc tác vụ chạy nền ngoài phiên của người dùng, CLI ghi thêm đầu ra vào `%LOCALAPPDATA%\SharePointDiff\logs`: tệp `cli-*.out.txt` chứa kết quả, tệp `cli-*.err.txt` chứa tiến độ và cảnh báo. Ứng dụng giữ 20 lượt mới nhất. Đầu ra đã được chuyển hướng thì không ghi thêm. Các tệp này có đường dẫn và tên tệp của bạn.

~~~powershell
$options = '--non-interactive', '--format', 'json', '--exit-code'
$diff = .\SharePointDiff.exe compare --site $site --root $root @options | ConvertFrom-Json
$code = $LASTEXITCODE
$diff.data.counts
$diff.reportDirectory
~~~

JSON gồm một kết quả trên stdout, có schemaVersion, command, exitCode, data, message, reportDirectory, error, permissions và warnings (danh sách cảnh báo, thường rỗng). Hãy kiểm tra exitCode trước: error là null khi lệnh chạy xong nhưng còn mục cần xem (mã 4), hoặc khi apply đã bắt đầu rồi bị hủy hay phải dừng (lý do dừng nằm ở data.stopReason). Các mục cần xem nằm trong data.issues và data.entries với compare, hoặc data.scan.issues, data.scan.entries, data.skipped và data.transfers với apply. Tiến độ xuất ở stderr. Đọc mã thoát bằng %ERRORLEVEL% trong CMD hoặc $LASTEXITCODE trong PowerShell. Ctrl+C dừng tác vụ và để lõi hoàn tất xác minh, ghi nhật ký cho tệp vừa thay.

| Mã thoát | Ý nghĩa |
|---|---|
| 0 | Hoàn tất. |
| 1 | Lỗi ngoài dự kiến. Xem công đoạn và nhật ký. |
| 2 | Sai tham số, cấu hình hoặc danh sách đã lưu. |
| 3 | Cần đăng nhập hoặc thiếu quyền. |
| 4 | Có mục lỗi, chưa xác minh hoặc cần duyệt lại. |
| 5 | Không thể chạy hoặc phải dừng tác vụ, chẳng hạn do khóa thư mục, hết chỗ hoặc dịch vụ tạm thời. |
| 10 | compare --exit-code hoàn tất và có mục không khớp: tệp thiếu, tệp khác biệt hoặc tệp chỉ có trên máy. Nếu có lỗi hoặc mục chưa xác minh thì trả 4. |
| 130 | Đã hủy. Xem báo cáo để biết tệp nào đã hoàn tất. |

<!-- lang:en -->

## English guide

### Quick start

1. Open **Connection & folders**: paste the SharePoint site URL, click **Browse** to choose where the files go on this computer, click **Sign in & connect** and sign in with your Microsoft account in the browser.
2. Click **Compare** to see which files are missing or different.
3. Click **Download**.

If the app says there is no sign-in profile, click **Set up sign-in…** and enter the Tenant ID and Client ID from your IT team. This is needed only once.

**The app only reads SharePoint:** it never uploads, changes or deletes anything on the site. Files that exist only on your computer are never deleted or moved. Before a file on the computer is replaced, the old copy is always backed up and the backup is checked with SHA-256.

This guide is also in the app: **⚙ Settings → Guide and documentation…** (F1). The program file, the data folders and the command line use the name `SharePointDiff`.

### Skip folders

The **Skip folders** box is next to the **Handle differences** list. While it is ticked, files in folders that match the rules are not listed, counted, downloaded or replaced, not even with **Replace all differences**. The box shows how many files it hides.

- **Built-in rule:** a folder named `Recordings` (where Teams saves meeting recordings) in every library, whatever its capitals and accents.
- **To see those files again:** clear the box. They appear at once, without a new **Compare**. The box is ticked every time the app starts.
- **To edit the rules:** open **⚙ Settings → Skip folders**. Each rule you add applies to one library of the open site. Choose **Exact name** (optionally matching case or accents) or **Regular expression (regex)**. The expression must match the whole folder name, for example `Meeting.*`.
- **Subfolders:** a file is skipped when any folder above it inside the library matches a rule.
- **Nothing is changed:** Compare still reads these folders. Files already on the computer, their backups and partial downloads are kept as before; the clean-up described under [Backups, metadata and reports](#backups-metadata-and-reports) does not depend on the rules.
- **The check at Windows sign-in** and the **Sync** button on its card follow the saved rules, not the tick in the window. To stop skipping in both places, clear **Turn on folder skipping** in the rules window.
- **The command line does not apply these rules.** Use `--file` or `--files-from` to limit the files (see [Command line](#command-line)).

The rules are stored in `skip-folders.json`, which exists only after you click **Save** in the rules window. If the file is damaged, the main window reports it and uses the built-in rule for the time being, the rules window does not save, and the check at Windows sign-in reports the error and downloads nothing. Recreate the file in **History**.

### The ⚙ Settings menu

| Entry | What it is for |
|---|---|
| **Skip folders…** | Turn folder skipping on or off and edit the rules |
| **Sign-in and profile…** | Add and edit sign-in profiles; **Sign out on this computer** |
| **Check for changes when I sign in to Windows** | Checks by itself and asks before downloading (see [Check at Windows sign-in](#check-at-windows-sign-in)) |
| **Ngôn ngữ / Language** | Vietnamese or English |
| **Guide and documentation…** (F1) | This guide, what is new in each version, the verification report and the licenses |
| **Technical information…** | Memory, read and write figures, data folders; for bug reports |
| **Advanced** | Three check options (see [Check options, data and disk use](#check-options-data-and-disk-use)) and **Open the reports folder** |

While the app is working you can still change the language and open the documentation, the technical information and the reports folder. The reports folder can be opened after the first connection and holds reports after the first **Compare**.

### Requirements and launch

Windows x64. The EXE includes the .NET 10 Desktop Runtime. Download the ZIP or standalone EXE from [GitHub Releases](https://github.com/qwerty78456/SharePointDiff/releases). If you downloaded the ZIP, extract it and open `SharePointDiff.exe`. To verify the download in PowerShell, run `Get-FileHash -Algorithm SHA256 -LiteralPath .\SharePointDiff.exe` and compare it with `SHA256SUMS.txt`. Use the ZIP filename to verify the archive. Source builds place the EXE in `publish\win-x64`. **⚙ Settings → Ngôn ngữ / Language** switches between Vietnamese and English at once and remembers the choice.

`SHA256SUMS.txt` lists the SHA-256 of both the ZIP and `SharePointDiff.exe` (the standalone EXE and the one inside the ZIP are the same file). This check is optional and not required to run the app.

### Connect

1. Enter an HTTPS SharePoint **site URL**, not a file-sharing or library-view URL.
2. Choose an existing local folder; drive roots, symlinks and junctions are not accepted as a mirror root. For a network folder, enter the path as `\\server\share\folder` (a folder inside the share). Do not choose it through the letter of a mapped network drive (such as Z:): files that already exist there are reported as `OutsideRoot`.
3. If there are several sign-in profiles, choose one next to **Sign in & connect**. If there is none, click **Set up sign-in…**, enter a name, the tenant ID/domain and the Entra application/client ID, and click **Save profile**. Edit profiles later under **⚙ Settings → Sign-in and profile**.
4. The registered public desktop application needs `http://localhost` redirect, delegated Graph `Sites.Read.All` and SharePoint `AllSites.Read`, with consent according to your organization. No client secret is used.
5. Click **Sign in & connect**, complete Microsoft browser sign-in/MFA, then select document libraries. If the connection has a saved library group, only that group is ticked, so tick new libraries yourself; otherwise all visible document libraries are ticked.

### History, profiles and moving to another PC

Open **History** beside the site address. Choose **Open connection** to restore a group or expand a connection and choose **Open this library only**. The library group is saved after each Compare that finishes without reporting any issue; opening a single library does not change the saved group. Click **Sign in & connect** when ready. Library IDs survive renames. If a selected library is unavailable, review the selection before comparing. **Remove from history** never deletes files, reports or backups. If that connection is pinned for the Windows sign-in check, the check reports an error until you connect and compare again, then turn the option off and back on.

Open **%LOCALAPPDATA%\SharePointDiff** in Explorer. All copies of the EXE under this Windows account share these files. **history.json** stores connections and library selections. **profiles.json** stores profile IDs, names, tenant/client IDs and the CLI default. **preferences.json** stores the language, the idle check and the pinned background check. **skip-folders.json** stores the folder rules; without it the built-in rule applies. A missing history starts with a blank site and folder. A missing profile file leaves history available and prompts for a profile. With both missing, the desktop opens empty and CLI help works. Renaming a profile does not affect the history. Changing its Tenant ID or Client ID creates a new profile ID: older history entries ask for a profile again, and the Windows sign-in check must be turned on again.

To move PCs, close the application and tray process, back up existing files on the destination, then copy history.json, profiles.json and, if present, skip-folders.json into the new account's configuration folder. Choose the current mirror path and sign in on the new PC. For a damaged JSON file, open **History** and click **Recreate**, which saves a .bak copy first. For access errors, check the displayed path and permissions. To migrate from 1.3.2, use **History → Import old settings**, select settings.json or cauhinh.json, review the preview, then confirm. The importer can recover the last connection and its library selection. Repeating the import preserves existing entries. Language, options and the Windows sign-in check are not imported: set them again, then run Compare once and re-enable the check if you use it.

The Microsoft sign-in (MSAL token cache) is saved **encrypted with DPAPI for the current Windows user** in `%LOCALAPPDATA%\SharePointDiff\msal\`, so later runs and the background check need no new sign-in; other Windows accounts cannot decrypt it, programs running as your own account can. A lost network connection, a short outage at Microsoft or cancelling half-way does not remove a session that was seen to be read-only. **Sign out on this computer** under **⚙ Settings → Sign-in and profile…** removes it for the profile chosen there. Use a dedicated **read-only** Entra app. A sign-in is saved only when **every** scope in the token is a known read-only scope (such as `Sites.Read.All`, `AllSites.Read`, `User.Read`). Anything else means the sign-in is never kept on disk, checking at Windows sign-in is unavailable and the app shows `WriteScopedApp`. Examples are write scopes (a PnP app with `AllSites.FullControl`) and per-site grants such as `Sites.Selected` whose level the token does not show. **Sign in & connect** checks both the Graph and the SharePoint token first, and a new sign-in stays on disk only when both pass. A compatible existing `sp_chuanhoa` configuration can be imported without modifying it. Each tenant uses its own connection profile. No security policy or application permission is changed by this program.

The [two-profile sample](samples/settings.example.json) uses the legacy import format. For a new workspace, create a profile under **⚙ Settings → Sign-in and profile…** (click **New**, fill in the fields, then **Save profile**) or with `profile add`. Replace the example values before connecting.

Permission warnings list the actual granted scopes for Graph and SharePoint, the required read permissions and every rejected scope. Opaque tokens are reported as unverified, not incorrectly labelled as write permissions. The audit records permission names only, never access or refresh tokens. Changing the UI language also updates an error that is already displayed.

### Compare and select actions

**Compare** refreshes remote inventory/metadata and compares hashes in the selected library folders plus loose root files (other root folders are not read; folders skipped by a rule are). Since **1.2.0**, unchanged NTFS identities can reuse saved local hashes; new, changed or unsupported files are read again. It never downloads remote file content. If the sign-in expires during a Compare, the main window reopens the Microsoft sign-in page; if that sign-in fails or is left unanswered for 5 minutes, the scan stops at once. Leftover `*.spdiff-<guid>.tmp` files from an interrupted run are reported as `StaleInstallTemp`, never compared or deleted. The **Locally changed** filter lists differences whose local copy is not the last synced version, or that have no earlier sync record. The statuses are Same as SharePoint, Missing locally, Different size, Different content, Local only, Not verified and Error / conflict. The **Last checked** line gives the time of the last completed check of this site and folder, also after the app is reopened.

QuickXorHash plus size is used for SharePoint comparison; SHA-256 verifies backups and installed bytes. QuickXorHash is non-cryptographic. Equal size alone does not prove equal content. The tool does not open documents or explain textual changes.

Missing files are selected by default. Uncheck large files before applying. Matching bytes from local files, earlier backups or the cache are reused without moving the source (the line next to **Download** says so; hover over it to see how many, and the backup size). The filter affects **Select visible**, but **Replace all differences** covers the entire scanned library scope, including rows hidden by filters but not files in skipped folders. Click a column header to sort: the size columns sort by bytes and Status by what needs attention first. Click a row to open the **File details** pane and its close button to give the space back to the list; ticking a file does not open the pane.

- **Keep local:** add selected missing files only.
- **Select files:** add selected missing files and replace selected known differences. Use **Compare this file again** on an error row to refresh it before reviewing the next apply.
- **Replace all differences:** replace every known size/hash difference outside skipped folders and add selected missing files.

Existing files for which SharePoint provides no hash (**Not verified**, whatever their size), local-only files and errors are never replaced, in any mode. A missing file without a SharePoint hash can still be downloaded; if SharePoint still has no hash for it, the report marks it `DownloadedUnverified`. **Local-only files are never moved or deleted.** Review estimated network and backup sizes, then click **Download**. Remote writes are never performed.

The mode returns to **Keep local** after every Compare and Download, so choose it after comparing. The drive needs free space of up to about twice the total size of the files to be added or replaced, plus the backups; otherwise the run stops before downloading with a disk-space error (`DiskFull`).

### Backups, metadata and reports

For `D:\Mirror`, application data is placed in the sibling `D:\Mirror_SPDiff\<site-hash>`; `D:\Mirror_SPDiff\mirror.lock` keeps two scans/syncs off the same folder (`WorkspaceBusy`). Each run has JSON/CSV reports. Every replacement requires a verified backup under `runs/<run>/backups/<original-path>`, described by `runs/<run>/backup-meta/<id>.json`.

**Old Compare reports are deleted automatically.** The `scan.json`, `diff.csv` and `metadata.csv` of a large library can take hundreds of MB, sometimes more than 1 GB. At each **Compare**, **Download** or **Sync** the app keeps the **3 newest full Compare reports** and deletes older ones. Download runs, backups and folders with any other file in them are never touched. To keep a report for longer, copy it out of the `_SPDiff` folder. A report that is open in another program is left whole and deleted next time.

**Library folders in 1.4.1.** Each library ID keeps its saved folder while it is unavailable or after its title changes. If two IDs claim a folder, connecting stops with `LibraryFolderCollision` and names both IDs. `LibraryMappingsInvalid` means the existing mapping file needs examination. If the app finds evidence of a different previous folder, it shows a warning and still allows Compare and Sync. The warning is also recorded in `library-mapping-warnings.json` and reported in CLI JSON as `mappingWarnings`.

1. Confirm the library ID on SharePoint and compare the folders named in the warning. Close the main window and tray agent, then back up the workspace's `library-mappings.json`.
2. Set the value for that ID to the confirmed folder name, such as `"Documents"`. A value is a single folder name beneath the mirror root. Each folder can belong to one ID. Run `libraries` to check the mapping.
3. Reconnect and run **Compare**. Review the destination paths before applying changes.

The previous-folder warning can appear again on later connections even when the mapping is correct, because the old evidence stays in the workspace. Once you have confirmed the ID and folder, you can ignore that warning.

**Remote inventory in 1.4.1.** A regular Compare repairs `remote-snapshot.json` after a write failure or cancellation leaves it behind the saved delta state. Partial scans record the inventory they read and any issues. The next successful scan replaces that file even when the delta feeds report no new changes.

Retention runs only at the end of a complete Download or Sync that was not cancelled or stopped and that follows a full Compare (not after **Compare this file again**, not for a further Download in the main window without a new Compare, and not for a CLI run limited with `--file`/`--files-from` without `--full-remote`):

- **Backups that are earlier SharePoint versions** (the replaced bytes equal a previously synced and verified version): the **3 newest distinct versions per file** are kept; older and duplicate copies are deleted permanently. They may still be recovered from SharePoint version history while it exists. Matching relies on QuickXorHash, which is not cryptographic.
- **Backups of local edits, of unknown origin or without a SharePoint hash are kept forever**, as are backups from runs that ended abruptly (no `results.json`) or from interrupted replacements. For a run you stopped yourself, backups that are earlier SharePoint versions still follow the 3-version rule in later runs.
- `prune-plan.json` records full tombstones (path, hashes, ItemId, ETag, WebUrl, modified date) before anything is deleted; each backup is re-hashed and deleted only if it matches its record; `pruned.json` records the outcome.
- **Cache:** entries of installed versions and of versions seen on SharePoint in that scan are kept. If a local file is deleted and SharePoint still has that version, Compare and Download reuse the entry without downloading the content again, but still need the network to check SharePoint. Offline, the only option is to copy by hand the `cache/<id>.bin` whose SHA-256 (in `<id>.bin.verified.json`) matches `installed-manifest.json`. Entries of superseded versions are deleted, only for libraries read completely in that scan; a `.partial` without its resume state is also deleted. `.invalid_*` and foreign files are left alone.

Downloads are staged and checked against current remote metadata/hash. Local changes since the scan prevent replacement. The final Windows replacement is atomic and the installed bytes are verified. File creation/modification dates follow SharePoint.

Full readable column values, schema, lookups, taxonomy and multivalues are saved separately as typed JSON and readable CSV. File bytes are not modified to embed metadata. `remote-snapshot.json` describes remote observations; `installed-manifest.json` associates metadata with verified local content, so skipped local differences are not labelled with the wrong remote version.

Use **⚙ Settings → Advanced → Open the reports folder** to find `results.csv`, backup locations, SHA-256 values, downloaded byte counts and per-file diagnostics. To restore, close the affected document and manually copy the verified backup to its original path after reviewing the report; check `pruned.json` if a version is missing. Backup paths can exceed 260 characters: use PowerShell 7 `Copy-Item -LiteralPath` or `robocopy` rather than Explorer.

### Check options, data and disk use

Open **⚙ Settings → Advanced**. **Read all local file contents again** forces a full local hash; **Read the full SharePoint inventory and metadata again** bypasses saved delta cursors. They apply to the next Compare only and reset afterwards. Select both for an audit. In the **File details** pane, **Technical details** shows the hash source, last full hash date and metadata observation date; reusing a saved hash does not mean contents were read now.

Account-bound drive and list-item delta feeds detect changes. There is **no scheduled full remote refresh**. Lookup, taxonomy or user display values may change outside the library; use the full remote option when those labels need refreshing. Invalid cursors or inconsistent trees fall back to one full read per library per scan; unresolved errors do not become empty libraries. Services without list delta use full inventory instead. Every installation still obtains fresh metadata and checks the current remote version.

**Check file contents while the computer is idle** defaults to on (`IdleVerification: true`). It runs only while the app is open, including when only the tray icon is left, after 5 minutes without input, using 8 MiB SHA-256 blocks. It covers only the most recent connection in History. The daily budget is 2% of cached data, at most 1 GiB, rounded to a minimum block for small folders. It pauses for user activity or foreground operations, and never refreshes the full-hash date merely after checking a block. Stop pauses it; toggle the option off/on to resume. No extra scheduled task is registered. Saved identities are an optimization, not an absolute integrity proof; replacement and backup deletion still verify actual bytes.

**⚙ Settings → Technical information…** opens a read-only window that stays usable while Compare or Download runs. It shows the app's memory (updated every second), saved and fresh hash counts, the reads, writes and API requests of the last operation and of the one running now, the sizes of the large `_SPDiff` data files, the number of files in skipped folders, the settings and data folders, and the backup rules. **Copy details** puts all of it on the clipboard for a bug report; the text includes local folder paths. The window never contacts SharePoint and never changes a file.

These figures and the I/O JSON files report **logical application I/O**, not physical SSD traffic. `Network.JsonDecodedBytes` counts decompressed JSON, not wire bytes. Download estimates exclude authentication, inventory JSON, HTTP overhead and retries. Manual Compare still writes its complete JSON/CSV reports; the logon check omits that report set.

Schemas are stored once in `schemas/<sha256>.json` and referenced by `SchemaRef`. Keep the whole `_SPDiff` tree when moving metadata. Each per-file commit journal is written durably first. Since 1.5.0 the v2 manifest itself is rewritten at most once a minute (or after 2,000 commits) and at the end, and the large machine files (`installed-manifest.json`, `remote-snapshot.json`, `remote-state/`, `local-hash-cache.json`, `committed/`, `intents/`) are written as compact JSON that 1.4.x also reads. Unmerged commits from all relevant runs are replayed on open; interrupted intents are inspected, never blindly restored over user files. Legacy manifests are preserved byte-for-byte as `.v1.backup` before migration. A raced replacement keeps the actually displaced file in `replaced/` for review.

### Cancellation and failures

**Stop** cancels outstanding work but preserves completed installations and their audit records. Verified downloads are reused on retry. Partial content resumes when the source bytes are unchanged (same size and hash; a metadata-only edit keeps the partial) and the server supports Range. Up to two transfers run concurrently; throttling honors `Retry-After`.

On an unreliable line a download that receives no byte for 60 s is treated as stalled; dropped connections, expired download URLs and busy servers are retried too. Every attempt asks for a fresh download URL and resumes with Range, up to 8 attempts (5 s, doubling, at most 60 s apart). `results.csv` reports `Attempts` and `Stalls`. Local write failures are never retried. A partial file left after the last attempt resumes next time. Timeouts are reported as errors (`RequestTimeout`), not as cancellations.

Most expected operational errors are reported per file. Free space is checked before the first transfer; if it is short, the whole run is refused with `DiskFull` and nothing is replaced. `SignInRequired`, `RetryLater`, `ManifestWriteFailed` and `MetadataStoreCorrupt` stop the whole run: completed files are kept and, when the report can be written, files not yet processed are listed as `Cancelled`. Logs are in `%LOCALAPPDATA%\SharePointDiff\logs`. Expand **Technical details & cause** and use **Copy error** for the exact operation, path, root cause, HTTP status/request ID, log and stack trace. Unexpected programming exceptions stop processing and terminate the application with exit code `1` after the diagnostic dialog is closed; they are not swallowed to continue running.

| Error | What to do |
|---|---|
| AuthenticationFailed / AADSTS | Check the tenant, Client ID, redirect URI, account, MFA and granted permissions; do not turn off security policies |
| SignInRequired | The saved sign-in is missing or expired; click **Sign in & connect**, or **Sign in** on the card |
| WriteScopedApp | The Client ID has more than confirmed read access; use a dedicated read-only app |
| AuthNetworkFailed | The Microsoft sign-in service cannot be reached; check the network and try again |
| TokenCacheUnavailable | The saved sign-in cannot be read or written; sign in again and, if that fails, click **Sign out on this computer** under **⚙ Settings → Sign-in and profile…** first |
| SignInAccountChanged | Graph and SharePoint were signed in with different accounts; use the same account for both |
| AccessDenied | Check both the account's access and the app's delegated permissions |
| InvalidSite / InvalidRoot / InvalidProfile | Check the site URL, the local folder and the sign-in profile |
| LibraryFolderCollision / LibraryMappingsInvalid | Check the reported IDs and folders, back up and correct `library-mappings.json` (see [Backups, metadata and reports](#backups-metadata-and-reports)) |
| ReadLibraryFailed / IncompleteInventory / CountChanged / UnscannedLibrary | A library was not read completely or changed during the scan. Compare again; if it persists, choose **⚙ Settings → Advanced → Read the full SharePoint inventory and metadata again** |
| MetadataIncomplete | Some columns could not be read; the file was not updated |
| LocalReadFailed / LinkBlocked | A local file or folder could not be read, or is a symbolic link/junction; links are not followed |
| FileChanged | The local file changed or appeared after the scan; compare again |
| RemoteChanged | Review the old and new values in the details, then click **Compare this file again** |
| RemoteMissing | The file is no longer on SharePoint or no longer visible to the account; compare again |
| DownloadSizeMismatch | The download size differs from the size SharePoint reported; it was not installed. See the byte counts in the report |
| HashMismatch | The bytes do not match the expected hash. Check the stage and paths in the error details before trying again |
| FileIoError | Close the open document; check write access and free space |
| DiskFull | Not enough room for the staged copy, the installation and the backups. Nothing was replaced; free space or select fewer files |
| PathCollision / InvalidPath | Check Unicode names, a file and folder with the same name, and names Windows does not allow; nothing is renamed automatically. A damaged character in a local name is shown as `[U+D800]`: that file or folder is not read, and all others are still compared. Rename it, then compare again |
| WorkspaceBusy | Another scan or sync is using the folder; wait and try again. The command line waits up to 2 minutes before it reports this |
| RequestTimeout / ServiceUnavailable | Slow network or busy SharePoint; try again later |
| RetryLater | SharePoint asked for a longer wait than the app allows (15 minutes in the main window); try again after the time in the error details |
| DownloadStalled / DownloadInterrupted | The downloaded part is kept; run again to resume |
| StaleInstallTemp | A temporary file from an interrupted run; check it, then delete it yourself |
| InterruptedCommit | An earlier update was interrupted. See `recovery-reviewed.json` in that run and compare the current file with `backups/` and `replaced/` |
| CommitPathConflict | Another program changed the destination during the replacement. Review the copy in `replaced/` and the backup before restoring |
| ManifestWriteFailed / MetadataStoreCorrupt | Data in `_SPDiff` could not be written or read. Check write access and free space, keep the folder as it is and see the file named in the details |
| HashCacheInvalid | Saved hashes cannot be used (also after the folder path changed); the app reads the files again by itself |
| HashCacheMismatch | The idle check found contents that do not match the saved hash; compare again before updating |
| SettingsRead / SettingsWrite / SettingsBusy | The configuration in `%LOCALAPPDATA%\SharePointDiff` could not be read or written; see [History, profiles and moving to another PC](#history-profiles-and-moving-to-another-pc). If `SettingsWrite` names `library-selection.json` in `_SPDiff`, the comparison is still valid; only the library group in that file was not saved. Close the program that holds the file or check write access, then compare again |
| AgentNotReady | The saved library selection for this site and folder is missing or damaged. Click **Compare** in the main window to save it again; in the CLI, pass `--library` |
| BackgroundCheckOff | The Windows sign-in check is off while the tray icon still runs. Finish a Compare without issues and turn the option on again, or choose **Exit** in the tray menu |
| PinnedTargetChanged | The pinned connection or libraries changed after the check; nothing was downloaded. Click **Retry** on the card |
| PinnedHistoryMissing / PinnedProfileMissing / PinnedLibraryMissing | The pinned connection, profile or library is gone. Connect again, choose the profile and libraries, turn the option off, Compare, then turn it on again |
| NoLibrariesSelected | There is no library to compare. Select at least one; in the CLI, run `libraries` and pass `--library` |

### Check at Windows sign-in

The **Check for changes when I sign in to Windows** option in **⚙ Settings** keeps a local copy ready for when M365 online is slow. It can be turned on only while connected, after a Compare of the current site, folder and library selection that finished **without any issue** (compare again after restarting the app or changing the libraries). It also needs a read-only app, no `SPDIFF_SETTINGS_PATH` and non-demo mode. It takes effect at the next Windows sign-in.

1. The app registers its own `HKCU\...\CurrentVersion\Run` entry (`"<exe>" --agent`): no admin rights, no Windows service.
2. About 60 s after sign-in the tray agent waits for the network (up to 15 min) and uses the saved sign-in.
3. It scans, at low priority, only the libraries pinned when you enabled the check. To change the target, turn the check off, compare the new group, then enable it again. Transient failures are retried up to 5 times (after 1, 2, 5, 10 and 15 minutes) within a 60-minute limit.
4. It does not re-check on unlock or resume from Sleep; use **Check now** in the tray menu.

The card (bottom-right) shows:
- new and updated files with sizes;
- **files that differ from the last synced copy** (changed on both sides, changed only on this computer, never synced), naming up to 5;
- the number of files skipped by the folder rules, if any;
- items to review, new or unreadable libraries, and the download and backup estimate.

**Sync** downloads every missing file and **replaces every differing file, including your local edits**, except files in skipped folders, always after a verified backup. **Details** opens the main window in Keep-local mode. **Later** does nothing.

With no changes only the tooltip is updated, except that a scan with issues (such as an unreadable library) shows a problem card and a previous library folder raises a Windows notification. When there are changes, the previous-folder warning is shown on the card itself.

Nothing is written to the folder before you click Sync. When the saved sign-in has expired the icon turns amber and a Sign-in card appears; the browser opens **only when you click**.

Keep the exe in a stable folder such as `%LOCALAPPDATA%\Programs\SharePointDiff`. After moving it, choose **Exit** in the tray menu of the old copy, open the new copy, click **Sign in & connect** and **Compare**, and once Compare finishes without any issue click **Use this copy**.

Before using the option:
- pin the tray icon;
- exit the agent before republishing;
- remove v1.0 copies, which ignore the folder lock;
- unblock a downloaded ZIP.

To turn the check off, untick the option (always possible, even when the conditions for turning it on no longer hold); this removes the Run entry. **Exit** in the tray menu only stops the agent for the current Windows session; it starts again at the next sign-in. **Check now** stops a logon check that is waiting for the network or a retry and checks at once. A Compare, a Download or a change of the folder rules in the main window drops the agent's out-of-date prompt. After a stopped or partly failed Sync the tray tooltip says the sync is incomplete (or asks you to sign in if the sign-in expired), never up to date. If the sync stopped because the sign-in expired, the notification is titled "Microsoft sign-in required"; otherwise it is still titled "Sync finished", so read its text for the stop or the error count.

Version 1 supports commercial SharePoint Online and current file versions only. It does not upload, synchronize permissions or download version history/comments. Validate replacement on a separate test folder before using a new production mirror.

### Command line

Double-click SharePointDiff.exe to open WPF or run it in CMD or PowerShell. On Windows 11 24H2 or later, Explorer starts WPF without a console window. Older versions may briefly display a console. Run SharePointDiff.exe --help for ASCII English instructions or --gui to open WPF from a terminal.

~~~powershell
.\SharePointDiff.exe profile list
$site = 'https://contoso.sharepoint.com/sites/Engineering'
$root = 'D:\Mirrors\Engineering'
.\SharePointDiff.exe libraries --site $site --root $root
$plan = 'D:\Plans\engineering.json'
.\SharePointDiff.exe compare --site $site --root $root --overwrite ask --save-plan $plan
.\SharePointDiff.exe apply --plan $plan
~~~

Use profile add NAME --tenant ID --client-id GUID to create an Entra profile and profile use NAME to select it. Repeat --library with IDs from the libraries command to choose libraries; without it the scope saved for that site and folder is used, or all visible document libraries when nothing is saved. Repeat --file, or pass --files-from with a UTF-8 text file that has one path per line; each path is relative to the mirror folder and starts with the library folder, for example Docs/Handover.pdf. Only the listed paths are compared. Help, questions and messages in the terminal are ASCII English, so accented file names can appear as \uXXXX there; names on disk, in reports and in parsed JSON keep their Unicode. Use --full-remote to request a complete inventory. The default keep mode adds missing files only. ask reviews differences one at a time, selected replaces explicit differences, and all replaces all eligible differences in scope. **The CLI does not apply the folder rules**, so keep and all include files in those folders. Use apply without --plan to compare and apply in the same sign-in session. The CLI skips saved-plan entries that changed and reports them for review.

Omit --site, --root or --profile to use saved values: site and folder come from the newest connection in history.json, and the profile is the default one, set by profile use or by **Save profile** in the app. **Pass --site and --root together.** If you give only one, the other comes from the newest connection even when that connection belongs to a different site. With a saved profile, libraries, compare and apply without --plan record the site and folder as the newest connection. A compare that finishes without issues and has no file filter also saves the library scope, including one chosen with --library. Use --tenant and --client-id instead of --profile for a one-off connection that is not recorded. The mirror folder must already exist. It can be on a network share, written as `\\server\share\folder`. Do not use the letter of a mapped network drive (such as Z:): files that already exist there are reported as `OutsideRoot`. On a network share saved hashes are not used: every full compare reads the contents of every file in the selected libraries again over the network, so it is slower than on a fixed NTFS drive in the computer.

If history.json is busy or damaged, a command that has both --site and --root still runs, keeps its result and adds a warning. A damaged file is never overwritten. Only apply and compare --save-plan stop with exit code 2 when the damaged file hides which libraries were saved and the command has no --library, --file or --files-from; pass --library then. Any other compare reads every library in that case.

If another operation is using the folder, the command waits up to 2 minutes before it reports WorkspaceBusy. apply keeps the folder locked from the comparison to the end of the download, also while it asks about each file.

Use --non-interactive --format json with a valid saved sign-in for scripts. Redirected input or output also disables prompts and browser sign-in. --overwrite ask is then rejected with exit code 2; use keep, selected (with --file or --files-from) or all. A FullControl profile is available interactively for one process only. JSON uses stdout and progress uses stderr. The result has schemaVersion, command, exitCode, data, message, reportDirectory, error, permissions and warnings (usually empty). Check exitCode first: error is null when the command finishes with items to review (exit code 4), or when apply is cancelled or has to stop after it has started (data.stopReason gives the reason for a stop). Items to review are in data.issues and data.entries for compare, or in data.scan.issues, data.scan.entries, data.skipped and data.transfers for apply. Unicode filenames and metadata remain intact. Add --exit-code to compare to get exit code 10 when entries do not match. Use --rehash-all to read all local content again. --save-plan needs a new file path outside the mirror folder. Ctrl+C stops the operation and allows an active commit to finish verification and journaling.

The CLI also asks nothing and opens no browser when nobody can see its window: a program started without a console, a hidden console, or a background task outside the session of a signed-in user. On a locked PC or over SSH it can still ask questions but does not open the browser. Always pass --non-interactive in scheduled tasks, because a visible command window counts as a person being there.

Without a console, with a hidden one, or in a background task outside a user's session, the CLI also writes its output to `%LOCALAPPDATA%\SharePointDiff\logs`: the result to `cli-*.out.txt`, progress and warnings to `cli-*.err.txt`. The newest 20 runs are kept. Output that is already redirected is not copied. These files contain your paths and file names.

| Exit code | Meaning |
|---|---|
| 0 | Completed. |
| 1 | Unexpected fault. Check the stage and the log. |
| 2 | Invalid arguments, configuration or saved plan. |
| 3 | Sign-in required or access denied. |
| 4 | Some items failed, are unverified or need another review. |
| 5 | The operation could not run or had to stop, for example because the folder is locked, the disk is full or the service is unavailable. |
| 10 | compare --exit-code completed and found entries that do not match: missing files, differing files or files that exist only on this PC. Errors or unverified entries return 4 instead. |
| 130 | Cancelled. Check the report for files that were completed. |

<!-- lang:all -->

## Tác giả, giấy phép và mã nguồn / Authors, license and source

- **Tác giả / Authors:** Vũ Mạnh Quân (taladinhcao@gmail.com) & Trong-Nghia Be (benghia1st@gmail.com)
- **Giấy phép / License:** [MIT](LICENSE) · [Thư viện đi kèm / Third-party notices](THIRD-PARTY-NOTICES.md)
- **Có gì mới / What's new:** [Changelog](https://github.com/qwerty78456/SharePointDiff/blob/main/CHANGELOG.md)
- **Kiểm chứng / Verification:** [Báo cáo kiểm chứng / Verification report](docs/Verification.md)
- **Dành cho người phát triển / For developers:** [Build, kiểm thử, Git / Build, tests, Git](https://github.com/qwerty78456/SharePointDiff/blob/main/docs/Development.md)
