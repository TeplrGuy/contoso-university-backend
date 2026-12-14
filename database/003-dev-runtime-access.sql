-- SQLCMD inputs: DatabaseName and BackendPrincipalObjectId (system-assigned MI principalId, NOT clientId).
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'$(DatabaseName)' OR DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 51000, 'Explicit Dev database does not match the current database.', 1;
DECLARE @principal uniqueidentifier = TRY_CONVERT(uniqueidentifier, N'$(BackendPrincipalObjectId)');
IF @principal IS NULL OR @principal = '00000000-0000-0000-0000-000000000000'
    THROW 51004, 'A verified backend system-assigned principal object ID is required.', 1;
DECLARE @sid binary(16) = CONVERT(binary(16), @principal);
BEGIN TRANSACTION;
IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'contoso-university-backend-runtime' AND (sid <> @sid OR type <> 'E'))
    THROW 51005, 'Existing runtime principal does not match the verified identity.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'contoso-university-backend-runtime')
BEGIN
    DECLARE @sql nvarchar(300) = N'CREATE USER [contoso-university-backend-runtime] WITH SID = '
        + CONVERT(nvarchar(34), @sid, 1) + N', TYPE = E;';
    EXEC sys.sp_executesql @sql;
END;
GRANT SELECT ON OBJECT::dbo.tbl_Student TO [contoso-university-backend-runtime];
GRANT SELECT ON OBJECT::dbo.tbl_Instructor TO [contoso-university-backend-runtime];
GRANT SELECT ON OBJECT::dbo.tbl_Department TO [contoso-university-backend-runtime];
GRANT SELECT ON OBJECT::dbo.tbl_Course TO [contoso-university-backend-runtime];
GRANT SELECT ON OBJECT::dbo.tbl_StudentCourse TO [contoso-university-backend-runtime];
DENY INSERT, UPDATE, DELETE, CREATE TABLE, ALTER ANY SCHEMA TO [contoso-university-backend-runtime];
COMMIT TRANSACTION;
