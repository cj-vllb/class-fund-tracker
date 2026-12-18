using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;

namespace ClassFundTracker.Tests.Unit;

// TC03 Group Membership Authorization.
// GroupMembershipRules.CanRemove is the single rule behind "remove member" and "manage administrators":
// the Owner can never be removed, Admins only by the Owner, Members by the Owner or an Admin, and nobody
// removes themselves (they use Leave). Roles are compared exactly; any other value grants nothing.
[TestFixture]
public class GroupMembershipRulesTests
{
    private const string Owner = GroupRoles.Owner;
    private const string Admin = GroupRoles.Admin;
    private const string Member = GroupRoles.Member;

    [Test]
    public void TC03_GroupMembershipAuthorization()
    {
        // Arrange
        // Every actor role against every target role (two different people).
        var matrix = new (string Actor, string Target, bool Allowed)[]
        {
            (Owner, Owner, false),
            (Owner, Admin, true),
            (Owner, Member, true),
            (Admin, Owner, false),
            (Admin, Admin, false),
            (Admin, Member, true),
            (Member, Owner, false),
            (Member, Admin, false),
            (Member, Member, false),
        };
        var roles = new[] { Owner, Admin, Member };
        var unknownRoles = new[] { "owner", "ADMIN", "", "Moderator" };

        // Act
        var matrixResults = matrix.Select(c => GroupMembershipRules.CanRemove(c.Actor, c.Target, isSamePerson: false)).ToList();
        var selfResults = roles.Select(r => GroupMembershipRules.CanRemove(r, r, isSamePerson: true)).ToList();
        var unknownResults = unknownRoles.Select(r => GroupMembershipRules.CanRemove(r, Member, isSamePerson: false)).ToList();

        // Assert
        Assert.Multiple(() =>
        {
            for (var i = 0; i < matrix.Length; i++)
            {
                Assert.That(matrixResults[i], Is.EqualTo(matrix[i].Allowed),
                    $"Step 1 role matrix: {matrix[i].Actor} removing {matrix[i].Target}");
            }

            for (var i = 0; i < roles.Length; i++)
            {
                Assert.That(selfResults[i], Is.False, $"Step 2 self-removal: {roles[i]} removing themselves");
            }

            for (var i = 0; i < unknownRoles.Length; i++)
            {
                Assert.That(unknownResults[i], Is.False,
                    $"Step 3 unknown roles: \"{unknownRoles[i]}\" (unknown or differently cased) grants nothing");
            }
        });
    }
}
