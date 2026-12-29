-- 3TViewer Support SDK 238. Chạy trên eZSupport trước khi cập nhật máy chủ.
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF DB_NAME() <> N'eZSupport' THROW 51000, 'Select eZSupport first.', 1;
IF COL_LENGTH('dbo.CustomerComments','SupportRequestId') IS NULL
    THROW 51001, 'Missing CustomerComments support schema.', 1;
BEGIN TRAN;
IF OBJECT_ID(N'dbo.ThreeTSupportCategories',N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ThreeTSupportCategories(
        Id int IDENTITY(1,1) NOT NULL PRIMARY KEY,
        Name nvarchar(120) NOT NULL UNIQUE,
        SortOrder int NOT NULL,
        IsActive bit NOT NULL DEFAULT(1)
    );
END;
IF COL_LENGTH('dbo.CustomerComments','SupportCategoryId') IS NULL
    ALTER TABLE dbo.CustomerComments ADD SupportCategoryId int NULL
        CONSTRAINT FK_CustomerComments_ThreeTSupportCategories REFERENCES dbo.ThreeTSupportCategories(Id);
INSERT dbo.ThreeTSupportCategories(SortOrder,Name)
SELECT s.Pos,s.Name FROM (VALUES
 (1,N'Cập nhật bản quyền'),
 (2,N'Đăng nhập, user, phần quyền'),
 (3,N'Giá vốn VTHH'),
 (4,N'Tài sản, CCDC'),
 (5,N'Giá thành công trình'),
 (6,N'Giá thành sản xuất'),
 (7,N'Kế toán tổng hợp, BCTC'),
 (8,N'Hướng dẫn nhập liệu'),
 (9,N'Đối chiếu sổ sách tài khoản'),
 (10,N'Đối chiếu sổ sách VTHH'),
 (11,N'Cập nhật excel'),
 (12,N'Sửa mẫu in'),
 (13,N'Tích hợp hóa đơn điện tử'),
 (14,N'Tích hợp hóa đơn mua vào - bán ra'),
 (15,N'Tích hợp sàn TMĐT'),
 (16,N'Lỗi phần mềm'),
 (17,N'Tư vấn dịch vụ, báo giá'),
 (18,N'Tư vấn khác')
) s(Pos,Name)
WHERE NOT EXISTS (SELECT 1 FROM dbo.ThreeTSupportCategories WITH (UPDLOCK,HOLDLOCK) WHERE Name=s.Name);
COMMIT;
SELECT Id,Name,IsActive FROM dbo.ThreeTSupportCategories ORDER BY SortOrder,Id;
