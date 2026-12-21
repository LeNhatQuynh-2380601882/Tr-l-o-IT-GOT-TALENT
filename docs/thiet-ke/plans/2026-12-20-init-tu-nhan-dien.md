# init.exe tự nhận diện + AI nhiều nguồn — Implementation Plan


**Goal:** Gắn Trợ lý AI vào website bất kỳ bằng `cai-dat.bat` (kéo thả thư mục), gỡ bằng `go-cai-dat.bat`, và cho lõi + `init.exe` dùng AI của nhiều nhà cung cấp theo chuẩn OpenAI.

**Architecture:** Lõi (`src/CoreApi`) thêm khóa ký riêng từng website (chọn theo `kid`, khóa website không cấp được `admin`) và client chuẩn OpenAI cài đặt `IAiClient` sẵn có. `src/InitTool` thành CLI .NET 8 gồm các khối nhỏ: quét dự án → nhận diện 3 tầng (hồ sơ YAML / AI / hỏi người dùng) → lập `ChangeSet` từ mẫu 4 ngôn ngữ → in diff → sao lưu + ghi + `manifest.json` → sửa `.env` của lõi và tạo phòng ban qua API. File `.bat` chỉ là vỏ: build `init.exe` bằng image Docker .NET SDK rồi gọi nó.

**Tech Stack:** .NET 8 (ASP.NET Core, xUnit, Testcontainers), YamlDotNet 16.3.0, System.IdentityModel.Tokens.Jwt (đã có trong test), Windows batch + PowerShell 5.1, Docker Desktop.

**Spec:** `docs/thiet-ke/specs/2026-12-20-init-tu-nhan-dien-design.md`

## Global Constraints

- Không yêu cầu cài .NET SDK trên máy người dùng: `init.exe` build bằng `mcr.microsoft.com/dotnet/sdk:8.0` qua Docker; đầu ra `installer/bin/` nằm trong `.gitignore`.
- `init.exe`: `net8.0`, `win-x64`, `--self-contained true`, `-p:PublishSingleFile=true`.
- `.bat`: ASCII không dấu, CRLF. `.ps1`: UTF-8 có BOM, chạy trên Windows PowerShell 5.1, không đặt tên hàm trùng alias có sẵn (dùng dạng `Verb-Noun` dài).
- Không ghi file nào của website khi người dùng chưa gõ `CO`; không gửi mã lên AI khi chưa gõ `CO`.
- Khóa (`JWT_SIGNING_KEY`, khóa website, `AI_API_KEY`) không bao giờ nằm trong file được git theo dõi, không in ra log/màn hình.
- Không gửi lên AI: `.env*`, `appsettings*.json`, `*.pem`, `*.key`, file nhị phân, `vendor/`, `node_modules/`, `bin/`, `obj/`, `.git/`, `.tro-ly-ai-backup/`.
- JWT website: HS256, header `kid` = mã website; claim `sub`, `role`, `department_code`, `iss`=`web-chu`, `aud`=`tro-ly-ai`, `iat`, `nbf`, `exp` = iat + 600.
- Khóa website: ≥ 32 ký tự ngẫu nhiên (RandomNumberGenerator). `.env` lõi: `JWT_SITE_KEYS=<ma>:<khoa>,<ma>:<khoa>`.
- Token ký bằng khóa website mang `role=admin` → Khách. `kid` lạ → 401.
- Biến AI: `AI_BASE_URL`, `AI_API_KEY`, `AI_MODEL`; `.env` cũ chỉ có `GEMINI_API_KEY` vẫn dùng `GeminiClient` như cũ (lõi) / địa chỉ OpenAI của Gemini `https://generativelanguage.googleapis.com/v1beta/openai/` (init).
- Ollama trong container gọi `http://host.docker.internal:11434/v1`; timeout Ollama 90 s, nhà cung cấp mạng 25 s.
- Thư mục sao lưu: `<website>/.tro-ly-ai-backup/<yyyyMMdd-HHmmss>/` + `manifest.json`; thêm `.tro-ly-ai-backup/` và file khóa vào `.gitignore` website.
- Mọi lỗi gọi AI trong lõi → trả `null` (chế độ offline), không ném lỗi ra ngoài.
- Commit trên nhánh `feat/init-tu-nhan-dien`, tác giả là tài khoản git của Huy, **không** thêm dòng đồng tác giả; không push khi Huy chưa đồng ý; không đụng `main`.
- Sau cùng: 66 test cũ của `tests/CoreApi.Tests` + test mới xanh; Bước 6 /ai-admin vẫn 0 lộ.

## Review Focus

- Thư mục website có dấu cách hoặc tiếng Việt (`C:\Users\Admin\Desktop\Dự án Thử`) → `cai-dat.bat`, `init.exe`, sao lưu, gỡ đều chạy. Test: Task 9 `Apply_and_uninstall_work_in_path_with_spaces_and_diacritics`.
- Layout có `</BODY>` viết hoa, nhiều `</body>`, hoặc không có → chèn trước `</body>` cuối (không phân biệt hoa thường); không có thì hỏi tầng 3. Test: Task 8 `Widget_inserted_before_last_body_case_insensitive`, `Layout_without_body_is_rejected`.
- Chạy `cai-dat.bat` lần 2 trên cùng website → không chèn widget 2 lần; phát hiện manifest cũ và đề nghị gỡ trước. Test: Task 9 `Second_install_is_refused_while_manifest_exists`, Task 8 `Planner_skips_layout_already_containing_widget`.
- AI trả JSON hỏng hoặc đường dẫn ra ngoài thư mục (`../`, ổ khác, tuyệt đối) → loại bỏ đề xuất, chuyển tầng 3. Test: Task 6 `Proposal_with_path_outside_root_is_rejected`, `Malformed_json_returns_null`.
- `.env` của lõi có CRLF, chú thích tiếng Việt, thiếu khóa → `EnvFile` giữ nguyên các dòng khác, thêm khóa thiếu ở cuối. Test: Task 4 `EnvFile_preserves_crlf_comments_and_appends_missing_key`.

---

## File Structure

