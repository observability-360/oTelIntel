CREATE TABLE IF NOT EXISTS Applications (
    Id          INTEGER PRIMARY KEY AUTOINCREMENT,
    Name        TEXT    NOT NULL CHECK(length(Name) <= 70),
    Description TEXT    NOT NULL DEFAULT '' CHECK(length(Description) <= 255),
    IsActive    INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS Repos (
    Id             INTEGER PRIMARY KEY AUTOINCREMENT,
    Name           TEXT    NOT NULL CHECK(length(Name) <= 150),
    Url            TEXT    NOT NULL CHECK(length(Url)  <= 500),
    -- Subdirectory analysis is limited to, relative to the repo root. NULL means the whole repo.
    SourcePath     TEXT             CHECK(length(SourcePath) <= 260),
    LastAnalysedAt TEXT
);

CREATE TABLE IF NOT EXISTS ApplicationRepos (
    ApplicationId INTEGER NOT NULL REFERENCES Applications(Id) ON DELETE CASCADE,
    RepoId        INTEGER NOT NULL REFERENCES Repos(Id)        ON DELETE CASCADE,
    PRIMARY KEY (ApplicationId, RepoId)
);

CREATE TABLE IF NOT EXISTS Services (
    Id              INTEGER PRIMARY KEY AUTOINCREMENT,
    RepoId          INTEGER NOT NULL REFERENCES Repos(Id) ON DELETE CASCADE,
    Name            TEXT    NOT NULL CHECK(length(Name) <= 150),
    Path            TEXT    NOT NULL DEFAULT '',
    Language        TEXT    NOT NULL DEFAULT '',
    OtelServiceName TEXT,
    HasTraces       INTEGER NOT NULL DEFAULT 0,
    HasMetrics      INTEGER NOT NULL DEFAULT 0,
    HasLogs         INTEGER NOT NULL DEFAULT 0,
    Include         INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS Clusters (
    Id                               INTEGER PRIMARY KEY AUTOINCREMENT,
    Name                             TEXT    NOT NULL CHECK(length(Name) <= 150),
    UseInClusterConfig               INTEGER NOT NULL DEFAULT 0,
    -- Legacy: superseded by ClusterSecrets and always NULL once migrated. Kept rather than dropped
    -- so a failed copy can never be followed by a drop that destroys the credential.
    KubeConfigContent                TEXT,
    Namespace                        TEXT    NOT NULL DEFAULT 'default',
    CollectorServiceName             TEXT    NOT NULL DEFAULT 'opentelemetry-collector',
    CountConnectorPort               INTEGER NOT NULL DEFAULT 8889,
    CountConnectorScrapeAttempts     INTEGER NOT NULL DEFAULT 3,
    CountConnectorScrapeDelaySeconds INTEGER NOT NULL DEFAULT 5
);

CREATE TABLE IF NOT EXISTS ApplicationClusters (
    ApplicationId INTEGER NOT NULL REFERENCES Applications(Id) ON DELETE CASCADE,
    ClusterId     INTEGER NOT NULL REFERENCES Clusters(Id)     ON DELETE CASCADE,
    PRIMARY KEY (ApplicationId, ClusterId)
);

-- One row per verification run. A run checks one application's services against one
-- cluster, so it belongs to the (ApplicationId, ClusterId) pair, not to the cluster alone.
-- References the application and cluster rather than the link so unlinking keeps history.
-- The collector's state is one per run, so it is columns here rather than a table.
CREATE TABLE IF NOT EXISTS Verifications (
    Id                                         INTEGER PRIMARY KEY AUTOINCREMENT,
    ApplicationId                              INTEGER NOT NULL REFERENCES Applications(Id) ON DELETE CASCADE,
    ClusterId                                  INTEGER NOT NULL REFERENCES Clusters(Id)     ON DELETE CASCADE,
    VerifiedAt                                 TEXT    NOT NULL,
    Success                                    INTEGER NOT NULL,
    ErrorMessage                               TEXT,
    CollectorReachable                         INTEGER NOT NULL DEFAULT 0,
    CollectorReceivingTraces                   INTEGER NOT NULL DEFAULT 0,
    CollectorReceivingMetrics                  INTEGER NOT NULL DEFAULT 0,
    CollectorReceivingLogs                     INTEGER NOT NULL DEFAULT 0,
    CollectorMetricsEndpointUnavailable        INTEGER NOT NULL DEFAULT 0,
    CollectorCountConnectorEndpointUnavailable INTEGER NOT NULL DEFAULT 0,
    CollectorLogScan                           TEXT    NOT NULL DEFAULT 'NotAttempted'
        CHECK (CollectorLogScan IN ('NotAttempted', 'Success', 'AccessDenied', 'Unavailable')),
    CollectorLogScanNote                       TEXT
);

CREATE INDEX IF NOT EXISTS IX_Verifications_Pair
    ON Verifications (ApplicationId, ClusterId, VerifiedAt DESC);

-- One row per service checked in a run. Seq is the service's position in the run: names are not
-- unique, because services in different repos of one application can share a name.
-- The Emitting columns are NULL when the Count Connector could not be checked. The Count columns
-- hold the largest single-scrape Count Connector value (a batch size, not a total), NULL likewise.
CREATE TABLE IF NOT EXISTS VerificationServices (
    Id                     INTEGER PRIMARY KEY AUTOINCREMENT,
    VerificationId         INTEGER NOT NULL REFERENCES Verifications(Id) ON DELETE CASCADE,
    Seq                    INTEGER NOT NULL,
    ServiceName            TEXT    NOT NULL,
    OtelServiceName        TEXT,
    HasTraces              INTEGER NOT NULL,
    HasMetrics             INTEGER NOT NULL,
    HasLogs                INTEGER NOT NULL,
    FoundInCluster         INTEGER NOT NULL,
    K8sServiceName         TEXT,
    OtelEndpoint           TEXT,
    K8sOtelServiceName     TEXT,
    OtelEndpointConfigured INTEGER NOT NULL,
    EmittingTraces         INTEGER,
    EmittingMetrics        INTEGER,
    EmittingLogs           INTEGER,
    TracesConfirmedAt      TEXT,
    MetricsConfirmedAt     TEXT,
    LogsConfirmedAt        TEXT,
    TracesCount            INTEGER,
    MetricsCount           INTEGER,
    LogsCount              INTEGER,
    UNIQUE (VerificationId, Seq)
);

CREATE TABLE IF NOT EXISTS VerificationServiceIssues (
    VerificationServiceId INTEGER NOT NULL REFERENCES VerificationServices(Id) ON DELETE CASCADE,
    Seq                   INTEGER NOT NULL,
    Message               TEXT    NOT NULL,
    PRIMARY KEY (VerificationServiceId, Seq)
);

-- The collector's lists for a run: exporters, issues and error or warning lines from its log.
CREATE TABLE IF NOT EXISTS VerificationCollectorItems (
    VerificationId INTEGER NOT NULL REFERENCES Verifications(Id) ON DELETE CASCADE,
    Kind           TEXT    NOT NULL CHECK (Kind IN ('Exporter', 'Issue', 'LogError')),
    Seq            INTEGER NOT NULL,
    Detail         TEXT    NOT NULL,
    PRIMARY KEY (VerificationId, Kind, Seq)
);

-- Kubeconfig content, encrypted by ISecretProtector. Always stored locally, even when the rest of
-- the data lives in SQL Server. No foreign key: in SQL Server mode the cluster row is not in this
-- database. Rows for deleted clusters are removed at startup instead.
CREATE TABLE IF NOT EXISTS ClusterSecrets (
    ClusterId         INTEGER PRIMARY KEY,
    KubeConfigContent TEXT    NOT NULL
);

-- Where the application data lives: 'Sqlite' (this file), 'SqlServer' or 'Postgres'. Always local,
-- because it is read before the app knows which store to use. Read once at startup, so a change
-- takes effect after a restart. ConnectionString is ciphertext from ISecretProtector, and
-- ConnectionProvider says which external database it is for. It is saved before any switch, so
-- Provider alone cannot say.
CREATE TABLE IF NOT EXISTS StorageConfig (
    Id                 INTEGER PRIMARY KEY CHECK (Id = 1),
    Provider           TEXT    NOT NULL DEFAULT 'Sqlite' CHECK (Provider IN ('Sqlite', 'SqlServer', 'Postgres')),
    ConnectionString   TEXT,
    ConnectionProvider TEXT    CHECK (ConnectionProvider IN ('SqlServer', 'Postgres'))
);

-- Legacy, unused: replaced by StorageConfig, because SQLite cannot widen a CHECK constraint.
-- Kept rather than dropped (see the copy in Migrations). Still created so the copies below
-- run in order on any database.
CREATE TABLE IF NOT EXISTS StorageSettings (
    Id                        INTEGER PRIMARY KEY CHECK (Id = 1),
    Provider                  TEXT    NOT NULL DEFAULT 'Sqlite' CHECK (Provider IN ('Sqlite', 'SqlServer')),
    SqlServerConnectionString TEXT
);

-- ASP.NET Core Data Protection key ring (portable, travels with the database).
-- Key XML is itself encrypted at rest by the operator master key when configured.
CREATE TABLE IF NOT EXISTS DataProtectionKeys (
    FriendlyName TEXT PRIMARY KEY,
    Xml          TEXT NOT NULL
);

-- Migrations: run on every start, idempotent — DatabaseInitializer ignores "already applied" failures (duplicate column, no such column or table) and prints a warning for any other
ALTER TABLE Clusters ADD COLUMN UseInClusterConfig INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Clusters ADD COLUMN KubeConfigContent TEXT;
ALTER TABLE Clusters DROP COLUMN KubeConfigPath;
ALTER TABLE Clusters DROP COLUMN ZPagesPort;
ALTER TABLE Repos ADD COLUMN SourcePath TEXT CHECK(length(SourcePath) <= 260);
-- Move cluster-level results to Verifications. Only clusters linked to exactly one application
-- can be attributed, the rest are discarded. NOT EXISTS keeps this safe to re-run on every start.
-- No semicolons in comments: DatabaseInitializer splits on them before stripping comments.
-- Verifications.ResultJson is re-added as a nullable staging column so the move below and the
-- detail backfill at the end of this file read from one place. It is dropped again at the end,
-- so on an up-to-date database it only exists while this file runs.
ALTER TABLE Verifications ADD COLUMN ResultJson TEXT;
ALTER TABLE Verifications ADD COLUMN ErrorMessage TEXT;
ALTER TABLE Verifications ADD COLUMN CollectorReachable INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Verifications ADD COLUMN CollectorReceivingTraces INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Verifications ADD COLUMN CollectorReceivingMetrics INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Verifications ADD COLUMN CollectorReceivingLogs INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Verifications ADD COLUMN CollectorMetricsEndpointUnavailable INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Verifications ADD COLUMN CollectorCountConnectorEndpointUnavailable INTEGER NOT NULL DEFAULT 0;
ALTER TABLE Verifications ADD COLUMN CollectorLogScan TEXT NOT NULL DEFAULT 'NotAttempted'
    CHECK (CollectorLogScan IN ('NotAttempted', 'Success', 'AccessDenied', 'Unavailable'));
ALTER TABLE Verifications ADD COLUMN CollectorLogScanNote TEXT;
INSERT INTO Verifications (ApplicationId, ClusterId, VerifiedAt, Success, ResultJson)
SELECT ac.ApplicationId, c.Id, c.LastVerifiedAt,
       COALESCE(json_extract(c.LastVerificationResultJson, '$.Success'), 0),
       c.LastVerificationResultJson
FROM   Clusters c
JOIN   ApplicationClusters ac ON ac.ClusterId = c.Id
WHERE  c.LastVerifiedAt IS NOT NULL
  AND  json_valid(c.LastVerificationResultJson)
  AND  (SELECT COUNT(*) FROM ApplicationClusters x WHERE x.ClusterId = c.Id) = 1
  AND  NOT EXISTS (SELECT 1 FROM Verifications v
                   WHERE v.ApplicationId = ac.ApplicationId AND v.ClusterId = c.Id
                     AND v.VerifiedAt = c.LastVerifiedAt);
ALTER TABLE Clusters DROP COLUMN LastVerifiedAt;
ALTER TABLE Clusters DROP COLUMN LastVerificationResultJson;
ALTER TABLE Clusters DROP COLUMN LogScanWindowSeconds;
ALTER TABLE Clusters DROP COLUMN LogScanTailLines;
-- Move kubeconfigs into ClusterSecrets, ciphertext copied as-is. A value still in the column is
-- newer than any copy (only an older build writes there), so it overwrites. WHERE is required
-- by SQLite to parse an upsert that uses SELECT.
INSERT INTO ClusterSecrets (ClusterId, KubeConfigContent)
SELECT Id, KubeConfigContent FROM Clusters WHERE KubeConfigContent IS NOT NULL AND KubeConfigContent <> ''
ON CONFLICT(ClusterId) DO UPDATE SET KubeConfigContent = excluded.KubeConfigContent;
-- Clear only values that are now an exact copy, so a failed copy above leaves the column intact.
UPDATE Clusters SET KubeConfigContent = NULL
WHERE  KubeConfigContent IS NOT NULL
  AND  KubeConfigContent = (SELECT s.KubeConfigContent FROM ClusterSecrets s WHERE s.ClusterId = Clusters.Id);
-- Carry the connection string saved by the retired verification export into StorageSettings,
-- ciphertext as-is (same protector). Only when no storage settings exist yet, so it never
-- overwrites a later choice. Then drop the retired table. On a fresh database both statements
-- fail harmlessly because ExportSettings never existed.
INSERT INTO StorageSettings (Id, Provider, SqlServerConnectionString)
SELECT 1, 'Sqlite', ConnectionString FROM ExportSettings
WHERE  Id = 1 AND NOT EXISTS (SELECT 1 FROM StorageSettings);
DROP TABLE ExportSettings;
-- Copy the storage setting into StorageConfig, ciphertext as-is, only while StorageConfig is
-- empty so it never overwrites a later choice. StorageSettings is not dropped: the runner
-- swallows failures, and a failed copy followed by a drop would lose the encrypted connection string.
INSERT INTO StorageConfig (Id, Provider, ConnectionString)
SELECT Id, Provider, SqlServerConnectionString FROM StorageSettings
WHERE  Id = 1 AND NOT EXISTS (SELECT 1 FROM StorageConfig);
-- For a StorageConfig created before ConnectionProvider existed. A connection string saved before
-- then can only be for SQL Server, the one external database there was.
ALTER TABLE StorageConfig ADD COLUMN ConnectionProvider TEXT CHECK (ConnectionProvider IN ('SqlServer', 'Postgres'));
UPDATE StorageConfig SET ConnectionProvider = 'SqlServer'
WHERE  ConnectionProvider IS NULL AND ConnectionString IS NOT NULL;
-- Count Connector values per service, added after VerificationServices existed. Runs recorded
-- before then keep NULL, the same as not checked.
ALTER TABLE VerificationServices ADD COLUMN TracesCount INTEGER;
ALTER TABLE VerificationServices ADD COLUMN MetricsCount INTEGER;
ALTER TABLE VerificationServices ADD COLUMN LogsCount INTEGER;
-- Move run details out of Verifications.ResultJson into columns and the detail tables. JSON that
-- cannot be read is replaced by an empty object, so its run keeps its row but gets no details,
-- and one bad row cannot fail the whole statement. LogScan was serialised as the enum's number.
-- The NOT EXISTS guards stop a re-run adding details twice.
UPDATE Verifications SET
    ErrorMessage                               = json_extract(ResultJson, '$.ErrorMessage'),
    CollectorReachable                         = COALESCE(json_extract(ResultJson, '$.Collector.Reachable'), 0),
    CollectorReceivingTraces                   = COALESCE(json_extract(ResultJson, '$.Collector.ReceivingTraces'), 0),
    CollectorReceivingMetrics                  = COALESCE(json_extract(ResultJson, '$.Collector.ReceivingMetrics'), 0),
    CollectorReceivingLogs                     = COALESCE(json_extract(ResultJson, '$.Collector.ReceivingLogs'), 0),
    CollectorMetricsEndpointUnavailable        = COALESCE(json_extract(ResultJson, '$.Collector.MetricsEndpointUnavailable'), 0),
    CollectorCountConnectorEndpointUnavailable = COALESCE(json_extract(ResultJson, '$.Collector.CountConnectorEndpointUnavailable'), 0),
    CollectorLogScan = CASE json_extract(ResultJson, '$.Collector.LogScan')
                           WHEN 1 THEN 'Success' WHEN 2 THEN 'AccessDenied' WHEN 3 THEN 'Unavailable'
                           ELSE 'NotAttempted' END,
    CollectorLogScanNote                       = json_extract(ResultJson, '$.Collector.LogScanNote')
WHERE  json_valid(ResultJson);
INSERT INTO VerificationServices (VerificationId, Seq, ServiceName, OtelServiceName, HasTraces, HasMetrics, HasLogs,
                                  FoundInCluster, K8sServiceName, OtelEndpoint, K8sOtelServiceName, OtelEndpointConfigured,
                                  EmittingTraces, EmittingMetrics, EmittingLogs,
                                  TracesConfirmedAt, MetricsConfirmedAt, LogsConfirmedAt,
                                  TracesCount, MetricsCount, LogsCount)
SELECT v.Id, s.key,
       COALESCE(json_extract(s.value, '$.ServiceName'), ''),
       json_extract(s.value, '$.OtelServiceName'),
       COALESCE(json_extract(s.value, '$.HasTraces'), 0),
       COALESCE(json_extract(s.value, '$.HasMetrics'), 0),
       COALESCE(json_extract(s.value, '$.HasLogs'), 0),
       COALESCE(json_extract(s.value, '$.FoundInCluster'), 0),
       json_extract(s.value, '$.K8sServiceName'),
       json_extract(s.value, '$.OtelEndpoint'),
       json_extract(s.value, '$.K8sOtelServiceName'),
       COALESCE(json_extract(s.value, '$.OtelEndpointConfigured'), 0),
       json_extract(s.value, '$.EmittingTraces'),
       json_extract(s.value, '$.EmittingMetrics'),
       json_extract(s.value, '$.EmittingLogs'),
       json_extract(s.value, '$.TracesConfirmedAt'),
       json_extract(s.value, '$.MetricsConfirmedAt'),
       json_extract(s.value, '$.LogsConfirmedAt'),
       json_extract(s.value, '$.TracesCount'),
       json_extract(s.value, '$.MetricsCount'),
       json_extract(s.value, '$.LogsCount')
FROM   Verifications v
JOIN   json_each(CASE WHEN json_valid(v.ResultJson) THEN v.ResultJson ELSE '{}' END, '$.Services') s
WHERE  NOT EXISTS (SELECT 1 FROM VerificationServices x WHERE x.VerificationId = v.Id);
INSERT INTO VerificationServiceIssues (VerificationServiceId, Seq, Message)
SELECT vs.Id, i.key, i.value
FROM   VerificationServices vs
JOIN   Verifications v ON v.Id = vs.VerificationId
JOIN   json_each(CASE WHEN json_valid(v.ResultJson) THEN v.ResultJson ELSE '{}' END,
                 '$.Services[' || vs.Seq || '].Issues') i
WHERE  NOT EXISTS (SELECT 1 FROM VerificationServiceIssues x WHERE x.VerificationServiceId = vs.Id);
INSERT INTO VerificationCollectorItems (VerificationId, Kind, Seq, Detail)
SELECT v.Id, k.Kind, e.key, e.value
FROM   Verifications v
JOIN   (SELECT 'Exporter' AS Kind, '$.Collector.Exporters' AS Path
        UNION ALL SELECT 'Issue',    '$.Collector.Issues'
        UNION ALL SELECT 'LogError', '$.Collector.LogErrors') k
JOIN   json_each(CASE WHEN json_valid(v.ResultJson) THEN v.ResultJson ELSE '{}' END, k.Path) e
WHERE  NOT EXISTS (SELECT 1 FROM VerificationCollectorItems x WHERE x.VerificationId = v.Id);
ALTER TABLE Verifications DROP COLUMN ResultJson;
-- Reporting view for third-party tools: the most recent run of each application/cluster pair,
-- with names and per-run service counts. Same definition as db/sqlserver/004. It is here, after
-- the column migrations, because on an older database the columns it reads only exist from this
-- point. Recreated on every start so a changed definition always takes effect.
DROP VIEW IF EXISTS LatestVerifications;
CREATE VIEW LatestVerifications AS
SELECT r.Id AS VerificationId,
       r.ApplicationId, a.Name AS ApplicationName,
       r.ClusterId,     c.Name AS ClusterName,
       r.VerifiedAt, r.Success, r.ErrorMessage,
       r.CollectorReachable, r.CollectorReceivingTraces, r.CollectorReceivingMetrics, r.CollectorReceivingLogs,
       r.CollectorMetricsEndpointUnavailable, r.CollectorCountConnectorEndpointUnavailable,
       r.CollectorLogScan, r.CollectorLogScanNote,
       COALESCE(s.ServiceCount, 0)            AS ServiceCount,
       COALESCE(s.ServicesFoundInCluster, 0)  AS ServicesFoundInCluster,
       COALESCE(s.ServicesEmittingTraces, 0)  AS ServicesEmittingTraces,
       COALESCE(s.ServicesEmittingMetrics, 0) AS ServicesEmittingMetrics,
       COALESCE(s.ServicesEmittingLogs, 0)    AS ServicesEmittingLogs
FROM  (SELECT v.Id, v.ApplicationId, v.ClusterId, v.VerifiedAt, v.Success, v.ErrorMessage,
              v.CollectorReachable, v.CollectorReceivingTraces, v.CollectorReceivingMetrics, v.CollectorReceivingLogs,
              v.CollectorMetricsEndpointUnavailable, v.CollectorCountConnectorEndpointUnavailable,
              v.CollectorLogScan, v.CollectorLogScanNote,
              ROW_NUMBER() OVER (PARTITION BY v.ApplicationId, v.ClusterId
                                 ORDER BY v.VerifiedAt DESC, v.Id DESC) AS RunRank
       FROM   Verifications v) r
JOIN   Applications a ON a.Id = r.ApplicationId
JOIN   Clusters     c ON c.Id = r.ClusterId
LEFT JOIN (SELECT VerificationId,
                  COUNT(*)                                            AS ServiceCount,
                  SUM(CASE WHEN FoundInCluster  = 1 THEN 1 ELSE 0 END) AS ServicesFoundInCluster,
                  SUM(CASE WHEN EmittingTraces  = 1 THEN 1 ELSE 0 END) AS ServicesEmittingTraces,
                  SUM(CASE WHEN EmittingMetrics = 1 THEN 1 ELSE 0 END) AS ServicesEmittingMetrics,
                  SUM(CASE WHEN EmittingLogs    = 1 THEN 1 ELSE 0 END) AS ServicesEmittingLogs
           FROM   VerificationServices
           GROUP BY VerificationId) s ON s.VerificationId = r.Id
WHERE  r.RunRank = 1;
-- Reporting view: one row per service of each pair's latest run, with IssueCount. Built on
-- LatestVerifications so both views always agree on which run is latest. VerificationServiceId
-- joins to VerificationServiceIssues for the issue text. Same definition as db/sqlserver/005.
DROP VIEW IF EXISTS LatestVerificationServices;
CREATE VIEW LatestVerificationServices AS
SELECT lv.VerificationId, s.Id AS VerificationServiceId,
       lv.ApplicationId, lv.ApplicationName,
       lv.ClusterId,     lv.ClusterName,
       lv.VerifiedAt, lv.Success,
       s.Seq, s.ServiceName, s.OtelServiceName,
       s.HasTraces, s.HasMetrics, s.HasLogs,
       s.FoundInCluster, s.K8sServiceName, s.OtelEndpoint, s.K8sOtelServiceName, s.OtelEndpointConfigured,
       s.EmittingTraces, s.EmittingMetrics, s.EmittingLogs,
       s.TracesConfirmedAt, s.MetricsConfirmedAt, s.LogsConfirmedAt,
       -- OK = emitting, or not expected and not emitting. NULL Emitting (not checked) is not OK.
       CASE WHEN s.EmittingTraces  = 1 OR s.EmittingTraces  = s.HasTraces  THEN 1 ELSE 0 END AS TracesOk,
       CASE WHEN s.EmittingMetrics = 1 OR s.EmittingMetrics = s.HasMetrics THEN 1 ELSE 0 END AS MetricsOk,
       CASE WHEN s.EmittingLogs    = 1 OR s.EmittingLogs    = s.HasLogs    THEN 1 ELSE 0 END AS LogsOk,
       CASE WHEN (s.EmittingTraces  = 1 OR s.EmittingTraces  = s.HasTraces)
             AND (s.EmittingMetrics = 1 OR s.EmittingMetrics = s.HasMetrics)
             AND (s.EmittingLogs    = 1 OR s.EmittingLogs    = s.HasLogs)    THEN 1 ELSE 0 END AS AllOk,
       COALESCE(i.IssueCount, 0) AS IssueCount
FROM   LatestVerifications lv
JOIN   VerificationServices s ON s.VerificationId = lv.VerificationId
LEFT JOIN (SELECT VerificationServiceId, COUNT(*) AS IssueCount
           FROM   VerificationServiceIssues
           GROUP BY VerificationServiceId) i ON i.VerificationServiceId = s.Id;
