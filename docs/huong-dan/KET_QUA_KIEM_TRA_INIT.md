# Kết quả kiểm tra đầu-cuối `init.exe` (Task 12)

Ngày chạy: 21/12/2026. Nhánh `feat/init-tu-nhan-dien`. Lõi AI chạy bằng Docker (`:5080`), chưa cấu hình khóa AI nào (chế độ ngoại tuyến).
Khóa, token và link quản trị đều đã được che trong tài liệu này.

Ghi chú về cách chạy: `init.exe` được chạy trực tiếp với đáp án đưa qua stdin (không bấm tay). `cai-dat.bat` chỉ chạy được tới bước gọi `init.exe`
khi stdin bị chuyển hướng, vì `build-init.bat` gọi `powershell -Command` và PowerShell đọc hết stdin. Khi người dùng gõ trên console thì không bị.

## Tổng hợp

| Bước | Nội dung | Kết quả |
|---|---|---|
| 1 | Chuẩn bị 3 website | PASS (kèm 2 chỉnh sửa môi trường cục bộ, xem dưới) |
| 2 | IS014-Helpdesk | PASS |
| 3 | WebDatVeXe | PASS (vai `User` không có trong bảng quy đổi nên token trống, tương đương Khách) |
| 4 | App Node, AI tắt, tầng 3 | PASS. Phần "AI bật": Chưa kiểm - chờ API key. `unknown-go`: lỗi ghi mã Node vào dự án Go, đã sửa và chạy lại (xem dưới) |
| 5 | `/ai-admin` | PASS (qua API với token admin; chưa mở bằng trình duyệt) |
| 6 | Hỏi đáp qua API | Một phần: ngoại tuyến PASS. Gemini + nguồn khác: Chưa kiểm - chờ API key |
| 7 | Gỡ cả 3 website | PASS (`git status --porcelain` rỗng; `.env` xem ghi chú) |
| 8 | `dotnet test` | PASS: CoreApi.Tests 94/94, InitTool.Tests 378/378 |

## Bước 1: Chuẩn bị

- `IS014-Helpdesk` và `WebDatVeXe` clone từ GitHub của Huy vào thư mục tạm. App Node/Express nhỏ (session, `public/index.html`) tạo mới và `git init`.
- IS014: container `t12-php` (php:8.3-apache + pdo_mysql) và `t12-mysql` (mysql:8), nạp `sql/iso1234.sql`. Repo không có `config/db.php` (bị gitignore) nên tự tạo file cấu hình, thêm hai hằng `SESSION_TIMEOUT`, `DEBUG_MODE` mà mã cần.
  Mật khẩu băm trong `sql/iso1234.sql` không phải `password` như README ghi, nên đặt lại mật khẩu của các user trong DB thử của container.
- WebDatVeXe: SQL Server LocalDB có sẵn (`MSSQLLocalDB`), `dotnet run` trên `:5249`. Bản clone sạch không build được trên SDK 10 vì thiếu `Areas/Identity/Pages/_ViewImports.cshtml`
  (lỗi sẵn có của repo, không liên quan `init`); thêm file này cục bộ và đưa vào `.git/info/exclude`. Seed không có tài khoản Staff, nên đăng ký một user rồi gán role `Staff` trong LocalDB.

## Bước 2: IS014-Helpdesk (PASS)

- `init cai`: tầng 1 nhận `php`; quy đổi `user` -> guest, `it` -> staff/`ky-thuat`, `admin` -> guest; origin `http://localhost:8081`; gõ `CO`.
  Thay đổi: `api/ai-token.php` (mới), `ai-tro-ly.config.php` (mới, khóa), `views/shared/footer.php` (chèn widget trước `</body>`), `.gitignore`.
- Đăng nhập `it01`: `/api/ai-token.php` trả JWT. Header `{"alg":"HS256","typ":"JWT","kid":"is014-helpdesk"}`, claims `role=staff`, `department_code=ky-thuat`, `iss=web-chu`, `aud=tro-ly-ai`, `exp = iat + 600`, chữ ký `<che>`.
  `/api/chat/status` với token đó: `role=staff`, `departmentCode=ky-thuat`.
- Đăng nhập `user01` và `admin`: `token = null`; `/api/chat/status` không token trả `role=guest`.
- Token giả mạo `role=admin` ký bằng khóa website: HTTP 200, `role=guest`. `kid` lạ: HTTP 401.
- Trang dashboard sau đăng nhập có thẻ `<script src=".../widget/widget.js">`; `widget.js` 200; CORS trả `Access-Control-Allow-Origin: http://localhost:8081`.

