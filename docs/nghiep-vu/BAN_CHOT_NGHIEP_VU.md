# Trợ lý AI phân quyền theo phòng ban – Bản chốt nghiệp vụ

Tạo 17/12/2026, cập nhật 17/12/2026. Trạng thái: **Huy đã chốt Q3–Q9 và BR08–BR13 ngày 17/12**; Q1, Q2 đang theo phương án đề xuất, chờ Huy xác nhận. Lý do và ví dụ: `LY_DO_QUYET_DINH.md`.
Nguồn: `Tro_ly_AI_phan_quyen_tong_hop.md` (17/12) và repo sườn hiện tại. Mục ghi **[ĐỀ XUẤT]** là đang theo phương án đề xuất, chưa được xác nhận.

## 1. Bối cảnh và phạm vi

- **Mục tiêu:** bài dự thi HUTECH IT Got Talent 2026, gây ấn tượng với BGK và nhà tuyển dụng. Không chạy thật với dữ liệu người thật.
- **Đội:** 2 người (Quỳnh code, Huy nghiệp vụ/test/demo). Mốc: đăng ký 22/12, Bán kết 25–31/12/2026, Chung kết 08/01/2027.
- **Công nghệ:** ASP.NET Core 8 Web API, PostgreSQL 16 (FTS), Gemini API, widget JS thuần, Docker Compose.
- **Quy mô demo:** 1 công ty giả, 3 phòng ban (Kinh doanh, Nhân sự, Kỹ thuật), 9–15 tài liệu, 2 web chủ demo (WebDatVeXe ASP.NET, IS014 Helpdesk PHP).
- **Ngoài phạm vi bản thi:** Zalo/Messenger, vector DB, nhiều doanh nghiệp trên một lõi, ghi dữ liệu vào web chủ, tích hợp tự động mọi stack, email/push.

## 2. Actor và ranh giới quyền

| Actor | Xác thực | Được làm | Không được làm |
|---|---|---|---|
| Khách (Guest) | Không token | Hỏi, nhận câu trả lời từ tài liệu **Công khai** đã duyệt; yêu cầu gặp người thật (không phải cung cấp tên/sđt) | Thấy bất kỳ tài liệu nội bộ nào |
| Nhân viên (Staff) | Token do web chủ ký (userId, phòng ban) | Như khách + tài liệu **Nội bộ toàn công ty** + **Nội bộ phòng** của phòng mình; nhận ca chuyển của phòng mình | Xem nội bộ phòng khác, ca chuyển phòng khác |
| Trưởng phòng (Dept Manager) | Token, vai trò manager | Như nhân viên + tải lên, duyệt/từ chối, ngừng dùng tài liệu phòng mình; xem câu chưa trả lời của phòng mình | Duyệt tài liệu phòng khác (BR03) |
| Quản trị tích hợp (Integrator Admin) | Tài khoản admin web chủ | Chạy wizard `/ai-admin`: phòng ban, phân quyền, chọn bảng/cột dữ liệu sống, chạy tự kiểm tra, bật/tắt trợ lý | Đọc nội dung tài liệu nội bộ của bất kỳ phòng nào (Q3, chốt 17/12) |
| Hệ thống AI | – | Phân loại câu hỏi, đọc đoạn tài liệu đã lọc quyền, gọi hàm chỉ đọc trong whitelist | Tự quyết quyền; đọc dữ liệu chưa lọc |

- Phòng ban và vai trò **lấy từ web chủ** qua token, lõi không tự tạo tài khoản người dùng.
- Một nhân viên thuộc **đúng 1 phòng ban** **[ĐỀ XUẤT Q1]**.
- Lõi không tin `departmentId` gửi từ client; chỉ tin claim trong token đã kiểm tra chữ ký và hạn.

## 3. Vòng đời và trạng thái

### 3.1 Tài liệu
| Từ | Sang | Ai | Điều kiện |
|---|---|---|---|
| (mới) | Chờ duyệt | Nhân viên hoặc trưởng phòng đúng phòng | File PDF/DOCX hợp lệ, chuyển Markdown thành công, có phòng ban và mức công khai |
| Chờ duyệt | Đã duyệt | Trưởng phòng đúng phòng | Người duyệt **khác** người tải lên **[ĐỀ XUẤT Q2]** |
| Chờ duyệt | Bị từ chối | Trưởng phòng đúng phòng | Bắt buộc ghi lý do |
| Đã duyệt | Ngừng dùng | Trưởng phòng đúng phòng | Khi có bản thay thế hoặc hết hiệu lực; giữ lại để truy vết (P6) |
| Bị từ chối | Chờ duyệt | Người tải lên | Tải bản sửa (bản mới, trỏ về bản cũ) |

