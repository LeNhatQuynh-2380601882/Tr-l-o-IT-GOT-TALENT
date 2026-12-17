# Trợ lý AI phân quyền theo phòng ban (bản tổng hợp)

Cập nhật: 17/12/2026 · Dự thi HUTECH IT Got Talent 2026

> Tài liệu gộp toàn bộ những gì đã bàn đến 17/12: ý tưởng, nghiệp vụ, kiến trúc, cách tích hợp, bộ cài .bat, việc sau khi cài, chi phí, độ khó và kế hoạch. Các con số thời gian và chi phí là ước tính, chưa đo thực tế.

---

## 1. Ý tưởng

Một trợ lý AI cho doanh nghiệp, trả lời cả **khách hàng** lẫn **nhân sự** dựa trên kho nội dung chia theo từng phòng ban hoặc cá nhân. Khách chỉ thấy nội dung công khai. Nhân viên thấy thêm nội dung nội bộ đúng phòng ban của mình.

Điểm khác biệt: toàn bộ được đóng gói thành **một folder chép thẳng vào dự án web hoặc app có sẵn**. Folder tự đọc dự án, tự nhận ra công nghệ, tự lắp phần kết nối, nên doanh nghiệp gần như không phải viết code tích hợp.

- **Mục đích:** chỉ để dự thi.
- **Ngôn ngữ:** trả lời được nhiều thứ tiếng, theo ngôn ngữ người hỏi.

## 2. Vấn đề giải quyết

- Chatbot doanh nghiệp thường dùng chung một kho, không phân biệt khách và nhân viên, dễ lộ thông tin nội bộ.
- Mỗi lần gắn chatbot vào hệ thống mới phải viết code tích hợp riêng, tốn công, khó với dự án cũ.
- Thông tin thay đổi liên tục (bảng giá, lịch, tồn kho) nhưng chatbot không đọc được dữ liệu thật trong hệ thống.

## 3. Cách sản phẩm hoạt động

**Khách hàng:** mở khung chat, hỏi câu đầu tiên. AI xác định câu hỏi thuộc phòng ban và chủ đề nào, trả lời từ nội dung công khai của phòng đó, kèm nguồn. Hỏi bằng tiếng gì thì trả lời bằng tiếng đó.

**Nhân viên:** đăng nhập bằng tài khoản của web chủ. Trợ lý nhận phòng ban từ web chủ, mở thêm nội dung nội bộ đúng phòng. Phòng khác hoặc khách không xem được.

**Chuyển nhân viên thật:** khi AI không trả lời được, khách không hài lòng hoặc khách muốn gặp người, AI tóm tắt hội thoại và chuyển cho nhân viên đúng phòng ban. Nhân viên trả lời ngay trong phiên chat đó.

**Quản trị phòng ban:** tải PDF, Word lên. Hệ thống chuyển sang Markdown, AI gợi ý nhãn, trưởng phòng duyệt. Xem danh sách câu AI chưa trả lời được để bổ sung tài liệu.

**Người tích hợp:** chạy `cai-dat.bat` (hoặc chép folder và chạy `init`). Công cụ tự nhận diện dự án, sinh phần kết nối, hiện diff để duyệt.

## 4. Kiến trúc 3 lớp

| Lớp | Vai trò | Khác giữa các dự án? |
| --- | --- | --- |
| Lõi AI | Service riêng, database riêng: phân quyền, kho tài liệu, tìm kiếm, gọi AI, function calling, hàng đợi chuyển nhân viên | Không, một bản dùng chung |
| Lớp nối | Một dòng script khung chat cho web, REST API cho app, một endpoint nhỏ trong web chủ cấp token chứa người dùng và phòng ban | Có, nhưng rất mỏng |
| Tự thiết lập | Lệnh `init` của đội + thư viện "hồ sơ tích hợp" + SKILL.md/AGENTS.md cho trợ lý lập trình | Không, thích nghi theo hồ sơ |

## 5. Quy tắc nghiệp vụ

- **BR01:** Câu hỏi đầu tiên chỉ dùng để chọn phòng ban và chủ đề, không cấp quyền.
- **BR02:** Nội dung nội bộ chỉ hiện với tài khoản nhân viên đúng phòng ban. Lọc ở backend trước khi gửi cho AI, không nhờ AI tự giữ bí mật.
- **BR03:** Thiết lập nội dung của phòng ban (tải lên, duyệt, gắn nhãn) cần tài khoản đúng phòng ban.
- **BR04:** Database web chủ chỉ được đọc, qua tài khoản chỉ đọc và các hàm/view trong danh sách cho phép.
- **BR05:** Mỗi câu trả lời ghi nguồn. Không có nguồn thì AI nói chưa có thông tin và ghi lại thành câu cần bổ sung.
- **BR06:** AI chỉ dùng tài liệu đã duyệt. Bản chờ duyệt không được dùng để trả lời.
- **BR07:** Ca chuyển nhân viên chỉ nhân viên đúng phòng ban xem và nhận. Ca lưu trong database của lõi, không ghi vào database web chủ.

