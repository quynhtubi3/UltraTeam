-- Run once in eZSupport or the configured support history database.
IF OBJECT_ID(N'dbo.ThreeTSupportHistory',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.ThreeTSupportHistory (
   RequestId uniqueidentifier NOT NULL PRIMARY KEY,
   StaffId int NOT NULL, RequestedUtc datetimeoffset NOT NULL,
   StartedUtc datetimeoffset NULL, EndedUtc datetimeoffset NULL,
   DurationSeconds bigint NOT NULL CHECK(DurationSeconds >= 0),
   Stars tinyint NULL CHECK(Stars BETWEEN 1 AND 5),
   Comment nvarchar(1000) NOT NULL, Payload nvarchar(max) NOT NULL
 );
 CREATE INDEX IX_ThreeTSupportHistory_Staff ON dbo.ThreeTSupportHistory(StaffId,EndedUtc);
END;
