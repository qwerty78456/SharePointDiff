# Verification / Báo cáo kiểm chứng

## 1.6.1 — Báo cáo So sánh cũ, tên tệp có ký tự hỏng và chạy tự động / Old Compare reports, damaged file names and unattended runs

| Lượt chạy / Run | Kết quả / Result |
|---|---|
| Build Release | 0 lỗi, 0 cảnh báo / 0 errors, 0 warnings |
| Kiểm thử tự động / Automated tests | 808 đạt, 0 lỗi, 0 bỏ qua / 808 passed, 0 failed, 0 skipped |
| `Smoke.ps1` trên bản publish một tệp / on the single-file publish | 6/6 mục đạt / 6 of 6 checks passed |
| `CliSmoke.ps1` trên bản publish một tệp / on the single-file publish | 17/17 mục đạt / 17 of 17 checks passed |
| `HistorySmoke.ps1` trên bản publish một tệp / on the single-file publish | 9/9 mục đạt / 9 of 9 checks passed |

- **Xoá báo cáo cũ.** Các ca mới kiểm tra: giữ 3 báo cáo đầy đủ mới nhất; lượt **So sánh lại tệp này** và báo cáo viết dở không đẩy báo cáo đầy đủ ra ngoài; thư mục của lượt tải về, thư mục có tệp lạ, thư mục con hoặc liên kết không bị đụng tới; báo cáo đang mở được giữ nguyên cả bộ; báo cáo hiện tại luôn được giữ, kể cả khi đồng hồ máy từng sai; lượt tải về dọn trước khi kiểm tra dung lượng trống; lượt chỉ kiểm tra vài tệp và lượt kiểm tra khi đăng nhập Windows không xoá gì.
- **Tên tệp có ký tự hỏng.** Các ca mới dùng tệp và thư mục thật trên NTFS với tên chứa nửa cặp surrogate: So sánh, kiểm tra khi đăng nhập Windows, tải tệp vào cùng thư mục và **So sánh lại tệp này** đều hoàn tất; tệp đó được báo là `InvalidPath` và còn nguyên. Thư mục đồng bộ có tên như vậy bị từ chối.
- **Smoke demo.** Kiểm tra thêm: dòng ước tính khi mọi tệp hoặc một phần tệp có sẵn trên máy, hàng không bị lệch khi ô đầu hàng của WPF hiện nhầm, thẻ ở khay nêu tên tệp cần đổi.
- **Phiên đăng nhập.** Các ca mới dùng máy chủ đăng nhập giả lập: mất mạng, lỗi 503, bấm huỷ và đóng trang đăng nhập đều giữ phiên đã xác nhận chỉ đọc; phiên có quyền ghi, đổi tài khoản, trang đăng nhập đã hoàn tất nhưng chưa kiểm tra được đủ hai dịch vụ, và phiên mà tệp trạng thái không xác nhận đều bị xoá. Có ca mô phỏng nhiều tiến trình chạy cùng lúc (mỗi tiến trình là một đối tượng đăng nhập riêng trong cùng tiến trình kiểm thử, dùng chung thư mục lưu phiên), trang đăng nhập bị tắt giữa chừng, trang thứ hai bị đóng và tệp đang bị khoá. Giới hạn đã biết: bản cũ hơn không cập nhật tệp trạng thái, nên đừng dùng bản cũ song song hoặc quay lại dùng nó sau khi đã dùng bản này.
- **Chạy tự động.** Thư mục mạng được thử qua `\\localhost`, gồm ghi đè có sao lưu và thiếu dung lượng. Các ca khác: chờ khoá, huỷ khi đang chờ, khoá giữ đến khi tải xong, `history.json` bận hoặc hỏng. `CliSmoke.ps1` chạy EXE không có console, với console ẩn và với cửa sổ bình thường. Đã thử tay trong một terminal ConPTY và qua winpty. Phần này được rà soát độc lập nhiều lượt; các lỗi do bản sửa gây ra đã được sửa.
- **Chưa kiểm thử.** Site SharePoint và đăng nhập Microsoft thật, nhiều tiến trình thật (cửa sổ và dòng lệnh) dùng chung phiên đăng nhập đã lưu, thư mục `_SPDiff` thật, Task Scheduler ở phiên nền, SSH, máy đang khoá, máy chủ tệp thật, Windows cũ hơn 11 24H2. Các mục chưa kiểm thử của 1.6.0 vẫn còn nguyên.

- **Deleting old reports.** The new cases check that the 3 newest full reports stay; that **Compare this file again** and unfinished reports do not push out a full one; that folders of download runs and folders with any other file, a subfolder or a link are not touched; that a report in use keeps all its files; that the current report always stays, even if the clock was once wrong; that a download run cleans up before it checks the free space; and that a check of a few files or at Windows sign-in deletes nothing.
- **File names with a damaged character.** The new cases use real NTFS files and folders whose names contain half a surrogate pair: Compare, the check at Windows sign-in, a download into the same folder and **Compare this file again** all finish; the file is reported as `InvalidPath` and stays as it was. A sync folder with such a name is refused.
- **Demo smoke.** It now also checks the estimate when all or some of the files are already on this computer, that rows stay in line when WPF wrongly shows a row header, and that the tray card names the file to rename.
- **The saved sign-in.** The new cases use a simulated sign-in server: a lost network, a 503 error, cancelling and closing the sign-in page all keep a session that was seen read-only; a session with write permissions, a change of account, a completed sign-in page whose session could not be checked for both services, and a session that the state file does not confirm are all deleted. There are cases that simulate processes running at the same time (each one is a separate sign-in object inside the test process, and they share one cache folder), a sign-in page cut off half-way, a second page that is closed, and locked files. Known limit: an older version does not update the state file, so do not use it beside this version or go back to it afterwards.
- **Unattended runs.** A network share is tested through `\\localhost`, with a replacement and its backup and with too little free space. Other cases: waiting for the lock, cancelling the wait, the lock held to the end of the download, and a busy or damaged `history.json`. `CliSmoke.ps1` starts the EXE without a console, with a hidden one and in a normal window. A ConPTY terminal and winpty were tried by hand. This part had several independent reviews, and the defects that the fixes themselves had caused were fixed.
- **Not tested.** A live SharePoint site and a real Microsoft sign-in, real separate processes (the window and the command line) sharing the saved sign-in, a real `_SPDiff` folder, Task Scheduler in the background session, SSH, a locked PC, a real file server, and Windows older than 11 24H2. What was not tested for 1.6.0 is still open.

[Ghi chú phát hành / Release notes](releases/v1.6.1.md)

## 1.6.0 — Giao diện, bỏ qua thư mục, tài liệu và bộ nhớ / Interface, folder rules, documentation and memory

| Lượt chạy / Run | Kết quả / Result |
|---|---|
| Build Release | 0 lỗi, 0 cảnh báo / 0 errors, 0 warnings |
| Kiểm thử tự động / Automated tests | 727 đạt, 0 lỗi, 0 bỏ qua / 727 passed, 0 failed, 0 skipped |
| Smoke demo trên bản build (cửa sổ chính, khay) / Demo smoke on the build output (main window, tray) | Đạt / Passed |
| `Smoke.ps1` trên bản publish một tệp / on the single-file publish | 6/6 mục đạt / 6 of 6 checks passed |
| `CliSmoke.ps1` trên bản publish một tệp / on the single-file publish | 14/14 mục đạt / 14 of 14 checks passed |
| `HistorySmoke.ps1` trên bản publish một tệp / on the single-file publish | 9/9 mục đạt / 9 of 9 checks passed |

