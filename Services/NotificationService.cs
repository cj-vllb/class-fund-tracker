using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Services
{
    // The values stored in Notification.Type.
    public static class NotificationTypes
    {
        public const string ContributionSubmitted = "ContributionSubmitted";
        public const string ContributionApproved = "ContributionApproved";
        public const string ContributionRejected = "ContributionRejected";
        public const string PaymentRecorded = "PaymentRecorded";
        public const string SubclassCreated = "SubclassCreated";
        public const string SubclassUpdated = "SubclassUpdated";
        public const string MemberJoined = "MemberJoined";
        public const string AddedToGroup = "AddedToGroup";
        public const string PromotedToAdmin = "PromotedToAdmin";
        public const string RemovedAsAdmin = "RemovedAsAdmin";
        public const string MemberLeft = "MemberLeft";
        public const string MemberRemoved = "MemberRemoved";
    }

    // Creates and reads notifications.
    //
    // The Add... methods only ADD rows to the DbContext. They never call SaveChanges, so the
    // notification is saved in the same SaveChanges (and the same database transaction) as the
    // action that caused it: if the action fails or is rolled back, no notification is left behind.
    //
    // Each recipient's own Notification Settings for that group are applied HERE, when the row would be
    // created: a type the recipient turned off is simply not created for them. Every other recipient of
    // the same event is unaffected, notifications that already exist are never touched, and the bell,
    // the dropdown and the Notifications page all stay consistent because there is nothing to hide later.
    public class NotificationService
    {
        private readonly ApplicationDbContext _db;

        public NotificationService(ApplicationDbContext db) => _db = db;

        // One notification for one user, unless they turned this type off for this group.
        public async Task AddForUserAsync(string userId, int groupId, string type, string title, string message, string? linkUrl)
        {
            if (NotificationSettings.ConfigurableTypes.Contains(type))
            {
                var turnedOff = await _db.NotificationPreferences.AnyAsync(p =>
                    p.GroupMember.UserId == userId && p.GroupMember.GroupId == groupId
                    && p.Type == type && !p.IsEnabled);
                if (turnedOff)
                {
                    return;
                }
            }

            Add(userId, groupId, type, title, message, linkUrl);
        }

        private void Add(string userId, int groupId, string type, string title, string message, string? linkUrl)
        {
            _db.Notifications.Add(new Notification
            {
                UserId = userId,
                GroupId = groupId,
                Type = type,
                Title = Truncate(title, 100),
                Message = Truncate(message, 400),
                LinkUrl = linkUrl == null ? null : Truncate(linkUrl, 300),
                CreatedAt = DateTime.UtcNow
            });
        }

        // The group's Owner and Admins (active members only), except exceptUserId (the person who did it).
        public async Task AddForGroupManagersAsync(
            int groupId, string exceptUserId, string type, string title, string message, string? linkUrl)
        {
            var recipients = await WantingType(type)
                .Where(m => m.GroupId == groupId
                            && m.IsActive
                            && (m.Role == GroupRoles.Owner || m.Role == GroupRoles.Admin)
                            && m.UserId != exceptUserId)
                .Select(m => m.UserId)
                .Distinct()
                .ToListAsync();

            foreach (var userId in recipients)
            {
                Add(userId, groupId, type, title, message, linkUrl);
            }
        }

        // The group's Owner only (active), except the users in exceptUserIds.
        public async Task AddForGroupOwnerAsync(
            int groupId, IEnumerable<string> exceptUserIds, string type, string title, string message, string? linkUrl)
        {
            var except = exceptUserIds.ToList();

            var recipients = await WantingType(type)
                .Where(m => m.GroupId == groupId
                            && m.IsActive
                            && m.Role == GroupRoles.Owner
                            && !except.Contains(m.UserId))
                .Select(m => m.UserId)
                .Distinct()
                .ToListAsync();

            foreach (var userId in recipients)
            {
                Add(userId, groupId, type, title, message, linkUrl);
            }
        }

        // Every active member of the group (Owner, Admins and Members), except exceptUserId.
        public async Task AddForGroupMembersAsync(
            int groupId, string exceptUserId, string type, string title, string message, string? linkUrl)
        {
            var recipients = await WantingType(type)
                .Where(m => m.GroupId == groupId && m.IsActive && m.UserId != exceptUserId)
                .Select(m => m.UserId)
                .Distinct()
                .ToListAsync();

            foreach (var userId in recipients)
            {
                Add(userId, groupId, type, title, message, linkUrl);
            }
        }

        // The notifications this user is allowed to see: their own, for groups that are not in
        // Trash and that they are still an active member of.
        public IQueryable<Notification> VisibleTo(string userId) =>
            _db.Notifications.Where(n => n.UserId == userId
                                         && n.Group.DeletedAt == null
                                         && n.Group.Members.Any(m => m.UserId == userId && m.IsActive));

        // Memberships that have NOT turned this notification type off.
        private IQueryable<GroupMember> WantingType(string type)
        {
            var members = _db.GroupMembers.AsNoTracking();
            if (!NotificationSettings.ConfigurableTypes.Contains(type))
            {
                return members;
            }

            return members.Where(m => !_db.NotificationPreferences.Any(p =>
                p.GroupMemberId == m.GroupMemberId && p.Type == type && !p.IsEnabled));
        }

        private static string Truncate(string text, int maxLength) =>
            text.Length <= maxLength ? text : text.Substring(0, maxLength);
    }
}