```
src/CoreApi/
  Options.cs                         (sửa) JwtSiteKeys, AiBaseUrl/AiApiKey/AiModel, AiProviderName
  Program.cs                         (sửa) chọn khóa theo kid, hạ admin của khóa website, chọn IAiClient
  Auth/SiteKeyPolicy.cs              (mới) phân tích JWT_SITE_KEYS, resolver khóa, hạ quyền
  Services/OpenAiCompatibleClient.cs (mới) IAiClient chuẩn OpenAI
  Controllers/ChatController.cs      (sửa) privacyNotice theo nguồn AI
src/ChatWidget/widget.js             (sửa) dùng privacyNotice từ /api/chat/status
docker-compose.yml, .env.example, start.bat (sửa) biến AI_*, JWT_SITE_KEYS
scripts/env-file.ps1                 (mới) Set-EnvFileValue / Get-EnvFileValue dùng chung
scripts/cai-ai.ps1, cai-ai.bat       (mới)
src/InitTool/
  InitTool.csproj                    (sửa) YamlDotNet, AssemblyName init
  Program.cs                         (sửa) lệnh: cai | go | link-admin
  Scan/ProjectScanner.cs             quét file, bỏ thư mục cấm
  Profiles/Profile.cs, ProfileLoader.cs   mô hình + nạp YAML
  Detect/DetectionResult.cs, Tier1Detector.cs, Tier2AiProposer.cs, Tier3Questions.cs
  Ai/AiSettings.cs, IChatAi.cs, OpenAiChat.cs, SecretRedactor.cs
  Io/IConsoleIO.cs, SystemConsoleIO.cs
  Env/EnvFile.cs
  Plan/ChangeSet.cs, ChangePlanner.cs, TemplateRenderer.cs, DiffPrinter.cs
  Apply/Manifest.cs, Installer.cs, Uninstaller.cs
  Core/JwtMini.cs, CoreAdminClient.cs
profiles/php.yaml, aspnet-mvc.yaml   (sửa) lược đồ mới, đường dẫn widget đúng
profiles/node-express.yaml, python-flask.yaml, python-django.yaml (mới)
profiles/templates/{php,aspnet,node,python}/...  (sửa/mới)
installer/cai-dat.bat, go-cai-dat.bat, mo-ai-admin.bat (sửa/mới)
tests/CoreApi.Tests/SiteKeyTests.cs, OpenAiClientTests.cs (mới); Infrastructure.cs (sửa: kid)
tests/InitTool.Tests/ (mới) + fixtures/{php-session,aspnet-identity,node-express,flask-app,unknown-go}/
docs/huong-dan/HUONG_DAN_CHAY_THU.md, README.md (sửa)
```

---

### Task 1: Lõi — khóa ký riêng từng website

**Files:**
- Create: `src/CoreApi/Auth/SiteKeyPolicy.cs`
- Modify: `src/CoreApi/Options.cs`, `src/CoreApi/Program.cs`, `docker-compose.yml` (truyền `JWT_SITE_KEYS: ${JWT_SITE_KEYS:-}`), `.env.example` (dòng `JWT_SITE_KEYS=` + chú thích)
- Test: `tests/CoreApi.Tests/SiteKeyTests.cs`; Modify `tests/CoreApi.Tests/Infrastructure.cs`

**Interfaces:**
- Produces: `CoreOptions.JwtSiteKeys : IReadOnlyDictionary<string,string>` (đọc `JWT_SITE_KEYS`, `Validate()` ném lỗi khi khóa < 32 byte hoặc mã rỗng/trùng); `static class SiteKeyPolicy { IEnumerable<SecurityKey> ResolveKeys(string? kid, CoreOptions o); void DemoteSiteAdmin(TokenValidatedContext ctx); }`; test helper `TestApp.Token(..., string? kid = null)` thêm tham số cuối và `TestApp.StartAsync(..., string? siteKeys = null)` đặt `JWT_SITE_KEYS`.

- [ ] **Step 1: Thêm `kid` vào helper test và viết test hỏng** — `SiteKeyTests` (dùng `TestApp.StartAsync(siteKeys: "is014:" + SiteKey)`, `SiteKey` = chuỗi 40 ký tự cố định):
  - `Site_token_staff_reads_internal_docs`: token `Token("u1","staff","kinh-doanh", key: SiteKey, kid: "is014")` → `GET /api/chat/status` trả `role == "staff"`, `departmentCode == "kinh-doanh"`.
  - `Site_token_with_admin_role_is_guest`: `Token("a1","admin",null, key: SiteKey, kid:"is014")` → status `role == "guest"`; `POST /api/admin/self-test` → 403.
  - `Unknown_kid_is_401`: `kid: "la"` → status 401.
  - `Site_key_cannot_sign_without_kid`: ký bằng `SiteKey`, không `kid` → 401.
  - `Main_key_admin_still_admin`: `Token("a1","admin",null)` → status `role == "admin"`.
  - `Removed_site_key_rejects_token`: app khởi động với `siteKeys: ""`, token có `kid:"is014"` → 401.
  - `Options_reject_short_site_key`: `CoreOptions.FromConfiguration` với `JWT_SITE_KEYS=x:short` ném `InvalidOperationException`.
- [ ] **Step 2:** Run `dotnet test tests/CoreApi.Tests --filter SiteKeyTests` → FAIL (biên dịch: thiếu tham số `kid`/`siteKeys`, rồi thiếu tính năng).
- [ ] **Step 3: Cài đặt.** `Program.cs`: thay `IssuerSigningKey` bằng `IssuerSigningKeyResolver = (_, _, kid, _) => SiteKeyPolicy.ResolveKeys(kid, options)` (kid rỗng → khóa chính; kid có trong `JwtSiteKeys` → chỉ khóa đó; còn lại → rỗng ⇒ 401). Thêm `o.Events = new JwtBearerEvents { OnTokenValidated = ctx => { SiteKeyPolicy.DemoteSiteAdmin(ctx); return Task.CompletedTask; } }`: nếu `((JsonWebToken)ctx.SecurityToken).Kid` không rỗng và claim `role == "admin"` → thay `ctx.Principal` bằng principal mới bỏ claim `role` (⇒ `UserContext` thành Khách). Không thêm claim tự đặt tên nào (website có thể giả mạo payload).
- [ ] **Step 4:** Run `dotnet test tests/CoreApi.Tests` → toàn bộ (66 cũ + 7 mới) PASS.
- [ ] **Step 5: Commit** `feat(auth): khoa ky rieng tung website theo kid, khoa website khong cap admin`.

### Task 2: Lõi — `OpenAiCompatibleClient`

**Files:**
- Create: `src/CoreApi/Services/OpenAiCompatibleClient.cs`
- Test: `tests/CoreApi.Tests/OpenAiClientTests.cs` (không cần DB)

**Interfaces:**
- Consumes: `IAiClient`, `AiTool`, `GeminiClient.StripFence`, `GeminiClient.MaxToolRounds` (=3).
- Produces: `public sealed class OpenAiCompatibleClient : IAiClient` ctor `(HttpClient http, CoreOptions options, ILogger<OpenAiCompatibleClient> logger)`; `IsEnabled => options.AiCompatEnabled`. Task này cũng thêm vào `CoreOptions`: `string? AiBaseUrl`, `string? AiApiKey`, `string AiModel` (đọc `AI_BASE_URL`, `AI_API_KEY`, `AI_MODEL`) và `bool AiCompatEnabled => !IsNullOrWhiteSpace(AiBaseUrl) && !IsNullOrWhiteSpace(AiModel)`; Task 3 thêm phần còn lại.

