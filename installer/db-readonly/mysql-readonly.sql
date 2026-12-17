-- Tao tai khoan chi doc cho MySQL / MariaDB (BR04)
CREATE USER 'ai_readonly'@'%' IDENTIFIED BY 'CHANGE_ME_STRONG_PASSWORD';
GRANT SELECT ON host_db.* TO 'ai_readonly'@'%';
FLUSH PRIVILEGES;