## 6. Nguồn nội dung và đa ngôn ngữ

- **Tài liệu tải lên:** PDF, Word chuyển sang Markdown, chia mục, gắn phòng ban và mức công khai. Tìm bằng PostgreSQL full-text search, lọc theo quyền, rồi gửi cho AI đọc.
- **Dữ liệu sống:** đơn hàng, lịch, tồn kho đọc trực tiếp trong database web chủ qua function calling, chỉ đọc.
- **Đa ngôn ngữ:** câu hỏi tiếng nước ngoài được AI chuyển thành từ khóa tiếng Việt trước khi tìm, sau đó trả lời bằng ngôn ngữ của người hỏi.

## 7. Tích hợp bằng "hồ sơ tích hợp"

Mỗi loại dự án có một file hồ sơ mô tả cách gắn trợ lý vào. Lệnh `init` đọc hồ sơ để làm việc.

```yaml
ten: aspnet-mvc
nhan_dien: ["*.csproj có Microsoft.AspNetCore.Mvc"]
gan_chat: Views/Shared/_Layout.cshtml   # chèn trước </body>
nguoi_dung: User.Claims (NameIdentifier, Department)
endpoint: Controllers/AiTokenController.cs   # sinh từ mẫu
database: appsettings.json > ConnectionStrings
```

Luồng của `init`:
1. Quét dự án, so với thư viện hồ sơ.
2. Có hồ sơ khớp: điền mẫu, hiện diff, người duyệt, tự kiểm tra.
3. Không khớp: AI soạn hồ sơ mới, người duyệt, lưu vào thư viện cho lần sau.

Có sẵn cấu trúc dự án (hồ sơ đã làm) thì tích hợp nhanh hơn nhiều: khoảng 10–20 phút thay vì 30–60 phút.

## 8. Bộ cài `cai-dat.bat`

Cách dùng: nháy đúp, hoặc kéo folder dự án thả vào file.

1. Kiểm tra máy: Docker, cổng 5080 và 5432, quyền ghi.
2. Sao lưu dự án (tạo commit git hoặc bản copy).
3. Chép folder trợ lý vào.
4. Chạy `init`: nhận diện, chèn khung chat, sinh endpoint token, cấu hình database chỉ đọc.
5. Bật Docker cho phần lõi.
6. Mở trình duyệt vào trang quản trị và chạy tự kiểm tra.

`go-cai-dat.bat` gỡ toàn bộ, trả dự án về như trước khi cài.

### Độ khó từng bước

| Bước | Mức | Ghi chú |
| --- | --- | --- |
| Kiểm tra máy, sao lưu, chép folder | Dễ | |
| Nhận diện loại dự án | Dễ – trung bình | Dễ nếu có hồ sơ |
| Chèn khung chat | Trung bình | Khó với nhiều layout hoặc SPA |
| Endpoint cấp token | Khó nhất | Mỗi dự án lưu người dùng, phòng ban một kiểu |
| Database chỉ đọc | Khó | Cần quyền quản trị DB, cú pháp khác nhau |
| Bật Docker | Dễ nếu có sẵn image | Tải/build lần đầu 10–20 phút |
| Gỡ cài đặt | Trung bình | Phải ghi lại mọi file đã sửa |

Viết bộ cài mất khoảng 2–3 ngày. Với 2 dự án demo có hồ sơ: tự làm gần hết. Với dự án lạ: tự làm chắc phần đầu, phần đăng nhập và database cần người làm cùng.

### Lỗi thường gặp khi cài vào dự án bất kỳ

- Chưa cài hoặc chưa bật Docker.
- Trùng cổng 5080 hoặc 5432.
- CORS hoặc CSP chặn khung chat.
- Dự án không có trường phòng ban.
- Nhiều layout, hoặc dự án là SPA.
- Chuỗi kết nối DB nằm trong biến môi trường, hoặc dùng loại DB khác.
- Không có quyền tạo tài khoản DB chỉ đọc.
- Đường dẫn có dấu tiếng Việt hoặc khoảng trắng, lỗi mã hóa.
- Web chủ chạy HTTPS còn lõi chạy HTTP.
- Dự án đang có thay đổi chưa commit.

