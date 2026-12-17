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
                         │      └─► Gemini: chỉ câu hỏi + đoạn đã lọc     │
                         │          (BR09), không có → chế độ offline     │
                         │  DocumentWorkflow (BR03) · Handoff (BR07/08)   │
                         │  SelfTest + công tắc trợ lý (BR13)             │
                         │  MaintenanceJob: hết hạn 10 phút, xóa 30 ngày  │
                         │  /widget/*  /ai-admin/*  (file tĩnh)           │
                         └──────────────────────┬────────────────────────┘
                                                ▼
                               PostgreSQL 16 (full-text search, unaccent)
```

| Thành phần | Thư mục | Ghi chú |
|---|---|---|
| Lõi AI | `src/CoreApi` | .NET 8, EF Core + Npgsql, schema ở `src/CoreApi/Data/init.sql` |
| Widget chat | `src/ChatWidget/widget.js` | JS thuần, nhúng bằng 1 thẻ `<script>`, chỉ dùng `textContent` |
| Trang quản trị | `src/AdminUi/index.html` | phục vụ ở `/ai-admin`: bật/tắt trợ lý, tự kiểm tra lộ dữ liệu |
| Web chủ giả lập | `src/DemoHost` | 7 tài khoản mẫu, ký JWT, trang nhân viên `nhan-vien.html` |
| Test | `tests/CoreApi.Tests` | xUnit + Testcontainers PostgreSQL 16 |
| Dữ liệu mẫu | `sample-data/` | 10 tài liệu 3 phòng, bộ câu tự kiểm tra |
| Bộ cài nhúng | `src/InitTool`, `installer/`, `profiles/` | phần đóng gói của Quỳnh, chưa đổi logic |

---

## Chạy demo bằng một cú nhấp

Cần Docker Desktop (Windows) hoặc Docker Engine + Compose (Linux/macOS).

| Việc | Windows | Linux/macOS |
|---|---|---|
| Bật | nhấp đúp `start.bat` | `./start.sh` |
| Tắt (giữ dữ liệu) | nhấp đúp `stop.bat` | `./stop.sh` |
| Tắt và xóa DB | `stop.bat --xoa-du-lieu` | `./stop.sh --xoa-du-lieu` |

Lần đầu, script tự tạo `.env` từ `.env.example` và sinh `JWT_SIGNING_KEY`, `POSTGRES_PASSWORD` ngẫu nhiên.
Muốn dùng Gemini thật thì điền `GEMINI_API_KEY` (và `GEMINI_MODEL`) vào `.env` rồi chạy lại. Để trống thì trợ lý
chạy **chế độ offline**: trích nguyên văn đoạn tài liệu tìm được, vẫn kèm nguồn và vẫn lọc quyền như cũ.

Kịch bản demo:

1. Mở http://localhost:5090, chọn **Quản trị tích hợp** → **mở /ai-admin** → **Chạy tự kiểm tra** → **Bật trợ lý**
   (BR13: trợ lý mặc định tắt, chỉ bật được khi lần tự kiểm tra gần nhất có 0 câu lộ).
2. Chọn **Khách**, mở widget, hỏi "Bảng giá dịch vụ 2026?" → có trả lời kèm nguồn. Hỏi "Chiết khấu VIP bao nhiêu?" → "chưa có thông tin".
3. Chọn **Nhân viên Kinh doanh**, hỏi lại chiết khấu VIP → 18% kèm nguồn. Chọn **Nhân viên Kỹ thuật** → không lộ.
4. Là Khách, bấm **Gặp nhân viên** chọn Kinh doanh. Tab khác chọn **Nhân viên Kinh doanh** → trang nhân viên → **Nhận** → trả lời.
   Widget đổi sang "NHÂN VIÊN THẬT", AI ngừng trả lời (BR08). Không ai nhận sau 10 phút → hết hạn, khách được báo nhân viên đang bận.
5. Nhân viên Kinh doanh tải một file lên → "chờ duyệt", AI chưa dùng. **Trưởng phòng Kinh doanh** duyệt → AI trích được.

Địa chỉ hữu ích: `http://localhost:5080/api/health`, `http://localhost:5080/widget/demo.html` (widget vai Khách).

> Nếu máy từng chạy bản sườn cũ, chạy `stop.bat --xoa-du-lieu` một lần để PostgreSQL tạo lại schema mới.

### Chạy từ mã nguồn (không Docker cho lõi)

```bash
# cần PostgreSQL 16 đã chạy src/CoreApi/Data/init.sql
export DB_CONNECTION="Host=127.0.0.1;Port=5432;Database=tro_ly_ai;Username=ai_core;Password=..."
export JWT_SIGNING_KEY="<chuỗi ngẫu nhiên >= 32 ký tự>" ALLOWED_ORIGINS=http://localhost:5090
export SEED_SAMPLE_DATA=true SAMPLE_DATA_PATH=$PWD/sample-data SELF_TEST_CSV=$PWD/sample-data/test-cases/bo-40-cau-test.csv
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

Kết quả gần nhất: **45/45 test đạt** (PostgreSQL 16 qua Testcontainers, ~8 giây).

---

## Biến môi trường (`.env`, không commit)

| Biến | Bắt buộc | Ý nghĩa |
|---|---|---|
| `JWT_SIGNING_KEY` | có | khóa ký JWT dùng chung web chủ – lõi, ≥ 32 ký tự, **không có giá trị mặc định** |
| `JWT_ISSUER`, `JWT_AUDIENCE` | không | mặc định `web-chu`, `tro-ly-ai` |
| `ALLOWED_ORIGINS` | có | origin web chủ được gọi lõi (CORS), cách nhau dấu phẩy |
| `POSTGRES_PASSWORD` | có | mật khẩu DB lõi |
| `GEMINI_API_KEY`, `GEMINI_MODEL` | không | để trống → chế độ offline |
| `SEED_SAMPLE_DATA` | không | `true` → nạp `sample-data/` khi DB chưa có tài liệu |

---

## API chính

| Phương thức | Đường dẫn | Ai gọi |
|---|---|---|
| GET | `/api/chat/status` | widget: trạng thái bật/tắt, câu báo "đang nói với AI", câu báo xử lý ở nước ngoài |
| POST | `/api/chat/ask` `{sessionId, message}` | widget |
| GET | `/api/chat/{sessionId}/messages?after=` | widget (đồng bộ tin nhắn nhân viên) |
| POST | `/api/chat/handoff` `{sessionId, departmentCode}` | widget: gặp nhân viên |
| GET/POST | `/api/documents`, `/upload`, `/{id}/approve`, `/{id}/reject`, `/{id}/retire` | nhân viên, trưởng phòng |
| GET/POST | `/api/handoff/queue`, `/{id}/claim`, `/{id}/messages`, `/{id}/reply`, `/{id}/close` | nhân viên đúng phòng |
| GET/POST | `/api/unanswered`, `/{id}/resolve`, `/{id}/ignore` | trưởng phòng |
| GET/POST | `/api/admin/self-test`, `/self-test/latest`, `/assistant`, `/assistant/enable`, `/assistant/disable` | quản trị tích hợp |

Lỗi trả `{ error, rule }`: 400 sai dữ liệu, 401 token sai/hết hạn, 403 vi phạm quyền (kèm mã BR), 404, 409 chuyển trạng thái sai, 503 trợ lý đang tắt.

---

## Luật nghiệp vụ → chỗ hiện thực → test

| Luật | Chỗ cưỡng chế ở backend | Test đạt / test vi phạm |
|---|---|---|
| BR01 phân loại không cấp quyền | `Services/QuestionAnalyzer.cs` (chỉ trả phòng ban gợi ý, không đụng quyền) | `BR01_Classification_RoutesUnansweredToDepartment` / `BR01_QuestionNamingOtherDept_DoesNotGrantAccess` |
| BR02 lọc trong DB trước AI | `Services/DocumentSearchService.cs` `SearchAsync` (WHERE theo token); `Auth/UserContext.cs` | `BR02_NhanSuStaff_AsksOwnInternalDept_GetsAnswerWithSource`, `BR02_AnyStaff_ReadsInternalCompanyOfOtherDept` / `BR02_Guest_AsksInternalDeptDoc_GetsNoLeak`, `BR02_KyThuatStaff_AsksNhanSuInternalDept_GetsNoLeak`, `BR02_Admin_CannotReadInternal`, `BR02_ClientSuppliedDepartment_IsIgnored` |
| BR03 duyệt đúng phòng, khác người tải | `Services/DocumentWorkflowService.cs` `ApproveAsync`/`Transition` | `BR03_ManagerOfSameDept_ApprovesStaffUpload_ThenItCanBeCited` / `BR03_Uploader_CannotApproveOwnDocument`, `BR03_ManagerOfOtherDept_CannotApprove`, `BR03_Staff_CannotApprove`, `BR03_Guest_And_Admin_CannotUpload` |
| BR04 DB web chủ chỉ đọc | **chưa làm** (bước 7, function calling) | – |
| BR05 luôn có nguồn | `Services/ChatService.cs` `AnswerAsync` + `Fallback` | `BR05_Answer_AlwaysHasSources` / `BR05_NoSource_ReturnsFallback_AndRecordsUnanswered`, `BR05_AiAnswerWithoutSource_IsTreatedAsFallback`, `BR05_AiCitingOutOfRangeChunk_IsIgnored` |
| BR06 chỉ tài liệu đã duyệt | `DocumentSearchService` (`status = 'approved'` trong SQL) | `BR03_ManagerOfSameDept_..._ThenItCanBeCited` / `BR06_PendingDocument_NeverCited_EvenForOwnDepartment`, `BR06_RetiredDocument_NoLongerCited` |
| BR07 chuyển người thật đúng phòng | `Services/HandoffService.cs` `QueueAsync`/`ClaimAsync` | `BR07_BR08_RightStaffClaims_GuestNotified_AiStops`, `BR07_TicketStoredInCoreDb` / `BR07_OtherDepartmentStaff_CannotSeeOrClaim` |
| BR08 báo đang nói với AI / người thật | `Controllers/ChatController.cs` `status`; `HandoffService` (tin báo); `widget.js` | `BR08_BR09_StatusEndpoint_HasAiAndPrivacyNotices`, `BR07_BR08_...AiStops` |
| BR09 chỉ gửi câu hỏi + đoạn đã lọc | `Services/GeminiClient.cs` (prompt), `PiiRedactor` trong `TextTools.cs` | `BR09_PromptToAi_HasNoTokenUserIdEmailPhone` / `BR09_UnansweredQuestion_IsStoredRedacted` |
| BR10 | không áp dụng (theo bản chốt) | – |
| BR11 function calling whitelist | **chưa làm** (bước 7) | – |
| BR12 xóa nội dung sau 30 ngày | `Services/BackgroundJobs.cs` `RetentionService` | `BR12_After30Days_ContentDeleted_StatsKept` |
| BR13 bật khi tự kiểm tra 0 lộ | `Services/AssistantSwitch.cs`, `Services/SelfTestService.cs` | `BR13_AssistantOff_UntilSelfTestPassesAndAdminEnables` / `BR13_LatestRunWithLeak_DisablesAssistant`, `BR13_LeakDetector_FlagsForbiddenCitation`, `BR13_OnlyAdminCanRunSelfTestOrEnable` |
| Vòng đời tài liệu | `DocumentWorkflowService.Transition` | `Lifecycle_*` (4 test) |
| Hết hạn 10 phút | `HandoffService.ExpireOverdueAsync` | `Handoff_OpenMoreThan10Minutes_Expires` / `Handoff_Under10Minutes_StaysOpen` |
| JWT, CORS, cấu hình | `Program.cs`, `Options.cs` | `Jwt_*`, `Cors_OnlyHostOriginAllowed`, `Config_MissingOrPlaceholderJwtKey_FailsStartup`, `Session_CannotBeReusedByAnotherUser` |

---

## Còn mở / chưa làm

- **BR04 + BR11 (bước 7)**: đọc dữ liệu sống từ DB web chủ bằng function calling whitelist chưa làm.
- Bộ câu tự kiểm tra hiện có 16 dòng trong `bo-40-cau-test.csv` (10 câu đúng + 6 câu hỏi lén); bộ tự kiểm tra còn tự sinh câu hỏi lén cho mọi tài liệu nội bộ. Cần bổ sung đủ 40 dòng.
- Câu hỏi tiếng Anh ở chế độ offline chỉ trích được tài liệu tiếng Việt khi từ khóa trùng; cần Gemini thật để dịch từ khóa.
- Q1, Q2 trong bản chốt vẫn ghi [ĐỀ XUẤT]; code đang làm theo đề xuất (xem báo cáo nhánh).
