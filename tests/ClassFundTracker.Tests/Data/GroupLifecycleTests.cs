using System.Text.RegularExpressions;
using ClassFundTracker.Models;
using Group = ClassFundTracker.Models.Group;
using ClassFundTracker.Services;
using ClassFundTracker.Tests.Infrastructure;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Tests.Data;

// TC12 Group Creation and Joining.
// GroupController.Create makes the creator the group's active Owner with a random 8-character join code (no
// 0/O/1/I/L). GroupController.Join adds a Member by code; a former member's row is reactivated (never duplicated)
// and a wrong code and a trashed group's code get the same answer, so nothing private is revealed.
[TestFixture]
public class GroupLifecycleTests
{
    private const string InvalidCodeMessage = "That code isn't valid. Check it and try again.";
    private static readonly Regex JoinCodeFormat = new("^[ABCDEFGHJKMNPQRSTUVWXYZ23456789]{8}$");

    private TestDatabase _db = null!;

    [SetUp]
    public void SetUp() => _db = new TestDatabase();

    [TearDown]
    public void TearDown() => _db.Dispose();

    // The model-level errors of one field, as the re-shown form would display them.
    private static IEnumerable<string> ErrorsOf(Controller controller, string field) =>
        controller.ModelState.TryGetValue(field, out var entry) ? entry.Errors.Select(e => e.ErrorMessage) : Enumerable.Empty<string>();

