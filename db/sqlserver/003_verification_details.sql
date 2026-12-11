-- Moves verification run details out of dbo.Verifications.ResultJson into columns and child
-- tables, so third-party tools can query them directly. Also adds columns that later versions
-- need on existing tables, so re-running this script is the one upgrade step.
--
-- Run after 002_app_schema.sql. Safe to re-run: every step checks whether it is already done.
-- The backfill needs OPENJSON, so the database compatibility level must be 130 or higher.

-- The subdirectory a repo's analysis is limited to, relative to the repo root. NULL means the
-- whole repo.
IF COL_LENGTH(N'dbo.Repos', N'SourcePath') IS NULL
    ALTER TABLE dbo.Repos ADD SourcePath nvarchar(260) NULL;
GO

-- The collector's state is one per run, so it is columns on the run rather than a table.
IF COL_LENGTH(N'dbo.Verifications', N'ErrorMessage') IS NULL
    ALTER TABLE dbo.Verifications ADD
        ErrorMessage                               nvarchar(max) NULL,
        CollectorReachable                         bit           NOT NULL CONSTRAINT DF_Verifications_CollectorReachable DEFAULT (0),
        CollectorReceivingTraces                   bit           NOT NULL CONSTRAINT DF_Verifications_CollectorReceivingTraces DEFAULT (0),
        CollectorReceivingMetrics                  bit           NOT NULL CONSTRAINT DF_Verifications_CollectorReceivingMetrics DEFAULT (0),
        CollectorReceivingLogs                     bit           NOT NULL CONSTRAINT DF_Verifications_CollectorReceivingLogs DEFAULT (0),
        CollectorMetricsEndpointUnavailable        bit           NOT NULL CONSTRAINT DF_Verifications_CollectorMetricsEndpointUnavailable DEFAULT (0),
        CollectorCountConnectorEndpointUnavailable bit           NOT NULL CONSTRAINT DF_Verifications_CollectorCountConnectorEndpointUnavailable DEFAULT (0),
        CollectorLogScan                           nvarchar(20)  NOT NULL CONSTRAINT DF_Verifications_CollectorLogScan DEFAULT (N'NotAttempted')
            CONSTRAINT CK_Verifications_CollectorLogScan CHECK (CollectorLogScan IN (N'NotAttempted', N'Success', N'AccessDenied', N'Unavailable')),
        CollectorLogScanNote                       nvarchar(max) NULL;
GO

-- One row per service checked in a run. Seq is the service's position in the run: names are not
-- unique, because services in different repos of one application can share a name.
-- The Emitting columns are NULL when the Count Connector could not be checked. The Count columns
-- hold the largest single-scrape Count Connector value (a batch size, not a total), NULL likewise.
IF OBJECT_ID(N'dbo.VerificationServices', N'U') IS NULL
CREATE TABLE dbo.VerificationServices (
    Id                     int IDENTITY(1,1) NOT NULL CONSTRAINT PK_VerificationServices PRIMARY KEY,
    VerificationId         int               NOT NULL CONSTRAINT FK_VerificationServices_Verifications REFERENCES dbo.Verifications (Id) ON DELETE CASCADE,
    Seq                    int               NOT NULL,
    ServiceName            nvarchar(255)     NOT NULL,
    OtelServiceName        nvarchar(255)     NULL,
    HasTraces              bit               NOT NULL,
    HasMetrics             bit               NOT NULL,
    HasLogs                bit               NOT NULL,
    FoundInCluster         bit               NOT NULL,
    K8sServiceName         nvarchar(253)     NULL,
    OtelEndpoint           nvarchar(1000)    NULL,
    K8sOtelServiceName     nvarchar(1000)    NULL,
    OtelEndpointConfigured bit               NOT NULL,
    EmittingTraces         bit               NULL,
    EmittingMetrics        bit               NULL,
    EmittingLogs           bit               NULL,
    TracesConfirmedAt      datetime2(7)      NULL,
    MetricsConfirmedAt     datetime2(7)      NULL,
    LogsConfirmedAt        datetime2(7)      NULL,
    TracesCount            bigint            NULL,
    MetricsCount           bigint            NULL,
    LogsCount              bigint            NULL,
    CONSTRAINT UQ_VerificationServices_Run_Seq UNIQUE (VerificationId, Seq)
);
GO

