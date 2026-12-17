# Phân công công việc & Checklist — HUTECH IT Got Talent 2026

Dự án: **Trợ lý AI phân quyền theo phòng ban**  
Thành viên: **Quỳnh** (Kỹ thuật & Đóng gói) · **Huy** (Nghiệp vụ, Môi trường demo, Kiểm thử & Demo)  
Mốc thi: Đăng ký trước **22/12/2026** · Bán kết **25–31/12/2026** (báo cáo đề tài & nhận góp ý BGK) · Chung kết **08/01/2027**

---

## 1. Phân chia vai trò tổng thể

| Hạng mục | Quỳnh | Huy |
| :--- | :--- | :--- |
| **Nghiệp vụ & Dữ liệu mẫu** | Review tính khả thi kỹ thuật | **Chủ trì:** Chốt BR01–BR07, luồng user, soạn công ty giả (3 phòng ban, 9–15 file PDF/Word), bộ test 40 câu |
| **Lõi AI & Phân quyền** | **Chủ trì:** ASP.NET Core Web API, PostgreSQL FTS, Gemini, lọc quyền backend, upload/duyệt Markdown, đa ngôn ngữ | Kiểm thử theo bộ 40 câu, log bug nghiệp vụ |
| **Tích hợp web chủ** | **Chủ trì:** Khung chat JS, endpoint token (ASP.NET & PHP), Function Calling chỉ đọc, chuyển nhân viên | Dựng chạy 2 dự án demo (`WebDatVeXe`, `IS014 Helpdesk`), cung cấp thông tin DB & bảng user |
| **Trang `/ai-admin`** | **Chủ trì:** Code trình hướng dẫn 6 bước (ưu tiên Bước 6 tự kiểm tra lộ dữ liệu), hàng đợi, thống kê | Nạp dữ liệu thật, test trọn 6 bước, tổng hợp số liệu |
| **Tự thiết lập & Bộ cài** | **Chủ trì:** Tool `init.exe` + 2 hồ sơ YAML + `cai-dat.bat`, `go-cai-dat.bat`, Docker Compose, image `.tar` | **Chủ trì test:** Test cài & gỡ trên máy Windows sạch ≥ 2 lần, ghi nhận lỗi thực tế |
| **Thi đấu & Demo** | Đóng băng code, fix bug nóng, trả lời câu hỏi kỹ thuật/bảo mật | **Chủ trì:** Đăng ký thi, slide Bán kết & Chung kết, kịch bản demo, video dự phòng, dẫn demo chính |

---

## 2. Checklist theo từng giai đoạn

### Giai đoạn 1: Kiểm tra đồ cũ & Chốt nền (18/12)
**Quỳnh:**
- [ ] Chạy thử khung `EnterpriseAIAssistant` cũ; nếu sửa tốn > 0,5 ngày thì dựng mới từ sườn `src/CoreApi`.
- [ ] Hoàn thiện schema DB lõi (`src/CoreApi/Data/init.sql`).
- [ ] Đẩy sườn dự án lên Git và chia nhánh làm việc.
- [ ] Chuẩn bị Gemini API key (không commit lên Git).

**Huy:**
- [ ] Đăng ký dự thi sớm (ưu tiên trước hạn 22/12).
- [ ] Chạy thử `WebDatVeXe` (ASP.NET) và `IS014 Helpdesk` (PHP) trên máy; ghi lại loại DB, bảng user, cột phòng ban.
- [ ] Báo ngay cho Quỳnh nếu dự án demo nào không chạy được để chốt phương án thay thế.
- [ ] Chốt nghiệp vụ chi tiết BR01–BR07 và 3 phòng ban mẫu (Kinh doanh, Nhân sự, Kỹ thuật).

---

### Giai đoạn 2: Bản chạy thử cho Vòng Bán kết (19/12 – 24/12)
**Quỳnh:**
- [ ] (19–21/12) Code Lõi AI: upload PDF/Word → Markdown → duyệt tài liệu (BR06).
- [ ] (19–21/12) Code tìm kiếm PostgreSQL FTS + lọc quyền ở backend (BR02) + trích nguồn (BR05) + câu chưa trả lời + đa ngôn ngữ.
- [ ] (22–23/12) Code khung chat JS (`src/ChatWidget`) + endpoint token ASP.NET.
- [ ] (22–23/12) Code Function Calling chỉ đọc DB chủ (BR04) + chuyển nhân viên kèm tóm tắt (BR07).
- [ ] (24/12) Ghép chạy trọn 1 luồng trên dự án ASP.NET, fix bug theo kết quả test.