    [Test]
    public async Task TC12_GroupCreationAndJoining()
    {
        // Arrange
        var creator = _db.AddUser("Olivia Owner");
        var joinerUser = _db.AddUser("Mark Joiner");

        // ---------- Step 1: creating groups makes the creator the Owner, with a valid, unique join code ----------
        // Step 1 - Act
        var firstResult = await TestControllers.Group(_db, creator).Create(new CreateGroupViewModel
        {
            Name = "  BSIT 3-C  ", Description = "Class fund", Category = "Class"
        });
        var secondResult = await TestControllers.Group(_db, creator).Create(new CreateGroupViewModel
        {
            Name = "Robotics Club", Category = "Student Organization"
        });

        // Step 1 - Assert
        Assert.That(firstResult, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): first group created");
        Assert.That(secondResult, Is.InstanceOf<RedirectToActionResult>(), "Step 1 (precondition): second group created");
        var groupId = (int)((RedirectToActionResult)firstResult).RouteValues!["id"]!;

        Group group;
        using (var db = _db.CreateContext())
        {
            group = await db.Groups.AsNoTracking().SingleAsync(g => g.GroupId == groupId);
            var codes = await db.Groups.Select(g => g.JoinCode).ToListAsync();
            var members = await db.GroupMembers.Where(m => m.GroupId == groupId).ToListAsync();

            Assert.Multiple(() =>
            {
                Assert.That(((RedirectToActionResult)firstResult).ControllerName, Is.EqualTo("Dashboard"), "Step 1: opens the new group's dashboard");
                Assert.That(group.Name, Is.EqualTo("BSIT 3-C"), "Step 1: name is trimmed");
                Assert.That(group.OwnerId, Is.EqualTo(creator.Id), "Step 1: creator is the group owner");
                Assert.That(group.DeletedAt, Is.Null, "Step 1: not in Trash");
                Assert.That(group.JoinCode, Does.Match(JoinCodeFormat), "Step 1: join code has 8 characters without 0/O/1/I/L");
                Assert.That(codes, Is.Unique, "Step 1: each group gets a different join code");
                Assert.That(members, Has.Count.EqualTo(1), "Step 1: one membership");
                Assert.That(members[0].UserId, Is.EqualTo(creator.Id), "Step 1: membership belongs to the creator");
                Assert.That(members[0].Role, Is.EqualTo(GroupRoles.Owner), "Step 1: creator has the Owner role");
                Assert.That(members[0].IsActive, Is.True, "Step 1: owner membership is active");
                Assert.That(db.ActivityLogs.Count(l => l.GroupId == groupId && l.Action == "Created"), Is.EqualTo(1), "Step 1: Created log");
            });
        }

        // ---------- Step 2: an empty name or an unlisted category is refused ----------
        // Step 2 - Act
        var noName = TestControllers.Group(_db, creator);
        var noNameResult = await noName.Create(new CreateGroupViewModel { Name = "   " });
        var badCategory = TestControllers.Group(_db, creator);
        var badCategoryResult = await badCategory.Create(new CreateGroupViewModel { Name = "Choir", Category = "Gaming" });

        // Step 2 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(noNameResult, Is.InstanceOf<ViewResult>(), "Step 2: empty name shows the form again");
                Assert.That(ErrorsOf(noName, nameof(CreateGroupViewModel.Name)), Does.Contain("Enter a group name."), "Step 2: name error");
                Assert.That(badCategoryResult, Is.InstanceOf<ViewResult>(), "Step 2: unlisted category shows the form again");
                Assert.That(ErrorsOf(badCategory, nameof(CreateGroupViewModel.Category)), Does.Contain("Choose one of the listed categories."), "Step 2: category error");
                Assert.That(db.Groups.Count(), Is.EqualTo(2), "Step 2: no group saved");
            });
        }

        // ---------- Step 3: joining by code (any case, surrounding spaces) adds a Member and notifies ----------
        // Step 3 - Act
        var joinResult = await TestControllers.Group(_db, joinerUser).Join(new JoinGroupViewModel
        {
            JoinCode = "  " + group.JoinCode.ToLowerInvariant() + " "
        });

        // Step 3 - Assert
        using (var db = _db.CreateContext())
        {
            var joined = await db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == joinerUser.Id).ToListAsync();
            var notifications = (await db.Notifications.Where(n => n.GroupId == groupId).ToListAsync())
                .Select(n => $"{n.UserId}|{n.Type}").ToList();

            Assert.Multiple(() =>
            {
                Assert.That(joinResult, Is.InstanceOf<RedirectToActionResult>(), "Step 3: joined");
                Assert.That(joined, Has.Count.EqualTo(1), "Step 3: one membership");
                Assert.That(joined.SingleOrDefault()?.Role, Is.EqualTo(GroupRoles.Member), "Step 3: joins as Member");
                Assert.That(joined.SingleOrDefault()?.IsActive, Is.True, "Step 3: membership active");
                Assert.That(db.ActivityLogs.Count(l => l.GroupId == groupId && l.Action == "Joined" && l.UserId == joinerUser.Id), Is.EqualTo(1), "Step 3: Joined log");
                Assert.That(notifications, Does.Contain($"{creator.Id}|{NotificationTypes.MemberJoined}"),
                    "Step 3: the Owner is told a member joined");
                Assert.That(notifications, Does.Contain($"{joinerUser.Id}|{NotificationTypes.AddedToGroup}"),
                    "Step 3: the new member gets a confirmation");
            });
        }

        // ---------- Step 4: joining again while already a member is refused, with no second row ----------
        // Step 4 - Act
        var again = TestControllers.Group(_db, joinerUser);
        var againResult = await again.Join(new JoinGroupViewModel { JoinCode = group.JoinCode });

        // Step 4 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(againResult, Is.InstanceOf<ViewResult>(), "Step 4: refused");
                Assert.That(ErrorsOf(again, nameof(JoinGroupViewModel.JoinCode)), Does.Contain("You are already a member of this group."), "Step 4: message");
                Assert.That(db.GroupMembers.Count(m => m.GroupId == groupId && m.UserId == joinerUser.Id), Is.EqualTo(1), "Step 4: no duplicate membership");
            });
        }

        // ---------- Step 5: a wrong code and a trashed group's code get the same answer ----------
        // Step 5 - Arrange
        var trashed = _db.AddGroup(_db.AddUser("Tina Trashed"), "Old Section", inTrash: true);

        // Step 5 - Act
        var wrong = TestControllers.Group(_db, joinerUser);
        var wrongResult = await wrong.Join(new JoinGroupViewModel { JoinCode = "ZZZZZZZZ" });
        var toTrash = TestControllers.Group(_db, joinerUser);
        var toTrashResult = await toTrash.Join(new JoinGroupViewModel { JoinCode = trashed.JoinCode });

        // Step 5 - Assert
        using (var db = _db.CreateContext())
        {
            Assert.Multiple(() =>
            {
                Assert.That(wrongResult, Is.InstanceOf<ViewResult>(), "Step 5: wrong code refused");
                Assert.That(toTrashResult, Is.InstanceOf<ViewResult>(), "Step 5: trashed group's code refused");
                Assert.That(ErrorsOf(wrong, nameof(JoinGroupViewModel.JoinCode)), Is.EqualTo(new[] { InvalidCodeMessage }), "Step 5: wrong code message");
                Assert.That(ErrorsOf(toTrash, nameof(JoinGroupViewModel.JoinCode)), Is.EqualTo(new[] { InvalidCodeMessage }), "Step 5: same message for a trashed group");
                Assert.That(db.GroupMembers.Count(m => m.GroupId == trashed.GroupId && m.UserId == joinerUser.Id), Is.Zero, "Step 5: not added to the trashed group");
            });
        }

        // ---------- Step 6: a former Admin who rejoins gets the SAME row back, as a Member ----------
        // Step 6 - Arrange
        var formerUser = _db.AddUser("Fiona Former");
        var formerRow = _db.AddMember(group, formerUser, GroupRoles.Admin, isActive: false);
        using (var setup = _db.CreateContext())
        {
            await setup.GroupMembers.Where(m => m.GroupMemberId == formerRow.GroupMemberId)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.IsArchived, true));
        }

        // Step 6 - Act
        var rejoin = await TestControllers.Group(_db, formerUser).Join(new JoinGroupViewModel { JoinCode = group.JoinCode });

        // Step 6 - Assert
        using (var db = _db.CreateContext())
        {
            var rows = await db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == formerUser.Id).ToListAsync();
            Assert.Multiple(() =>
            {
                Assert.That(rejoin, Is.InstanceOf<RedirectToActionResult>(), "Step 6: rejoined");
                Assert.That(rows, Has.Count.EqualTo(1), "Step 6: still one row, never duplicated");
                Assert.That(rows.SingleOrDefault()?.GroupMemberId, Is.EqualTo(formerRow.GroupMemberId), "Step 6: the same row is reactivated");
                Assert.That(rows.SingleOrDefault()?.IsActive, Is.True, "Step 6: active again");
                Assert.That(rows.SingleOrDefault()?.Role, Is.EqualTo(GroupRoles.Member), "Step 6: comes back as Member, not Admin");
                Assert.That(rows.SingleOrDefault()?.IsArchived, Is.False, "Step 6: no longer archived");
            });
        }
    }
}
