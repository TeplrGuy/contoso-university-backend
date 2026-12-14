-- Explicit, optional Dev fixture. Never seed on API startup.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'$(DatabaseName)' OR DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 51000, 'Explicit Dev database does not match the current database.', 1;
BEGIN TRANSACTION;
DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource = N'ContosoUniversityDevSchema', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lockResult < 0 THROW 51006, 'Could not acquire the Dev schema lock.', 1;
IF NOT EXISTS (SELECT 1 FROM [dbo].[ContosoSchemaVersion] WHERE [Version] = 1)
    THROW 51002, 'Apply the reviewed baseline before synthetic records.', 1;
IF NOT EXISTS (SELECT 1 FROM [dbo].[ContosoSchemaVersion] WHERE [Version] = 2)
BEGIN
    IF EXISTS (SELECT 1 FROM [dbo].[tbl_Student])
       OR EXISTS (SELECT 1 FROM [dbo].[tbl_Instructor])
       OR EXISTS (SELECT 1 FROM [dbo].[tbl_Department])
       OR EXISTS (SELECT 1 FROM [dbo].[tbl_Course])
       OR EXISTS (SELECT 1 FROM [dbo].[tbl_StudentCourse])
        THROW 51003, 'Synthetic fixture requires empty application tables.', 1;
    INSERT INTO [dbo].[tbl_Instructor] ([LastName], [FirstName], [HireDate])
        VALUES (N'Instructor', N'Synthetic', '20240101');
    DECLARE @instructor int = SCOPE_IDENTITY();
    INSERT INTO [dbo].[tbl_Department] ([Name], [Budget], [StartDate], [InstructorID])
        VALUES (N'Mathematics', 100000, '20240101', @instructor);
    DECLARE @department int = SCOPE_IDENTITY();
    INSERT INTO [dbo].[tbl_Course] ([Title], [Credits], [DepartmentID], [InstructorID])
        VALUES (N'Calculus', 4, @department, @instructor);
    DECLARE @course int = SCOPE_IDENTITY();
    INSERT INTO [dbo].[tbl_Student] ([LastName], [FirstName], [EnrollmentDate])
        VALUES (N'Student One', N'Synthetic', '20240901');
    DECLARE @student int = SCOPE_IDENTITY();
    INSERT INTO [dbo].[tbl_StudentCourse] ([StudentID], [CourseID]) VALUES (@student, @course);
    INSERT INTO [dbo].[ContosoSchemaVersion] ([Version]) VALUES (2);
END;
COMMIT TRANSACTION;
