-- SQLCMD input: DatabaseName. Run only as the approved Dev schema deployment identity.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'$(DatabaseName)' OR DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 51000, 'Explicit Dev database does not match the current database.', 1;

BEGIN TRANSACTION;
DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource = N'ContosoUniversityDevSchema', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000;
IF @lockResult < 0 THROW 51006, 'Could not acquire the Dev schema lock.', 1;
IF OBJECT_ID(N'dbo.ContosoSchemaVersion', N'U') IS NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.tables WHERE is_ms_shipped = 0)
        THROW 51001, 'Initial baseline requires an empty, dedicated synthetic Dev database.', 1;

    CREATE TABLE [dbo].[tbl_Instructor] (
        [ID] int NOT NULL IDENTITY,
        [LastName] nvarchar(50) NULL,
        [FirstName] nvarchar(50) NULL,
        [HireDate] datetime2 NOT NULL,
        CONSTRAINT [PK_tbl_Instructor] PRIMARY KEY ([ID])
    );
    CREATE TABLE [dbo].[tbl_Student] (
        [ID] int NOT NULL IDENTITY,
        [LastName] nvarchar(max) NOT NULL,
        [FirstName] nvarchar(max) NOT NULL,
        [EnrollmentDate] datetime2 NOT NULL,
        CONSTRAINT [PK_tbl_Student] PRIMARY KEY ([ID])
    );
    CREATE TABLE [dbo].[tbl_Department] (
        [ID] int NOT NULL IDENTITY,
        [Name] nvarchar(50) NULL,
        [Budget] money NOT NULL,
        [StartDate] datetime2 NOT NULL,
        [InstructorID] int NULL,
        CONSTRAINT [PK_tbl_Department] PRIMARY KEY ([ID]),
        CONSTRAINT [FK_tbl_Department_tbl_Instructor_InstructorID] FOREIGN KEY ([InstructorID]) REFERENCES [dbo].[tbl_Instructor] ([ID])
    );
    CREATE TABLE [dbo].[tbl_Course] (
        [ID] int NOT NULL IDENTITY,
        [Title] nvarchar(50) NULL,
        [Credits] int NOT NULL,
        [DepartmentID] int NULL,
        [InstructorID] int NULL,
        CONSTRAINT [PK_tbl_Course] PRIMARY KEY ([ID]),
        CONSTRAINT [FK_tbl_Course_tbl_Department_DepartmentID] FOREIGN KEY ([DepartmentID]) REFERENCES [dbo].[tbl_Department] ([ID]),
        CONSTRAINT [FK_tbl_Course_tbl_Instructor_InstructorID] FOREIGN KEY ([InstructorID]) REFERENCES [dbo].[tbl_Instructor] ([ID])
    );
    CREATE TABLE [dbo].[tbl_StudentCourse] (
        [StudentID] int NOT NULL,
        [CourseID] int NOT NULL,
        CONSTRAINT [PK_tbl_StudentCourse] PRIMARY KEY ([CourseID], [StudentID]),
        CONSTRAINT [FK_tbl_StudentCourse_tbl_Course_CourseID] FOREIGN KEY ([CourseID]) REFERENCES [dbo].[tbl_Course] ([ID]) ON DELETE CASCADE,
        CONSTRAINT [FK_tbl_StudentCourse_tbl_Student_StudentID] FOREIGN KEY ([StudentID]) REFERENCES [dbo].[tbl_Student] ([ID]) ON DELETE CASCADE
    );
    CREATE INDEX [IX_tbl_Course_DepartmentID] ON [dbo].[tbl_Course] ([DepartmentID]);
    CREATE INDEX [IX_tbl_Course_InstructorID] ON [dbo].[tbl_Course] ([InstructorID]);
    CREATE INDEX [IX_tbl_Department_InstructorID] ON [dbo].[tbl_Department] ([InstructorID]);
    CREATE INDEX [IX_tbl_StudentCourse_StudentID] ON [dbo].[tbl_StudentCourse] ([StudentID]);
    CREATE TABLE [dbo].[ContosoSchemaVersion] (
        [Version] int NOT NULL PRIMARY KEY,
        [AppliedAtUtc] datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
    INSERT INTO [dbo].[ContosoSchemaVersion] ([Version]) VALUES (1);
END;
IF NOT EXISTS (SELECT 1 FROM [dbo].[ContosoSchemaVersion] WHERE [Version] = 1)
    THROW 51002, 'Unknown Dev schema version. Explicit migration review is required.', 1;
COMMIT TRANSACTION;
