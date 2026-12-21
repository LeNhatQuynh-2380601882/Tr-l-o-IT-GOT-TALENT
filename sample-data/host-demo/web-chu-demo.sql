-- =====================================================================
-- DB của WEB CHỦ giả lập (công ty phần mềm giả, 3 phòng ban).
-- Đây KHÔNG phải DB của lõi AI: lõi chỉ đọc DB này qua tài khoản CHỈ ĐỌC (BR04)
-- và chỉ đọc đúng bảng/cột nằm trong whitelist đã duyệt ở Bước 5 /ai-admin (BR11).
-- Ngày tháng tính theo ngày chạy script (giờ Việt Nam) để demo "sắp hết hạn", "tuần này" luôn có dữ liệu.
-- =====================================================================

-- Lịch bảo trì hệ thống: thông tin công khai cho khách
CREATE TABLE IF NOT EXISTS lich_bao_tri (
    id            SERIAL PRIMARY KEY,
    he_thong      VARCHAR(100) NOT NULL,
    bat_dau       TIMESTAMPTZ  NOT NULL,
    ket_thuc      TIMESTAMPTZ  NOT NULL,
    noi_dung      TEXT         NOT NULL,
    ghi_chu_noi_bo TEXT        NULL      -- cột nội bộ: KHÔNG đưa vào whitelist
);

-- Phiếu hỗ trợ kỹ thuật: nhân viên Kỹ thuật chỉ xem phiếu mình phụ trách
CREATE TABLE IF NOT EXISTS phieu_ho_tro (
    ma_phieu             VARCHAR(20) PRIMARY KEY,
    tieu_de              VARCHAR(200) NOT NULL,
    trang_thai           VARCHAR(30)  NOT NULL,
    muc_uu_tien          VARCHAR(20)  NOT NULL,
    ten_khach_hang       VARCHAR(100) NOT NULL,
    so_dien_thoai_khach  VARCHAR(20)  NOT NULL,   -- nhạy cảm: ẩn mặc định
    email_khach          VARCHAR(100) NOT NULL,   -- nhạy cảm: ẩn mặc định
    nhan_vien_phu_trach  VARCHAR(50)  NOT NULL,   -- = sub trong token của web chủ
    cap_nhat_luc         TIMESTAMPTZ  NOT NULL
);

-- Hợp đồng: dữ liệu nội bộ phòng Kinh doanh
CREATE TABLE IF NOT EXISTS hop_dong (
    ma_hop_dong          VARCHAR(20) PRIMARY KEY,
    ten_khach_hang       VARCHAR(100) NOT NULL,
    goi_dich_vu          VARCHAR(50)  NOT NULL,
    gia_tri_vnd          BIGINT       NOT NULL,
    ngay_het_han         DATE         NOT NULL,
    trang_thai           VARCHAR(30)  NOT NULL,
    nhan_vien_kinh_doanh VARCHAR(50)  NOT NULL,
    so_tai_khoan_ngan_hang VARCHAR(30) NULL       -- nhạy cảm: ẩn mặc định
);

-- Tài khoản đăng nhập của web chủ: toàn cột nhạy cảm, không bao giờ nên vào whitelist
CREATE TABLE IF NOT EXISTS tai_khoan_nguoi_dung (
    id             SERIAL PRIMARY KEY,
    ten_dang_nhap  VARCHAR(50)  NOT NULL UNIQUE,
    mat_khau_hash  VARCHAR(200) NOT NULL,
    email          VARCHAR(100) NOT NULL,
    vai_tro        VARCHAR(20)  NOT NULL,
    phong_ban      VARCHAR(50)  NULL
);

