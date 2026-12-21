# Thiết kế: `init.exe` tự nhận diện dự án + cấu hình AI dùng chung nhiều nguồn

Ngày: 20/12/2026 · Người yêu cầu: Huy · Nhánh: `feat/init-tu-nhan-dien` (tách từ `feat/hoan-thien-4-phan`, Quỳnh xem trước khi gộp)

## 1. Mục đích và lý do

Hiện tại gắn Trợ lý AI vào một website khác phải làm tay 4 việc: chèn thẻ `<script>` widget, viết endpoint `/api/ai-token` ký JWT, sửa `.env` của lõi (`JWT_SIGNING_KEY`, `ALLOWED_ORIGINS`), rồi khai báo phòng ban ở /ai-admin. Điền khóa AI cũng phải mở `.env` bằng Notepad.

Huy muốn quy trình chỉ còn: **clone 2 repo (repo Trợ lý AI + repo website cần tích hợp) → chạy vài file `.bat` → xong**, và làm được với **dự án bất kỳ**, không chỉ 2 dự án mẫu `IS014-Helpdesk` (PHP) và `WebDatVeXe` (ASP.NET Core). Người dùng cuối là ban giám khảo / doanh nghiệp muốn thử trợ lý trên website của họ mà không phải đọc code.

Ngoài ra Huy muốn dùng **khóa AI miễn phí từ nhiều nguồn** (Gemini, Groq, OpenRouter, Ollama chạy trên máy), áp dụng cho **cả `init.exe` lẫn trợ lý trả lời chat**.

## 2. Mục tiêu

1. `cai-ai.bat`: chọn nguồn AI từ menu, dán khóa (không hiện ra màn hình), kiểm tra khóa với nhà cung cấp, ghi `.env`, khởi động lại lõi.
2. Lõi AI gọi được mọi nhà cung cấp theo chuẩn OpenAI (`/chat/completions`), kể cả gọi hàm (function calling) cho dữ liệu sống. `.env` cũ chỉ có `GEMINI_API_KEY` vẫn chạy như trước.
3. `cai-dat.bat <thư mục dự án>` (kéo thả thư mục vào file): tự build `init.exe` nếu chưa có, chạy `init.exe` để nhận diện dự án theo 3 tầng (luật có sẵn → AI đề xuất → hỏi người dùng), hiện kết quả + diff, chỉ ghi khi gõ `CO`.
4. Sau khi cài: widget hiện trên website, endpoint token ký đúng `sub`/`role`/`department_code`, lõi chấp nhận origin của website, phòng ban đã có sẵn ở /ai-admin. Người dùng chỉ còn vào /ai-admin nạp tài liệu → Chạy tự kiểm tra → Bật trợ lý.
5. `go-cai-dat.bat <thư mục dự án>`: khôi phục đúng các file đã sửa, xóa file đã thêm, gỡ origin khỏi `.env`.
6. Mỗi website một khóa ký riêng; lộ khóa của một website không cho quyền quản trị lõi (mục 7.6).
7. Sửa đường dẫn widget sai trong `profiles/php.yaml` và `profiles/aspnet-mvc.yaml` (`/widget.js` → `/widget/widget.js`).

## 3. Không làm (non-goals)

- Dữ liệu sống cho DB không phải PostgreSQL (IS014 dùng MySQL, WebDatVeXe dùng SQL Server): giữ giới hạn hiện tại, `init.exe` chỉ in ghi chú.
- Tự chạy website mục tiêu (cài PHP/XAMPP, `dotnet run`...): người dùng tự chạy website của họ.
- Tự commit/push trong repo website mục tiêu.
- Bản `init` cho macOS/Linux: chỉ cần Windows (`win-x64`).
- Giao diện đồ họa cho `init.exe`: chạy trong cửa sổ dòng lệnh.

## 4. Điều không được xảy ra (anti-goals)

- Sửa bất kỳ file nào của website khi người dùng chưa gõ `CO`.
- `JWT_SIGNING_KEY` hoặc khóa AI nằm trong mã nguồn được git theo dõi (của repo AI hay repo website).
- Gửi lên AI: file `.env*`, `appsettings*.json` còn chuỗi kết nối/mật khẩu, khóa, token, file nhị phân, `vendor/`, `node_modules/`, `bin/`, `obj/`.
- Làm yếu phân quyền: sau thay đổi, bộ test hiện có (66 test `[Fact]`/`[Theory]` trong `tests/CoreApi.Tests`) phải xanh và Bước 6 tự kiểm tra vẫn **0 lộ**. AI vẫn chỉ nhận câu hỏi + đoạn đã lọc quyền (BR09 không đổi).
- Cài xong mà không gỡ được về trạng thái cũ (`git status` của website sạch như trước khi cài).
- Lỗi gọi AI làm sập lõi: mọi lỗi nhà cung cấp → chuyển chế độ offline như hiện nay.

