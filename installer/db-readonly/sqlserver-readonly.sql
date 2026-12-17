-- Tao tai khoan chi doc cho SQL Server (BR04)
CREATE LOGIN ai_readonly WITH PASSWORD = 'CHANGE_ME_STRONG_PASSWORD';
GO
USE [HostDb];
GO
CREATE USER ai_readonly FOR LOGIN ai_readonly;
ALTER ROLE db_datareader ADD MEMBER ai_readonly;
GO