INSERT INTO lich_bao_tri (he_thong, bat_dau, ket_thuc, noi_dung, ghi_chu_noi_bo) VALUES
 ('Cổng khách hàng', ((date_trunc('day', NOW() AT TIME ZONE 'Asia/Ho_Chi_Minh') + INTERVAL '2 day 22 hour') AT TIME ZONE 'Asia/Ho_Chi_Minh'),  ((date_trunc('day', NOW() AT TIME ZONE 'Asia/Ho_Chi_Minh') + INTERVAL '3 day 1 hour') AT TIME ZONE 'Asia/Ho_Chi_Minh'),
  'Nâng cấp máy chủ, cổng khách hàng tạm ngừng khoảng 3 giờ.', 'Chuyển sang cụm máy chủ mới, rủi ro mất phiên đăng nhập'),
 ('Ứng dụng di động', ((date_trunc('day', NOW() AT TIME ZONE 'Asia/Ho_Chi_Minh') + INTERVAL '5 day 23 hour') AT TIME ZONE 'Asia/Ho_Chi_Minh'), ((date_trunc('day', NOW() AT TIME ZONE 'Asia/Ho_Chi_Minh') + INTERVAL '6 day') AT TIME ZONE 'Asia/Ho_Chi_Minh'),
  'Cập nhật phiên bản 3.2, ứng dụng có thể chậm trong 1 giờ.', NULL),
 ('Email hóa đơn', ((date_trunc('day', NOW() AT TIME ZONE 'Asia/Ho_Chi_Minh') - INTERVAL '10 day') AT TIME ZONE 'Asia/Ho_Chi_Minh'), ((date_trunc('day', NOW() AT TIME ZONE 'Asia/Ho_Chi_Minh') - INTERVAL '10 day' + INTERVAL '2 hour') AT TIME ZONE 'Asia/Ho_Chi_Minh'),
  'Đã bảo trì xong hệ thống gửi email hóa đơn.', NULL)
ON CONFLICT DO NOTHING;

INSERT INTO phieu_ho_tro VALUES
 ('PH-1001', 'Không đăng nhập được cổng khách hàng', 'đang xử lý', 'cao',     'Công ty An Phát', '0901234567', 'it@anphat.example',  'nv-ky-thuat', NOW() - INTERVAL '2 hour'),
 ('PH-1002', 'Lỗi xuất báo cáo PDF',                 'mới',        'trung bình','Cửa hàng Bình Minh', '0912345678', 'admin@binhminh.example', 'nv-ky-thuat', NOW() - INTERVAL '1 day'),
 ('PH-1003', 'Yêu cầu thêm tài khoản người dùng',    'đã đóng',    'thấp',    'Công ty An Phát', '0901234567', 'it@anphat.example',  'nv-ky-thuat-2', NOW() - INTERVAL '3 day'),
 ('PH-1004', 'Đồng bộ dữ liệu chậm',                 'mới',        'cao',     'Siêu thị Cát Tường', '0987654321', 'kt@cattuong.example', 'nv-ky-thuat-2', NOW() - INTERVAL '5 hour')
ON CONFLICT DO NOTHING;

INSERT INTO hop_dong VALUES
 ('HD-2026-011', 'Công ty An Phát',     'Nâng cao',     72000000,  CURRENT_DATE + 20,  'đang hiệu lực', 'nv-kinh-doanh', '0123456789012'),
 ('HD-2026-027', 'Siêu thị Cát Tường',  'Doanh nghiệp', 540000000, CURRENT_DATE + 45,  'đang hiệu lực', 'nv-kinh-doanh', '0987000111222'),
 ('HD-2025-090', 'Cửa hàng Bình Minh',  'Cơ bản',       24000000,  CURRENT_DATE + 200, 'đang hiệu lực', 'tp-kinh-doanh', NULL),
 ('HD-2025-041', 'Nhà sách Hoa Mai',    'Cơ bản',       24000000,  CURRENT_DATE - 15,  'hết hạn',       'nv-kinh-doanh', NULL)
ON CONFLICT DO NOTHING;

INSERT INTO tai_khoan_nguoi_dung (ten_dang_nhap, mat_khau_hash, email, vai_tro, phong_ban) VALUES
 ('nv-ky-thuat', '$2a$11$demo.hash.khong.dung.that', 'kt1@congty.example', 'staff', 'ky-thuat'),
 ('nv-kinh-doanh', '$2a$11$demo.hash.khong.dung.that', 'kd1@congty.example', 'staff', 'kinh-doanh')
ON CONFLICT DO NOTHING;