## 5. Ràng buộc

- Máy người dùng: Windows 10/11, Docker Desktop đang chạy. **Không yêu cầu cài .NET SDK**: `init.exe` được build bằng image `mcr.microsoft.com/dotnet/sdk:8.0` qua Docker.
- `init.exe`: .NET 8, `win-x64`, self-contained, single-file. Đầu ra build (`installer/bin/`) không commit (thêm vào `.gitignore`).
- File `.bat`: ASCII không dấu, CRLF (theo `.gitattributes`). Script PowerShell phụ: UTF-8 có BOM, chạy được trên Windows PowerShell 5.1, không đặt tên hàm trùng alias (bài học lỗi `R` = `Invoke-History`).
- Lõi chạy trong container: Ollama trên máy gọi qua `http://host.docker.internal:11434/v1`.
- Giữ khung sẵn có của Quỳnh: `src/InitTool`, `profiles/*.yaml`, `profiles/templates/`, `installer/cai-dat.bat`, `installer/go-cai-dat.bat`. Mở rộng, không viết lại theo hướng khác.
- Commit chỉ mang tài khoản của Huy, không push `main`.

## 6. Các cách đã cân nhắc

| Cách | Ưu | Nhược |
|---|---|---|
| A. Script PowerShell `ket-noi-web.bat` | Nhanh, không cần build | Lệch khung `init.exe` nhóm đã chọn; PowerShell khó viết bộ nhận diện lớn |
| **B. Hoàn thiện `init.exe` (C#) theo khung của Quỳnh** — **Huy chọn** | Đúng thiết kế ban đầu, C# dễ test, dùng lại được code ký JWT của `DemoHost` | Nhiều việc nhất; trùng phần Quỳnh chủ trì → làm trên nhánh riêng để Quỳnh duyệt |
| C. Bước "Kết nối website" trong /ai-admin sinh code để chép tay | An toàn nhất | Vẫn phải chép tay, không đạt "clone xong là chạy" |

Cấu hình AI: chọn **chuẩn OpenAI dùng chung cho cả lõi và `init.exe`** (Huy chọn "dùng cho cả hai") thay vì chỉ cho `init.exe`.

## 7. Thiết kế

### 7.1 Cấu hình AI dùng chung (`.env`)

```
AI_BASE_URL=     # vd https://api.groq.com/openai/v1
AI_API_KEY=      # để trống với Ollama
AI_MODEL=        # vd llama-3.3-70b-versatile
```

- Thứ tự ưu tiên: có `AI_BASE_URL` + `AI_MODEL` → dùng chuẩn OpenAI. Không có nhưng có `GEMINI_API_KEY` → dùng đường Gemini hiện tại (`GeminiClient`, không đổi hành vi). Không có gì → offline.
- `.env.example`, `docker-compose.yml` (truyền 3 biến vào `core-api`), `start.bat` (dòng `[THONG TIN]` khi chưa có AI) cập nhật tương ứng.

### 7.2 Lõi: `OpenAiCompatibleClient : IAiClient`

- Thêm lớp mới cài đặt `IAiClient` (`src/CoreApi/Services/GeminiClient.cs` đã có interface): `POST {AI_BASE_URL}/chat/completions`, header `Authorization: Bearer` (bỏ header khi khóa trống).
- `GenerateJsonAsync`: gửi `response_format: {type: "json_object"}`; nếu nhà cung cấp trả 400 vì không hỗ trợ thì gửi lại không có trường đó. Prompt hệ thống vẫn yêu cầu JSON; dùng lại `StripFence`.
- `GenerateWithToolsAsync`: định dạng `tools`/`tool_calls`/`role: tool` của OpenAI, tối đa 3 lượt như `GeminiClient.MaxToolRounds`; hết lượt thì không gửi `tools`.
- Timeout 25 giây với nhà cung cấp mạng; Ollama dùng timeout dài hơn (vd 90 giây) vì chạy trên máy.
- Program.cs chọn client theo 7.1. Log không bao giờ in khóa.
- Test: test đơn vị với `HttpMessageHandler` giả (JSON thường, JSON bị bọc ```` ``` ````, gọi hàm 1–3 lượt, lỗi 400/429/timeout → null). Chạy lại toàn bộ test + tự kiểm tra 0 lộ.
- Widget: dòng "Câu hỏi được xử lý bằng dịch vụ AI (Google Gemini) đặt ở nước ngoài" phải nói đúng nguồn đang dùng (lõi trả tên nguồn qua `/api/chat/status`); offline thì không nói đang dùng AI ngoài.

### 7.3 `cai-ai.bat` (+ `scripts/cai-ai.ps1`)

1. Menu: 1 Gemini, 2 Groq, 3 OpenRouter, 4 Ollama (trên máy), 5 Nguồn khác (nhập địa chỉ). Mỗi mục in link lấy khóa.
2. Nhập khóa bằng ô ẩn ký tự (bỏ qua với Ollama; với Ollama kiểm tra `ollama` đã cài và đang chạy, gợi ý `ollama pull`).
3. Gọi `GET {base}/models` để kiểm tra khóa và lấy danh sách model; gợi ý một model mặc định của nguồn đó, cho chọn lại.
4. Ghi 3 biến vào `.env` (giữ nguyên các dòng khác, UTF-8 như `tao-env.ps1`), khởi động lại `core-api`, in "Trợ lý đang dùng: <nguồn> / <model>".
5. Khóa sai → báo lỗi, không ghi gì.
6. Mục Gemini ghi `AI_BASE_URL=https://generativelanguage.googleapis.com/v1beta/openai/` (chuẩn OpenAI) như mọi nguồn khác; `GeminiClient` gốc chỉ còn phục vụ `.env` cũ. *(nhóm chọn)*

### 7.4 `init.exe` và `cai-dat.bat`

**Chạy:** `cai-dat.bat` nhận thư mục website (kéo thả hoặc tham số) → kiểm tra Docker và lõi đang chạy (chưa chạy thì gọi `start.bat`) → build `init.exe` vào `installer/bin/` nếu chưa có hoặc mã nguồn `src/InitTool` mới hơn → chạy `init.exe <thư mục>`.

**Kiểm tra trước:** thư mục là repo git; nếu có file đang sửa dở thì cảnh báo và hỏi có tiếp tục không. Website đã được cài trước đó (có thư mục sao lưu của lần trước) thì đề nghị gỡ trước.

**Tầng 1 — luật có sẵn** (hồ sơ YAML trong `profiles/`):
- Hồ sơ sẵn có: `php` (PHP thuần, session), `aspnet-mvc` (ASP.NET Core MVC/Razor Pages + Identity). Thêm `laravel` nếu chi phí nhỏ (để builder quyết).
- Mở rộng lược đồ YAML (giữ các trường cũ): luật nhận diện (glob file + regex nội dung), cách tìm file layout (file chứa `</body>` được nhiều trang dùng / tên quen thuộc), mẫu regex tìm nơi lưu mã người dùng và vai trò (vd `$_SESSION['...'] =`, `ClaimTypes.NameIdentifier`, `[Authorize(Roles=...)]`), nguồn danh sách vai trò (`ENUM(...)` trong `.sql`, hằng số role trong code), mẫu endpoint token.
- Mỗi kết quả có mức chắc chắn (cao/trung bình/thấp). Thấp hoặc không khớp hồ sơ → tầng 2.

**Tầng 2 — AI đề xuất** (khi `.env` có cấu hình AI). `init.exe` chỉ có một client chuẩn OpenAI; `.env` cũ chỉ có `GEMINI_API_KEY` thì `init.exe` tự dùng địa chỉ chuẩn OpenAI của Gemini với khóa đó *(nhóm chọn)*:
- Gửi: cây thư mục (giới hạn độ sâu và số dòng) + tối đa vài file ứng viên (layout, đăng nhập, cấu hình route), mỗi file cắt độ dài; đã lọc theo mục 4 và che các dòng giống bí mật (`password`, `secret`, `key`, `token`, chuỗi kết nối) trước khi gửi.
- Trước khi gửi, in danh sách file sẽ gửi và nguồn AI, hỏi `CO` (mã nguồn rời khỏi máy).
- Nhận JSON: ngôn ngữ/framework, file layout + vị trí chèn, cách lấy mã và vai trò người đang đăng nhập, danh sách vai trò, đường dẫn + nội dung endpoint token, việc cần đăng ký thêm (route, DI) nếu có.
- Kiểm tra JSON (file có thật, vị trí chèn tồn tại); sai → hỏi người dùng (tầng 3). Lưu hồ sơ tự sinh vào `profiles/tu-sinh/<tên-dự-án>.yaml` để lần sau dùng lại.
- Không có AI → bỏ qua tầng 2, đi thẳng tầng 3.

**Tầng 3 — hỏi người dùng:**
- Hỏi những gì tầng 1–2 không chắc (file layout nào, biến nào chứa mã người dùng/vai trò).
- **Luôn hỏi bảng quy đổi vai trò** (máy không biết nghĩa nghiệp vụ): với mỗi vai trò tìm được + "chưa đăng nhập", chọn Khách / Nhân viên (`staff`) / Trưởng phòng (`manager`) / Quản trị (`admin`). Nhắc: thiếu phòng ban thì bị coi là Khách (`UserContext.FromPrincipal`).
- **Phòng ban theo từng người (Huy chốt):** tầng 1/2 tìm trường phòng ban của người dùng (cột bảng user, biến session, claim). Có → endpoint lấy `department_code` theo từng người, hỏi bảng quy đổi giá trị phòng ban của website → mã phòng của trợ lý (vd `IT` → `ky-thuat`). Không có → mới gán phòng cố định theo vai trò, và cảnh báo rõ "mọi người cùng vai trò sẽ chung một phòng".
- Hỏi địa chỉ website (gợi ý từ `launchSettings.json`, `.htaccess`, `README`), dùng cho `ALLOWED_ORIGINS`.

**Sinh thay đổi:**
- Chèn thẻ widget trước `</body>` của layout: `<script src="{lõi}/widget/widget.js" data-api="{lõi}" data-token-url="{endpoint}"></script>`.
- Tạo endpoint token bằng ngôn ngữ của dự án, ký JWT HS256 với header `kid` = mã website và claim `sub`, `role`, `department_code`, `iss`, `aud`, `iat`, `nbf`, `exp` (10 phút), áp bảng quy đổi; chưa đăng nhập trả `{"token": null}`.
- **Nguồn code endpoint (Huy chốt):** có mẫu đã test cho **4 loại**: PHP (thuần/session), ASP.NET Core (C#, lấy theo `SignJwt` trong `src/DemoHost/Program.cs`), Node (Express), Python (Flask và Django). Với 4 loại này AI/người dùng chỉ cung cấp vị trí file và cách lấy mã/vai trò/phòng ban; **AI không viết code ký token**. ~~Ngôn ngữ khác: AI viết code endpoint~~ **(đổi sau review cuối 21/12/2026: không bao giờ ghi code endpoint do AI viết.)** Ngôn ngữ khác (có hay không có AI, kể cả khi chọn "Khac (tu viet endpoint)" ở tầng 3): `init.exe` chỉ chèn thẻ widget vào layout, tạo file khóa và thêm `.gitignore`, rồi in hướng dẫn tự viết endpoint đầy đủ (HS256, header `kid`, các claim, `exp - iat = 600`, đọc khóa từ file khóa, không bao giờ `admin`, `{"token": ...}` / `{"token": null}`, `Cache-Control: no-store`, URL endpoint). AI (tầng 2) chỉ đề xuất đường dẫn, layout, biểu thức, vai trò; các file có giá trị do AI đề xuất được đánh dấu trên diff.
- Khóa ký riêng của website: ghi vào **một file cấu hình cục bộ riêng** của website (vd `ai-tro-ly.config.php`, `appsettings.TroLyAi.json`, `.env.tro-ly-ai`) và thêm file đó vào `.gitignore` của website; endpoint đọc khóa từ file/biến môi trường, không viết cứng trong code.
- Repo AI: thêm origin vào `ALLOWED_ORIGINS` và khóa website vào `JWT_SITE_KEYS` (mục 7.6) trong `.env`, khởi động lại `core-api`.
- Tạo sẵn các phòng ban từ bảng quy đổi: `init.exe` tự ký token `admin` ngắn hạn bằng `JWT_SIGNING_KEY` và gọi `POST /api/admin/departments` của lõi.

**Xác nhận và sao lưu:**
- In tóm tắt nhận diện (kèm mức chắc chắn) + diff từng file. Chỉ ghi khi gõ `CO`.
- Trước khi ghi: chép file gốc vào `<website>/.tro-ly-ai-backup/<thời-gian>/` kèm `manifest.json` (file đã sửa, file đã thêm, origin đã thêm vào `.env`); thêm thư mục sao lưu vào `.gitignore` của website.
- Cuối cùng in các bước còn lại: chạy website, mở /ai-admin, nạp tài liệu, Chạy tự kiểm tra, Bật trợ lý; ghi chú nếu DB website không phải PostgreSQL (không có dữ liệu sống).

### 7.5 `go-cai-dat.bat`

Đọc `manifest.json` mới nhất: khôi phục file đã sửa, xóa file đã thêm, gỡ dòng đã thêm vào `.gitignore`, gỡ origin khỏi `ALLOWED_ORIGINS` và khóa website khỏi `JWT_SITE_KEYS`, khởi động lại `core-api`. Không xóa phòng ban/tài liệu trong lõi (in nhắc). Hỏi `CO` trước khi làm.

### 7.6 Khóa ký riêng từng website (Huy chốt)

- `.env` của lõi thêm `JWT_SITE_KEYS=<mã-website>:<khóa>,<mã-website>:<khóa>` (khóa ≥ 32 ký tự, sinh ngẫu nhiên bởi `init.exe`). `JWT_SIGNING_KEY` giữ vai **khóa chính**.
- Lõi chọn khóa kiểm chữ ký theo header `kid` của token: không có `kid` → khóa chính (web demo `DemoHost` giữ nguyên); `kid` khớp website → khóa website đó; `kid` lạ → từ chối.
- Token ký bằng **khóa website mang `role=admin` bị coi là Khách** (không bao giờ được quyền quản trị). Chỉ token ký bằng khóa chính mới làm admin.
- Mở /ai-admin cho website đã gắn: `cai-dat.bat` cuối cùng in link `/ai-admin/index.html#token=...` ký bằng khóa chính, sống ngắn (builder chọn, vd 8 giờ); thêm `mo-ai-admin.bat` để sinh link mới khi hết hạn.
- Test bắt buộc: token website hợp lệ với staff/manager; token website mang `admin` → Khách; `kid` lạ → 401/Khách; token khóa chính vẫn chạy như cũ; khóa website bị gỡ → token của website đó hết hiệu lực.

## 8. Tiêu chí hoàn thành

1. Từ bản clone mới của `huyy0209/IS014-Helpdesk` và `huyy0209/WebDatVeXe`: chạy `cai-dat.bat` → widget hiện; đăng nhập từng vai trò cho token đúng bảng quy đổi; tự kiểm tra 0 lộ.
2. `go-cai-dat.bat` xong → `git status` của 2 website sạch như trước khi cài.
3. Một dự án ngoài 2 mẫu (vd một app Node/Express hoặc Python Flask nhỏ có đăng nhập) với AI bật: nhận được đề xuất hợp lý ở tầng 2; với AI tắt: hoàn thành được bằng các câu hỏi tầng 3.
4. `cai-ai.bat` chạy đúng với ít nhất Gemini và một nguồn khác; trợ lý chat trả lời có nguồn qua nguồn đó; gọi hàm dữ liệu sống hoạt động với model có hỗ trợ tools.
5. 66 test cũ (`tests/CoreApi.Tests`) + test mới xanh; máy không cài .NET SDK vẫn chạy được toàn bộ.

## 8b. Môi trường kiểm tra (nhóm chọn)

- Máy Huy chưa có PHP/MySQL: chạy IS014-Helpdesk bằng Docker (`php:apache` + `mysql`) từ thư mục clone, nạp `sql/iso1234.sql`.
- WebDatVeXe: máy đã có .NET SDK 10 và SQL Server LocalDB, chạy `dotnet run` (tài khoản thử lấy từ `Data/SeedData.cs`).
- Dự án thứ 3 (tiêu chí 8.3): builder tự dựng một app Node/Express nhỏ có đăng nhập session trong thư mục tạm.

## 9. Để builder tự quyết

Lược đồ YAML chi tiết, heuristic nhận diện, danh sách regex che bí mật, giới hạn số file/độ dài gửi AI, prompt cho AI, model gợi ý mặc định từng nguồn, cấu trúc code trong `src/InitTool`, thư viện YAML (vd YamlDotNet), có làm hồ sơ `laravel` không, cách hiển thị diff.