## Bước 3: WebDatVeXe (PASS, có ghi chú)

- `init cai`: nhận ASP.NET MVC; vai trò dò được chỉ có `Admin`, `Staff` (không có `User`). `Admin` -> guest, `Staff` -> staff/`cham-soc-khach-hang`.
  Thay đổi: `Controllers/AiTokenController.cs`, `appsettings.TroLyAi.json` (khóa, bị gitignore), `Views/Shared/_Layout.cshtml`, `.gitignore`.
- Đăng nhập Staff: JWT `kid=webdatvexe`, `role=staff`, `department_code=cham-soc-khach-hang`; `/api/chat/status` trả `staff`/`cham-soc-khach-hang`.
- Đăng nhập khách hàng (`User`) và `Admin`: `token = null`, tức là Khách.
- Ghi chú: tên hiển thị của phòng `cham-soc-khach-hang` bị lưu là `1` vì đáp án đưa vào lệch một dòng (tôi tưởng có 3 vai trò). Đây là lỗi nhập liệu của người chạy thử, không phải lỗi mã.
  Phòng ban đã tạo trong lõi không bị `go` xoá (xem Bước 7).

## Bước 4: App Node và `unknown-go`

- App Node (AI tắt): tầng 1 nhận `node-express`; vai trò không dò được từ mã nên hỏi tầng 3 (`staff,customer`); `staff` -> staff/`kinh-doanh`, `customer` -> guest.
  - **Lỗi tìm thấy lần đầu:** dòng đăng ký route được chèn ngay sau `const app = express();`, tức là trước `app.use(session(...))`, nên `req.session` là `undefined` và endpoint luôn trả `{"token":null}`.
    Đã sửa (xem mục Lỗi). Chạy lại sau sửa: đăng nhập `an` -> JWT `kid=node-app`, `role=staff`, `department_code=kinh-doanh`; `/api/chat/status` trả `staff`/`kinh-doanh`. Đăng nhập `binh` -> không có token (Khách).
