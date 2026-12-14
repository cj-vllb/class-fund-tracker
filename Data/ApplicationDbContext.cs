using ClassFundTracker.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        // The 10 custom tables. (AspNetUsers comes from IdentityDbContext.)
        public DbSet<Group> Groups => Set<Group>();
        public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
        public DbSet<Semester> Semesters => Set<Semester>();
        public DbSet<Fund> Funds => Set<Fund>();
        public DbSet<Obligation> Obligations => Set<Obligation>();
        public DbSet<FundMember> FundMembers => Set<FundMember>();
        public DbSet<Contribution> Contributions => Set<Contribution>();
        public DbSet<FinancialTransaction> FinancialTransactions => Set<FinancialTransaction>();
        public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();
        public DbSet<Notification> Notifications => Set<Notification>();
        public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            builder.Entity<Group>().ToTable("Groups");

            builder.Entity<Group>()
                .HasIndex(g => g.JoinCode)
                .IsUnique();

            builder.Entity<GroupMember>()
                .HasIndex(m => new { m.GroupId, m.UserId })
                .IsUnique();

            builder.Entity<Obligation>()
                .HasIndex(o => new { o.FundId, o.GroupMemberId })
                .IsUnique();

            builder.Entity<FundMember>()
                .HasIndex(fm => new { fm.FundId, fm.GroupMemberId })
                .IsUnique();

            builder.Entity<FinancialTransaction>()
                .HasOne(t => t.Contribution)
                .WithOne(c => c.FinancialTransaction)
                .HasForeignKey<FinancialTransaction>(t => t.ContributionId);

            builder.Entity<FinancialTransaction>()
                .HasIndex(t => t.ContributionId)
                .IsUnique()
                .HasFilter("[ContributionId] IS NOT NULL");

            // The bell counts and lists one user's notifications, so the index starts with the user.
            builder.Entity<Notification>()
                .HasIndex(n => new { n.UserId, n.IsRead, n.CreatedAt });

            // At most one choice per membership and notification type.
            builder.Entity<NotificationPreference>()
                .HasIndex(p => new { p.GroupMemberId, p.Type })
                .IsUnique();

            builder.Entity<Fund>().Property(f => f.TargetAmount).HasPrecision(18, 2);
            builder.Entity<Fund>().Property(f => f.AmountPerPeriod).HasPrecision(18, 2);
            builder.Entity<Obligation>().Property(o => o.ExpectedAmount).HasPrecision(18, 2);
            builder.Entity<Contribution>().Property(c => c.Amount).HasPrecision(18, 2);
            builder.Entity<FinancialTransaction>().Property(t => t.Amount).HasPrecision(18, 2);

            var ourForeignKeys = builder.Model.GetEntityTypes()
                .Where(e => e.ClrType.Namespace == typeof(Group).Namespace)
                .SelectMany(e => e.GetForeignKeys());

            foreach (var foreignKey in ourForeignKeys)
            {
                foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
            }
        }
    }
}