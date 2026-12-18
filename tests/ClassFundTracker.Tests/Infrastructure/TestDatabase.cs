using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Infrastructure;

// One private, throw-away database per test: SQLite in memory, living only as long as this object's open
// connection. The connection string is fixed here and never read from configuration, so a test can't reach
// the development or production database (no appsettings, no DefaultConnection, no file, no server).
// The schema comes from the real ApplicationDbContext model (unique indexes, Restrict foreign keys, precision).
//
// The Add... methods seed data the way the app stores it. Each saves in its own short-lived context, so the
// controller under test and the assertions read only what is really in the database.
public sealed class TestDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    private int _joinCodeCounter;

    public TestDatabase()
    {
        // Foreign Keys=True: SQLite enforces them only when asked, and the tests rely on them like SQL Server does.
        _connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        _connection.Open();

        using var db = CreateContext();
        db.Database.EnsureCreated();   // this in-memory database only; the app's databases are never touched
    }

    public ApplicationDbContext CreateContext() =>
        new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connection)
            .Options);

    public void Dispose() => _connection.Dispose();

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
    public Group AddGroup(ApplicationUser owner, string name = "BSIT 2-A", bool inTrash = false)
    {
        var group = new Group
        {
            Name = name,
            JoinCode = $"TEST{++_joinCodeCounter:D4}",
            OwnerId = owner.Id,
            DeletedAt = inTrash ? DateTime.UtcNow : null
        };

        using var db = CreateContext();
        db.Groups.Add(group);
        db.SaveChanges();

        db.GroupMembers.Add(new GroupMember { GroupId = group.GroupId, UserId = owner.Id, Role = GroupRoles.Owner });
        db.SaveChanges();
        return group;
    }

    public GroupMember AddMember(Group group, ApplicationUser user, string role = GroupRoles.Member, bool isActive = true)
    {
        var member = new GroupMember { GroupId = group.GroupId, UserId = user.Id, Role = role, IsActive = isActive };

        using var db = CreateContext();
        db.GroupMembers.Add(member);
        db.SaveChanges();
        return member;
    }

    public GroupMember OwnerMembership(Group group)
    {
        using var db = CreateContext();
        return db.GroupMembers.AsNoTracking().Single(m => m.GroupId == group.GroupId && m.UserId == group.OwnerId);
    }

    // A Subclass (Fund) with an amount per member. involvedMembers: the "Select Members" choice
    // (null = no FundMember rows = every active member is involved).
    public Fund AddSubclass(Group group, decimal? amountPerMember = 500m, string status = "Active",
        IEnumerable<GroupMember>? involvedMembers = null)
    {
        var fund = new Fund
        {
            GroupId = group.GroupId,
            Name = "Class T-shirt",
            ContributionType = SubclassFrequency.OneTime,
            AmountPerPeriod = amountPerMember,
            Status = status,
            CreatedById = group.OwnerId
        };

        using var db = CreateContext();
        db.Funds.Add(fund);
        db.SaveChanges();

        foreach (var member in involvedMembers ?? Enumerable.Empty<GroupMember>())
        {
            db.FundMembers.Add(new FundMember { FundId = fund.FundId, GroupMemberId = member.GroupMemberId });
        }

        db.SaveChanges();
        return fund;
    }

    // A payment as the app stores it: the member's Obligation (created on first payment, expected = the
    // Subclass amount unless given), the Contribution, and for an Approved one its Income ledger row.
    public Contribution AddContribution(Fund fund, GroupMember member, decimal amount, string status,
        decimal? expectedAmount = null)
    {
        using var db = CreateContext();

        var obligation = db.Obligations.FirstOrDefault(o => o.FundId == fund.FundId && o.GroupMemberId == member.GroupMemberId);
        if (obligation == null)
        {
            obligation = new Obligation
            {
                FundId = fund.FundId,
                GroupMemberId = member.GroupMemberId,
                ExpectedAmount = expectedAmount ?? fund.AmountPerPeriod ?? 0m
            };
            db.Obligations.Add(obligation);
        }

        var contribution = new Contribution
        {
            Obligation = obligation,
            Amount = amount,
            PaymentDate = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3),
            Status = status,
            SubmittedById = member.UserId
        };
        db.Contributions.Add(contribution);
        db.SaveChanges();

        if (status == "Approved")
        {
            db.FinancialTransactions.Add(new FinancialTransaction
            {
                GroupId = fund.GroupId,
                FundId = fund.FundId,
                ContributionId = contribution.ContributionId,
                Type = "Income",
                Amount = amount,
                Description = "Seeded approved contribution",
                TransactionDate = contribution.PaymentDate,
                RecordedById = fund.CreatedById
            });
            db.SaveChanges();
        }

        return contribution;
    }
}