- [ ] **Step 1: Viết test hỏng** với `FakeHandler : HttpMessageHandler` (hàng đợi phản hồi, ghi lại request):
  - `Json_reply_is_parsed`: phản hồi `{"choices":[{"message":{"content":"{\"a\":1}"}}]}` → `GenerateJsonAsync` trả node có `a == 1`; request tới `{base}/chat/completions`, header `Authorization: Bearer k`, body có `model`, `response_format.type == "json_object"`, messages `[system, user]`.
  - `Fenced_json_is_parsed`: content "```json\n{\"a\":2}\n```" → `a == 2`.
  - `Retries_without_response_format_on_400`: lần 1 trả 400, lần 2 trả JSON → kết quả đúng, request thứ 2 không có `response_format`.
  - `No_key_sends_no_authorization_header` (Ollama).
  - `Tool_call_round_trip`: lần 1 trả `tool_calls:[{id:"c1",function:{name:"f",arguments:"{\"x\":\"1\"}"}}]`, lần 2 trả content `"ok"` → `invoke` được gọi với `("f", {x:"1"})`; request 2 có message `role:"tool", tool_call_id:"c1"`; kết quả `"ok"`.
  - `Stops_offering_tools_after_3_rounds`: 3 lần liền trả tool_calls → request thứ 4 không có `tools`.
  - `Errors_return_null`: 429, 500, timeout (`TaskCanceledException`), body không phải JSON → `null`, không ném.
- [ ] **Step 2:** Run `dotnet test tests/CoreApi.Tests --filter OpenAiClientTests` → FAIL (thiếu lớp).
- [ ] **Step 3: Cài đặt** theo spec 7.2: tools dạng `{type:"function",function:{name,description,parameters:{type:"object",properties:{p:{type:"string",description}}}}}`; timeout `90 s` khi `AiBaseUrl` chứa `11434`, ngược lại `25 s`; log chỉ in mã HTTP/thông điệp, không in khóa hay prompt.
- [ ] **Step 4:** Run lại filter → PASS.
- [ ] **Step 5: Commit** `feat(ai): client chuan OpenAI cho Groq/OpenRouter/Ollama/Gemini`.

### Task 3: Lõi — chọn nguồn AI, thông báo nguồn cho widget, cấu hình

**Files:**
- Modify: `src/CoreApi/Options.cs`, `src/CoreApi/Program.cs`, `src/CoreApi/Controllers/ChatController.cs`, `src/ChatWidget/widget.js`, `docker-compose.yml`, `.env.example`, `start.bat`
- Test: thêm vào `tests/CoreApi.Tests/OpenAiClientTests.cs` (options) và `tests/CoreApi.Tests/ChatPermissionTests.cs` (status)

**Interfaces:**
- Consumes: `CoreOptions.AiBaseUrl`, `AiModel`, `AiCompatEnabled` (Task 2).
- Produces: `string? CoreOptions.AiProviderName` (`"Google Gemini"` nếu url chứa `generativelanguage` hoặc dùng `GeminiClient`; `"Groq"` / `"OpenRouter"` theo host; `"Ollama (chạy trên máy)"` nếu `11434`; còn lại = host của url; `null` khi offline); `bool AiRunsLocally` (Ollama).

- [ ] **Step 1: Test hỏng:**
  - `Options_prefer_ai_compat_over_gemini`: có cả `AI_*` và `GEMINI_API_KEY` → `AiCompatEnabled == true`, `AiProviderName == "Groq"` với url `https://api.groq.com/openai/v1`.
  - `Options_legacy_gemini_only`: chỉ `GEMINI_API_KEY`+`GEMINI_MODEL` → `AiCompatEnabled == false`, `GeminiEnabled == true`, `AiProviderName == "Google Gemini"`.
  - `Status_notice_offline`: `TestApp` (không AI) → `privacyNotice` không chứa "Gemini" và chứa "không gửi ra ngoài".
- [ ] **Step 2:** Run filter → FAIL.
- [ ] **Step 3: Cài đặt.** `Program.cs`: đăng ký `AddHttpClient<OpenAiCompatibleClient>()`; `IAiClient` = `OpenAiCompatibleClient` nếu `AiCompatEnabled`, ngược lại `GeminiClient`. `ChatController.Status`: `privacyNotice` = `AiProviderName is null` → `"Trợ lý đang chạy ngoại tuyến: câu hỏi không gửi ra ngoài. Đừng nhập thông tin cá nhân."`; `AiRunsLocally` → `"Câu hỏi được xử lý bằng AI chạy trên máy chủ nội bộ ({tên}). Đừng nhập thông tin cá nhân."`; còn lại → `"Câu hỏi được xử lý bằng dịch vụ AI ({tên}) bên ngoài. Đừng nhập thông tin cá nhân."`. `widget.js` dòng 92: dùng `status.privacyNotice` (giữ chuỗi cũ làm mặc định khi status lỗi). Compose: thêm `AI_BASE_URL`, `AI_API_KEY`, `AI_MODEL` (`${...:-}`) và `extra_hosts: ["host.docker.internal:host-gateway"]` cho `core-api`. `.env.example`: khối 3 biến + chú thích 4 nguồn (giữ `GEMINI_*` ghi "kiểu cũ"). `start.bat`: dòng `[THONG TIN]` hiện khi cả `AI_BASE_URL` và `GEMINI_API_KEY` trống, gợi ý `cai-ai.bat`.
- [ ] **Step 4:** Run `dotnet test tests/CoreApi.Tests` → tất cả PASS.
- [ ] **Step 5: Commit** `feat(ai): chon nguon AI theo .env, widget bao dung nguon dang dung`.

### Task 4: `cai-ai.bat`

**Files:**
- Create: `scripts/env-file.ps1`, `scripts/cai-ai.ps1`, `cai-ai.bat`, `tests/scripts/test-env-file.ps1`

**Interfaces:**
- Produces (dot-source `scripts/env-file.ps1`): `Get-EnvFileValue -Path <string> -Name <string> -> string|null`; `Set-EnvFileValue -Path <string> -Name <string> -Value <string>` (giữ dòng khác, giữ CRLF/LF, UTF-8 không BOM, thêm cuối file nếu thiếu).

