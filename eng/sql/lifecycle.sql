-- Run as the administrator on new and existing lifecycle databases before upgrading hosts.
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

IF OBJECT_ID(N'dbo.CloudShellPreparationAttempts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CloudShellPreparationAttempts (
        AttemptSequence bigint IDENTITY PRIMARY KEY,
        AttemptId char(32) NOT NULL UNIQUE,
        ScopeKey varchar(160) COLLATE Latin1_General_100_BIN2 NOT NULL,
        EventKey varchar(32) NOT NULL,
        Phase varchar(16) NOT NULL,
        TriggerKind varchar(16) NOT NULL,
        StartedUtc datetime2 NOT NULL,
        FinishedUtc datetime2 NULL,
        Outcome varchar(32) NULL,
        ExitCode int NULL
    );
    CREATE INDEX IX_CloudShellPreparationAttempts_History
        ON dbo.CloudShellPreparationAttempts(ScopeKey, EventKey, Phase, AttemptSequence);
END;

IF COL_LENGTH('dbo.CloudShellPreparationAttempts', 'RetryActor') IS NULL
    ALTER TABLE dbo.CloudShellPreparationAttempts ADD RetryActor char(64) NULL;
IF COL_LENGTH('dbo.CloudShellPreparationAttempts', 'AuditEventId') IS NULL
    ALTER TABLE dbo.CloudShellPreparationAttempts ADD AuditEventId char(32) NULL;
