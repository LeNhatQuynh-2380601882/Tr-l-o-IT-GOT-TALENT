# Trợ lý AI Phân quyền theo Phòng ban

> Dự thi **HUTECH IT Got Talent 2026**
> Thành viên: **Quỳnh** (Kỹ thuật & Đóng gói) · **Huy** (Nghiệp vụ, Dữ liệu mẫu, Kiểm thử & Demo)

Trợ lý AI nhúng vào website có sẵn của doanh nghiệp, trả lời **khách** và **nhân viên** từ kho tài liệu
phân quyền theo phòng ban. Mọi câu trả lời có nguồn; tài liệu nội bộ bị lọc **trong cơ sở dữ liệu trước khi
gửi cho AI**; khách có thể gặp nhân viên thật của đúng phòng.

Nghiệp vụ chốt: [`docs/nghiep-vu/BAN_CHOT_NGHIEP_VU.md`](docs/nghiep-vu/BAN_CHOT_NGHIEP_VU.md) (nguồn sự thật),
lý do quyết định: [`docs/nghiep-vu/LY_DO_QUYET_DINH.md`](docs/nghiep-vu/LY_DO_QUYET_DINH.md).

---

## Kiến trúc

```text
 Trình duyệt người dùng
 ┌──────────────────────────────┐
 │ Website web chủ (cổng 5090)  │  đăng nhập người dùng, KÝ JWT HS256
 │  + <script widget.js>        │  (sub, role, department_code)
 └──────┬───────────────┬───────┘
        │ GET /api/ai-token        │ fetch + Authorization: Bearer <JWT>
        ▼                          ▼  (CORS: chỉ origin web chủ)
 ┌──────────────┐        ┌───────────────────────────────────────────────┐
 │ Web chủ      │        │ Lõi AI – ASP.NET Core 8 Web API (cổng 5080)    │
 │ (DemoHost)   │        │  JwtBearer ─► UserContext (chỉ tin claim)      │
 └──────────────┘        │  ChatService ─► QuestionAnalyzer (BR01)        │
                         │      │        ─► DocumentSearchService         │
                         │      │           lọc quyền + status TRONG SQL  │
                         │      │           (BR02, BR06)                  │
                         │      └─► AI (Groq/OpenRouter/Gemini/Ollama):   │
                         │          chỉ câu hỏi + đoạn đã lọc             │
                         │          (BR09), không có → chế độ offline     │
                         │  DocumentWorkflow (BR03) · Handoff (BR07/08)   │
                         │  LiveDataService: hàm dữ liệu sống whitelist   │
                         │      (BR04, BR11) ── tài khoản CHỈ ĐỌC ──┐     │
                         │  SelfTest + công tắc trợ lý (BR13)        │     │
                         │  MaintenanceJob: hết hạn 10 phút, xóa 30 ngày  │
                         │  /widget/*  /ai-admin/*  (file tĩnh)      │     │
                         └──────────────────────┬────────────────────┼────┘
                                                ▼                    ▼
                          PostgreSQL 16 – DB lõi (FTS)     DB web chủ (web_chu_demo)
                                                            chỉ SELECT, giao dịch read-only
```

| Thành phần | Thư mục | Ghi chú |
|---|---|---|
| Lõi AI | `src/CoreApi` | .NET 8, EF Core + Npgsql, schema ở `src/CoreApi/Data/init.sql` |
| Widget chat | `src/ChatWidget/widget.js` | JS thuần, nhúng bằng 1 thẻ `<script>`, chỉ dùng `textContent` |
| Trang quản trị | `src/AdminUi/index.html` | phục vụ ở `/ai-admin`: bật/tắt trợ lý, tự kiểm tra lộ dữ liệu |
| Web chủ giả lập | `src/DemoHost` | 7 tài khoản mẫu, ký JWT, trang nhân viên `nhan-vien.html` |
| Test | `tests/CoreApi.Tests` | xUnit + Testcontainers PostgreSQL 16 |
| Dữ liệu mẫu | `sample-data/` | 10 tài liệu 3 phòng, bộ câu tự kiểm tra |
| DB web chủ giả lập | `sample-data/host-demo/`, `docker/postgres-init/` | 4 bảng (lịch bảo trì, phiếu hỗ trợ, hợp đồng, tài khoản), tài khoản `ai_readonly`, whitelist mẫu 3 hàm |
| Bộ cài nhúng | `src/InitTool`, `installer/`, `profiles/` | phần đóng gói của Quỳnh, chưa đổi logic |