### Chuẩn bị trước để cài nhanh

- Đóng gói sẵn image Docker thành file `.tar`, nạp tại chỗ (giảm từ khoảng 20–40 phút xuống 5–10 phút).
- Build sẵn `init.exe` tự chứa, máy chủ không cần .NET SDK.
- Mẫu file theo từng stack: đoạn chèn khung chat, controller token ASP.NET, file token PHP.
- Script tạo tài khoản chỉ đọc cho SQL Server, MySQL, PostgreSQL.
- Hỏi Gemini key và cổng một lần, lưu cấu hình.
- Ghi log từng bước, báo lỗi tiếng Việt kèm cách sửa.
- Cài thử trên máy Windows sạch ít nhất 2 lần.

## 9. Sau khi cài: trình hướng dẫn 6 bước tại `/ai-admin`

1. **Đăng nhập** bằng tài khoản quản trị của web chủ.
2. **Xác nhận phòng ban:** AI đọc database chủ, gợi ý danh sách, người sửa và xác nhận.
3. **Phân quyền:** phòng nào xem gì, ai duyệt tài liệu phòng nào.
4. **Nạp tài liệu:** kéo thả PDF, Word; AI gợi ý phòng ban và mức công khai; trưởng phòng duyệt.
5. **Chọn dữ liệu sống:** tick bảng và cột được phép đọc; cột nhạy cảm ẩn sẵn.
6. **Chạy thử rồi bật:** tự sinh câu hỏi kiểm tra, đóng vai khách và nhân viên phòng khác thử lộ dữ liệu, ra bảng điểm. Đạt thì bật.

Bước 6 là phần nên đưa lên demo nhất.

**Vận hành hằng ngày:** trang câu chưa trả lời được, hàng đợi chuyển nhân viên theo phòng, thống kê (số câu, tỉ lệ AI tự trả lời, ngôn ngữ, chi phí AI trong tháng), tùy chỉnh (tên trợ lý, lời chào, màu, giờ trực).

## 10. Phạm vi bản thi (MVP)

**Làm:**
- Lõi AI phân quyền theo phòng ban và tài khoản.
- Kho tài liệu: tải lên, chuyển Markdown, duyệt, tìm kiếm.
- Khung chat nhúng một dòng script, trả lời nhiều thứ tiếng.
- Function calling đọc dữ liệu web chủ, chỉ đọc.
- Chuyển nhân viên thật kèm tóm tắt.
- `init` và bộ cài, chạy chắc trên 2 dự án demo.
- Trình hướng dẫn và tự kiểm tra lộ dữ liệu.
- Trang câu chưa trả lời được.

**Để sau:** Zalo, Messenger, vector database, nhiều doanh nghiệp trên một lõi, ghi dữ liệu vào web chủ, tích hợp tự động cho mọi stack.

## 11. Công nghệ

- **Lõi:** ASP.NET Core 8 Web API, PostgreSQL (full-text search), Gemini API.
- **Khung chat:** JavaScript thuần.
- **Tự thiết lập:** `init` viết bằng .NET (build tự chứa), hồ sơ YAML, SKILL.md, AGENTS.md.
- **Chạy:** Docker Compose, kèm `start.bat`, `stop.bat`, `start.sh`, `stop.sh`, `cai-dat.bat`, `go-cai-dat.bat`.
- **Dự án demo đề xuất:** WebDatVeXe (ASP.NET) và IS014 Helpdesk (PHP), cần kiểm tra lại còn chạy được.
- **Có thể dùng lại:** khung EnterpriseAIAssistant đã dựng (.NET 8, EF Core, PostgreSQL, Gemini), bớt khoảng 1–1,5 ngày; cần chuyển sang Web API và thêm bảng phòng ban, quyền, ca chuyển.

## 12. Chi phí và thời gian tích hợp (ước tính)

**Chi phí AI** (bảng giá Gemini đọc ngày 17/12, giả định mỗi câu khoảng 3.000 token vào, 400 token ra):

| Model | Giá vào / 1 triệu token | Giá ra / 1 triệu token | 1.000 câu |
| --- | --- | --- | --- |
| gemini-3.1-flash-lite | $0,25 | $1,50 | khoảng $1,4 |
| gemini-3.5-flash | $1,50 | $9,00 | khoảng $8 |

Gói miễn phí đủ cho cuộc thi, nhưng Google có thể dùng dữ liệu gửi qua gói này.

