using System.Text.RegularExpressions;
using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Group = ClassFundTracker.Models.Group;

namespace ClassFundTracker.Tests.Infrastructure;

// One private, throw-away SQL Server database per test, for the concurrency tests (SQLite can't run requests in
// parallel or reproduce SQL Server row locks).
//
// SAFETY: the server and database name are fixed here and never read from configuration (no appsettings, no
// user-secrets, no DefaultConnection). Only (localdb)\MSSQLLocalDB is ever contacted, every database is named
// FundoTests_<32 hex digits>, both are validated before anything is created or dropped, and Dispose drops only the
// database this object created. If construction fails after the database exists, it is dropped before the error
// is rethrown (NUnit does not run TearDown when SetUp throws).
//
// The schema comes from the application's real EF Core migrations (Database.Migrate), so it matches production,
// including SQL Server-only parts such as the filtered unique index on FinancialTransactions.ContributionId.
// READ_COMMITTED_SNAPSHOT is switched on, as on Azure SQL by default: plain reads never wait for the Subclass row
// lock, so concurrent requests queue only at the lock itself (LockFundAsync), which is what the tests coordinate.
public sealed class SqlServerTestDatabase : IDisposable
{
    public const string Server = @"(localdb)\MSSQLLocalDB";
    private const string NamePrefix = "FundoTests_";
    private static readonly Regex SafeName = new("^FundoTests_[0-9a-f]{32}$");

    // Requests queued behind the lock wait inside a command; give them far more than the default 30 seconds.
    private const int CommandTimeoutSeconds = 120;

    private readonly string _masterConnectionString;
    private bool _created;
    private bool _disposed;
    private int _joinCodeCounter;

    public string DatabaseName { get; }
    public string ConnectionString { get; }

    private SqlServerTestDatabase()
    {
        DatabaseName = NamePrefix + Guid.NewGuid().ToString("N");
        ConnectionString = BuildConnectionString(DatabaseName);
        _masterConnectionString = BuildConnectionString("master");
        EnsureSafe();
    }

    // Creates the database, or marks the test Inconclusive when LocalDB can't be reached on this machine
    // (that is an environment problem, not a test result).
    public static SqlServerTestDatabase Create()
    {
        var database = new SqlServerTestDatabase();
        try
        {
            database.Initialize();
            return database;
        }
        catch (LocalDbUnavailableException ex)
        {
            database.Dispose();
            Assert.Inconclusive($"SQL Server LocalDB ({Server}) is not available on this machine: {ex.InnerException?.Message}");
            throw;   // not reached: Assert.Inconclusive throws
        }
        catch
        {
            database.Dispose();   // drops the database if it was already created
            throw;
        }
    }

    private void Initialize()
    {
        using (var master = new SqlConnection(_masterConnectionString))
        {
            try
            {
                master.Open();
            }
            catch (SqlException ex)
            {
                throw new LocalDbUnavailableException(ex);
            }

            EnsureSafe();
            Execute(master, $"CREATE DATABASE [{DatabaseName}]");
            _created = true;
            Execute(master, $"ALTER DATABASE [{DatabaseName}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE");
        }

        using var db = CreateContext();
        db.Database.Migrate();   // this temporary LocalDB database only
    }