-- For a VerificationServices table created before the Count columns existed. Runs recorded before
-- then keep NULL, the same as not checked.
IF COL_LENGTH(N'dbo.VerificationServices', N'TracesCount') IS NULL
    ALTER TABLE dbo.VerificationServices ADD
        TracesCount  bigint NULL,
        MetricsCount bigint NULL,
        LogsCount    bigint NULL;
GO

IF OBJECT_ID(N'dbo.VerificationServiceIssues', N'U') IS NULL
CREATE TABLE dbo.VerificationServiceIssues (
    VerificationServiceId int           NOT NULL CONSTRAINT FK_VerificationServiceIssues_VerificationServices REFERENCES dbo.VerificationServices (Id) ON DELETE CASCADE,
    Seq                   int           NOT NULL,
    Message               nvarchar(max) NOT NULL,
    CONSTRAINT PK_VerificationServiceIssues PRIMARY KEY (VerificationServiceId, Seq)
);
GO

-- The collector's lists for a run: exporters, issues and error or warning lines from its log.
IF OBJECT_ID(N'dbo.VerificationCollectorItems', N'U') IS NULL
CREATE TABLE dbo.VerificationCollectorItems (
    VerificationId int           NOT NULL CONSTRAINT FK_VerificationCollectorItems_Verifications REFERENCES dbo.Verifications (Id) ON DELETE CASCADE,
    Kind           nvarchar(10)  NOT NULL CONSTRAINT CK_VerificationCollectorItems_Kind CHECK (Kind IN (N'Exporter', N'Issue', N'LogError')),
    Seq            int           NOT NULL,
    Detail         nvarchar(max) NOT NULL,
    CONSTRAINT PK_VerificationCollectorItems PRIMARY KEY (VerificationId, Kind, Seq)
);
GO