Ba bộ smoke được chạy lại trên EXE đã đóng gói, và kết quả đó được công bố cùng bản phát hành. The three suites are run again on the packaged EXE, and that result is published with the release.

- **Ca mới.** 549 ca của 1.5.0 vẫn đạt và có thêm 178 ca:
  - quy tắc bỏ qua thư mục: chữ hoa/thường, dấu, Unicode, regex khớp toàn bộ tên, tên thư mục ở mọi cấp, quy tắc theo site và thư viện, biểu thức có số lần lặp quá lớn, tệp quy tắc hỏng;
  - tệp trong thư mục bị bỏ qua không vào kế hoạch, kể cả khi ghi đè tất cả; **Đồng bộ** ở khay không tải chúng, kể cả khi quy tắc được lưu sau lần kiểm tra; bản đã tải của chúng trong cache không bị dọn; dòng lệnh không áp dụng quy tắc;
  - dữ liệu SharePoint ở dạng gọn trong bộ nhớ ghi ra tệp giống từng byte với 1.5.0;
  - bộ đọc Markdown: cú pháp, liên kết được phép mở, đầu vào bất thường; mọi tài liệu nhúng chỉ dùng cú pháp hiển thị được và không có liên kết hỏng.
- **Smoke demo.** Kiểm tra thêm: năm ô số liệu, ngăn **Thông tin tệp** mở và đóng, tích ô không chọn hàng, căn chỉnh và chuyển ngôn ngữ, menu **Cài đặt**, ô **Bỏ qua thư mục** với 1.248 tệp, cửa sổ quy tắc (kể cả khi thêm năm quy tắc trên màn hình thấp), cửa sổ hồ sơ (đóng là huỷ, lưu không đổi gì thì giữ danh sách), cửa sổ tài liệu, trả bộ nhớ sau thao tác, giải phóng cửa sổ đã đóng, thông báo đã đóng và kế hoạch của lượt tải đã xong. Ở cửa sổ 960×680 và 1366×696, với lỗi dài và phần kết nối mở, hai hàng của danh sách, các nút và dòng trạng thái vẫn nhìn thấy được. Màn hình thấp ở đây chỉ được giả lập.
- **`HistorySmoke.ps1`.** Có thêm hai ca: tệp quy tắc hỏng (cửa sổ báo lỗi cả sau một lượt So sánh với máy chủ giả, không lưu đè tệp hỏng) và kết nối có hồ sơ không còn tồn tại.
- **Đo bộ nhớ.** Mirror giả lập 30.512 tệp trong hai thư viện, 38.212 bản ghi manifest, máy chủ SharePoint giả lập trong bộ nhớ. Chương trình đo dạng console chạy phần lõi của từng phiên bản, mỗi kịch bản trong một tiến trình riêng. Bộ nhớ riêng, tính bằng MiB (1.048.576 byte):

  | Thời điểm | 1.5.0 | 1.6.0 |
  |---|---|---|
  | Lúc cao nhất ở lần So sánh đầu (3 kịch bản) | 876–894 | 648–651 |
  | Sau khi So sánh | 886 | 255 |
  | Trong khi Thực hiện; lúc cao nhất | 1.334; 1.343 | 631; 638 |
  | Sau khi Thực hiện | 1.343 | 269 |
  | Lúc cao nhất ở lần So sánh thứ hai | 1.538 | 647 |
  | Khay, sau khi kiểm tra xong | 863 | 19 |

  Trong cùng phép đo, So sánh không chậm đi: 3,50–3,64 giây so với 4,15–4,24 giây khi không xuất báo cáo, 8,14–8,36 giây so với 8,72–8,92 giây khi có báo cáo. Cửa sổ WPF dùng thêm khoảng 90–100 MiB theo ước tính.
- **Tương thích.** Manifest do lõi 1.6.0 ghi được lõi 1.5.0 đọc và ghi lại giống từng byte, và ngược lại. Manifest, bản kiểm kê, nhật ký, `scan.json` và `plan.json` do hai bản ghi từ cùng dữ liệu cũng giống từng byte.
- **Chưa kiểm thử.**
  - Site SharePoint và đăng nhập Microsoft thật, kể cả nút **Đăng xuất khỏi máy này** và một lượt **Đồng bộ** từ khay.
  - Bộ nhớ trên thư mục thật và trong cửa sổ thật.
  - Tên thư mục bản ghi cuộc họp Teams trên tenant đang dùng.
  - Giao diện tương phản cao; thu phóng 125 % và 150 % trên màn hình thật; trình đọc màn hình.
  - Bấm phím F1 thật và mở liên kết bằng trình duyệt thật (smoke gọi thẳng lệnh và thay trình duyệt bằng hàm giả).
  - Nút **Tạo lại** cho `skip-folders.json` trong cửa sổ **Lịch sử** (phần phục hồi bên dưới đã có ca kiểm thử).

- **New cases.** The 549 cases of 1.5.0 still pass, and 178 were added:
  - folder rules: case, accents, Unicode, expressions that match the whole name, folder names at any level, rules per site and library, expressions with a huge repeat count, a damaged rules file;
  - files in skipped folders never enter a plan, not even with replace all; **Sync** in the tray does not download them, also when a rule is saved after the check; their cached downloads are not cleaned up; the command line ignores the rules;
  - SharePoint data kept in compact form in memory gives files that are byte for byte those of 1.5.0;
  - the Markdown reader: syntax, which links may open, hostile input; every embedded document uses only syntax that can be shown and has no broken link.
- **Demo smoke.** It now also checks: the five figures, opening and closing the **File details** pane, ticking without selecting the row, alignment and language switching, the **Settings** menu, the **Skip folders** box with 1,248 files, the rules window (also with five rules on a low screen), the profile window (Close cancels, saving without a change keeps the list), the documentation window, memory returned after an operation, and the release of a closed window, a closed notification and the plan of a finished download run. In windows of 960×680 and 1366×696, with a long error and with the connection panel open, two rows of the list, the buttons and the status line stay visible. The low screens were only simulated.
- **`HistorySmoke.ps1`.** Two cases were added: a damaged rules file (the window still says so after a Compare against a simulated server, and never saves over the damaged file) and a connection whose profile no longer exists.
- **Memory measurement.** A synthetic mirror of 30,512 files in two libraries, 38,212 manifest records and an in-memory simulated SharePoint server. A console program ran the core of each version, each scenario in its own process. Private memory in MiB (1,048,576 bytes):

  | Moment | 1.5.0 | 1.6.0 |
  |---|---|---|
  | Highest during the first Compare (3 scenarios) | 876–894 | 648–651 |
  | After Compare | 886 | 255 |
  | During Apply; highest | 1,334; 1,343 | 631; 638 |
  | After Apply | 1,343 | 269 |
  | Highest during a second Compare | 1,538 | 647 |
  | Tray, after its check | 863 | 19 |

  In the same measurement Compare did not get slower: 3.50–3.64 s against 4.15–4.24 s without reports, and 8.14–8.36 s against 8.72–8.92 s with reports. The WPF window uses about 90–100 MiB more, by estimate.
