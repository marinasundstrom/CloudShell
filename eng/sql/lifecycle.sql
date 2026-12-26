-- Run once as the administrator of the shared lifecycle database.
IF OBJECT_ID(N'dbo.CloudShellLifecycleAssignments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CloudShellLifecycleAssignments (
        ScopeKey varchar(160) COLLATE Latin1_General_100_BIN2 NOT NULL PRIMARY KEY,
        EventKind varchar(32) NOT NULL,
        EventId uniqueidentifier NOT NULL UNIQUE DEFAULT NEWID(),
        HasHandler bit NOT NULL,
        CreatedUtc datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
        CompletedUtc datetime2 NULL
    );
END;