- [ ] **Step 1: Test hỏng** `tests/scripts/test-env-file.ps1` (script tự kiểm, `exit 1` khi sai, in `PASS`/`FAIL <tên>`): `EnvFile_preserves_crlf_comments_and_appends_missing_key` (file CRLF có chú thích tiếng Việt; đặt `AI_MODEL` mới + sửa `AI_BASE_URL` có sẵn → chú thích giữ nguyên byte, vẫn CRLF, `AI_MODEL` ở cuối), `Value_with_special_chars_roundtrips` (giá trị chứa `=`, `/`, `:`).
- [ ] **Step 2:** Run `powershell -NoProfile -ExecutionPolicy Bypass -File tests/scripts/test-env-file.ps1` → FAIL.
- [ ] **Step 3: Cài đặt** `env-file.ps1`; `cai-ai.ps1` theo spec 7.3: menu 1–5 kèm link (`https://aistudio.google.com/apikey`, `https://console.groq.com/keys`, `https://openrouter.ai/keys`, `https://ollama.com/download`); khóa nhập bằng `Read-Host -AsSecureString`; kiểm tra `GET {base}/models` với `Authorization: Bearer` (Ollama: `GET http://localhost:11434/v1/models`, ghi `AI_BASE_URL=http://host.docker.internal:11434/v1`); hiện tối đa 20 model, gợi ý mặc định (Gemini `gemini-2.5-flash` nếu có trong danh sách, Groq `llama-3.3-70b-versatile`, OpenRouter model đầu tiên có `:free`, Ollama model đầu tiên); lỗi → `[LOI]`, không ghi; thành công → ghi 3 biến, `docker compose up -d core-api`, in `Tro ly dang dung: <nguon> / <model>`. `cai-ai.bat` gọi `powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\cai-ai.ps1"` rồi `pause`.
- [ ] **Step 4:** Run test script → `PASS` hết. Kiểm tay: chọn Groq với khóa sai → `[LOI]` và `.env` không đổi (`git diff --no-index` bản sao trước/sau).
- [ ] **Step 5: Commit** `feat(cai-ai): chon nguon AI, kiem tra khoa, ghi .env`.

### Task 5: InitTool — khung, quét dự án, hồ sơ YAML, tầng 1

**Files:**
- Modify: `src/InitTool/InitTool.csproj` (thêm `YamlDotNet 16.3.0`, `<AssemblyName>init</AssemblyName>`), `EnterpriseAi.sln` (thêm 2 project), `profiles/php.yaml`, `profiles/aspnet-mvc.yaml`
- Create: `src/InitTool/Scan/ProjectScanner.cs`, `Profiles/Profile.cs`, `Profiles/ProfileLoader.cs`, `Detect/DetectionResult.cs`, `Detect/Tier1Detector.cs`, `profiles/node-express.yaml`, `profiles/python-flask.yaml`, `profiles/python-django.yaml`
- Test: `tests/InitTool.Tests/InitTool.Tests.csproj` (net8, xunit 2.9.2, ref `src/InitTool`, copy `fixtures/**` và `../../profiles/**` ra output), `Tier1DetectorTests.cs`, fixtures `php-session/` (rút gọn từ IS014: `index.php`, `controllers/AuthController.php` có `$_SESSION['user_id']`, `$_SESSION['user_role']`, `views/shared/footer.php` có `</body>`, `sql/schema.sql` có `vaiTro ENUM('user','it','admin')`), `aspnet-identity/` (csproj `Microsoft.NET.Sdk.Web`, `Views/Shared/_Layout.cshtml`, controller có `[Authorize(Roles = "Admin,Staff")]`), `node-express/` (`package.json` có express, `app.js` có `express()` + `req.session.user`, `views/layout.ejs`), `flask-app/` (`app.py` `Flask(__name__)`, `session["user_id"]`, `templates/base.html`), `unknown-go/` (`main.go`, `templates/base.html`).

**Interfaces:**
- Produces:
  - `sealed record ProjectScan(string Root, IReadOnlyList<string> Files)`; `static ProjectScan ProjectScanner.Scan(string root)` — đường dẫn tương đối dùng `/`, bỏ `.git node_modules vendor bin obj .tro-ly-ai-backup`, tối đa 20 000 file.
  - `sealed class Profile` (YAML, `UnderscoredNamingConvention`): `Ten`, `MoTa`, `NgonNgu` (`php|csharp|node|python`), `NhanDien { List<string> File; List<string> NoiDung }`, `GanChat { List<string> FileUngVien; string ViTri = "truoc </body>" }`, `NguoiDung { List<string> Ma; List<string> VaiTro; List<string> PhongBan }` (regex, nhóm 1 = biểu thức lấy giá trị), `VaiTroNguon : List<{ string File; string Regex }>`, `Endpoint { string Dich; string Mau; string Url }`, `DangKy? { string File; string ChenSau; string Dong }`.
  - `static IReadOnlyList<Profile> ProfileLoader.LoadAll(string profilesDir)` (đọc `*.yaml` và `tu-sinh/*.yaml`).
  - `enum Confidence { Thap, TrungBinh, Cao }`; `sealed record DetectionResult(string ProfileName, string Language, Confidence Confidence, string? LayoutFile, string? UserIdExpr, string? RoleExpr, string? DepartmentExpr, IReadOnlyList<string> Roles, IReadOnlyList<string> DepartmentValues, string EndpointPath, string EndpointUrl, string TemplateName, Registration? Registration, string? AiWrittenEndpoint, IReadOnlyList<string> Notes)`; `sealed record Registration(string File, string InsertAfterRegex, string Line)`.
  - `static DetectionResult? Tier1Detector.Detect(ProjectScan scan, IReadOnlyList<Profile> profiles)` — `Cao` khi khớp nhận diện + tìm được layout + mã người dùng; `TrungBinh` khi thiếu một trong vai trò/phòng ban; `Thap`/`null` khi không khớp.

- [ ] **Step 1: Test hỏng** `Tier1DetectorTests`:
  - `Php_fixture_detected_high`: `ProfileName=="php"`, `LayoutFile=="views/shared/footer.php"`, `UserIdExpr=="$_SESSION['user_id']"`, `RoleExpr=="$_SESSION['user_role']"`, `Roles` = `["user","it","admin"]`, `Confidence.Cao`, `DepartmentExpr == null`.
  - `Aspnet_fixture_detected`: `ProfileName=="aspnet-mvc"`, `LayoutFile=="Views/Shared/_Layout.cshtml"`, `Roles` chứa `"Admin"`,`"Staff"`, `UserIdExpr` chứa `ClaimTypes.NameIdentifier`.
  - `Node_fixture_detected`, `Flask_fixture_detected` (layout `views/layout.ejs` / `templates/base.html`, `Registration` khác null).
  - `Unknown_go_not_matched`: trả `null`.
  - `Scanner_skips_forbidden_dirs`: fixture có `node_modules/x.js` → không có trong `Files`.
  - `Profiles_use_correct_widget_path`: mọi hồ sơ nạp được, không hồ sơ nào chứa chuỗi `/widget.js"` mà thiếu `/widget/`.
- [ ] **Step 2:** Run `dotnet test tests/InitTool.Tests --filter Tier1DetectorTests` → FAIL.
- [ ] **Step 3: Cài đặt** scanner, loader, detector; viết lại `php.yaml`, `aspnet-mvc.yaml` theo lược đồ mới (giữ `ten`, `mo_ta`), thêm 3 hồ sơ mới. Chọn layout: lọc `GanChat.FileUngVien` (glob) → file chứa `</body>` (không phân biệt hoa thường); nhiều file → ưu tiên file có tên `layout|footer|base|_Layout`.
- [ ] **Step 4:** Run filter → PASS.
- [ ] **Step 5: Commit** `feat(init): quet du an, ho so YAML 5 loai, nhan dien tang 1`.

