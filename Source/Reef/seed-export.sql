SET NOCOUNT ON;
IF OBJECT_ID('dbo.orders') IS NOT NULL AND '$(reset)' = '1' DROP TABLE dbo.orders;
GO
IF OBJECT_ID('dbo.orders') IS NULL
BEGIN
    CREATE TABLE dbo.orders (
        id INT PRIMARY KEY, customer NVARCHAR(100) NOT NULL, note NVARCHAR(200) NULL, total DECIMAL(12, 2) NOT NULL,
        exported_customer NVARCHAR(100) NULL, exported_note NVARCHAR(200) NULL, exported_total DECIMAL(12, 2) NULL, exported_count INT NOT NULL DEFAULT 0, exported_at DATETIME2 NULL);
    INSERT INTO dbo.orders (id, customer, note, total)
    SELECT n, CONCAT(N'Café ', n, CASE n % 3 WHEN 0 THEN N', Utrecht' WHEN 1 THEN N' "Zuid"' ELSE N'; Köln' END),
        CASE n % 5 WHEN 0 THEN NULL WHEN 1 THEN CONCAT(N'Line 1', CHAR(10), N'Line 2') WHEN 2 THEN N'O''Brien' ELSE CONCAT(N'€ ', n) END, n * 1.25
    FROM (SELECT TOP ($(rows)) ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_columns a CROSS JOIN sys.all_columns b) x;
END
GO
-- Running it twice with the same rows gives the same result
CREATE OR ALTER PROCEDURE dbo.mark_exported @rows NVARCHAR(MAX) AS
BEGIN
    SET NOCOUNT OFF;
    SET XACT_ABORT ON;
    UPDATE o SET exported_customer = r.customer, exported_note = NULLIF(r.note, ''), exported_total = r.total, exported_count += 1, exported_at = SYSUTCDATETIME()
    FROM dbo.orders o JOIN OPENJSON(@rows) WITH (id INT, customer NVARCHAR(100), note NVARCHAR(200), total DECIMAL(12, 2)) r ON r.id = o.id;
END
GO