Chỉ **Đã duyệt** được dùng để trả lời (BR06). Không xóa cứng tài liệu đã từng được duyệt.

### 3.2 Ca chuyển nhân viên thật
| Từ | Sang | Ai | Điều kiện |
|---|---|---|---|
| (mới) | Đang chờ | Hệ thống | Khách yêu cầu / AI không có nguồn / khách không hài lòng; có tóm tắt hội thoại |
| Đang chờ | Đang xử lý | Nhân viên đúng phòng | Ca chưa ai nhận |
| Đang xử lý | Đã đóng | Nhân viên đang nhận ca | – |
| Đang chờ | Hết hạn | Hệ thống | Quá **10 phút** không ai nhận (Q6): báo khách "nhân viên đang bận", ghi vào câu chưa trả lời của phòng |

### 3.3 Câu chưa trả lời
Mới → Đã bổ sung tài liệu / Bỏ qua (trưởng phòng đúng phòng, bỏ qua phải ghi lý do).

## 4. Quy tắc nghiệp vụ

Đã có từ tài liệu tổng hợp (giữ nguyên ý):
- **BR01** Câu hỏi đầu tiên chỉ dùng để phân loại phòng ban/chủ đề, không cấp quyền.
- **BR02** Nội dung nội bộ chỉ trả về cho nhân viên đúng phòng ban. Lọc ở truy vấn DB **trước** khi gửi cho AI.
- **BR03** Tải lên, duyệt, gắn nhãn tài liệu của phòng nào cần tài khoản trưởng phòng đúng phòng đó.
- **BR04** DB web chủ chỉ đọc: tài khoản DB read-only + whitelist bảng/cột; cột nhạy cảm ẩn mặc định.
- **BR05** Mọi câu trả lời kèm nguồn (tài liệu + mục). Không có nguồn thì nói chưa có thông tin và ghi vào câu chưa trả lời.
- **BR06** Chỉ tài liệu Đã duyệt được dùng để trả lời.
- **BR07** Ca chuyển chỉ nhân viên đúng phòng xem/nhận; lưu ở DB lõi, không ghi vào DB web chủ.

Bổ sung (Huy duyệt 17/12):
- **BR08** Khung chat ghi rõ người dùng đang nói chuyện với AI, và khi chuyển sang người thật thì báo rõ (Luật AI 134/2025, tinh thần Đ11 – cần đối chiếu văn bản gốc).
- **BR09** Trước khi gửi cho Gemini: chỉ gửi đoạn tài liệu đã lọc quyền + câu hỏi; không gửi token, userId, email, sđt. Thông báo ngắn ở widget rằng câu hỏi được xử lý bằng dịch vụ AI đặt ở nước ngoài (Luật 91/2025 Đ20 về chuyển dữ liệu xuyên biên giới – cần đối chiếu).
- **BR10** Khi chuyển người thật, nếu xin tên/sđt của khách thì phải có checkbox đồng ý không tick sẵn, nêu mục đích; lưu nhật ký đồng ý (Luật 91/2025 Đ9 – cần đối chiếu). **Hiện không áp dụng** vì Q5 chốt không xin tên/sđt; giữ lại nếu sau này đổi.
- **BR11** Function Calling chỉ được gọi các hàm/view nằm trong whitelist đã duyệt ở Bước 5 wizard; tham số lọc theo người dùng (ví dụ "đơn của tôi") lấy từ token, không lấy từ câu hỏi.
- **BR12** Hội thoại lưu tối đa **30 ngày** rồi xóa nội dung, chỉ giữ số liệu thống kê (Q7).
- **BR13** Chỉ bật trợ lý khi Bước 6 tự kiểm tra đạt 0 lần lộ dữ liệu nội bộ.