**Thời gian để một dự án bắt đầu dùng được:**
- Web chuẩn: 30–60 phút, có hồ sơ sẵn còn 10–20 phút.
- Nối dữ liệu sống: thêm 1–3 giờ.
- Stack lạ hoặc app mobile: nửa ngày đến 1 ngày.
- Soạn tài liệu: 1–3 ngày, việc của doanh nghiệp.

Phương pháp ước tính: chia nhỏ công việc theo từng bước (WBS) rồi cộng lại.

## 13. Độ khó và tính khả thi

| Phần | Mức | Ước tính |
| --- | --- | --- |
| Chat, tìm theo quyền, trích nguồn | Trung bình | 2–3 ngày (1–2 nếu dùng lại khung) |
| Đa ngôn ngữ | Dễ | Nửa ngày |
| Khung chat và endpoint token | Dễ – trung bình | 1 ngày |
| Function calling chỉ đọc | Trung bình | 1–2 ngày |
| Chuyển nhân viên thật | Dễ – trung bình | 1 ngày |
| Trình hướng dẫn và tự kiểm tra | Trung bình | 1–2 ngày |
| `init` và bộ cài | Khó | 2–3 ngày |

**Tổng:** khoảng 9–12 ngày công. Làm đủ trước 22/12 là không khả thi. Cắt gọn và làm đến chung kết (08/01/2027) thì khả thi với 2 người.

**Đánh giá góc nhìn tuyển dụng:** ý tưởng 7/10, khác biệt 6/10 (đối thủ: Chatbase, Botpress, Dify, Intercom Fin), khả thi trong 1 tuần 4/10, giá trị portfolio 8/10. Điểm mạnh nhất để thuyết phục: công cụ `init` do đội tự làm và kết quả đo được (tỉ lệ trả lời đúng, số lần lộ dữ liệu).

## 14. Chuẩn bị trước, không cần chờ code

1. Đăng ký sớm (25 đội/bảng, ưu tiên đăng ký trước, hạn 22/12).
2. Đọc thể lệ PDF: bán kết cần bản chạy hay chỉ trình bày, hồ sơ cần nộp gì.
3. Kiểm tra 2 dự án demo: còn chạy không, dùng DB gì, có bảng người dùng và phòng ban không.
4. Soạn công ty giả: 3 phòng ban (Kinh doanh, Nhân sự, Kỹ thuật), mỗi phòng 3–5 tài liệu, chia công khai và nội bộ.
5. Bộ chấm điểm: 30 câu có đáp án + 10 câu cố tình hỏi lén phòng khác.
6. Máy: Docker trên Windows, Gemini API key, cổng 5080 và 5432 trống.
7. Chia việc: một người code, một người làm tài liệu mẫu, bộ câu hỏi, slide, kịch bản demo.
8. Quay video demo dự phòng.

## 15. Kế hoạch đề xuất

| Thời gian | Việc |
| --- | --- |
| 18/12 | Đăng ký, đọc thể lệ, chốt nghiệp vụ, chuẩn bị dữ liệu mẫu |
| 19–21/12 | Lõi: chat, phòng ban, tài khoản, kho tài liệu, tìm theo quyền, đa ngôn ngữ |
| 22–23/12 | Khung chat, endpoint token, function calling chỉ đọc, chuyển nhân viên |
| 24/12 | Bản chạy trọn một luồng trên dự án ASP.NET, chấm thử bộ câu hỏi |
| 25–31/12 | Bán kết; song song làm `init`, bộ cài, hồ sơ PHP |
| 01–05/01 | Trình hướng dẫn, tự kiểm tra lộ dữ liệu, thống kê |
| 06–07/01 | Cài thử máy sạch, slide, video dự phòng, tập demo |
| 08/01/2027 | Chung kết |

Thứ tự này cần điều chỉnh sau khi đọc thể lệ bán kết.

## 16. Rủi ro và cách giảm

- **Tự thiết lập sinh code sai:** luôn hiện diff, có mẫu viết sẵn cho từng stack, giới hạn 2 hồ sơ cho bản thi.
- **Lộ nội dung nội bộ:** lọc ở backend, test giả danh trước khi demo.
- **Gemini lỗi hoặc chậm lúc demo:** video dự phòng.
- **Thiếu thời gian:** ưu tiên một luồng chạy trọn trước, tính năng phụ sau.
- **Dữ liệu cá nhân:** thông báo theo Luật Bảo vệ dữ liệu cá nhân 91/2025 khi chat lưu tên hoặc số điện thoại; API key không nằm trong mã nguồn.

## 17. Việc chưa quyết

- Tên sản phẩm.
- Chia việc trong đội.
- Chốt 2 dự án demo.
- Yêu cầu cụ thể của vòng bán kết (chờ đọc thể lệ).
