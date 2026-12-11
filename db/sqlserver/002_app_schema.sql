-- oTelIntel application schema for SQL Server (task 8).
--
-- Run once by a DBA against the target database before switching oTelIntel's storage to SQL Server.
-- oTelIntel never creates or alters this schema itself. The script is safe to re-run: every object
-- is guarded, so existing tables and data are left untouched.
--
-- Mirrors oTelIntel/Data/schema.sql, except for the tables that always stay in local SQLite:
-- ClusterSecrets (kubeconfigs), DataProtectionKeys and the storage settings.
-- Keep the two files in step when either changes.
--
-- Permissions for the app login: SELECT, INSERT, UPDATE, DELETE on these tables. The one-off
-- migrate-to-sqlserver command additionally needs ALTER on them (for SET IDENTITY_INSERT).

SET XACT_ABORT ON;
GO

-- The verification export proof of concept created a different dbo.Verifications table. Rename it
-- out of the way rather than dropping it, so no data is lost. Its primary key is renamed too,
-- because constraint names must be unique within the schema.
IF OBJECT_ID(N'dbo.Verifications', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.Verifications', N'ExportTimeStamp') IS NOT NULL
BEGIN
    EXEC sp_rename N'dbo.Verifications', N'VerificationExports_PoC';
    IF OBJECT_ID(N'dbo.PK_Verifications', N'PK') IS NOT NULL
        EXEC sp_rename N'dbo.PK_Verifications', N'PK_VerificationExports_PoC', N'OBJECT';
END;
GO

IF OBJECT_ID(N'dbo.Applications', N'U') IS NULL
CREATE TABLE dbo.Applications (
    Id          int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Applications PRIMARY KEY,
    Name        nvarchar(70)      NOT NULL,
    Description nvarchar(255)     NOT NULL CONSTRAINT DF_Applications_Description DEFAULT (N''),
    IsActive    bit               NOT NULL CONSTRAINT DF_Applications_IsActive DEFAULT (1)
);
GO

IF OBJECT_ID(N'dbo.Repos', N'U') IS NULL
CREATE TABLE dbo.Repos (
    Id             int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Repos PRIMARY KEY,
    Name           nvarchar(150)     NOT NULL,
    Url            nvarchar(500)     NOT NULL,
    LastAnalysedAt datetime2(7)      NULL
);
GO

IF OBJECT_ID(N'dbo.ApplicationRepos', N'U') IS NULL
CREATE TABLE dbo.ApplicationRepos (
    ApplicationId int NOT NULL CONSTRAINT FK_ApplicationRepos_Applications REFERENCES dbo.Applications (Id) ON DELETE CASCADE,
    RepoId        int NOT NULL CONSTRAINT FK_ApplicationRepos_Repos        REFERENCES dbo.Repos (Id)        ON DELETE CASCADE,
    CONSTRAINT PK_ApplicationRepos PRIMARY KEY (ApplicationId, RepoId)
);
GO

IF OBJECT_ID(N'dbo.Services', N'U') IS NULL
CREATE TABLE dbo.Services (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Services PRIMARY KEY,
    RepoId          int               NOT NULL CONSTRAINT FK_Services_Repos REFERENCES dbo.Repos (Id) ON DELETE CASCADE,
    Name            nvarchar(150)     NOT NULL,
    Path            nvarchar(1000)    NOT NULL CONSTRAINT DF_Services_Path     DEFAULT (N''),
    Language        nvarchar(100)     NOT NULL CONSTRAINT DF_Services_Language DEFAULT (N''),
    OtelServiceName nvarchar(255)     NULL,
    HasTraces       bit               NOT NULL CONSTRAINT DF_Services_HasTraces  DEFAULT (0),
    HasMetrics      bit               NOT NULL CONSTRAINT DF_Services_HasMetrics DEFAULT (0),
    HasLogs         bit               NOT NULL CONSTRAINT DF_Services_HasLogs    DEFAULT (0),
    Include         bit               NOT NULL CONSTRAINT DF_Services_Include    DEFAULT (1)
);
GO

-- Cluster metadata only. Kubeconfigs stay in oTelIntel's local SQLite ClusterSecrets table.
IF OBJECT_ID(N'dbo.Clusters', N'U') IS NULL
CREATE TABLE dbo.Clusters (
    Id                               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Clusters PRIMARY KEY,
    Name                             nvarchar(150)     NOT NULL,
    UseInClusterConfig               bit               NOT NULL CONSTRAINT DF_Clusters_UseInClusterConfig DEFAULT (0),
    Namespace                        nvarchar(253)     NOT NULL CONSTRAINT DF_Clusters_Namespace DEFAULT (N'default'),
    CollectorServiceName             nvarchar(253)     NOT NULL CONSTRAINT DF_Clusters_CollectorServiceName DEFAULT (N'opentelemetry-collector'),
    CountConnectorPort               int               NOT NULL CONSTRAINT DF_Clusters_CountConnectorPort DEFAULT (8889),
    CountConnectorScrapeAttempts     int               NOT NULL CONSTRAINT DF_Clusters_CountConnectorScrapeAttempts DEFAULT (3),
    CountConnectorScrapeDelaySeconds int               NOT NULL CONSTRAINT DF_Clusters_CountConnectorScrapeDelaySeconds DEFAULT (5)
);
GO

IF OBJECT_ID(N'dbo.ApplicationClusters', N'U') IS NULL
CREATE TABLE dbo.ApplicationClusters (
    ApplicationId int NOT NULL CONSTRAINT FK_ApplicationClusters_Applications REFERENCES dbo.Applications (Id) ON DELETE CASCADE,
    ClusterId     int NOT NULL CONSTRAINT FK_ApplicationClusters_Clusters     REFERENCES dbo.Clusters (Id)     ON DELETE CASCADE,
    CONSTRAINT PK_ApplicationClusters PRIMARY KEY (ApplicationId, ClusterId)
);
GO

-- One row per verification run of an application's services against one cluster.
IF OBJECT_ID(N'dbo.Verifications', N'U') IS NULL
CREATE TABLE dbo.Verifications (
    Id            int IDENTITY(1,1) NOT NULL CONSTRAINT PK_Verifications PRIMARY KEY,
    ApplicationId int               NOT NULL CONSTRAINT FK_Verifications_Applications REFERENCES dbo.Applications (Id) ON DELETE CASCADE,
    ClusterId     int               NOT NULL CONSTRAINT FK_Verifications_Clusters     REFERENCES dbo.Clusters (Id)     ON DELETE CASCADE,
    VerifiedAt    datetime2(7)      NOT NULL,
    Success       bit               NOT NULL,
    ResultJson    nvarchar(max)     NOT NULL
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Verifications_Pair' AND object_id = OBJECT_ID(N'dbo.Verifications'))
CREATE INDEX IX_Verifications_Pair ON dbo.Verifications (ApplicationId, ClusterId, VerifiedAt DESC);
GO