**Huy:**
- [ ] (19–21/12) Soạn xong tài liệu mẫu công ty giả vào `sample-data/` (mỗi phòng 3–5 file, tách rõ Công khai vs Nội bộ).
- [ ] (19–21/12) Hoàn thiện bộ 40 câu test vào `sample-data/test-cases/bo-40-cau-test.csv` (30 đáp án + 10 hỏi lén).
- [ ] (22–23/12) Làm slide Vòng Bán kết + kịch bản demo 3–5 phút.
- [ ] (24/12) Chạy test nghiệm thu vòng 1 bằng bộ 40 câu, ghi nhận tỉ lệ trả lời đúng & số lần lộ dữ liệu (mục tiêu = 0).

---

### Giai đoạn 3: Bán kết + Công cụ `init` & Bộ cài (25/12 – 31/12)
**Quỳnh:**
- [ ] Tham gia báo cáo Bán kết (phần kỹ thuật) & ghi nhận góp ý BGK.
- [ ] Code `src/InitTool` (build `init.exe` tự chứa) + hoàn thiện `profiles/aspnet-mvc.yaml` và `profiles/php.yaml`.
- [ ] Viết mẫu endpoint token PHP & ghép dự án demo thứ 2.
- [ ] Hoàn thiện `docker-compose.yml`, `installer/cai-dat.bat`, `installer/go-cai-dat.bat`, script SQL chỉ đọc, xuất image `.tar`.

**Huy:**
- [ ] Chủ trì báo cáo Vòng Bán kết trước Hội đồng BGK; tổng hợp góp ý của BGK để điều chỉnh cho Chung kết.
- [ ] Kiểm thử bản tích hợp trên dự án demo thứ 2 (`IS014 Helpdesk`).
- [ ] Chuẩn bị máy Windows sạch (hoặc VM) để test bộ cài đặt.

---

### Giai đoạn 4: Trình hướng dẫn `/ai-admin` & Test máy sạch (01/01 – 05/01/2027)
**Quỳnh:**
- [ ] Code `/ai-admin` 6 bước — ưu tiên làm nổi bật **Bước 6 (tự kiểm tra lộ dữ liệu & xuất bảng điểm)**.
- [ ] Code trang câu chưa trả lời, hàng đợi chuyển nhân viên, thống kê cơ bản.
- [ ] Fix toàn bộ lỗi phát sinh từ đợt test cài đặt máy sạch của Huy.

**Huy:**
- [ ] Test `cai-dat.bat` và `go-cai-dat.bat` trên máy Windows sạch **lần 1**; ghi chi tiết mọi lỗi (cổng trùng, Docker, đường dẫn có dấu, CORS/HTTPS...).
- [ ] Nạp toàn bộ tài liệu mẫu qua trình hướng dẫn 6 bước `/ai-admin`.
- [ ] Chốt số liệu đo đạc thật (thời gian cài, tỉ lệ đúng, 0 lần lộ dữ liệu, chi phí ước tính).

---

### Giai đoạn 5: Đóng băng code, Slide & Chung kết (06/01 – 08/01/2027)
**Quỳnh:**
- [ ] Đóng băng tính năng mới, chỉ fix bug nghiêm trọng.
- [ ] Đóng gói bộ cài bản cuối (`init.exe` + `.tar` + `.bat`).
- [ ] Chuẩn bị trả lời phản biện kỹ thuật & bảo mật.

**Huy:**
- [ ] Test cài trên máy Windows sạch **lần 2** (bấm giờ cài thực tế).
- [ ] Hoàn thiện slide Chung kết có số liệu đo thật.
- [ ] Quay video demo dự phòng.
- [ ] Tập demo trọn vẹn: Cài nhanh → Bước 6 bảng điểm chống lộ → Khách vs Nhân viên → Đa ngôn ngữ → Chuyển người thật.
- [ ] **08/01/2027:** Thi Chung kết!

---

## 3. Quy ước làm việc trên Git

- **Nhánh `main`:** Luôn giữ ở trạng thái chạy được.
- **Nhánh của Quỳnh:** `dev-quynh` (hoặc `feat/<tên-tính-năng>`).
- **Nhánh của Huy:** `docs-huy` (cập nhật `sample-data/`, `docs/`, slide, báo cáo test).
- **Tuyệt đối không commit:** file `.env`, Gemini API key, mật khẩu DB, file `.tar` nặng của Docker.