- **Compatibility.** The 1.5.0 core read a manifest written by the 1.6.0 core and wrote it back byte for byte, and the other way round. The manifest, inventory, journals, `scan.json` and `plan.json` that both versions wrote from the same data are identical too.
- **Not tested.**
  - A live SharePoint site and a real Microsoft sign-in, including **Sign out on this computer** and a **Sync** from the tray.
  - Memory on a real folder and in the real window.
  - The name of the Teams recordings folder on the tenant in use.
  - High-contrast themes; 125% and 150% scaling on a real screen; screen readers.
  - A real F1 key press and links opening in a real browser (the smoke run calls the command directly and replaces the browser with a stand-in).
  - The **Recreate** button for `skip-folders.json` in the **History** window (the recovery behind it has test cases).

[Ghi chú phát hành / Release notes](releases/v1.6.0.md)

## 1.5.0 — Bộ nhớ, sắp xếp và thông số kỹ thuật / Memory, sorting and technical information

- **Build và kiểm thử.** Bản Release có 0 lỗi và 0 cảnh báo. Cả 549 ca kiểm thử tự động đều đạt, hai lần liền (251 ca của 1.4.1 và 298 ca mới).
- **Ca mới.** Gồm:
  - manifest đọc và ghi theo luồng; lịch ghi lại manifest (không ghi trước 60 giây hoặc 2.000 tệp); phục hồi sau sự cố giữa hai lần ghi;
  - manifest, nhật ký và bộ đếm bị hỏng (cắt cụt, rỗng, toàn byte 0, bản ghi `null`, định dạng mới hơn) báo `MetadataStoreCorrupt` và không bị ghi đè;
  - phân loại **Đã sửa trên máy** bằng dữ liệu tóm tắt của lần quét cho kết quả giống hệt cách 1.4.1 đọc lại manifest, kể cả tên tệp khác hoa thường hoặc dạng Unicode;
  - mọi tệp JSON đọc giống nhau ở hai phía ngưỡng 1 MiB, với mọi kiểu mã hoá có BOM và cả byte UTF-8 hỏng;
  - định dạng đầu ra JSON của CLI không đổi; kế hoạch đã lưu lớn hơn 1 MiB; `library-selection.json` hỏng; lời giải thích cho mọi mã lỗi CLI có thể in ra;
  - hai mã lỗi mới của khay, tệp tài nguyên trung tính, phiên bản trong `app.manifest`.