### Task 6: InitTool — tầng 2 (AI đề xuất) + che bí mật

**Files:**
- Create: `src/InitTool/Ai/AiSettings.cs`, `IChatAi.cs`, `OpenAiChat.cs`, `SecretRedactor.cs`, `src/InitTool/Io/IConsoleIO.cs`, `SystemConsoleIO.cs`, `src/InitTool/Detect/Tier2AiProposer.cs`, `src/InitTool/Env/EnvFile.cs`
- Test: `tests/InitTool.Tests/Tier2Tests.cs`, `EnvFileTests.cs`, `ScriptedConsoleIO.cs` (test double)

**Interfaces:**
- Produces:
  - `sealed class EnvFile { static EnvFile Load(string path); string? Get(string key); void Set(string key, string value); void AddToList(string key, string item); void RemoveFromList(string key, string item); void RemoveFromListByPrefix(string key, string prefix); void Save(); }` (danh sách phân tách dấu phẩy; giữ CRLF/LF, UTF-8 không BOM, dòng khác giữ nguyên).
  - `sealed record AiSettings(string BaseUrl, string? ApiKey, string Model, string ProviderName)`; `static AiSettings? AiSettings.FromEnv(EnvFile env)` (ưu tiên `AI_*`; chỉ `GEMINI_API_KEY` → base Gemini OpenAI, model `GEMINI_MODEL`; Ollama `host.docker.internal` đổi thành `localhost` vì init chạy trên máy).
  - `interface IChatAi { Task<string?> CompleteJsonAsync(string system, string user, CancellationToken ct); }`; `OpenAiChat(HttpClient, AiSettings) : IChatAi`.
  - `static class SecretRedactor { bool IsForbiddenFile(string relPath); string Redact(string content); }` — che giá trị sau `password|passwd|pwd|secret|api[_-]?key|token|connectionstring|Server=|Host=` bằng `***`.
  - `interface IConsoleIO { string Ask(string question, string? defaultValue = null); int Choose(string question, IReadOnlyList<string> options); bool ConfirmCo(string question); void Info(string text); void Warn(string text); }`.
  - `sealed class Tier2AiProposer(IChatAi ai, IConsoleIO io) { Task<DetectionResult?> ProposeAsync(ProjectScan scan, string providerName, CancellationToken ct); }` — chọn tối đa 8 file ứng viên (layout/đăng nhập/route/entry), mỗi file cắt 12 000 ký tự, cây thư mục tối đa 400 dòng; in danh sách file + nguồn AI, `ConfirmCo` = false → `null` không gọi AI; JSON trả về theo khóa `language, layout_file, user_id_expr, role_expr, department_expr, roles[], department_values[], endpoint_path, endpoint_url, registration{file,insert_after_regex,line}, endpoint_code` (`endpoint_code` chỉ được dùng khi `language` không thuộc `php|csharp|node|python`); `Confidence.TrungBinh`; lưu `profiles/tu-sinh/<tên-thư-mục>.yaml` (không gồm `endpoint_code`).

- [ ] **Step 1: Test hỏng:**
  - `Forbidden_files_are_never_sent`: scan có `.env`, `appsettings.json`, `config/db.php` chứa `password = 'x'` → prompt gửi đi (bắt bởi `FakeChatAi`) không có `.env`/`appsettings.json`, và `'x'` bị thay bằng `***`.
  - `No_consent_no_call`: `ScriptedConsoleIO` trả `ConfirmCo=false` → `FakeChatAi.Calls == 0`, kết quả `null`.
  - `Valid_proposal_for_go_project`: fixture `unknown-go`, AI trả JSON hợp lệ (`language:"go"`, `endpoint_code:"package main..."`) → `DetectionResult.AiWrittenEndpoint` khác null, file `profiles/tu-sinh/unknown-go.yaml` được tạo (thư mục profiles tạm).
  - `Known_language_ignores_ai_code`: `language:"php"` kèm `endpoint_code` → `AiWrittenEndpoint == null`, `TemplateName == "php"`.
  - `Proposal_with_path_outside_root_is_rejected`: `layout_file:"../../x.html"` hoặc `"C:/x.html"` → `null`.
  - `Malformed_json_returns_null`: AI trả `"xin chao"` → `null`.
  - `EnvFile_preserves_crlf_comments_and_appends_missing_key`; `EnvFile_list_add_remove` (`ALLOWED_ORIGINS=http://a` → add `http://b` → `http://a,http://b` → remove `http://a` → `http://b`; add trùng không nhân đôi).
  - `AiSettings_legacy_gemini`: env chỉ có `GEMINI_API_KEY=k`, `GEMINI_MODEL=m` → `BaseUrl == "https://generativelanguage.googleapis.com/v1beta/openai/"`, `Model == "m"`.
- [ ] **Step 2:** Run `dotnet test tests/InitTool.Tests --filter "Tier2Tests|EnvFileTests"` → FAIL.
- [ ] **Step 3: Cài đặt** các lớp trên. Prompt hệ thống (tiếng Anh, chỉ trả JSON đúng khóa ở trên); `OpenAiChat` dùng `response_format json_object`, thử lại không có trường đó khi 400, timeout 90 s.
- [ ] **Step 4:** Run filter → PASS.
- [ ] **Step 5: Commit** `feat(init): tang 2 AI de xuat ho so, che bi mat, hoi CO truoc khi gui`.

### Task 7: InitTool — tầng 3 (hỏi người dùng, quy đổi vai trò/phòng ban)

**Files:**
- Create: `src/InitTool/Detect/Tier3Questions.cs`
- Test: `tests/InitTool.Tests/Tier3Tests.cs`

**Interfaces:**
- Consumes: `DetectionResult`, `ProjectScan`, `IConsoleIO`.
- Produces: `sealed record RoleMapping(string AiRole, string? DepartmentCode)` (`AiRole` ∈ `guest|staff|manager`); `sealed record IntegrationAnswers(DetectionResult Detection, IReadOnlyDictionary<string, RoleMapping> RoleMap, IReadOnlyDictionary<string, string> DepartmentMap, bool DepartmentPerUser, string SiteOrigin, string SiteId, IReadOnlyList<(string Code, string Name)> Departments)`; `static IntegrationAnswers Tier3Questions.Complete(DetectionResult? partial, ProjectScan scan, IConsoleIO io)`.
- Quyết định của kế hoạch: menu quy đổi **không có** lựa chọn `admin` (khóa website không cấp được admin — spec 7.6); với vai trò website có chữ `admin` in ghi chú "quản trị dùng link /ai-admin do cai-dat.bat in ra; trong widget họ là Khách".

