# Trợ lý AI Phân quyền theo Phòng ban

> Dự thi **HUTECH IT Got Talent 2026**  
> Thành viên: **Quỳnh** (Kỹ thuật & Đóng gói) · **Huy** (Nghiệp vụ, Dữ liệu mẫu, Kiểm thử & Demo)

Trợ lý AI cho doanh nghiệp trả lời cả **khách hàng** lẫn **nhân viên** dựa trên kho tài liệu phân quyền theo phòng ban, hỗ trợ đọc dữ liệu sống (chỉ đọc), đa ngôn ngữ, chuyển nhân viên thật kèm tóm tắt, và đóng gói thành **bộ cài tự nhận diện dự án (`init` + `cai-dat.bat`)** để nhúng nhanh vào web có sẵn.

---

## Cấu trúc dự án (Kiến trúc 3 lớp)

```text
├── Tro_ly_AI_phan_quyen_tong_hop.md   # Tài liệu tổng hợp ý tưởng, nghiệp vụ, kiến trúc
├── Phan_cong_cong_viec.md             # Phân công & checklist Quỳnh - Huy
├── docker-compose.yml                 # Chạy Lõi AI + PostgreSQL
├── .env.example                       # Mẫu biến môi trường (copy thành .env, không commit .env)
├── EnterpriseAi.sln                   # Solution .NET gồm CoreApi + InitTool
│
├── src/
│   ├── CoreApi/                       # [Lớp 1] Lõi AI: ASP.NET Core Web API, phân quyền, FTS, Gemini
│   ├── ChatWidget/                    # [Lớp 2] Khung chat JS thuần nhúng 1 dòng script
│   ├── AdminUi/                       # Trang quản trị /ai-admin (trình hướng dẫn 6 bước + test lộ dữ liệu)
│   └── InitTool/                      # [Lớp 3] CLI `init` tự nhận diện dự án & sinh lớp nối
│
├── profiles/                          # Thư viện "hồ sơ tích hợp" YAML + template code theo stack
│   ├── aspnet-mvc.yaml
│   ├── php.yaml
│   └── templates/
│
├── installer/                         # Bộ cài đặt Windows (.bat) & script tạo user DB chỉ đọc
│   ├── cai-dat.bat
│   ├── go-cai-dat.bat
│   ├── start.bat
│   ├── stop.bat
│   └── db-readonly/
│
├── sample-data/                       # [Huy] Tài liệu công ty giả (3 phòng ban) & bộ 40 câu test
└── docs/                              # [Huy] Slide Bán kết/Chung kết, kịch bản demo, báo cáo test
```

---

## Quy tắc nghiệp vụ cốt lõi (BR01–BR07)

- **BR01:** Câu hỏi đầu tiên chỉ dùng để phân loại phòng ban/chủ đề, không cấp quyền.
- **BR02:** Nội dung nội bộ chỉ trả về cho nhân viên đúng phòng ban — **lọc ở backend trước khi gửi cho AI**.
- **BR03:** Quản lý/duyệt tài liệu của phòng ban nào cần tài khoản đúng phòng ban đó.
- **BR04:** Database web chủ chỉ được **đọc** (read-only user + whitelist bảng/cột).
- **BR05:** Mọi câu trả lời phải kèm nguồn; không có nguồn thì báo chưa có thông tin và lưu vào danh sách câu cần bổ sung.
- **BR06:** AI chỉ dùng tài liệu ở trạng thái **đã duyệt**.
- **BR07:** Ca chuyển nhân viên thật chỉ nhân viên đúng phòng ban xem/nhận, lưu trong DB của lõi.

---

## Chạy nhanh (Local Dev)

1. Copy `.env.example` thành `.env` và điền `GEMINI_API_KEY`.
2. Build solution:
   ```powershell
   dotnet build EnterpriseAi.sln
   ```
3. Chạy Lõi AI + PostgreSQL bằng Docker:
   ```powershell
   docker compose up --build
   ```
4. Truy cập kiểm tra health: `http://localhost:5080/api/health`