- **Smoke Windows.** `Smoke.ps1` (cửa sổ chính, khay, hai lượt lỗi có chủ đích, không tạo cấu hình, không đổi gì ngoài `tmp\`), `CliSmoke.ps1` (14 bước) và `HistorySmoke.ps1` (6 trạng thái danh mục, cửa sổ Thông số kỹ thuật, lưu hồ sơ đồng thời) đều đạt trên bản publish một tệp. Smoke giao diện nay kiểm tra thêm: sắp xếp cột dung lượng theo byte, chân cửa sổ đã chuyển vào **Cài đặt**, cửa sổ Thông số kỹ thuật (một bản, tự cập nhật, mở lại khi đang thu nhỏ), định dạng số theo ngôn ngữ và độ tương phản của nút chính khi rê chuột và nhấn.
- **Đo bộ nhớ.** Manifest giả lập 26.000 bản ghi, 376,2 MB theo định dạng 1.4.1 (cỡ bằng manifest thật của một thư viện khoảng 30.000 tệp). Mỗi phép đo chạy trong một tiến trình riêng:

  | Thao tác | 1.4.1: RAM riêng lúc đỉnh | 1.5.0: RAM riêng lúc đỉnh | Ghi chú |
  |---|---|---|---|
  | Nạp manifest | 3.321 MB | 618 MB | cấp phát 3.777 MB so với 538 MB |
  | Nạp, sửa một bản ghi, ghi lại | 3.355 MB | 614 MB | tệp ghi ra 376,2 MB so với 286,5 MB |
  | Thực hiện mô phỏng 400 tệp | 5.843 MB | 620 MB | ghi manifest 8 lần (3.042 MB) so với 1 lần (296 MB) |

- **Tương thích hai chiều.** 1.4.1 và 1.5.0 đọc manifest do bản kia ghi với nội dung trùng khớp. Sau khi một bản bị ngắt giữa lượt Thực hiện, bản kia phát lại nhật ký và cho cùng kết quả.
- **Kiểm thử đối kháng.** Năm nhóm kiểm thử độc lập tìm ra và đã sửa:
  - nút chính khó đọc khi rê chuột;
  - byte UTF-8 hỏng trong tệp lớn gây lỗi lập trình ở lần So sánh sau;
  - bản ghi `null` trong manifest;
  - cửa sổ Thông số kỹ thuật không mở lại khi đang thu nhỏ.

  Cũng đã sửa vài lỗi có từ trước:
  - manifest hoặc nhật ký hỏng gây lỗi lập trình;
  - `library-selection.json` có ID `null` gây lỗi lập trình và làm CLI tải cả thư viện không được chọn;
  - CLI thiếu lời giải thích cho 17 mã lỗi;
  - một lần ghi manifest thất bại chặn ghi nhật ký của tệp đã cài xong.
- **Phạm vi.** Chưa kiểm thử trên tenant SharePoint thực tế và chưa đo RAM trên thư mục thật.

- **Build and tests.** The Release build had zero errors and warnings. All 549 automated tests passed twice in a row (the 251 of 1.4.1 plus 298 new ones).
- **New cases.** They cover:
  - streamed manifest reads and writes; the checkpoint schedule (no rewrite before 60 seconds or 2,000 files); recovery after a crash between checkpoints;
  - damaged manifests, journals and counters (truncated, empty, zero-filled, a `null` record, a newer format) reporting `MetadataStoreCorrupt` and never being overwritten;
  - **Locally changed** classified from the scan's digest exactly as 1.4.1 did by reloading the manifest, including paths that differ by case or Unicode form;
  - every JSON file reading the same on both sides of the 1 MiB threshold, in every encoding with a byte-order mark and with invalid UTF-8 bytes;
  - an unchanged CLI JSON output contract; saved plans above 1 MiB; a damaged `library-selection.json`; an explanation for every error code the CLI can print;
  - the two new tray error codes, the neutral resources and the `app.manifest` version.
- **Windows smoke suites.** `Smoke.ps1` (main window, tray, two deliberate faults, no settings created, nothing outside `tmp\` changed), `CliSmoke.ps1` (14 steps) and `HistorySmoke.ps1` (6 catalog states, the technical information window, concurrent profile saves) passed on the single-file publish. The UI smoke now also checks: size columns sorting by bytes, the footer moved under **Settings**, the technical information window (one instance, live refresh, restored when minimized), numbers formatted in the UI language, and the contrast of primary buttons on hover and press.
- **Memory measurement.** A synthetic manifest of 26,000 records and 376.2 MB in the 1.4.1 format (the size of the real manifest for a library of about 30,000 files). Each measurement ran in its own process:

  | Operation | 1.4.1 peak private memory | 1.5.0 peak private memory | Notes |
  |---|---|---|---|
  | Load the manifest | 3,321 MB | 618 MB | 3,777 MB allocated against 538 MB |
  | Load, change one record, write back | 3,355 MB | 614 MB | file written 376.2 MB against 286.5 MB |
  | Simulated 400-file Apply | 5,843 MB | 620 MB | manifest written 8 times (3,042 MB) against once (296 MB) |

- **Two-way compatibility.** 1.4.1 and 1.5.0 read each other's manifests with identical content. After either version was stopped in the middle of an Apply, the other replayed its journals and produced the same result.
- **Adversarial testing.** Five independent testing passes found these, now fixed:
  - primary buttons hard to read on hover;
  - an invalid UTF-8 byte in a large file causing a programming fault at the next Compare;
  - a `null` record in the manifest;
  - the technical information window not coming back when minimized.

  Some older defects were fixed too:
  - a damaged manifest or journal causing a programming fault;
  - a `library-selection.json` with `null` IDs causing a programming fault and widening a CLI apply to unselected libraries;
  - 17 CLI error codes without an explanation;
  - one failed manifest checkpoint blocking the journal of a file that was already installed.
- **Scope.** Not yet tested on a live SharePoint tenant, and memory has not been measured on a real mirror.

[Ghi chú phát hành / Release notes](releases/v1.5.0.md)

## 1.4.1 — Ánh xạ thư viện và bản kiểm kê / Library mappings and inventory

- **Build và kiểm thử.** Bản Release có 0 lỗi và 0 cảnh báo. Cả 251 ca kiểm thử tự động và ba nhóm smoke test CLI, lịch sử và giao diện Windows/khay đều đạt. Kiểm thử ánh xạ bao phủ thư viện tạm vắng, đổi tên, xung đột tên thư mục, cảnh báo từ dữ liệu lịch sử và hủy kế hoạch đang chờ ở khay.
- **Phục hồi và hiệu năng.** Thử giữ tệp tổng hợp ở chế độ chỉ đọc chia sẻ, gây hai lần ghi thất bại, rồi nhả khóa và mở lại trình đọc. Lần quét thường tiếp theo sửa bản tổng hợp bằng delta đã lưu. Khi dữ liệu giống hệt, lượt quét chỉ đọc 256 byte đầu snapshot, ghi 0 byte vào snapshot và gửi 0 yêu cầu lấy metadata.
- **Phạm vi.** Kiểm thử bản vá dùng HTTP giả lập và thư mục Windows cách ly. Kiểm chứng trên tenant SharePoint thực tế của bản vá vẫn đang chờ.

- **Build and tests.** The Release build had zero warnings and errors. All 251 automated tests and the CLI, history, and Windows desktop/tray smoke suites passed. Mapping coverage includes library visibility and renames, folder collisions, warnings from historical evidence, and clearing a stale sync plan in the tray.
- **Recovery and performance.** Two writes failed while a read-sharing handle held the snapshot open. After releasing the handle and recreating the reader, regular Compare repaired the snapshot from saved delta state. When inventory was unchanged, Compare read a 256-byte header, wrote zero snapshot bytes and sent zero metadata fetch requests.
- **Scope.** Patch tests use simulated HTTP and isolated Windows folders. Verification on a live tenant is pending for this patch.

[Ghi chú phát hành / Release notes](releases/v1.4.1.md) · [Chi tiết kiểm thử / Detailed test report](https://github.com/qwerty78456/SharePointDiff/blob/v1.4.1/docs/Bao-cao-kiem-thu-1.4.1.md)

## 1.4.0 — Configuration and standalone Windows release

- 226 automated tests passed. Coverage includes four independent catalog states, a legacy file and session folder on disk, idempotent manual import, schema or JSON errors, exclusive locks, a read-only file, recovery backups, concurrent writers, folder/site/profile separation, profile renaming, and missing pinned libraries.
- The Windows desktop smoke starts the published EXE from a directory containing only that file. It opens History with each catalog absent, present or damaged, expands a connection, selects an individual library and checks that Compare still requires a connection. The HTTP event counter observed zero requests during these checks. A desktop profile save and a separate CLI process both persisted their edits while contending for the same lock.
- The WPF smoke switches between Vietnamese and English, tests the 10,000-row view and tray. CLI smoke covers PowerShell, CMD, ASCII output and Unicode profile names. All test connections use synthetic data.
- The manual GitHub Actions workflow **Verify standalone Windows package** checks the SHA-256 of the release ZIP and extracts only its EXE. It runs the three smoke scripts on a fresh Windows runner with the machine-wide shared .NET frameworks temporarily removed from the runtime lookup directories. Check the run for the corresponding release tag and ZIP hash.

226 ca kiểm thử tự động và các lượt thử CLI, lịch sử, giao diện Windows/khay đã đạt. Các ca thử dùng danh mục và kết nối giả lập, gồm nhập cấu hình cũ, phục hồi tệp JSON và hai tiến trình lưu hồ sơ đồng thời.

## 1.3.2 — Chẩn đoán tải xuống / Transfer diagnostics

**Kiểm thử cách ly.** Cả 218 ca đạt. Máy chủ mô phỏng báo tệp Office 112.904.447 byte trong khi bản quét ghi 112.898.696 byte. Cả HTTP 200 trực tiếp và tải qua chuyển hướng đều dừng trước khi đọc nội dung. Các ca khác bao phủ HTTP 206/416, Range bị bỏ qua, tải quá một byte, hủy tải và kiểm tra riêng từng tệp. Ba đường WPF, PowerShell và CMD đều vượt qua kiểm thử nhanh.

**Thử giới hạn trên SharePoint.** Đọc metadata một PNG đã lỗi ở lần trước và xác nhận hash mới có sẵn. Tải một tệp Excel vào thư mục thử, nhận đúng 37.798 byte và xác minh QuickXorHash. Chưa xác nhận nguyên nhân của chênh lệch dung lượng ban đầu.

**Offline.** The Release suite passed 218 tests. A simulated Office download advertised 112,904,447 bytes for a file recorded as 112,898,696 bytes. Direct and redirected downloads both stopped before reading the body. The suite also covers HTTP 206/416, ignored ranges, oversized bodies, cancellation and targeted comparison. WPF, PowerShell and CMD smoke checks passed.

**Limited live check.** A metadata-only read found a QuickXorHash for a previously affected PNG. A small Excel file downloaded to an isolated folder in one attempt, returned exactly 37,798 bytes and matched its QuickXorHash. The cause of the original Office size mismatch remains unconfirmed.

## 1.3.1 — Phân trang metadata SharePoint

Đã tái hiện lỗi của 1.3.0 bằng REST giả lập. Lượt đầu đọc items theo bộ chọn thư viện có dấu nháy. Liên kết sang trang hai dùng %27 cho cùng dấu nháy. Bản cũ từ chối đường dẫn này ở PagesAsync, trước khi gửi yêu cầu đọc trang hai.

Bản vá đọc đủ metadata từ cả hai trang khi liên kết là URL đầy đủ hoặc đường dẫn tương đối. Kiểm thử giữ nguyên truy vấn $skiptoken và chặn 9 dạng liên kết không hợp lệ trước khi gửi yêu cầu sang trang tiếp theo. Một lỗi phân trang mới được báo bằng InvalidPagingLink, số trang, địa chỉ API đang đọc và lý do dừng. Chi tiết từ chối không ghi giá trị $skiptoken.

Toàn bộ 201 ca kiểm thử đạt. EXE lấy từ ZIP được thử lại trong PowerShell, CMD, cửa sổ WPF và khay hệ thống. Hồi quy phân trang dùng máy chủ giả lập, chưa thử lại trên hai thư viện thật đã báo lỗi.

The regression reproduces the 1.3.0 failure with a SharePoint REST continuation that escapes the list selector's quotes as %27. Both absolute and relative links to the same collection work. Nine invalid-link cases are rejected before any follow-up request. The 201 automated tests and packaged CLI/WPF smoke checks passed. The affected live libraries were not rescanned.

## 1.3.0 — WPF và dòng lệnh trong cùng một EXE

Trên Windows 11 24H2 (build 26100), EXE đã được thử qua ShellExecute từ một tiến trình không có console. Cửa sổ SharePoint Diff mở và đóng bình thường. AttachConsole xác nhận tiến trình WPF không được cấp console. Gọi không tham số từ console đang mở hiện trợ giúp và trả mã 0. Tín hiệu Ctrl+Break gửi riêng cho tiến trình CLI đang chờ khóa cấu hình trả mã 130 qua cùng bộ xử lý Ctrl+C.

- **190 kiểm thử tự động.** Phần mới kiểm tra ASCII trong JSON, Unicode sau khi giải mã, chọn từng tệp hoặc ghi đè toàn bộ phạm vi, hash bản sao lưu, tệp chỉ có trên máy, danh sách đã duyệt bị đổi, sai tài khoản hoặc thư mục, khóa trùng và dừng khi đang tải.
- **CMD, PowerShell và WPF.** CliSmoke.ps1 kiểm tra JSON qua pipe và chuyển hướng tệp, ERRORLEVEL, LASTEXITCODE, hồ sơ Unicode, trợ giúp ASCII và báo cần đăng nhập khi chạy tự động. Smoke.ps1 chạy bốn ca WPF/khay hệ thống/lỗi chủ đích với cấu hình riêng.
- **Data trên dữ liệu giả lập.** Lệnh compare tải 0 byte nội dung. Thực hiện danh sách đã duyệt dùng lại tệp trên máy cũng tải 0 byte và giữ bản nguồn.
- **Thử trên SharePoint.** Đăng nhập bằng EXE phát hành trong thư mục thử riêng. Microsoft Graph trả HTTP 403 khi liệt kê thư viện. Lượt thử CLI dừng trước khi quét và tải nội dung. Kết quả thử ở mục 1.2.0 bên dưới thuộc bản trước.

### English

On Windows 11 24H2 (build 26100), ShellExecute from a process without a console opened WPF. An AttachConsole probe confirmed that WPF had no console. Launching with no arguments from an existing console printed help and exited 0. A targeted Ctrl+Break, delivered through the CLI's Ctrl+C handler while a settings lock was held, returned 130.

All 190 automated tests passed. The CLI cases cover ASCII JSON, Unicode paths, replacement modes, backup hashes, local-only files, changed plan entries, wrong accounts or mirrors, workspace locks and cancellation. CLI and WPF smoke checks ran with isolated settings. Simulated compare and valid local reuse each transferred zero document bytes. During the live check, Microsoft sign-in completed and Microsoft Graph returned HTTP 403 while listing libraries. Live CLI inventory and the 40-byte replacement remain unverified.

## Bản tối ưu 1.2.0 — 13/11/2026

Mã nguồn mới được kiểm tra trên Windows x64, .NET SDK 10.0.302. Kết quả dưới đây tách riêng thử tự động, phép đo trên dữ liệu lưu sẵn và thử site thật.

| Nội dung | Kết quả / giới hạn |
|---|---|
| Kiểm thử tự động | **179/179 đạt**, gồm các kiểm thử cũ và ca mới cho nén HTTP, delta hai nguồn, bộ nhớ hash, ghi đè và phục hồi |
| Build Release | **0 cảnh báo, 0 lỗi** |
| Thư mục phẳng 3.000 tệp | 2 lượt duyệt: thư mục gốc và thư mục tài liệu; không duyệt lại thư mục theo từng tệp SharePoint |
| Apply 120 tệp | Đọc manifest 1 lần; ghi checkpoint theo đợt; một sơ đồ cột dùng chung |
| So sánh lại không đổi | Tệp có nhận dạng NTFS hợp lệ dùng hash đã lưu; đọc nội dung **0 byte** trong ca thử, không tính kiểm tra sâu riêng |
| Bắt buộc tính lại | Đọc lại đúng nội dung; cập nhật ngày tính hash thật; kiểm tra nền dùng 1 worker |
| Tệp vừa bị sửa, giữ mtime / thay nguyên tử | Không dùng nhầm hash cũ; tính lại từ nội dung |
| Hash lưu sai | Dù bước quan sát dùng hash lưu, kiểm tra nội dung trước ghi đè vẫn chặn thay tệp gốc |
| Tải mới và thay tệp 65.537 byte | Apply đọc **6S**, ghi **3S**; Scan đọc **S**. Tổng **10S**. V1.1.1 khoảng **15S** theo đếm luồng mã, không phải phép đo thiết bị |
| Dùng lại theo nhóm | Bản trên máy ở bất kỳ hàng được chọn nào có thể cấp dữ liệu cho cả nhóm; dự toán và thực hiện đều không tải nhóm đó khi bản nguồn hợp lệ |
| Đổi tên đích đúng lúc thay | Bản thực tế bị thay được giữ, báo `CommitPathConflict`; không tự khôi phục đè lên tệp có thể vừa được sửa tiếp |
| Kết thúc tiến trình cưỡng bức | **6/6 mốc đạt**: sau sao lưu, intent, thay tệp, xác minh, nhật ký hoàn tất và checkpoint. Giữ bản gốc, mở lại chỉ nhập bản ghi đã ghi bền |
| JSON gzip, Brotli, deflate | Kiểm tra qua TCP cục bộ bằng handler thật của .NET; giải nén đúng. Luồng nội dung riêng không giải nén |
| Delta | Không đổi: không gọi `/items`, không ghi lại snapshot lớn; metadata-only bắt qua list delta; đổi tên thư mục dựng lại đường dẫn con |
| Lỗi delta | Token hết hạn, thiếu cha, trang rỗng, URL lạ, cột/metadata thiếu; tối đa một lượt đọc đầy đủ lại, không nhập trạng thái lỗi |
| API list delta không hỗ trợ | Nhớ khả năng theo tài khoản/thư viện, tránh thử rồi đọc đầy đủ hai lần ở mọi lượt quét; lựa chọn đọc lại đầy đủ thử khả năng mới |
| Kiểm tra khi máy rảnh | Đọc theo khối, giới hạn ngân sách, tạm dừng và vô hiệu hash khi không khớp; không đổi ngày hash toàn tệp |
| WPF | Bốn lượt main/tray/fatal-main/fatal-tray đạt; 10.000 hàng có ảo hoá; đổi Việt–Anh và giữ lựa chọn; lọc/đổi ngôn ngữ/dừng được khi chạy công việc nền giả lập |
| Hình ảnh giao diện | Đã xem ảnh hai ngôn ngữ, cửa sổ nhỏ và ảnh kết xuất ở tỷ lệ 100–200%. Chưa nghiệm thu chuyển qua lại nhiều màn hình có DPI vật lý khác nhau |
| Cấu hình và dữ liệu thật | Bộ smoke không tạo settings/token cache và không thay mục khởi động hay thư mục dữ liệu thật |
| Site thật với 1.2.0 | **Đã thử thành công**: đối chiếu đầy đủ/delta trên thư viện nhỏ có tài liệu; tải tệp 40 byte, thay có sao lưu, dùng lại cache/local. Chi tiết và giới hạn bên dưới |

### Đo chuẩn hoá dữ liệu lưu sẵn

Dùng một bản lưu kiểm kê riêng **2.472 tệp** đã có, không tải lại dữ liệu từ SharePoint. JSON cũ **161.088.906 byte**, JSON mới **24.533.570 byte**, cộng **86.382 byte** cho hai sơ đồ cột. Tổng mới **24.619.952 byte**, giảm khoảng **84,7% dung lượng JSON lưu trên đĩa**. Đọc lại đã đối chiếu từng trường gốc, giá trị hiển thị, sơ đồ, dữ liệu Graph, đường dẫn, dung lượng và hash; không đổi kiểu dữ liệu.

Đây không phải phép đo giảm 84,7% data internet hoặc độ hao SSD. Bộ đếm ghi lượng đọc/ghi do ứng dụng yêu cầu; Windows có bộ đệm. Nén JSON không giảm tương ứng dung lượng tài liệu. Lượt Compare thủ công vẫn xuất báo cáo đầy đủ JSON/CSV; kiểm tra nền bỏ bộ báo cáo đó. Hash đã lưu và delta có thể dùng kết quả quan sát trước; trước ghi đè vẫn kiểm tra dữ liệu thật. Không dùng hard link hoặc bỏ đọc kiểm tra bản sao lưu, tệp tạm, tệp đã cài.

### Thử site thật với lõi xử lý 1.2.0

Ngày 13/11/2026, đã đăng nhập Microsoft bằng trình duyệt và thử trên site người dùng chỉ định. Dùng lõi xử lý tại commit `9f9dcda` của bản ZIP RC1 qua chương trình kiểm thử riêng; executable WPF trong ZIP được thử giao diện cách ly, không dùng nó để tự động thao tác đăng nhập. Tất cả cập nhật local nằm trong thư mục thử có tên ngẫu nhiên dưới `tmp/`. Không ghi dữ liệu lên SharePoint.

| Phép thử thực tế | Kết quả |
|---|---|
| Kết nối | Liệt kê được 6 thư viện |
| Chọn thư viện để kiểm tra delta | Thư viện nhỏ nhất có 2 thư mục và 0 tệp; không lấy lượt đó làm bằng chứng delta tài liệu. Đã thử tiếp thư viện nhỏ nhất có tài liệu: **1 tệp, 3 thư mục** |
| Đọc đầy đủ → delta → đọc đầy đủ đối chứng | Cả ba lượt không có issue; khớp đường dẫn, thư mục, dung lượng, hash, eTag, JSON Graph, giá trị metadata gốc/hiển thị và sơ đồ cột, giữ nguyên kiểu JSON |
| Delta khi không đổi | **4 yêu cầu API**: 1 drive delta, 1 list delta, 1 sơ đồ cột, 1 đếm mục; **0 `/items`**, không ghi lại snapshot lớn. Lượt đọc đầy đủ đối chứng dùng 7 yêu cầu. Không tính đăng nhập và bước kết nối chung |
| Hash local khi không đổi | Dùng hash đã lưu cho 2 tệp thử trên máy; **0 byte nội dung được đọc** trong lượt delta |
| Tải tệp được chọn | Một tệp thử **40 byte**, trạng thái `Verified`, dung lượng và QuickXorHash đúng; tệp cài được đọc lại để kiểm tra SHA-256 |
| Ghi đè bản local đã sửa cùng dung lượng | Sao lưu đúng toàn bộ bản local đã sửa; bản cài xác minh thành công, dùng cache nên tải thêm **0 byte** |
| Dùng lại local khác đường dẫn | Tách cache của tệp thử ra ngoài để buộc dùng bản local; chép về đúng chỗ, giữ nguồn và tệp local-only; tải thêm **0 byte** |
| Lượng tải nội dung | Tổng **40 byte** cho lượt tải, ghi đè và dùng lại. Lượt đọc đầy đủ/delta đối chứng không tải nội dung. Con số này không bao gồm đăng nhập, JSON hay HTTP |
| Đăng nhập | Hồ sơ có `AllSites.FullControl`; dùng phiên trong bộ nhớ theo lựa chọn của người dùng, không có đường dẫn cache đăng nhập và không lưu token |

Lượt delta đọc 34.621 byte JSON **sau giải nén**; đây không phải số byte internet. Bản gói cuối giữ nguyên mã ứng dụng/lõi đã thử, chỉ cập nhật chương trình kiểm thử và báo cáo. Các tình huống làm thay đổi dữ liệu SharePoint vẫn thử bằng giả lập, không tạo thay đổi trên site thật.

### Chưa kiểm chứng

- Delta trên site thật mới kiểm tra thư viện nhỏ đang không đổi. Thêm/sửa/xoá/đổi cha/metadata-only và token hết hạn được kiểm thử giả lập; không chủ động sửa dữ liệu SharePoint để tạo các ca đó.
- Chưa thử cắt điện thật, lỗi bộ điều khiển SSD, hoặc rút mạng vật lý. Cưỡng bức kết thúc tiến trình không chứng minh mọi tình huống mất điện.
- Chưa thử lại đăng xuất/đăng nhập Windows hoặc lưu đăng nhập bằng app Entra chỉ đọc trên tenant thật.
- Chưa thử ổ FAT/SMB thật hoặc DPI vật lý nhiều màn hình; khi không đủ thông tin nhận dạng, mã đi theo nhánh tính lại hash.

**English:** 1.2.0 passes 179 automated tests and the four isolated WPF/tray/fatal smoke runs. Six actual forced-process termination boundaries preserve originals and recover only durable commits. A private saved 2,472-file inventory shrank from 161,088,906 bytes to 24,619,952 bytes including schemas, with typed roundtrip validation. The replacement fixture measures 10 payload lengths of logical Scan+Apply I/O versus approximately 15 from the prior code-path count. These are not physical SSD or internet-bandwidth measurements. **New live tests passed** using the RC1 core at `9f9dcda` through an isolated test program: full/delta/full inventories match on a library with one file and three folders; the unchanged pass makes four API requests and no `/items` request, reuses two local hashes without content reads, and downloads no documents. The transfer tests download 40 bytes total, verify a replacement backup, reuse cache/local bytes and preserve the local-only file. Sign-in stays in memory with the user's FullControl app. WPF acceptance uses the packaged executable in isolated demo mode. Remote mutations, physical power/network loss, actual Windows sign-in, real FAT/SMB and physical multi-monitor DPI transitions remain unverified on the live environment; simulated cases are separate from these observations.

## Thử trên site thật ngày 12–13/11/2026

Đã chạy đúng executable trong ZIP phát hành **v1.1.0**, đối chiếu SHA-256 với tệp trên GitHub. Dùng site người dùng chỉ định và thư mục thử riêng; không thay tài liệu dự án hoặc dữ liệu SharePoint.

| Nội dung | Kết quả |
|---|---|
| Đăng nhập Microsoft trong ứng dụng | Thành công; kết nối **6 thư viện** |
| Lượt so sánh đầu tiên | **2.452 tệp**, tất cả có QuickXorHash và thông tin tệp đầy đủ; chưa có tệp nội dung nào trong thư mục hoặc bộ nhớ đệm |
| Tải tệp được chọn | Một tệp thử **40 byte**, kết quả `Verified`; SHA-256, dung lượng và QuickXorHash đúng |
| Sửa local nhưng giữ nguyên dung lượng | Phát hiện `DifferentHash`; chế độ không ghi đè giữ nguyên bản đã sửa |
| Ghi đè từng tệp | Chỉ thay một tệp đã chọn; bản sao lưu khớp SHA-256 của bản local đã sửa; bản cài đặt khớp bản SharePoint |
| Dùng lại bản đã tải | Lần ghi đè dùng bộ nhớ đệm, tải thêm **0 byte** |
| Dùng lại bản local ở đường dẫn khác | Đã chuyển bản trong thư mục thử sang chỗ khác và giữ bộ nhớ đệm ra ngoài để buộc dùng local; chép về đúng chỗ, giữ bản nguồn, tải thêm **0 byte** |
| Tệp chỉ có trên máy | Giữ nguyên cả nội dung, ngày tạo/sửa và thuộc tính sau lượt kiểm tra nền |
| Tải tiếp qua HTTP thật | Lõi xử lý của tag v1.1.0; chủ động ngắt luồng đọc sau **16 byte**, lượt sau gửi `Range: bytes=16-`, máy chủ trả **206**, tệp ghép xong đúng hash sau **2 lượt** |
| Agent thật sau khi đăng nhập bằng tay | Hoàn tất kiểm tra trong **20,9 giây**, băm 3 tệp local, nhận biết **2.464 tệp mới**; không tải nội dung và không thay tệp local |
| Chạy hai lượt kiểm tra cùng thư mục | Lượt thứ hai nhận `WorkspaceBusy`; không thay tệp local |
| Hồ sơ Entra đang dùng | Có `AllSites.FullControl`; người dùng cho phép thử trong bộ nhớ. Đã xác nhận không lưu thông tin đăng nhập; chưa nghiệm thu đăng nhập tự động sau khi mở lại Windows |
| Cấu hình thật | Tệp cấu hình mặc định và mục tự khởi động của Windows giữ nguyên |

Ứng dụng đã tải **40 byte nội dung**; lượt thử tải tiếp riêng tải thêm **40 byte nội dung**. Con số này không bao gồm dữ liệu đăng nhập, danh sách tệp, thông tin tệp hoặc HTTP. Không đọc nội dung để giải thích khác biệt. Không có thao tác ghi lên SharePoint.

Site tiếp tục nhận tệp mới trong lúc thử, nên các lượt quét sau có số tệp cao hơn và xuất hiện `CountChanged`. Đây không được ghi thành một thư viện rỗng hoặc một lượt so sánh hoàn toàn sạch.

Phần ngắt luồng đọc là lỗi được tạo có chủ đích trên kết nối SharePoint thật, **không phải rút mạng hoặc đổi cấu hình mạng Windows**. Không đăng xuất Windows trong phiên làm việc của người dùng. Chưa kiểm chứng bằng site thật việc tự đăng nhập sau khi khởi động lại hoặc xoá các phiên bản sao lưu cũ; phần xoay vòng vẫn được kiểm thử bằng dữ liệu thử riêng.

### Sửa sau lượt thử: v1.1.1

- Thông báo cũ về quyền quá chung chung: đã thay bằng danh sách quyền thực tế, quyền cần dùng, quyền bị từ chối và lý do; có trong cửa sổ chính, thẻ thông báo và nhật ký.
- Thông báo lỗi đã hiện không đổi ngôn ngữ: đã sửa để đổi cùng giao diện, giữ nguyên lựa chọn tệp.
- Viết lại các nhãn và thông báo tiếng Việt thường gặp; phần thông báo dài có thể cuộn để đọc hết.
- **138/138 kiểm thử tự động đạt**; bốn lượt kiểm tra giao diện/lỗi có chủ đích đạt. Kiểm tra thêm thông báo quyền bằng cả Việt–Anh, nội dung không bị cắt và không tạo cấu hình hoặc thông tin đăng nhập thật trong chế độ thử.

Live v1.1.0 testing used the actual release executable, an isolated mirror and real Microsoft sign-in. Inventory, selected download, same-size local edits, verified backups, local/cache reuse, read-only background checks and an intentional read interruption with a real HTTP 206 response were exercised. The current registration has FullControl; persistence remained disabled. Actual Windows sign-out/sign-in and live version-retention pruning were not exercised. v1.1.1 fixes the permission explanation and switching the language of an existing error; the v1.1.1 automated suite had 138 passing tests.

Private evidence remains outside tracked source. No customer host, file inventory, Entra IDs or token values are included here.

## Báo cáo tự động của v1.1.0 (lưu trữ) / v1.1.0 automated report (archived)

> Ba mục dưới đây là hồ sơ của v1.1.0. Từ 1.4.0, EXE đã kèm .NET 10 Desktop Runtime. Kết quả, phạm vi và giới hạn của các bản sau nằm ở những mục phía trên.
>
> The three sections below are the v1.1.0 record. Since 1.4.0 the EXE bundles the .NET 10 Desktop Runtime. Results, coverage and limits for later versions are in the sections above.

Ngày kiểm tra / Verification date: **2026-11-09** (v1.1.0), Windows x64, .NET SDK **10.0.302**.

### Kết quả v1.1.0 / v1.1.0 results

| Hạng mục / Check | Kết quả / Result |
|---|---|
| Release build | 0 warnings, 0 errors |
| Automated core and regression tests | **136/136 passed**, 5 consecutive runs (offline: simulated HTTP, fake clock, isolated temp folders) |
| Smoke runs (`scripts\Smoke.ps1`) | Main window `--demo --ui-smoke`: exit 0. Tray agent `--demo --agent --ui-smoke`: exit 0. `--demo --fatal-smoke`: exit 1 with log. `--demo --agent --fatal-smoke tray`: exit 1 with the deliberate-fault log. No unexpected error logs; no settings or token cache created; real app data, `*_SPDiff` folders (recursively), the demo root and the HKCU Run value unchanged |
| Tray agent checks (demo) | Summary 1,000 new / 1,000 updates / 500 locally changed / 1,000 to review; Sync plan 2,000 items, no replacement outside differences; Details opens the agent's scan in Keep-local mode (10,000 rows, 500 locally changed, plan 1,000; Replace all 2,000); every resource key resolves in VI and EN; tooltips ≤ 63 and balloons ≤ 255 characters; icon removed on exit |
| Published package | Windows x64, single executable, framework-dependent .NET 10 Desktop Runtime; adds `Microsoft.Identity.Client.Extensions.Msal` 4.92.0 (ProtectedData, Windows Forms and System.Drawing come from the Desktop Runtime) |
| Synthetic WPF dataset | **10,000 files**, VI/EN language switching preserves selection |
| Row virtualization | **9** realized rows during the measured run |
| Select visible | **5 ms** during the measured run; 2,000 eligible rows selected |
| Replace-all scope | 1,000 differences remain in the plan when the filter displays one row |
| Live SharePoint (v1.0.0, 2026-11-04) | Read-only inventory of **12 libraries**; document library **134 files / 79 folders**; complete metadata; **0 content downloads, 0 remote writes** |
| Live end-to-end on the TEST site (v1.1.0) | **Not run as of 2026-11-09.** Partly covered later by the live test of 12–13 November 2026 above (sign-in, download, replacement, agent check). Windows sign-out/sign-in is still untested |

Ảnh do smoke chụp trong phiên tự động của lần kiểm chứng này ra trắng (giới hạn chụp VisualBrush khi không có desktop tương tác; bản v1.0 cũng vậy trong cùng phiên). Các kiểm tra bố cục bằng JSON vẫn chạy và đạt. Cần tự xem thẻ thông báo bằng `SharePointDiff.exe --demo --agent`.

Smoke screenshots taken in this automated session came out blank (a VisualBrush capture limit without an interactive desktop; v1.0 behaves the same in that session). The layout checks in JSON ran and passed. Look at the card yourself with `SharePointDiff.exe --demo --agent`.

### Phạm vi kiểm thử v1.1.0 / v1.1.0 test coverage

- QuickXorHash against an independent reference, empty files, block boundaries and multiple blocks.
- Vietnamese/Chinese Unicode paths, case-insensitive matching, path traversal/collisions and reuse of matching local bytes.
- Different size/hash, missing remote hash, failed library reads, metadata field aliases and typed values.
- Keep-local, individually selected and replace-all plans; local-only files remain untouched.
- Verified backups, current metadata manifests, locked files, insufficient space, corrupt downloads, source/local changes and unexpected programming faults. A programming fault cancels the other active transfer and prevents queued downloads from starting.
- Cancellation, verified cache reuse, partial downloads, server Range behavior, retry throttling and authorization-header isolation.
- **v1.1.0:**
  - **Mirror lock:** second scan or apply, two sites on one folder, leftover lock file, release after a fault; commit gate.
  - **Logon check:**
    - persisted library selection and new-library exclusion;
    - auth failure before any hashing;
    - the mirror stays byte-identical (bytes, timestamps, attributes);
    - narrowed walk; stale install temps;
    - Pristine/Revert/Conflict/Unknown/NoHash split;
    - network wait, retry budget and state classification (virtual clock).
  - **Download resilience:**
    - stall mid-body and before the first byte;
    - slow but steady bodies are not stalls; long Retry-After;
    - 8-attempt limit, then resume in a later run;
    - socket reset retried, local write failure not retried;
    - user cancellation; metadata-only ETag change;
    - 404/sign-in not retried;
    - offline end-to-end through the real reader and engine with only GET requests, including a corrupt resumed prefix and a remote metadata change.
  - **Retention:**
    - 3 newest distinct pristine versions; duplicates;
    - local edits, unknown or unverified origin kept;
    - current run, unfinished runs and interrupted replacements kept;
    - unreadable or tampered records, legacy sidecars and junctions under `runs/`;
    - long paths over 300 characters; case/NFC grouping; sequence ordering;
    - prune failures;
    - cache liveness, shared content, failed/excluded libraries, no manifest;
    - no cleanup after a cancel, stop or fault.
  - **Sign-in:**
    - DPAPI-encrypted cache round trip; per-profile file;
    - silent token shared across instances;
    - `invalid_grant`, offline and Forget; two accounts;
    - read-only allowlist for `scp` (write scopes, `Sites.Selected` and unreadable tokens fail closed); such tokens are never kept on disk and a left-over file is removed;
    - a sign-in that cannot check both Graph and SharePoint keeps nothing on disk.
  - **Settings and startup:** settings normalisation (including the selected profile), no import in agent mode, Run-command quoting and parsing, temporary locations; a blank folder is NotConfigured, not a crash; the retry budget stops waiting when the next wait would exceed it.
  - **Resource keys:** every error code and every referenced key exists in all three resource files.
- Resource-key/format parity between Vietnamese and English; synthetic WPF rendering and selection checks.

### Giới hạn kiểm chứng v1.1.0 / v1.1.0 verification limits

Kiểm thử ghi đè, xoay vòng và phục hồi dùng thư mục thử biệt lập cùng HTTP giả lập. Lần tích hợp site thật (v1.0.0) chỉ đọc danh sách và metadata. Kiểm thử E2E thủ công của v1.1.0 trên site TEST (đăng nhập, đăng xuất/đăng nhập Windows, mạng chập chờn, Task Manager) chưa được thực hiện; thời gian kiểm tra khi đăng nhập trên thư mục thật chưa được đo. Hãy chạy kịch bản E2E và thử trên bản sao thư mục trước khi bật cho một bộ tài liệu mới.

> **Cập nhật:** đoạn trên là trạng thái ngày 09/11/2026. Sau đó đã thử trên site thật với v1.1.0 (12–13/11), lõi 1.2.0 (13/11) và 1.3.2: đăng nhập, tải tệp, thay tệp có sao lưu và tải tiếp bằng Range. Vẫn chưa thử: đăng xuất/đăng nhập Windows, rút mạng vật lý, dọn bản sao lưu trên site thật, thời gian kiểm tra trên thư mục thật và bản vá 1.4.1 trên tenant thật.

Replacement, retention and recovery tests use isolated temporary folders and simulated HTTP responses. The live integration (v1.0.0) only read inventory and metadata. The manual v1.1.0 end-to-end script on the TEST site has not been run yet: interactive sign-in, Windows sign-out/sign-in, unreliable network, Task Manager. The logon-check duration on a real mirror has not been measured. Run the end-to-end script and try a copy of the folder before enabling the agent for a new document set.

> **Update:** the paragraph above reflects 2026-11-09. Live tests followed with v1.1.0 (12–13 November), the 1.2.0 core (13 November) and 1.3.2. They covered sign-in, downloads, replacement with backup and Range resume. Still untested: Windows sign-out/sign-in, physical network loss, backup pruning on a live site, the check duration on a real mirror, and the 1.4.1 patch on a live tenant.

Ảnh thử được dựng ở hệ số 100%, 150% và 200%; đây không thay thế việc kiểm tra chuyển cửa sổ giữa nhiều màn hình có DPI khác nhau. Thời gian đo phụ thuộc phần cứng và tải hệ thống.

Test images were rendered at 100%, 150% and 200% scale. This does not replace physical mixed-DPI/multiple-monitor testing. Timings depend on hardware and system load.

Không đưa URL site thực, token, danh sách hồ sơ hoặc nội dung metadata riêng tư vào kho mã nguồn.

Use placeholders for tenant URLs, tokens, project inventory and private metadata in public documentation.
