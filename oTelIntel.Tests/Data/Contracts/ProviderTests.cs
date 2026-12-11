using oTelIntel.Tests.Data.Postgres;
using oTelIntel.Tests.Data.SqlServer;

namespace oTelIntel.Tests.Data.Contracts;

// Each repository contract runs once per storage provider. SQL Server and Postgres classes each share
// one container through their collection, so they run one at a time and skip when Docker is not running.

public sealed class SqliteApplicationRepositoryTests() : ApplicationRepositoryContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerApplicationRepositoryTests(SqlServerFixture f) : ApplicationRepositoryContract(new SqlServerStoreProvider(f));

public sealed class SqliteRepoRepositoryTests() : RepoRepositoryContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerRepoRepositoryTests(SqlServerFixture f) : RepoRepositoryContract(new SqlServerStoreProvider(f));

public sealed class SqliteApplicationRepoRepositoryTests() : ApplicationRepoRepositoryContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerApplicationRepoRepositoryTests(SqlServerFixture f) : ApplicationRepoRepositoryContract(new SqlServerStoreProvider(f));

public sealed class SqliteServiceRepositoryTests() : ServiceRepositoryContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerServiceRepositoryTests(SqlServerFixture f) : ServiceRepositoryContract(new SqlServerStoreProvider(f));

public sealed class SqliteClusterMetadataRepositoryTests() : ClusterMetadataRepositoryContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerClusterMetadataRepositoryTests(SqlServerFixture f) : ClusterMetadataRepositoryContract(new SqlServerStoreProvider(f));

public sealed class SqliteApplicationClusterRepositoryTests() : ApplicationClusterRepositoryContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerApplicationClusterRepositoryTests(SqlServerFixture f) : ApplicationClusterRepositoryContract(new SqlServerStoreProvider(f));

public sealed class SqliteVerificationRepositoryContractTests() : VerificationRepositoryContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerVerificationRepositoryTests(SqlServerFixture f) : VerificationRepositoryContract(new SqlServerStoreProvider(f));

public sealed class SqliteLatestVerificationsViewTests() : LatestVerificationsViewContract(new SqliteStoreProvider());
[Collection(SqlServerCollection.Name)]
public sealed class SqlServerLatestVerificationsViewTests(SqlServerFixture f) : LatestVerificationsViewContract(new SqlServerStoreProvider(f));

// SQLite only: the SQL Server version of this view (db/sqlserver/005) is tested by hand.
public sealed class SqliteLatestVerificationServicesViewTests() : LatestVerificationServicesViewContract(new SqliteStoreProvider());

// Postgres: every contract, including the services view, which is tested by hand on SQL Server.
[Collection(PostgresCollection.Name)]
public sealed class PostgresApplicationRepositoryTests(PostgresFixture f) : ApplicationRepositoryContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresRepoRepositoryTests(PostgresFixture f) : RepoRepositoryContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresApplicationRepoRepositoryTests(PostgresFixture f) : ApplicationRepoRepositoryContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresServiceRepositoryTests(PostgresFixture f) : ServiceRepositoryContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresClusterMetadataRepositoryTests(PostgresFixture f) : ClusterMetadataRepositoryContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresApplicationClusterRepositoryTests(PostgresFixture f) : ApplicationClusterRepositoryContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresVerificationRepositoryTests(PostgresFixture f) : VerificationRepositoryContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresLatestVerificationsViewTests(PostgresFixture f) : LatestVerificationsViewContract(new PostgresStoreProvider(f));
[Collection(PostgresCollection.Name)]
public sealed class PostgresLatestVerificationServicesViewTests(PostgresFixture f) : LatestVerificationServicesViewContract(new PostgresStoreProvider(f));