- [ ] **Step 1: Test hỏng:**
  - `Asks_missing_layout_and_user_expr`: `partial == null` → hỏi đường dẫn layout (kiểm tra file tồn tại, hỏi lại khi sai), biểu thức mã người dùng, vai trò, danh sách vai trò.
  - `Department_per_user_when_field_found`: `DepartmentExpr` khác null, `DepartmentValues=["IT","KD"]`, người dùng nhập `ky-thuat`, `kinh-doanh` → `DepartmentPerUser == true`, `DepartmentMap["IT"]=="ky-thuat"`; `RoleMap` chỉ hỏi vai trò (không hỏi phòng).
  - `Fixed_department_warns`: không có `DepartmentExpr` → `io.Warn` chứa `"chung mot phong"`; `RoleMap["it"] == new("staff","ky-thuat")`.
  - `Guest_option_for_not_logged_in_is_implicit`: `RoleMap` luôn chứa khóa `""` = `guest`.
  - `Site_id_from_folder_slug`: thư mục `IS014-Helpdesk` → `SiteId == "is014-helpdesk"`; mã phòng nhập sai định dạng (`Ky Thuat`) bị hỏi lại (chỉ `[a-z0-9-]`).
  - `Origin_suggested_from_launchSettings`: fixture aspnet có `Properties/launchSettings.json` `applicationUrl` `https://localhost:7001;http://localhost:5001` → gợi ý mặc định `https://localhost:7001`.
- [ ] **Step 2:** Run `dotnet test tests/InitTool.Tests --filter Tier3Tests` → FAIL.
- [ ] **Step 3: Cài đặt** `Tier3Questions.Complete`; tên phòng hỏi kèm mã (mặc định = mã).
- [ ] **Step 4:** Run filter → PASS.
- [ ] **Step 5: Commit** `feat(init): tang 3 hoi nguoi dung, quy doi vai tro va phong ban theo tung nguoi`.

### Task 8: InitTool — mẫu 4 ngôn ngữ, lập ChangeSet, diff

**Files:**
- Modify/Create: `profiles/templates/php/ai-token.php.tmpl`, `profiles/templates/aspnet/AiTokenController.cs.tmpl`, `profiles/templates/node/ai-token.js.tmpl`, `profiles/templates/python/ai_token_flask.py.tmpl`, `profiles/templates/python/ai_token_django.py.tmpl`
- Create: `src/InitTool/Plan/ChangeSet.cs`, `TemplateRenderer.cs`, `ChangePlanner.cs`, `DiffPrinter.cs`, `src/InitTool/Core/JwtMini.cs`
- Test: `tests/InitTool.Tests/PlannerTests.cs`, `TemplateRuntimeTests.cs`

**Interfaces:**
- Consumes: `IntegrationAnswers`.
- Produces:
  - `sealed record FileChange(string RelPath, string? OldContent, string NewContent, bool AiWritten)`; `sealed record ChangeSet(IReadOnlyList<FileChange> Files, IReadOnlyList<string> GitignoreLines, string SiteKey)`.
  - `static ChangeSet ChangePlanner.Plan(IntegrationAnswers a, ProjectScan scan, string coreUrl, string profilesDir)` — sinh `SiteKey` 48 ký tự; file khóa theo ngôn ngữ: php `ai-tro-ly.config.php` (`return ['key'=>..., 'kid'=>...];`), csharp `appsettings.TroLyAi.json`, node/python `.env.tro-ly-ai`; thẻ widget `<script src="{coreUrl}/widget/widget.js" data-api="{coreUrl}" data-token-url="{EndpointUrl}"></script>` chèn trước `</body>` cuối (không phân biệt hoa thường); nếu layout đã chứa `/widget/widget.js` → không sửa layout; `Registration` → chèn `Line` sau dòng khớp `InsertAfterRegex` lần đầu.
  - `static string TemplateRenderer.Render(string template, IReadOnlyDictionary<string,string> values)` — thay `{{TEN}}`; còn placeholder chưa thay → ném lỗi.
  - Placeholder chung: `{{SITE_ID}} {{ISSUER}} {{AUDIENCE}} {{KEY_FILE}} {{USER_ID_EXPR}} {{ROLE_EXPR}} {{DEPT_EXPR}} {{ROLE_MAP}} {{DEPT_MAP}} {{DEPT_PER_USER}}` (`ROLE_MAP`/`DEPT_MAP` là literal mảng/dict đúng cú pháp từng ngôn ngữ).
  - Mỗi mẫu tách **hàm ký thuần** để test: PHP `tla_sign_ai_token(string $sub, string $siteRole, ?string $siteDept): ?string`; C# `public static string? AiTokenController.Sign(string sub, string siteRole, string? siteDept, string key)`; Node `module.exports.signAiToken(sub, siteRole, siteDept)`; Python `sign_ai_token(sub, site_role, site_dept)`. Trả `null` khi vai trò quy đổi thành `guest`. Endpoint HTTP gọi hàm này với người đang đăng nhập; chưa đăng nhập → `{"token": null}`.
  - `static JwtMini.Sign(IDictionary<string, object> payload, string key, string? kid) -> string` (dùng cho Task 10 và test).
  - `static void DiffPrinter.Print(ChangeSet cs, IConsoleIO io)` — diff dòng kiểu unified, file `AiWritten` in `io.Warn("CODE DO AI VIET, CAN KIEM TRA: <file>")` trước diff.

- [ ] **Step 1: Test hỏng** `PlannerTests`:
  - `Widget_inserted_before_last_body_case_insensitive`: layout `...</body>...</BODY>` → thẻ nằm ngay trước `</BODY>`.
  - `Layout_without_body_is_rejected`: ném `InvalidOperationException` có chữ `</body>`.
  - `Planner_skips_layout_already_containing_widget`.
  - `Key_file_gitignored_and_not_in_code`: `GitignoreLines` chứa file khóa + `.tro-ly-ai-backup/`; không `FileChange` nào ngoài file khóa chứa `SiteKey`.
  - `Ai_written_endpoint_flagged`: `Detection.AiWrittenEndpoint` khác null → `FileChange.AiWritten == true`.
  - `Render_fails_on_missing_placeholder`.
- [ ] **Step 2: Test hỏng** `TemplateRuntimeTests` — mỗi test render mẫu với `RoleMap {"it": staff/ky-thuat, "user": guest}`, chạy hàm ký thuần bằng runtime thật, rồi kiểm JWT bằng `JwtSecurityTokenHandler` (khóa = `SiteKey`, `kid == SiteId`, `role=="staff"`, `department_code=="ky-thuat"`, `exp - iat == 600`, `iss=="web-chu"`, `aud=="tro-ly-ai"`); vai `user` → kết quả null/`None`:
  - `Php_template_signs_valid_jwt` (chạy `docker run --rm -v <tmp>:/w php:8.3-cli php /w/run.php`; bỏ qua khi không có Docker),
  - `Node_template_signs_valid_jwt` (`node run.js`; bỏ qua khi không có `node`),
  - `Python_flask_template_signs_valid_jwt`, `Python_django_template_signs_valid_jwt` (`python run.py`, chỉ import hàm thuần — mẫu không import flask/django ở mức module chứa hàm ký; bỏ qua khi không có `python`),
  - `Aspnet_template_compiles_and_signs` (biên dịch mẫu bằng Roslyn `CSharpCompilation` với tham chiếu ASP.NET Core, gọi `Sign` qua reflection).