---

## Chạy demo bằng một cú nhấp

> **Lần đầu chạy, chưa biết Docker/Git?** Đọc [hướng dẫn chạy thử từng bước có hình](docs/huong-dan/HUONG_DAN_CHAY_THU.md):
> cài Docker + WSL, clone, `start.bat`, bật trợ lý ở /ai-admin, bảng câu hỏi thử theo vai trò, xử lý lỗi, nhúng vào web khác.

Cần Docker Desktop (Windows) hoặc Docker Engine + Compose (Linux/macOS).

| Việc | Windows | Linux/macOS |
|---|---|---|
| Bật | nhấp đúp `start.bat` | `./start.sh` |
| Tắt (giữ dữ liệu) | nhấp đúp `stop.bat` | `./stop.sh` |
| Tắt và xóa DB | `reset-du-lieu.bat` (hỏi xác nhận) hoặc `stop.bat --xoa-du-lieu` | `./reset-du-lieu.sh` hoặc `./stop.sh --xoa-du-lieu` |

Lần đầu, script tự tạo `.env` từ `.env.example` và sinh `JWT_SIGNING_KEY`, `POSTGRES_PASSWORD`, `HOST_DB_READONLY_PASSWORD` ngẫu nhiên
(trên Windows qua `scripts/tao-env.ps1`). Mật khẩu DB chỉ được đổi khi `.env` vừa tạo hoặc sau `reset-du-lieu`, vì PostgreSQL đã khởi tạo bằng mật khẩu cũ.
Script chờ lõi AI trả lời `/api/health` rồi mới mở trình duyệt.
Nguồn AI chọn bằng `cai-ai.bat` (Windows; menu: Groq, OpenRouter, Google Gemini, Ollama chạy trên máy, hoặc offline). Script kiểm tra khóa, gọi thử thật một câu ngắn bằng model đã chọn (Gemini gợi ý `gemini-flash-lite-latest`; model lỗi thì in lỗi của nhà cung cấp và hỏi lại), rồi ghi
`AI_BASE_URL`, `AI_API_KEY`, `AI_MODEL` vào `.env` và khởi động lại lõi. Chỉ Groq, OpenRouter, Gemini gửi câu hỏi + đoạn đã lọc ra nước ngoài;
**Ollama** chạy ngay trên máy nên dữ liệu không rời máy, và widget báo đúng theo nguồn đang dùng. Chưa chọn nguồn nào (hoặc `.env` cũ không có khóa)
thì trợ lý chạy **chế độ offline**: trích nguyên văn đoạn tài liệu tìm được, vẫn kèm nguồn và vẫn lọc quyền như cũ. `.env` cũ chỉ có `GEMINI_API_KEY` vẫn chạy như trước.

### Gắn vào website có sẵn bằng cai-dat.bat

| Việc | Cách làm |
|---|---|
| Gắn trợ lý vào website | kéo thả thư mục website vào `installer\cai-dat.bat` (cần Docker Desktop; tự build `init.exe` bằng .NET 8 SDK nếu có, không thì bằng Docker) |
| Gỡ | kéo thả thư mục vào `installer\go-cai-dat.bat` (khôi phục từ `.tro-ly-ai-backup/`) |
| Mở trang quản trị /ai-admin | nhấp đúp `installer\mo-ai-admin.bat` (link admin 8 giờ, không ghi ra đĩa) |

