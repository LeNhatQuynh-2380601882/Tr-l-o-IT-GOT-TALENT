# Lý do quyết định – Trợ lý AI phân quyền

### BR02 – Lọc quyền ở backend, không nhờ AI giữ bí mật (chốt 17/12/2026)
- Phương án chọn: truy vấn tài liệu đã có điều kiện phòng ban + mức công khai lấy từ token; AI chỉ nhận đoạn được phép.
- Phương án loại: gửi toàn bộ kho rồi dặn AI "không tiết lộ nội bộ", vì prompt injection có thể vượt qua, và BGK sẽ hỏi đúng điểm này.
- Ví dụ: Staff phòng Kỹ thuật hỏi "bảng lương phòng Nhân sự" → truy vấn không trả về đoạn nào của tài liệu internal nhân-sự → AI trả "chưa có thông tin" + ghi câu chưa trả lời.

(Các quyết định Q1–Q4 sẽ ghi vào đây khi Huy chốt.)

### Q3 – Quản trị tích hợp không đọc tài liệu nội bộ (chốt 17/12/2026)
- Chọn: admin chỉ cấu hình và xem bảng điểm tự kiểm tra.
- Loại: admin đọc mọi phòng, vì làm yếu câu chuyện "không ai ngoài phòng ban thấy nội bộ".

### Q4 – 3 mức công khai (chốt 17/12/2026)
- Chọn: public, internal_company, internal_dept.
- Loại: 2 mức, vì nội quy chung cho mọi nhân viên sẽ phải nhân bản vào từng phòng.
- Ví dụ: "Nội quy nghỉ phép" là internal_company → staff mọi phòng đọc được, khách không đọc được.

### Q5 – Không xin tên/sđt khi chuyển người thật (chốt 17/12/2026)
- Chọn: nhân viên trả lời ngay trong phiên chat.
- Loại: xin tên/sđt, vì phát sinh nghĩa vụ đồng ý và nhật ký đồng ý theo Luật 91/2025, không cần cho bản thi.

### Q6, Q7, Q8 (chốt 17/12/2026)
- Ca chuyển hết hạn 10 phút; lưu hội thoại 30 ngày; test Việt + Anh.