- [ ] **Step 3:** Run `dotnet test tests/InitTool.Tests --filter "PlannerTests|TemplateRuntimeTests"` → FAIL.
- [ ] **Step 4: Cài đặt** planner, renderer, diff, `JwtMini`, 5 mẫu (C# theo `SignJwt` trong `src/DemoHost/Program.cs` + header `kid`; mẫu đọc khóa từ file khóa, không viết cứng).
- [ ] **Step 5:** Run filter → PASS (các test runtime có thể báo Skipped trên máy thiếu runtime; trên máy Huy: node, python, Docker có sẵn → phải chạy thật).
- [ ] **Step 6: Commit** `feat(init): mau endpoint token PHP/ASP.NET/Node/Python, lap thay doi va diff`.

### Task 9: InitTool — sao lưu, ghi, manifest, gỡ

**Files:**
- Create: `src/InitTool/Apply/Manifest.cs`, `Installer.cs`, `Uninstaller.cs`
- Test: `tests/InitTool.Tests/InstallerTests.cs` (tạo repo git tạm bằng `git init` + commit fixture)

**Interfaces:**
- Consumes: `ChangeSet`, `EnvFile`, `IConsoleIO`.
- Produces: `sealed record Manifest(string SiteId, string Origin, string CreatedUtc, IReadOnlyList<string> Modified, IReadOnlyList<string> Added, IReadOnlyList<string> GitignoreAdded, bool GitignoreCreated)`; `static string? Installer.FindExistingBackup(string root)`; `static Manifest Installer.Apply(string root, ChangeSet cs, string siteId, string origin)` (sao lưu → ghi → `.gitignore` → `manifest.json`; lỗi giữa chừng → khôi phục những gì đã ghi rồi ném lại); `static bool Uninstaller.Run(string root, EnvFile aiEnv, IConsoleIO io)` (hỏi `CO`; khôi phục, xóa file đã thêm, gỡ dòng `.gitignore` đã thêm hoặc xóa `.gitignore` nếu `GitignoreCreated`, `aiEnv.RemoveFromList("ALLOWED_ORIGINS", origin)`, `aiEnv.RemoveFromListByPrefix("JWT_SITE_KEYS", siteId + ":")`, `Save()`, xóa thư mục sao lưu).

- [ ] **Step 1: Test hỏng:**
  - `Apply_then_uninstall_leaves_git_status_clean`: fixture php trong repo git tạm → `Apply` → `git status --porcelain` không rỗng → `Uninstaller.Run` (CO) → `git status --porcelain` rỗng.
  - `Apply_and_uninstall_work_in_path_with_spaces_and_diacritics`: như trên trong thư mục `Dự án Thử`.
  - `Second_install_is_refused_while_manifest_exists`: `FindExistingBackup` khác null sau `Apply`.
  - `Failed_write_rolls_back`: file đích bị khóa (mở `FileShare.None`) → `Apply` ném, các file đã ghi trước đó trở về nội dung gốc.
  - `Uninstall_removes_origin_and_site_key_from_env`: `.env` có `ALLOWED_ORIGINS=http://localhost:5090,http://site`, `JWT_SITE_KEYS=a:k1,is014:k2` → sau gỡ còn `http://localhost:5090` và `a:k1`.
  - `Uninstall_without_co_changes_nothing`.
- [ ] **Step 2:** Run `dotnet test tests/InitTool.Tests --filter InstallerTests` → FAIL.
- [ ] **Step 3: Cài đặt** 3 lớp; `CreatedUtc` dạng `yyyyMMdd-HHmmss` = tên thư mục sao lưu.
- [ ] **Step 4:** Run filter → PASS.
- [ ] **Step 5: Commit** `feat(init): sao luu, ghi co hoan tac, manifest va go cai dat`.

### Task 10: InitTool — nối với lõi (khóa, origin, phòng ban, link admin) + CLI

**Files:**
- Create: `src/InitTool/Core/CoreAdminClient.cs`
- Modify: `src/InitTool/Program.cs`
- Test: `tests/InitTool.Tests/CoreAdminClientTests.cs`, `CliTests.cs`

**Interfaces:**
- Consumes: mọi lớp Task 5–9, `JwtMini.Sign`.
- Produces:
  - `sealed class CoreAdminClient(HttpClient http, string coreUrl, string mainKey, string issuer, string audience) { Task<bool> IsUpAsync(CancellationToken ct); Task EnsureDepartmentsAsync(IEnumerable<(string Code, string Name)> deps, CancellationToken ct); string AdminLink(TimeSpan life); }` — token admin ký bằng khóa chính, **không** `kid`, `sub = "init-tool"`, sống 5 phút cho API; `AdminLink` = `{coreUrl}/ai-admin/index.html#token={jwt}` với `life` mặc định 8 giờ; phòng ban đã tồn tại (HTTP 409/400 có thông điệp trùng) coi như thành công.
  - CLI `init.exe`:
    - `init cai <thư-mục-website> --ai-repo <thư-mục-repo-AI> [--core-url http://localhost:5080]`: kiểm `git` repo + `git status --porcelain` (bẩn → hỏi tiếp tục) → `FindExistingBackup` (có → khuyên chạy `go-cai-dat.bat`, thoát 2) → tầng 1 → (Thap/null) tầng 2 nếu `AiSettings.FromEnv` khác null → tầng 3 → `ChangePlanner.Plan` → `DiffPrinter.Print` → `ConfirmCo` → `Installer.Apply` → `.env` lõi: `AddToList("ALLOWED_ORIGINS", origin)`, `AddToList("JWT_SITE_KEYS", siteId + ":" + key)`, `Save()` → `docker compose up -d core-api` (cwd = repo AI) → chờ `IsUpAsync` tối đa 90 s → `EnsureDepartmentsAsync` → in `AdminLink(8h)` và các bước còn lại (spec 7.4 cuối); DB website không phải PostgreSQL → in ghi chú không có dữ liệu sống.
    - `init go <thư-mục-website> --ai-repo <...>`: `Uninstaller.Run` → `docker compose up -d core-api`.
    - `init link-admin --ai-repo <...> [--hours 8]`: in link.
    - Mã thoát: 0 thành công, 1 lỗi, 2 người dùng hủy/không đủ điều kiện.

- [ ] **Step 1: Test hỏng:**
  - `Admin_token_has_no_kid_and_admin_role` (giải mã JWT trong link).
  - `EnsureDepartments_posts_each_and_tolerates_existing` (fake handler: lần 2 trả 400 "đã tồn tại").
  - `Cli_cai_without_co_writes_nothing`: chạy `Program.Main` với `ScriptedConsoleIO` (CLI nhận `IConsoleIO` qua hàm `RunAsync(string[] args, IConsoleIO io, Func<HttpClient> http, Func<string,string,int> runProcess)` để test thay docker/git), fixture php trong repo git tạm, trả lời đủ tầng 3, `ConfirmCo=false` → `git status --porcelain` rỗng, `.env` lõi không đổi, mã thoát 2.
  - `Cli_cai_full_flow_updates_env_and_calls_compose`: `ConfirmCo=true` → `.env` lõi có origin và `JWT_SITE_KEYS` chứa `is014-helpdesk:`; `runProcess` được gọi với `docker compose up -d core-api`.
- [ ] **Step 2:** Run `dotnet test tests/InitTool.Tests --filter "CoreAdminClientTests|CliTests"` → FAIL.
- [ ] **Step 3: Cài đặt** `CoreAdminClient`, `Program.RunAsync` + `Main` mỏng dùng `SystemConsoleIO`, `HttpClient`, `Process`.
- [ ] **Step 4:** Run `dotnet test tests/InitTool.Tests` → tất cả PASS.
- [ ] **Step 5: Commit** `feat(init): noi voi loi - khoa website, origin, tao phong ban, link admin, CLI`.

### Task 11: File `.bat` cài/gỡ/link admin + build bằng Docker + tài liệu

**Files:**
- Modify: `installer/cai-dat.bat`, `installer/go-cai-dat.bat`, `.gitignore` (thêm `installer/bin/`, `profiles/tu-sinh/` giữ lại — **được** commit), `docs/huong-dan/HUONG_DAN_CHAY_THU.md` (mục 6 → `cai-ai.bat`; mục 9 → `cai-dat.bat`, `go-cai-dat.bat`, `mo-ai-admin.bat`, bảng 4 ngôn ngữ, khóa riêng từng website), `README.md` (mục cách chạy)
- Create: `installer/mo-ai-admin.bat`, `installer/build-init.bat`

**Interfaces:**
- Consumes: CLI Task 10.
- Produces: `installer\build-init.bat` — nếu `installer\bin\init.exe` chưa có hoặc cũ hơn file mới nhất trong `src\InitTool` thì chạy `docker run --rm -v "%REPO%:/src" -w /src mcr.microsoft.com/dotnet/sdk:8.0 dotnet publish src/InitTool/InitTool.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o installer/bin`; lỗi → `[LOI]` + gợi ý bật Docker.
- `cai-dat.bat "<thư mục>"`: không tham số → in cách kéo thả, `pause`; kiểm `docker info`; lõi chưa trả `/api/health` → gọi `..\start.bat`; `call build-init.bat`; `installer\bin\init.exe cai "%~1" --ai-repo "%REPO%"`; `pause`. `go-cai-dat.bat "<thư mục>"` → `init.exe go`. `mo-ai-admin.bat` → `init.exe link-admin` rồi mở link bằng `start ""`.
- Bỏ các file khung thừa `installer/start.bat`, `installer/stop.bat` **chỉ khi** chúng chỉ gọi lại `..\start.bat`/`..\stop.bat` (đọc trước; nếu có logic riêng thì giữ).

- [ ] **Step 1:** Viết các `.bat` (ASCII, CRLF; đường dẫn luôn trong `"..."`; `%~dp0` cho thư mục repo).
- [ ] **Step 2: Kiểm** `installer\build-init.bat` trên máy (Docker chạy) → `installer\bin\init.exe` tồn tại; chạy lần 2 không build lại (in `[OK] init.exe da co`).
- [ ] **Step 3: Kiểm** `cai-dat.bat` không tham số → in hướng dẫn; với thư mục không tồn tại → `[LOI]`.
- [ ] **Step 4:** Cập nhật tài liệu; `git status` không thấy `installer/bin/`.
- [ ] **Step 5: Commit** `feat(installer): cai-dat/go-cai-dat/mo-ai-admin, build init.exe bang Docker, cap nhat huong dan`.

### Task 12: Kiểm tra đầu-cuối trên 3 website

**Files:** không sửa mã (chỉ sửa lỗi phát sinh trong task tương ứng rồi quay lại đây). Ghi kết quả vào `docs/huong-dan/KET_QUA_KIEM_TRA_INIT.md`.

- [ ] **Step 1: Chuẩn bị** clone mới vào thư mục tạm: `git clone https://github.com/huyy0209/IS014-Helpdesk.git`, `git clone https://github.com/huyy0209/WebDatVeXe.git`; dựng app Node/Express nhỏ có đăng nhập session (thư mục tạm, `git init`). Chạy IS014 bằng Docker (`php:8.3-apache` + `mysql:8`, nạp `sql/iso1234.sql`, cấu hình DB theo `README`/`IMPORT_README.txt` của repo); WebDatVeXe bằng `dotnet run` (LocalDB, tài khoản thử trong `Data/SeedData.cs`).
- [ ] **Step 2: IS014:** `installer\cai-dat.bat <IS014>` → tầng 1 nhận `php`, quy đổi `it` → `staff`/`ky-thuat`, `user` → Khách → `CO`. Đăng nhập vai `it` → widget hiện, `/api/ai-token` trả JWT có `kid` = `is014-helpdesk`, `/api/chat/status` trả `staff`/`ky-thuat`; vai `user` → `guest`; vai `admin` → `guest`.
- [ ] **Step 3: WebDatVeXe:** tương tự (`Staff` → `staff`/`cham-soc-khach-hang`); khách hàng đăng nhập → `guest`.
- [ ] **Step 4: Node app:** AI bật (`cai-ai.bat` với một nguồn miễn phí) → tầng 1 nhận `node-express`; chạy lại một lần với AI tắt trên fixture `unknown-go` → hoàn thành bằng câu hỏi tầng 3 và in hướng dẫn tự viết endpoint (không sinh code).
- [ ] **Step 5:** `mo-ai-admin.bat` → /ai-admin mở với vai admin; Bước 2 thấy phòng ban đã tạo; Bước 6 Chạy tự kiểm tra → **0 lộ**; Bật trợ lý.
- [ ] **Step 6:** Hỏi thử qua widget với AI bật (Gemini và một nguồn khác): trả lời có nguồn; câu dữ liệu sống của web demo (`localhost:5090`, NV Kinh doanh "Hợp đồng tôi phụ trách") vẫn trả kết quả với model có hỗ trợ tools.
- [ ] **Step 7:** `go-cai-dat.bat` cho cả 3 website → `git status --porcelain` rỗng; `.env` lõi không còn origin/khóa của chúng.
- [ ] **Step 8:** `dotnet test tests/CoreApi.Tests` và `dotnet test tests/InitTool.Tests` → tất cả PASS. Ghi kết quả, commit `test(init): ket qua kiem tra dau cuoi IS014, WebDatVeXe, app Node`.