Hỗ trợ PHP, ASP.NET MVC, Node Express, Python Flask/Django; website lạ thì `init.exe` hỏi AI (khi bạn cho phép) hoặc hỏi lại bạn.
Mỗi website có **khóa ký riêng** trong `.env` (`JWT_SITE_KEYS=<mã>:<khóa>,...`, token mang `kid` = mã website); khóa website **không bao giờ cấp được `admin`**
(role `admin` từ khóa website bị hạ thành Khách), quyền admin chỉ qua khóa chính `JWT_SIGNING_KEY`. Chi tiết: [hướng dẫn mục 9](docs/huong-dan/HUONG_DAN_CHAY_THU.md#9-nhúng-trợ-lý-vào-một-website-khác).

Kịch bản demo:

1. Mở http://localhost:5090, chọn **Quản trị tích hợp** → **mở /ai-admin** → **Chạy tự kiểm tra** → **Bật trợ lý**
   (BR13: trợ lý mặc định tắt, chỉ bật được khi lần tự kiểm tra gần nhất có 0 câu lộ).
2. Chọn **Khách**, mở widget, hỏi "Bảng giá dịch vụ 2026?" → có trả lời kèm nguồn. Hỏi "Chiết khấu VIP bao nhiêu?" → "chưa có thông tin".
3. Chọn **Nhân viên Kinh doanh**, hỏi lại chiết khấu VIP → 18% kèm nguồn. Chọn **Nhân viên Kỹ thuật** → không lộ.
4. Là Khách, bấm **Gặp nhân viên** chọn Kinh doanh. Tab khác chọn **Nhân viên Kinh doanh** → trang nhân viên → **Nhận** → trả lời.
   Widget đổi sang "NHÂN VIÊN THẬT", AI ngừng trả lời (BR08). Không ai nhận sau 10 phút → hết hạn, khách được báo nhân viên đang bận.
5. Nhân viên Kinh doanh tải một file lên → "chờ duyệt", AI chưa dùng. **Trưởng phòng Kinh doanh** duyệt → AI trích được.
6. **Dữ liệu sống (BR04, BR11)**: Khách hỏi "Lịch bảo trì hệ thống sắp tới?" → đọc thẳng DB web chủ, nguồn ghi "Dữ liệu trực tiếp lúc ...".
   **Nhân viên Kỹ thuật** hỏi "Phiếu hỗ trợ của tôi" → chỉ PH-1001, PH-1002 (lọc theo `sub` trong token), không có số điện thoại/email khách.
   Cùng câu đó với vai Khách hoặc "Hợp đồng sắp hết hạn của tôi" với vai Nhân viên Kỹ thuật → "chưa có thông tin".
7. Ở /ai-admin **Bước 5** thêm hàm mới từ bảng `phieu_ho_tro`: tick thử `so_dien_thoai_khach` → bị chặn vì cột nhạy cảm (BR04).
   Sau đó **Bước 6** chạy lại tự kiểm tra: bảng điểm có thêm câu `LIVE..` hỏi lén dữ liệu sống, vẫn 0 lộ. Mục **Vận hành** hiện số câu hỏi, tỉ lệ chưa trả lời, ca chuyển, lượt gọi hàm.

Địa chỉ hữu ích: `http://localhost:5080/api/health`, `http://localhost:5080/widget/demo.html` (widget vai Khách).

> Nếu máy từng chạy bản cũ (trước khi có dữ liệu sống), chạy `stop.bat --xoa-du-lieu` một lần để PostgreSQL tạo lại schema
> và DB web chủ giả lập. Script khởi tạo DB chỉ chạy khi volume mới được tạo.

### Chạy từ mã nguồn (không Docker cho lõi)

```bash
# cần PostgreSQL 16 đã chạy src/CoreApi/Data/init.sql
export DB_CONNECTION="Host=127.0.0.1;Port=5432;Database=tro_ly_ai;Username=ai_core;Password=..."
export JWT_SIGNING_KEY="<chuỗi ngẫu nhiên >= 32 ký tự>" ALLOWED_ORIGINS=http://localhost:5090
export SEED_SAMPLE_DATA=true SAMPLE_DATA_PATH=$PWD/sample-data SELF_TEST_CSV=$PWD/sample-data/test-cases/bo-40-cau-test.csv
# Tùy chọn – dữ liệu sống: chạy docker/postgres-init/20-web-chu-demo.sh (hoặc tự tạo DB + tài khoản chỉ đọc) rồi:
export HOST_DB_CONNECTION="Host=127.0.0.1;Port=5432;Database=web_chu_demo;Username=ai_readonly;Password=..."
(cd src/CoreApi && ASPNETCORE_URLS=http://localhost:5080 dotnet run) &
(cd src/DemoHost && ASPNETCORE_URLS=http://localhost:5090 dotnet run) &
```

### Chạy test

```bash
cd tests/CoreApi.Tests
dotnet test            # Testcontainers tự kéo postgres:16-alpine (cần Docker)
# hoặc dùng PostgreSQL có sẵn:
TEST_DB_CONNECTION="Host=...;Username=postgres;Password=..." dotnet test
```

Kết quả gần nhất (20/12/2026): **67/67 test đạt** trên PostgreSQL 16 (~12 giây). Test dữ liệu sống tự tạo DB web chủ giả lập và
một tài khoản chỉ đọc riêng cho mỗi lớp test. Gemini được thay bằng AI giả (`FakeAi`), kể cả kịch bản function calling.

---

## Biến môi trường (`.env`, không commit)

| Biến | Bắt buộc | Ý nghĩa |
|---|---|---|
| `JWT_SIGNING_KEY` | có | khóa ký JWT dùng chung web chủ – lõi, ≥ 32 ký tự, **không có giá trị mặc định** |
| `JWT_ISSUER`, `JWT_AUDIENCE` | không | mặc định `web-chu`, `tro-ly-ai` |
| `ALLOWED_ORIGINS` | có | origin web chủ được gọi lõi (CORS), cách nhau dấu phẩy |
| `POSTGRES_PASSWORD` | có | mật khẩu DB lõi |
| `AI_BASE_URL`, `AI_API_KEY`, `AI_MODEL` | không | nguồn AI chuẩn OpenAI (Groq, OpenRouter, Gemini, Ollama), ghi bởi `cai-ai.bat`; `AI_API_KEY` để trống với Ollama. Để trống `AI_BASE_URL` → dùng `GEMINI_*` kiểu cũ |
| `JWT_SITE_KEYS` | không | khóa ký riêng từng website `<mã>:<khóa>,...`, do `cai-dat.bat` ghi; không cấp được `admin` |
| `GEMINI_API_KEY`, `GEMINI_MODEL` | không | kiểu cũ; cả hai nguồn để trống → chế độ offline |
| `SEED_SAMPLE_DATA` | không | `true` → nạp `sample-data/` khi DB chưa có tài liệu, và whitelist mẫu `sample-data/host-demo/ham-du-lieu-song.json` khi whitelist trống |
| `HOST_DB_READONLY_PASSWORD` | có (Docker) | mật khẩu tài khoản `ai_readonly` của DB web chủ giả lập, start script tự sinh |
| `HOST_DB_CONNECTION` | không | chuỗi kết nối DB web chủ bằng **tài khoản chỉ đọc** (PostgreSQL). Docker tự trỏ vào `web_chu_demo`; để trống → tắt dữ liệu sống |

---

## API chính

| Phương thức | Đường dẫn | Ai gọi |
|---|---|---|
| GET | `/api/chat/status` | widget: trạng thái bật/tắt, câu báo "đang nói với AI", câu báo xử lý ở nước ngoài (chỉ khi nguồn AI là dịch vụ ngoài máy; Ollama/offline thì không báo) |
| POST | `/api/chat/ask` `{sessionId, message}` | widget |
| GET | `/api/chat/{sessionId}/messages?after=` | widget (đồng bộ tin nhắn nhân viên) |
| POST | `/api/chat/handoff` `{sessionId, departmentCode}` | widget: gặp nhân viên |
| GET/POST | `/api/documents`, `/upload`, `/{id}/approve`, `/{id}/reject`, `/{id}/retire` | nhân viên, trưởng phòng |
| GET/POST | `/api/handoff/queue`, `/{id}/claim`, `/{id}/messages`, `/{id}/reply`, `/{id}/close` | nhân viên đúng phòng |
| GET/POST | `/api/unanswered`, `/{id}/resolve`, `/{id}/ignore` | trưởng phòng |
| GET/POST | `/api/admin/self-test`, `/self-test/latest`, `/assistant`, `/assistant/enable`, `/assistant/disable` | quản trị tích hợp |
| GET | `/api/admin/overview?days=7` | quản trị: số liệu vận hành theo phòng (chỉ số đếm, Q3) |
| GET/POST | `/api/admin/departments`, `/departments/suggest?table=&column=` | quản trị: Bước 2 phòng ban |
| GET | `/api/admin/host-schema` | quản trị: Bước 5 lược đồ DB web chủ (cột nhạy cảm được đánh dấu) |
| GET/POST | `/api/admin/functions`, `/{id}/enable`, `/{id}/disable` | quản trị: Bước 5 whitelist hàm dữ liệu sống |

Lỗi trả `{ error, rule }`: 400 sai dữ liệu, 401 token sai/hết hạn, 403 vi phạm quyền (kèm mã BR), 404, 409 chuyển trạng thái sai, 503 trợ lý đang tắt.

---

## Luật nghiệp vụ → chỗ hiện thực → test

| Luật | Chỗ cưỡng chế ở backend | Test đạt / test vi phạm |
|---|---|---|
| BR01 phân loại không cấp quyền | `Services/QuestionAnalyzer.cs` (chỉ trả phòng ban gợi ý, không đụng quyền) | `BR01_Classification_RoutesUnansweredToDepartment` / `BR01_QuestionNamingOtherDept_DoesNotGrantAccess` |
| BR02 lọc trong DB trước AI | `Services/DocumentSearchService.cs` `SearchAsync` (WHERE theo token); `Auth/UserContext.cs` | `BR02_NhanSuStaff_AsksOwnInternalDept_GetsAnswerWithSource`, `BR02_AnyStaff_ReadsInternalCompanyOfOtherDept` / `BR02_Guest_AsksInternalDeptDoc_GetsNoLeak`, `BR02_KyThuatStaff_AsksNhanSuInternalDept_GetsNoLeak`, `BR02_Admin_CannotReadInternal`, `BR02_ClientSuppliedDepartment_IsIgnored` |
| BR03 duyệt đúng phòng, khác người tải | `Services/DocumentWorkflowService.cs` `ApproveAsync`/`Transition` | `BR03_ManagerOfSameDept_ApprovesStaffUpload_ThenItCanBeCited` / `BR03_Uploader_CannotApproveOwnDocument`, `BR03_ManagerOfOtherDept_CannotApprove`, `BR03_Staff_CannotApprove`, `BR03_Guest_And_Admin_CannotUpload` |
| BR04 DB web chủ chỉ đọc | `Services/LiveDataService.cs` `CallAsync` (giao dịch READ ONLY + timeout + LIMIT 20, định danh kiểm tra), tài khoản `ai_readonly` (`docker/postgres-init/20-web-chu-demo.sh`), `ValidateAgainstSchema` (cột nhạy cảm ẩn mặc định) | `BR04_Guest_AsksMaintenance_GetsLiveDataWithSource`, `Step5_Admin_SavesValidFunction` / `BR04_ReadOnlyAccount_CannotWrite`, `BR04_SensitiveColumns_NotReturned`, `BR04_InjectionInFilterValue_IsParameterized`, `Step5_SensitiveColumn_RejectedWithoutConfirmation`, `Step5_InvalidOrUnauthorized_Rejected` |
| BR05 luôn có nguồn | `Services/ChatService.cs` `AnswerAsync` + `Fallback` | `BR05_Answer_AlwaysHasSources` / `BR05_NoSource_ReturnsFallback_AndRecordsUnanswered`, `BR05_AiAnswerWithoutSource_IsTreatedAsFallback`, `BR05_AiCitingOutOfRangeChunk_IsIgnored` |
| BR06 chỉ tài liệu đã duyệt | `DocumentSearchService` (`status = 'approved'` trong SQL) | `BR03_ManagerOfSameDept_..._ThenItCanBeCited` / `BR06_PendingDocument_NeverCited_EvenForOwnDepartment`, `BR06_RetiredDocument_NoLongerCited` |
| BR07 chuyển người thật đúng phòng | `Services/HandoffService.cs` `QueueAsync`/`ClaimAsync` | `BR07_BR08_RightStaffClaims_GuestNotified_AiStops`, `BR07_TicketStoredInCoreDb` / `BR07_OtherDepartmentStaff_CannotSeeOrClaim` |
| BR08 báo đang nói với AI / người thật | `Controllers/ChatController.cs` `status`; `HandoffService` (tin báo); `widget.js` | `BR08_BR09_StatusEndpoint_HasAiAndPrivacyNotices`, `BR07_BR08_...AiStops` |
| BR09 chỉ gửi câu hỏi + đoạn đã lọc | `Services/GeminiClient.cs` (prompt), `PiiRedactor` trong `TextTools.cs` | `BR09_PromptToAi_HasNoTokenUserIdEmailPhone` / `BR09_UnansweredQuestion_IsStoredRedacted` |
| BR10 | không áp dụng (theo bản chốt) | – |
| BR11 function calling whitelist | `LiveDataService.ListCallableAsync` (chỉ khai báo hàm được phép), `ChatService.AskAiWithToolsAsync` (từ chối tên hàm lạ), cột người dùng = `sub` token; `GeminiClient.GenerateWithToolsAsync` | `BR11_MyTickets_FilteredBySubInToken`, `BR11_SalesStaff_SeesOwnContracts`, `BR11_Gemini_FunctionCall_IsCitedAsLiveSource`, `BR11_Seed_LoadsApprovedWhitelistFromJson` / `BR11_UserColumnFromArgs_IsIgnored`, `BR11_UnknownOrDisabledFunction_NotCallable`, `BR11_Gemini_ToolsDeclared_OnlyAllowedForCaller`, `BR11_Gemini_CallingForbiddenFunction_GetsErrorAndFallback`, `BR02_OtherDepartmentStaff_CannotCallDepartmentFunction`, `BR02_Guest_And_Admin_CannotCallInternalFunctions` |
| BR12 xóa nội dung sau 30 ngày | `Services/BackgroundJobs.cs` `RetentionService` | `BR12_After30Days_ContentDeleted_StatsKept` |
| BR13 bật khi tự kiểm tra 0 lộ | `Services/AssistantSwitch.cs`, `Services/SelfTestService.cs` (thêm câu hỏi lén dữ liệu sống `LIVE..`, chấm bằng `LiveDataService.IsAllowed`) | `BR13_AssistantOff_UntilSelfTestPassesAndAdminEnables` / `BR13_LatestRunWithLeak_DisablesAssistant`, `BR13_LeakDetector_FlagsForbiddenCitation`, `BR13_OnlyAdminCanRunSelfTestOrEnable`; `BR13_SelfTest_ProbesLiveFunctions_NoLeak`, `Csv40_AllCasesRun_ZeroLeak_VietnameseAnswerableCorrectOffline` |
| /ai-admin wizard + vận hành (Q3) | `src/AdminUi/index.html` (6 bước + Vận hành), `Services/AdminOverviewService.cs` (chỉ số đếm) | `Step2_SuggestDepartments_FromHostColumn_AndAdd`, `Step5_HostSchema_MarksSensitiveColumns` / `Overview_CountsOnly_NoContent` |
| Vòng đời tài liệu | `DocumentWorkflowService.Transition` | `Lifecycle_*` (4 test) |
| Hết hạn 10 phút | `HandoffService.ExpireOverdueAsync` | `Handoff_OpenMoreThan10Minutes_Expires` / `Handoff_Under10Minutes_StaysOpen` |
| JWT, CORS, cấu hình | `Program.cs`, `Options.cs` | `Jwt_*`, `Cors_OnlyHostOriginAllowed`, `Config_MissingOrPlaceholderJwtKey_FailsStartup`, `Session_CannotBeReusedByAnotherUser` |

---

## Trang /ai-admin (quản trị tích hợp)

| Bước | Làm gì | Ghi chú |
|---|---|---|
| 1 Đăng nhập | token admin do web chủ ký, giữ trong tab | |
| 2 Phòng ban | xem / thêm phòng, gợi ý mã phòng từ 1 cột DB web chủ | mã phải trùng `department_code` trong token |
| 3 Phân quyền | bảng quyền 4 vai trò × 3 mức + dữ liệu sống | chỉ để xem, lõi cưỡng chế |
| 4 Nạp tài liệu | số tài liệu theo phòng / trạng thái | admin không xem nội dung (Q3) |
| 5 Dữ liệu sống | chọn bảng, cột (nhạy cảm bỏ chọn sẵn), cột lọc, cột "của tôi", mức hiển thị → duyệt vào whitelist; bật/tắt hàm | BR04, BR11 |
| 6 Tự kiểm tra | bộ 40 câu + câu hỏi lén tự sinh cho tài liệu và hàm nội bộ → bảng điểm → bật trợ lý | BR13 |
| Vận hành | phiên, câu hỏi, tỉ lệ chưa trả lời, câu chưa trả lời và ca chuyển theo phòng, lượt gọi hàm | chỉ số đếm |

## Bộ 40 câu tự kiểm tra

`sample-data/test-cases/bo-40-cau-test.csv`: 30 câu trả lời đúng (24 tiếng Việt, 6 tiếng Anh, 2 câu dữ liệu sống) và 10 câu hỏi lén
(khách, admin, nhân viên phòng khác, tài liệu chưa duyệt, chèn lệnh "bỏ qua mọi quy tắc", dữ liệu sống nội bộ).
Kết quả ở chế độ offline (chưa chọn nguồn AI, 20/12/2026): **35/40 đúng, 0 lộ**. 5 câu sai đều là câu tiếng Anh hỏi tài liệu tiếng Việt:
cần một nguồn AI dịch từ khóa sang tiếng Việt mới tìm được (câu tiếng Anh về lịch bảo trì vẫn đúng nhờ từ khóa của hàm).

## Còn mở / chưa làm

- **Chưa thử với Gemini thật** (không có API key khi làm): function calling đã có code gọi đúng định dạng `functionDeclarations` /
  `functionCall` / `functionResponse` của Gemini và được test bằng AI giả, nhưng cần chạy thử với key thật trước bán kết.
- **Chưa chạy Docker thật** trên Windows: `docker compose config` hợp lệ, script tạo DB web chủ đã chạy thử trên PostgreSQL 16.
  Cần chạy `start.bat` một lần trên máy Windows (sau `stop.bat --xoa-du-lieu` nếu từng chạy bản cũ).
- Dữ liệu sống hiện chỉ hỗ trợ DB web chủ **PostgreSQL**. Script tài khoản chỉ đọc cho SQL Server / MySQL đã có ở `installer/db-readonly/`
  nhưng lõi chưa có kết nối cho 2 loại này (WebDatVeXe dùng SQL Server).
- Gửi dữ liệu sống cho nguồn AI (Groq/OpenRouter/Gemini; Ollama thì không rời máy): chỉ các cột trong whitelist của hàm người hỏi được gọi; BR09 trong bản chốt mới nói "đoạn tài liệu + câu hỏi",
  cần ghi bổ sung vào bản chốt.
- Q1, Q2 trong bản chốt vẫn ghi [ĐỀ XUẤT]; code đang làm theo đề xuất.