-- Backfill from ResultJson, then drop it, all in one transaction. The statements are dynamic SQL
-- because they name ResultJson, which no longer exists when the script is re-run, and a batch
-- naming a missing column fails to compile even inside an IF.
-- JSON that cannot be read is replaced by an empty object, so its run keeps its row but gets no
-- details, and one bad row cannot fail the script. LogScan was serialised as the enum's number.
IF COL_LENGTH(N'dbo.Verifications', N'ResultJson') IS NOT NULL
BEGIN
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    EXEC sp_executesql N'
        UPDATE v SET
            ErrorMessage                               = x.ErrorMessage,
            CollectorReachable                         = COALESCE(x.Reachable, 0),
            CollectorReceivingTraces                   = COALESCE(x.ReceivingTraces, 0),
            CollectorReceivingMetrics                  = COALESCE(x.ReceivingMetrics, 0),
            CollectorReceivingLogs                     = COALESCE(x.ReceivingLogs, 0),
            CollectorMetricsEndpointUnavailable        = COALESCE(x.MetricsEndpointUnavailable, 0),
            CollectorCountConnectorEndpointUnavailable = COALESCE(x.CountConnectorEndpointUnavailable, 0),
            CollectorLogScan = CASE x.LogScan WHEN 1 THEN N''Success'' WHEN 2 THEN N''AccessDenied''
                                              WHEN 3 THEN N''Unavailable'' ELSE N''NotAttempted'' END,
            CollectorLogScanNote                       = x.LogScanNote
        FROM dbo.Verifications v
        CROSS APPLY OPENJSON(CASE WHEN ISJSON(v.ResultJson) = 1 THEN v.ResultJson ELSE N''{}'' END) WITH (
            ErrorMessage                      nvarchar(max) ''$.ErrorMessage'',
            Reachable                         bit           ''$.Collector.Reachable'',
            ReceivingTraces                   bit           ''$.Collector.ReceivingTraces'',
            ReceivingMetrics                  bit           ''$.Collector.ReceivingMetrics'',
            ReceivingLogs                     bit           ''$.Collector.ReceivingLogs'',
            MetricsEndpointUnavailable        bit           ''$.Collector.MetricsEndpointUnavailable'',
            CountConnectorEndpointUnavailable bit           ''$.Collector.CountConnectorEndpointUnavailable'',
            LogScan                           int           ''$.Collector.LogScan'',
            LogScanNote                       nvarchar(max) ''$.Collector.LogScanNote''
        ) x;';

    EXEC sp_executesql N'
        INSERT INTO dbo.VerificationServices (VerificationId, Seq, ServiceName, OtelServiceName, HasTraces, HasMetrics, HasLogs,
                                              FoundInCluster, K8sServiceName, OtelEndpoint, K8sOtelServiceName, OtelEndpointConfigured,
                                              EmittingTraces, EmittingMetrics, EmittingLogs,
                                              TracesConfirmedAt, MetricsConfirmedAt, LogsConfirmedAt,
                                              TracesCount, MetricsCount, LogsCount)
        SELECT v.Id, CAST(s.[key] AS int),
               COALESCE(d.ServiceName, N''''), d.OtelServiceName,
               COALESCE(d.HasTraces, 0), COALESCE(d.HasMetrics, 0), COALESCE(d.HasLogs, 0),
               COALESCE(d.FoundInCluster, 0), d.K8sServiceName, d.OtelEndpoint, d.K8sOtelServiceName,
               COALESCE(d.OtelEndpointConfigured, 0),
               d.EmittingTraces, d.EmittingMetrics, d.EmittingLogs,
               d.TracesConfirmedAt, d.MetricsConfirmedAt, d.LogsConfirmedAt,
               d.TracesCount, d.MetricsCount, d.LogsCount
        FROM   dbo.Verifications v
        CROSS APPLY OPENJSON(CASE WHEN ISJSON(v.ResultJson) = 1 THEN v.ResultJson ELSE N''{}'' END, ''$.Services'') s
        CROSS APPLY OPENJSON(s.value) WITH (
            ServiceName            nvarchar(255)  ''$.ServiceName'',
            OtelServiceName        nvarchar(255)  ''$.OtelServiceName'',
            HasTraces              bit            ''$.HasTraces'',
            HasMetrics             bit            ''$.HasMetrics'',
            HasLogs                bit            ''$.HasLogs'',
            FoundInCluster         bit            ''$.FoundInCluster'',
            K8sServiceName         nvarchar(253)  ''$.K8sServiceName'',
            OtelEndpoint           nvarchar(1000) ''$.OtelEndpoint'',
            K8sOtelServiceName     nvarchar(1000) ''$.K8sOtelServiceName'',
            OtelEndpointConfigured bit            ''$.OtelEndpointConfigured'',
            EmittingTraces         bit            ''$.EmittingTraces'',
            EmittingMetrics        bit            ''$.EmittingMetrics'',
            EmittingLogs           bit            ''$.EmittingLogs'',
            TracesConfirmedAt      datetimeoffset(7) ''$.TracesConfirmedAt'',
            MetricsConfirmedAt     datetimeoffset(7) ''$.MetricsConfirmedAt'',
            LogsConfirmedAt        datetimeoffset(7) ''$.LogsConfirmedAt'',
            TracesCount            bigint         ''$.TracesCount'',
            MetricsCount           bigint         ''$.MetricsCount'',
            LogsCount              bigint         ''$.LogsCount''
        ) d;';

    EXEC sp_executesql N'
        INSERT INTO dbo.VerificationServiceIssues (VerificationServiceId, Seq, Message)
        SELECT vs.Id, CAST(i.[key] AS int), i.value
        FROM   dbo.Verifications v
        CROSS APPLY OPENJSON(CASE WHEN ISJSON(v.ResultJson) = 1 THEN v.ResultJson ELSE N''{}'' END, ''$.Services'') s
        CROSS APPLY OPENJSON(s.value, ''$.Issues'') i
        JOIN   dbo.VerificationServices vs ON vs.VerificationId = v.Id AND vs.Seq = CAST(s.[key] AS int);';

    EXEC sp_executesql N'
        INSERT INTO dbo.VerificationCollectorItems (VerificationId, Kind, Seq, Detail)
        SELECT v.Id, e.Kind, CAST(e.[key] AS int), e.value
        FROM   dbo.Verifications v
        CROSS APPLY (SELECT CASE WHEN ISJSON(v.ResultJson) = 1 THEN v.ResultJson ELSE N''{}'' END AS Json) j
        CROSS APPLY (SELECT N''Exporter'' AS Kind, [key], value FROM OPENJSON(j.Json, ''$.Collector.Exporters'')
                     UNION ALL
                     SELECT N''Issue'',            [key], value FROM OPENJSON(j.Json, ''$.Collector.Issues'')
                     UNION ALL
                     SELECT N''LogError'',         [key], value FROM OPENJSON(j.Json, ''$.Collector.LogErrors'')) e;';

    ALTER TABLE dbo.Verifications DROP COLUMN ResultJson;

    COMMIT TRANSACTION;
END;
GO
