CREATE TABLE NguoiDung (
    maNguoiDung   INT PRIMARY KEY AUTO_INCREMENT,
    hoTen         VARCHAR(100) NOT NULL,
    vaiTro        ENUM('user','it','admin') DEFAULT 'user'
);
CREATE TABLE Ticket (
    maTicket      INT PRIMARY KEY AUTO_INCREMENT,
    trangThai     ENUM('moi','dangXuLy','daXong','huy') DEFAULT 'moi'
);