    public ApplicationDbContext CreateContext() =>
        new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(ConnectionString, sql => sql.CommandTimeout(CommandTimeoutSeconds))
            .Options);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_created)
        {
            return;
        }

        EnsureSafe();

        // Pooled connections of this test still point at the database; release them first.
        using (var pooled = new SqlConnection(ConnectionString))
        {
            SqlConnection.ClearPool(pooled);
        }

        using var master = new SqlConnection(_masterConnectionString);
        master.Open();
        // SINGLE_USER ... ROLLBACK IMMEDIATE ends any request still running against THIS database (for example
        // after a failed test), so the drop can't hang. Only the name created by this object is ever used.
        Execute(master,
            $"IF DB_ID(N'{DatabaseName}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{DatabaseName}]; END");
    }

    private static string BuildConnectionString(string database) =>
        new SqlConnectionStringBuilder
        {
            DataSource = Server,
            InitialCatalog = database,
            IntegratedSecurity = true,
            Encrypt = false,             // local LocalDB pipe; nothing leaves the machine
            ConnectTimeout = 60,         // LocalDB may need to start on the first connection
            Pooling = true,
            ApplicationName = "ClassFundTracker.Tests"
        }.ConnectionString;

    // Called before every create and drop: only LocalDB, only a FundoTests_ name, only this object's database.
    private void EnsureSafe()
    {
        var target = new SqlConnectionStringBuilder(ConnectionString);
        var master = new SqlConnectionStringBuilder(_masterConnectionString);

        if (!string.Equals(target.DataSource, Server, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(master.DataSource, Server, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Test databases may only be created on {Server}.");
        }

        if (!SafeName.IsMatch(DatabaseName) || target.InitialCatalog != DatabaseName || master.InitialCatalog != "master")
        {
            throw new InvalidOperationException("Refusing to touch a database that is not this test's FundoTests_ database.");
        }
    }

    private static void Execute(SqlConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = CommandTimeoutSeconds;
        command.ExecuteNonQuery();
    }

    private sealed class LocalDbUnavailableException(SqlException inner) : Exception("LocalDB is not available.", inner);

    // ----- Seed helpers: data stored the way the app stores it, each saved in its own short-lived context -----

    public ApplicationUser AddUser(string fullName)
    {
        var id = Guid.NewGuid().ToString();
        var email = $"{id}@example.test";
        var user = new ApplicationUser
        {
            Id = id,
            FullName = fullName,
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true
        };

        using var db = CreateContext();
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    // A group with its owner as an active Owner member (what GroupController.Create produces).
    public Group AddGroup(ApplicationUser owner, string name = "BSIT 2-A")
    {
        var group = new Group { Name = name, JoinCode = $"TEST{++_joinCodeCounter:D4}", OwnerId = owner.Id };

        using var db = CreateContext();
        db.Groups.Add(group);
        db.SaveChanges();

        db.GroupMembers.Add(new GroupMember { GroupId = group.GroupId, UserId = owner.Id, Role = GroupRoles.Owner });
        db.SaveChanges();
        return group;
    }

    public GroupMember AddMember(Group group, ApplicationUser user, string role = GroupRoles.Member)
    {
        var member = new GroupMember { GroupId = group.GroupId, UserId = user.Id, Role = role, IsActive = true };

        using var db = CreateContext();
        db.GroupMembers.Add(member);
        db.SaveChanges();
        return member;
    }

    // An Active one-time Subclass (Fund) without FundMember rows, so every active member is involved.
    public Fund AddSubclass(Group group, decimal amountPerMember)
    {
        var fund = new Fund
        {
            GroupId = group.GroupId,
            Name = "Class T-shirt",
            ContributionType = SubclassFrequency.OneTime,
            AmountPerPeriod = amountPerMember,
            Status = "Active",
            CreatedById = group.OwnerId
        };

        using var db = CreateContext();
        db.Funds.Add(fund);
        db.SaveChanges();
        return fund;
    }

    // A WAITING payment written straight into the database, together with the member's obligation (created on
    // first use). It bypasses every application rule, so it can also build states the app itself would refuse.
    public Contribution AddWaitingContribution(Fund fund, GroupMember member, decimal amount, decimal expectedAmount)
    {
        using var db = CreateContext();

        var obligation = db.Obligations.FirstOrDefault(o => o.FundId == fund.FundId && o.GroupMemberId == member.GroupMemberId);
        if (obligation == null)
        {
            obligation = new Obligation { FundId = fund.FundId, GroupMemberId = member.GroupMemberId, ExpectedAmount = expectedAmount };
            db.Obligations.Add(obligation);
        }

        var contribution = new Contribution
        {
            Obligation = obligation,
            Amount = amount,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3),
            Status = "Waiting for Approval",
            SubmittedById = member.UserId
        };
        db.Contributions.Add(contribution);
        db.SaveChanges();
        return contribution;
    }
}