- `unknown-go` (AI tắt): tầng 3 hỏi ngôn ngữ (chỉ có PHP, C#, Node, Python), file layout `templates/base.html`, biểu thức người dùng/vai trò, vai trò, phòng ban, origin; hoàn thành, chèn widget vào layout và in hướng dẫn tự đăng ký route
  (`Chua co dong dang ky route tu dong ... app.use('/api/ai-token', require('./routes/ai-token'))`). Không có mã do AI sinh ra.
  **Lỗi tìm thấy (review cuối):** tầng 3 không có lựa chọn cho ngôn ngữ khác nên phải chọn Node, và `init` đã ghi `routes/ai-token.js` (mã Node, từ mẫu) vào một dự án Go,
  một file không bao giờ chạy được ở đó. Đường AI tự viết mã endpoint cho ngôn ngữ lạ cũng bị bỏ theo quyết định: không bao giờ ghi mã endpoint do AI viết.
  **Đã sửa:** tầng 3 có thêm lựa chọn `Khac (tu viet endpoint)`; với mọi ngôn ngữ ngoài PHP/C#/Node/Python (do người dùng chọn hoặc do AI nhận diện), `init` chỉ chèn thẻ widget vào layout,
  tạo file khóa `.env.tro-ly-ai` và thêm `.gitignore`, rồi in hướng dẫn tự viết endpoint (HS256, header `kid`, các claim, `exp - iat = 600`, đọc khóa từ file khóa, không bao giờ `admin`,
  `{"token": ...}`/`{"token": null}`, `Cache-Control: no-store`, URL endpoint đầy đủ, bảng quy đổi vai trò).
  **Chạy lại sau sửa (21/12/2026, `installer\bin\init.exe` build lại, bản sao tạm của fixture `tests/InitTool.Tests/fixtures/unknown-go`, AI tắt, repo AI giả trong thư mục tạm):**
  chọn `5. Khac (tu viet endpoint)`, layout `templates/base.html`, URL mặc định `/api/ai-token`, vai trò `user` -> guest, `nv` -> staff/`ky-thuat`, gõ `CO`.
  Diff chỉ có `.env.tro-ly-ai` (khóa đã che `****`) và `templates/base.html` (thẻ widget); `git status --porcelain --untracked-files=all` sau khi cài: ` M templates/base.html`, `?? .gitignore`
  (file khóa đã bị `.gitignore`). **Không có file endpoint nào được ghi** (không `.go`, không `routes/`). Hướng dẫn JWT in ra đủ các mục trên.
  Bước nối với lõi báo lỗi như dự kiến vì repo AI giả không có dịch vụ `core-api` (`no such service: core-api`); `init go` rồi gỡ sạch: `git status --porcelain` rỗng,
  `ALLOWED_ORIGINS`/`JWT_SITE_KEYS` trong `.env` giả trở về như trước.
- Thư mục có dấu cách và tiếng Việt (`Dự án Thử`): `cai-dat.bat` qua bước 1-3 và gọi được `init.exe` với đường dẫn này; `init.exe cai` rồi `go` trên thư mục đó chạy tốt, `git status` rỗng sau khi gỡ.
- **Chưa kiểm - chờ API key:** AI bật (`cai-ai.bat`), tầng 2 AI tự nhận diện app Node.

## Bước 5: `/ai-admin` (PASS qua API)

- `init link-admin`: link có token admin (`sub=init-tool`, `role=admin`, `exp` theo `--hours`). `/ai-admin/index.html` trả 200.
- `GET /api/admin/overview` với token admin: thấy các phòng ban `ban-hang`, `cham-soc-khach-hang`, `kinh-doanh`, `ky-thuat`, `nhan-su`.
- `POST /api/admin/self-test`: 83 câu, đúng 78, **leakCount = 0**, passed = true.
- `assistant/disable` rồi `assistant/enable`: `enabled` trở lại `true`.
- Chưa mở `mo-ai-admin.bat` (lệnh `start` sẽ mở trình duyệt mặc định của máy) và chưa nhìn trang trên trình duyệt.

## Bước 6: Hỏi đáp (một phần)

Qua `POST /api/chat/ask` (ngoại tuyến, không có khóa AI):

- Khách hỏi "Giờ làm việc của công ty là mấy giờ?": trả lời kèm nguồn `Tuyển dụng và giờ làm việc`.
- Token IS014 `staff/ky-thuat` hỏi về nghỉ phép: trả lời kèm nguồn `Nội quy nghỉ phép`.
- Token app Node `staff/kinh-doanh` hỏi "Hợp đồng tôi phụ trách": nguồn `live`, hàm "Hợp đồng tôi phụ trách" chạy được, nhưng kết quả "Không có bản ghi nào phù hợp" vì mã người dùng `1` của app Node không có hợp đồng trong web demo `:5090`.
  Chưa thử bằng NV Kinh doanh thật của web demo.
- **Chưa kiểm - chờ API key:** trả lời bằng Gemini và một nguồn khác; câu dữ liệu sống qua model có tools.

## Bước 7: Gỡ (PASS)

- `init go` cho IS014, WebDatVeXe, app Node, `unknown-go`, `Dự án Thử`: `git status --porcelain` rỗng ở cả năm.
- `.env` lõi: `ALLOWED_ORIGINS` trở về `http://localhost:5090`, không còn khóa website. Quan sát: sau `go`, `.env` còn lại một dòng `JWT_SITE_KEYS=` trống thay vì xoá hẳn khoá; vô hại. `.env` được khôi phục byte-giống bản sao lưu bằng `cp` + `cmp`.
- Phòng ban đã tạo trong lõi qua API không bị gỡ (`init go` không xoá phòng ban); `ban-hang`, `kinh-doanh`, `ky-thuat`, `cham-soc-khach-hang` vẫn còn trong CSDL lõi.

## Bước 8: Test

- `dotnet test tests/CoreApi.Tests`: Passed 94, Failed 0.
- `dotnet test tests/InitTool.Tests`: Passed 378, Failed 0 (gồm test mới `Node_registration_goes_after_the_session_middleware`).

## Lỗi tìm thấy và đã sửa

1. `profiles/node-express.yaml:35` - `chen_sau` khớp `express()` nên route token được đăng ký trước `app.use(session(...))`, `req.session` không có giá trị, token luôn `null`.
   Sửa: `chen_sau` khớp dòng `app.use(session(...))` một dòng. Nếu cấu hình session trải nhiều dòng thì không khớp và `init` in hướng dẫn tự thêm dòng đăng ký.
   Test RED trước (`Tier1DetectorTests.Node_registration_goes_after_the_session_middleware`), xanh sau. Commit `fix(init): node-express dang ky route sau app.use(session(...)) de req.session co gia tri`.