## 5. Phân rã chức năng
1. **Hỏi đáp:** nhận câu hỏi, nhận diện ngôn ngữ, phân loại phòng ban (BR01), tìm FTS có lọc quyền (BR02, BR06), gọi Gemini, trả lời kèm nguồn (BR05), dữ liệu sống chỉ đọc (BR04, BR11).
2. **Kho tài liệu:** tải lên, chuyển Markdown, chia đoạn, AI gợi ý nhãn, duyệt/từ chối/ngừng dùng (BR03, BR06).
3. **Chuyển người thật:** tạo ca + tóm tắt, hàng đợi theo phòng, nhận/đóng ca (BR07).
4. **Quản trị `/ai-admin`:** wizard 6 bước, câu chưa trả lời, thống kê cơ bản, tùy chỉnh widget.
5. **Tích hợp:** widget 1 dòng script, endpoint token (ASP.NET, PHP), `init` + hồ sơ YAML, `cai-dat.bat`/`go-cai-dat.bat`.
6. **Tự kiểm tra:** chạy bộ 40 câu (30 đúng + 10 hỏi lén), ra bảng điểm (BR13).

## 6. Mô hình dữ liệu (sơ bộ – vẽ ERD/RD sau khi duyệt mục 2–4)
Thực thể dự kiến: `departments`, `documents`, `document_chunks` (mới, để trích nguồn tới mục), `document_reviews` (lịch sử duyệt, P4), `conversations`, `messages`, `handoff_tickets`, `unanswered_questions`, `allowed_functions` (whitelist BR11), `self_test_runs` + `self_test_results`, `consent_logs` (chỉ khi BR10 được bật lại), `audit_logs`.

Ràng buộc dự kiến:
- **RB01** `documents.status` ∈ {pending, approved, rejected, retired} (CHECK).
- **RB02** `documents.visibility` ∈ {public, internal_company, internal_dept} (Q4) (CHECK).
- **RB03** Từ chối tài liệu bắt buộc có lý do (`document_reviews.comment NOT NULL` khi decision = rejected).
- **RB04** Mỗi ca chuyển chỉ có tối đa 1 nhân viên đang nhận.

## 7. Bảng truy vết BR → code → test (điền khi code)
| Mã | Cưỡng chế ở đâu | Test đúng | Test vi phạm |
|---|---|---|---|
| BR02 | `DocumentSearchService.Search()` – WHERE theo token | Staff kinh-doanh hỏi chiết khấu → có nguồn | Guest / staff ky-thuat hỏi chiết khấu → từ chối, không lộ |
| BR06 | `DocumentSearchService.Search()` – `status = approved` | Tài liệu đã duyệt được trích | Tài liệu chờ duyệt không bao giờ xuất hiện |
| ... | | | |

## 8. Hướng phát triển (để sau)
Zalo/Messenger, vector DB/semantic search, nhiều doanh nghiệp, ghi dữ liệu web chủ, email/push thông báo, app mobile.

## 9. Quyết định đã chốt và việc chưa quyết

Đã chốt 17/12/2026:
- **Q3** Quản trị tích hợp KHÔNG đọc được tài liệu nội bộ.
- **Q4** 3 mức công khai: Công khai · Nội bộ toàn công ty · Nội bộ phòng.
- **Q5** Không xin tên/sđt khi chuyển người thật; nhân viên trả lời ngay trong phiên chat.
- **Q6** Ca chuyển hết hạn sau 10 phút không ai nhận.
- **Q7** Lưu hội thoại 30 ngày.
- **Q8** Test và demo tiếng Việt + tiếng Anh (bộ 40 câu có cả hai).
- **Q9** Chưa đọc thể lệ Bán kết: giữ mục tiêu có 1 luồng chạy trọn trước 24/12.
- **BR08–BR13** duyệt cả 6.

Đang theo đề xuất, chờ Huy xác nhận:
- **Q1** Mỗi nhân viên thuộc đúng 1 phòng ban.
- **Q2** Trưởng phòng đúng phòng duyệt, không được tự duyệt file mình tải lên.

Còn mở:
- Thể lệ Bán kết: cần bản chạy hay chỉ trình bày.

## 10. Việc kế tiếp
1. Huy xác nhận Q1, Q2.
2. Vẽ ERD + RD, chốt RB.
3. Quỳnh code theo thứ tự: phân quyền + token, luồng hỏi đáp end-to-end (BR01, BR02, BR05, BR06), kho tài liệu (BR03), chuyển người thật (BR07), dữ liệu sống (BR04, BR11), wizard + tự kiểm tra (BR13). Mỗi BR có 1 test đúng + 1 test vi phạm, ghi vào bảng truy vết mục 7.
