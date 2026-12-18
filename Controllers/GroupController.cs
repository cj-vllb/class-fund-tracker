using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// Every action needs a signed-in user. The user comes from ASP.NET Core Identity
// (UserManager), never from the browser.
[Authorize]
public class GroupController : Controller
{
    // The only pages an action may send the user back to (stops open redirects).
    private static readonly string[] ReturnPages = { "Index", "Archived", "Trash" };

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly NotificationService _notifications;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<GroupController> _log;

    public GroupController(
        ApplicationDbContext db, UserManager<ApplicationUser> userManager, NotificationService notifications,
        IWebHostEnvironment env, ILogger<GroupController> log)
    {
        _db = db;
        _userManager = userManager;
        _notifications = notifications;
        _env = env;
        _log = log;
    }

    private string CurrentUserId => _userManager.GetUserId(User)!;

    // =====================================================================
    // LIST PAGES  (GET)
    // =====================================================================

    // GET /Group  -> "My Group"
    [HttpGet]
    public async Task<IActionResult> Index(string? q)
    {
        return View(await BuildListAsync("Index", q));
    }

    // GET /Group/Archived
    [HttpGet]
    public async Task<IActionResult> Archived(string? q)
    {
        return View(await BuildListAsync("Archived", q));
    }

    // GET /Group/Trash
    [HttpGet]
    public async Task<IActionResult> Trash(string? q)
    {
        return View(await BuildListAsync("Trash", q));
    }

    // GET /Group/History
    [HttpGet]
    public async Task<IActionResult> History(string? q, string? status, int? groupId, string? kind)
    {
        var userId = CurrentUserId;

        // The user's OWN activity in every group they are an active member of.
        var myGroupIds = _db.GroupMembers
            .Where(m => m.UserId == userId && m.IsActive)
            .Select(m => m.GroupId);

        var items = await _db.ActivityLogs
            .AsNoTracking()
            .Where(l => myGroupIds.Contains(l.GroupId) && l.UserId == userId)  // only my own activity
            .OrderByDescending(l => l.CreatedAt)
            .Take(100)
            .Select(l => new GroupHistoryItemViewModel
            {
                GroupName = l.Group.Name,
                UserName = l.User.FullName,
                Action = l.Action,
                Details = l.Details,
                CreatedAt = l.CreatedAt
            })
            .ToListAsync();

        // ---- Personal transactions (real contribution records, only this user's own) ----
        var myGroups = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive && m.Group.DeletedAt == null)
            .Select(m => new { m.GroupId, m.Group.Name })
            .OrderBy(g => g.Name)
            .ToListAsync();
        var myGroupList = myGroups.Select(g => g.GroupId).ToList();

        // Payments made toward MY obligations, in groups I am still an active member of.
        var payments = _db.Contributions.AsNoTracking()
            .Where(c => c.Obligation.GroupMember.UserId == userId
                        && myGroupList.Contains(c.Obligation.GroupMember.GroupId))
            .Select(c => new MyTransactionRowViewModel
            {
                Kind = "Payment",
                GroupId = c.Obligation.GroupMember.GroupId,
                GroupName = c.Obligation.GroupMember.Group.Name,
                FundName = c.Obligation.Fund.Name,
                PersonName = null,
                Amount = c.Amount,
                Status = c.Status,
                PaymentDate = c.PaymentDate,
                When = c.CreatedAt
            });

        // Payments I approved or rejected myself as an Admin/Owner.
        var reviews = _db.Contributions.AsNoTracking()
            .Where(c => c.ReviewedById == userId && c.ReviewedAt != null
                        && myGroupList.Contains(c.Obligation.GroupMember.GroupId))
            .Select(c => new MyTransactionRowViewModel
            {
                Kind = "Review",
                GroupId = c.Obligation.GroupMember.GroupId,
                GroupName = c.Obligation.GroupMember.Group.Name,
                FundName = c.Obligation.Fund.Name,
                PersonName = c.Obligation.GroupMember.User.FullName,
                Amount = c.Amount,
                Status = c.Status,
                PaymentDate = c.PaymentDate,
                When = c.ReviewedAt!.Value
            });

        var allowedStatuses = new[] { "Waiting for Approval", "Approved", "Rejected" };
        var term = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        var statusFilter = status != null && allowedStatuses.Contains(status) ? status : null;
        var kindFilter = kind == "Payment" || kind == "Review" ? kind : null;
        var groupFilter = groupId.HasValue && myGroupList.Contains(groupId.Value) ? groupId : null;

        IQueryable<MyTransactionRowViewModel> Narrow(IQueryable<MyTransactionRowViewModel> rows)
        {
            if (statusFilter != null) rows = rows.Where(r => r.Status == statusFilter);
            if (groupFilter != null) rows = rows.Where(r => r.GroupId == groupFilter);
            if (term != null)
                rows = rows.Where(r => r.GroupName.Contains(term) || r.FundName.Contains(term) ||
                                       (r.PersonName != null && r.PersonName.Contains(term)));
            return rows.OrderByDescending(r => r.When).Take(300);
        }

        // Two small queries merged in memory (keeps the SQL simple).
        var transactions = new List<MyTransactionRowViewModel>();
        if (kindFilter != "Review") transactions.AddRange(await Narrow(payments).ToListAsync());
        if (kindFilter != "Payment") transactions.AddRange(await Narrow(reviews).ToListAsync());
        transactions = transactions.OrderByDescending(r => r.When).Take(300).ToList();

        return View(new GroupHistoryViewModel
        {
            Items = items,
            Transactions = transactions,
            GroupChoices = myGroups.Select(g => new KeyValuePair<int, string>(g.GroupId, g.Name)).ToList(),
            Search = term,
            Status = statusFilter,
            GroupId = groupFilter,
            Kind = kindFilter
        });
    }

    // =====================================================================
    // DETAILS  (GET)
    // =====================================================================

    // GET /Group/Details/5
    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var userId = CurrentUserId;

        // The user must be an ACTIVE member of this group. Anything else gets the
        // same 404, so the page never confirms that a group exists.
        var membership = await _db.GroupMembers
            .AsNoTracking()
            .Include(m => m.Group).ThenInclude(g => g.Owner)
            .FirstOrDefaultAsync(m => m.GroupId == id && m.UserId == userId && m.IsActive);

        if (membership == null)
        {
            return NotFound();
        }

        var group = membership.Group;

        // A group in Trash can only be opened by its owner.
        if (group.DeletedAt != null && membership.Role != GroupRoles.Owner)
        {
            return NotFound();
        }

        var members = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == id && m.IsActive)
            .OrderBy(m => m.Role == GroupRoles.Owner ? 0 : (m.Role == GroupRoles.Admin ? 1 : 2))
            .ThenBy(m => m.User.FullName)
            .Select(m => new GroupMemberViewModel
            {
                FullName = m.User.FullName,
                Role = m.Role,
                JoinedAt = m.JoinedAt
            })
            .ToListAsync();

        var canSeeJoinCode = membership.Role == GroupRoles.Owner || membership.Role == GroupRoles.Admin;

        var model = new GroupDetailsViewModel
        {
            GroupId = group.GroupId,
            Name = group.Name,
            Description = group.Description,
            Category = group.Category,
            OwnerName = group.Owner.FullName,
            CreatedAt = group.CreatedAt,
            IsInTrash = group.DeletedAt != null,
            CurrentUserRole = membership.Role,
            JoinCode = canSeeJoinCode ? group.JoinCode : null,
            Members = members
        };

        return View(model);
    }

    // =====================================================================
    // CREATE GROUP  (POST)
    // =====================================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(CreateGroupViewModel model)
    {
        var name = (model.Name ?? string.Empty).Trim();
        var description = (model.Description ?? string.Empty).Trim();
        var category = string.IsNullOrWhiteSpace(model.Category) ? null : model.Category.Trim();

        if (name.Length == 0)
        {
            ModelState.AddModelError(nameof(model.Name), "Enter a group name.");
        }

        // Never trust the dropdown value: it must be one of the allowed categories.
        if (category != null && !GroupCategories.All.Contains(category))
        {
            ModelState.AddModelError(nameof(model.Category), "Choose one of the listed categories.");
        }

        if (!ModelState.IsValid)
        {
            return await ReshowListAsync("create", model, null);
        }

        var userId = CurrentUserId;

        // A join code collision is very unlikely, but the database has a unique index,
        // so if two requests ever pick the same code we simply try again.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var now = DateTime.UtcNow;

            var group = new Group
            {
                Name = name,
                Description = description,
                Category = category,
                JoinCode = await GenerateUniqueJoinCodeAsync(),
                OwnerId = userId,
                CreatedAt = now
            };

            // The creator becomes the Owner automatically.
            group.Members.Add(new GroupMember
            {
                UserId = userId,
                Role = GroupRoles.Owner,
                JoinedAt = now,
                IsActive = true
            });

            group.ActivityLogs.Add(new ActivityLog
            {
                UserId = userId,
                Action = "Created",
                EntityType = "Group",
                Details = $"Created the group \"{name}\".",
                CreatedAt = now
            });

            _db.Groups.Add(group);

            try
            {
                // One SaveChanges = one database transaction: the group, its owner
                // membership and the history entry are saved together or not at all.
                await _db.SaveChangesAsync();

                TempData["Success"] = $"\"{name}\" was created. Share its join code with your members.";
                return RedirectToAction("Index", "Dashboard", new { id = group.GroupId });
            }
            catch (DbUpdateException)
            {
                _db.ChangeTracker.Clear();
            }
        }

        ModelState.AddModelError(string.Empty, "We couldn't create the group. Please try again.");
        return await ReshowListAsync("create", model, null);
    }

    // =====================================================================
    // JOIN GROUP  (POST)
    // =====================================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Join(JoinGroupViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return await ReshowListAsync("join", null, model);
        }

        var userId = CurrentUserId;
        var code = model.JoinCode.Trim().ToUpperInvariant();

        // Same message for "no such code" and "group is in Trash", so nothing
        // private is revealed about groups the user does not belong to.
        var group = await _db.Groups
            .FirstOrDefaultAsync(g => g.JoinCode == code && g.DeletedAt == null);

        if (group == null)
        {
            ModelState.AddModelError(nameof(model.JoinCode), "That code isn't valid. Check it and try again.");
            return await ReshowListAsync("join", null, model);
        }

        var membership = await _db.GroupMembers
            .FirstOrDefaultAsync(m => m.GroupId == group.GroupId && m.UserId == userId);

        if (membership != null && membership.IsActive)
        {
            ModelState.AddModelError(nameof(model.JoinCode), "You are already a member of this group.");
            return await ReshowListAsync("join", null, model);
        }

        // Removed by the group's Owner or an Admin (DashboardController.RemoveMember) and the code has not been
        // changed since: the code they knew doesn't let them back in. A new code (DashboardController.RegenerateJoinCode)
        // clears RemovedAt for the group, so the new code works for them. Checked by the signed-in user's id, so only
        // this group is affected. People who left on their own have no RemovedAt and can rejoin as before.
        if (membership?.RemovedAt != null)
        {
            ModelState.AddModelError(nameof(model.JoinCode),
                "You were removed from this group by its owner or an admin, so you can't rejoin it with this join code. " +
                "If you should be let back in, ask the group's owner or an admin for a new code.");
            return await ReshowListAsync("join", null, model);
        }

        var now = DateTime.UtcNow;

        if (membership != null)
        {
            // Former member: reactivate the SAME row. (GroupId, UserId) is unique, so a
            // second row would fail, and this keeps old obligations linked to the member.
            membership.IsActive = true;
            membership.IsArchived = false;
            membership.Role = GroupRoles.Member;
            membership.JoinedAt = now;
        }
        else
        {
            _db.GroupMembers.Add(new GroupMember
            {
                GroupId = group.GroupId,
                UserId = userId,
                Role = GroupRoles.Member,
                JoinedAt = now,
                IsActive = true
            });
        }

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = group.GroupId,
            UserId = userId,
            Action = "Joined",
            EntityType = "Group",
            EntityId = group.GroupId,
            Details = "Joined the group with its join code.",
            CreatedAt = now
        });

        // Saved by the same SaveChanges as the membership, so they exist only if the join worked.
        // The group's Owner and Admins learn about the new member; the new member gets a confirmation.
        var joinerName = (await _userManager.GetUserAsync(User))?.FullName ?? "A new member";
        await _notifications.AddForGroupManagersAsync(
            group.GroupId, userId, NotificationTypes.MemberJoined,
            "New member joined",
            $"{joinerName} joined \"{group.Name}\".",
            Url.Action("People", "Dashboard", new { id = group.GroupId }));
        await _notifications.AddForUserAsync(
            userId, group.GroupId, NotificationTypes.AddedToGroup,
            "Added to group",
            $"You joined \"{group.Name}\" as a member.",
            Url.Action("Index", "Dashboard", new { id = group.GroupId }));

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            ModelState.AddModelError(nameof(model.JoinCode), "We couldn't join the group. Please try again.");
            return await ReshowListAsync("join", null, model);
        }

        TempData["Success"] = $"You joined \"{group.Name}\".";
        return RedirectToAction("Index", "Dashboard", new { id = group.GroupId });
    }

    // =====================================================================
    // ARCHIVE / UNARCHIVE  (POST, per user)
    // =====================================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Archive(int id, string? from)
    {
        var membership = await GetActiveMembershipAsync(id);
        if (membership == null || membership.Group.DeletedAt != null)
        {
            return NotFound();
        }

        membership.IsArchived = true;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"\"{membership.Group.Name}\" was moved to Archived.";
        return RedirectToList(from);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unarchive(int id, string? from)
    {
        var membership = await GetActiveMembershipAsync(id);
        if (membership == null || membership.Group.DeletedAt != null)
        {
            return NotFound();
        }

        membership.IsArchived = false;
        await _db.SaveChangesAsync();

        TempData["Success"] = $"\"{membership.Group.Name}\" was moved back to My Group.";
        return RedirectToList(from);
    }

    // =====================================================================
    // LEAVE GROUP  (POST /Group/Leave/{id})
    // The signed-in user leaves THEIR OWN membership (the id is the group, the user comes from the login,
    // never from the form). Nothing is deleted: the membership is switched off, so contributions, payment
    // records and transactions stay in the group's history. The Owner can't leave while they own the group,
    // and nobody can leave if that would leave the group without an Owner/Admin.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Leave(int id)
    {
        var membership = await GetActiveMembershipAsync(id);
        if (membership == null || membership.Group.DeletedAt != null)
        {
            return NotFound();
        }

        if (membership.Role == GroupRoles.Owner)
        {
            TempData["Error"] = "You own this group, so you can't leave it. Delete the group instead.";
            return RedirectToAction(nameof(Index));
        }

        if (!await GroupMembershipRules.HasOtherManagerAsync(_db, id, new[] { membership.GroupMemberId }))
        {
            TempData["Error"] = "You can't leave because nobody else could manage this group.";
            return RedirectToAction(nameof(Index));
        }

        var userId = CurrentUserId;
        var leaverName = (await _userManager.GetUserAsync(User))?.FullName ?? "A member";
        var groupName = membership.Group.Name;
        var now = DateTime.UtcNow;

        membership.IsActive = false;
        membership.IsArchived = false;
        membership.Role = GroupRoles.Member;

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = id,
            UserId = userId,
            Action = "Left",
            EntityType = "Member",
            EntityId = membership.GroupMemberId,
            Details = $"{leaverName} left the group.",
            CreatedAt = now
        });

        await _notifications.AddForGroupManagersAsync(
            id, userId, NotificationTypes.MemberLeft,
            "A member left",
            $"{leaverName} left \"{groupName}\".",
            Url.Action("People", "Dashboard", new { id }));

        await _db.SaveChangesAsync();

        TempData["Success"] = $"You left \"{groupName}\".";
        return RedirectToAction(nameof(Index));
    }

    // =====================================================================
    // DELETE (to Trash) / RESTORE / DELETE PERMANENTLY  (POST, Owner only)
    // =====================================================================

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? from)
    {
        var membership = await GetActiveMembershipAsync(id);
        if (membership == null || membership.Group.DeletedAt != null)
        {
            return NotFound();
        }

        if (membership.Role != GroupRoles.Owner)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // Soft delete: nothing is removed, so financial history stays intact.
        membership.Group.DeletedAt = DateTime.UtcNow;

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = id,
            UserId = membership.UserId,
            Action = "Deleted",
            EntityType = "Group",
            EntityId = id,
            Details = "Moved the group to Trash.",
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();

        TempData["Success"] = $"\"{membership.Group.Name}\" was moved to Trash.";
        return RedirectToList(from);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Restore(int id)
    {
        var membership = await GetActiveMembershipAsync(id);
        if (membership == null || membership.Group.DeletedAt == null)
        {
            return NotFound();
        }

        if (membership.Role != GroupRoles.Owner)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // 30-day rule (server side): after the retention period a group with no financial records is
        // eligible for permanent deletion (TrashCleanupService) and can no longer be restored.
        // A group that holds financial records is never purged, so it stays restorable.
        if (TrashPolicy.IsExpired(membership.Group.DeletedAt.Value))
        {
            var holdsRecords =
                await _db.Semesters.AnyAsync(s => s.GroupId == id) ||
                await _db.Funds.AnyAsync(f => f.GroupId == id) ||
                await _db.FinancialTransactions.AnyAsync(t => t.GroupId == id) ||
                await _db.Obligations.AnyAsync(o => o.GroupMember.GroupId == id);

            if (!holdsRecords)
            {
                TempData["Error"] = $"\"{membership.Group.Name}\" has been in Trash for more than {TrashPolicy.RetentionDays} days " +
                                    "and can no longer be restored. It will be deleted permanently.";
                return RedirectToAction(nameof(Trash));
            }
        }

        membership.Group.DeletedAt = null;

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = id,
            UserId = membership.UserId,
            Action = "Restored",
            EntityType = "Group",
            EntityId = id,
            Details = "Restored the group from Trash.",
            CreatedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();

        TempData["Success"] = $"\"{membership.Group.Name}\" was restored.";
        return RedirectToAction(nameof(Trash));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePermanently(int id)
    {
        var membership = await GetActiveMembershipAsync(id);
        if (membership == null || membership.Group.DeletedAt == null)
        {
            return NotFound();
        }

        if (membership.Role != GroupRoles.Owner)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // The owner's explicit choice: the group AND all of its records (financial ones included) are erased,
        // in one transaction (see GroupPurge). The Trash page warns about this before the form is sent.
        // The automatic 30-day cleanup (TrashCleanupService) still never erases groups with financial records.
        var groupName = membership.Group.Name;

        GroupPurge.Result? result;
        try
        {
            result = await GroupPurge.DeleteGroupAndRecordsAsync(_db, id);
        }
        catch (Exception ex) when (ex is DbUpdateException or System.Data.Common.DbException)
        {
            // The transaction was rolled back: nothing was removed.
            _log.LogError(ex, "Permanent deletion of group {GroupId} failed and was rolled back.", id);
            TempData["Error"] = "We couldn't delete the group, so nothing was removed. Please try again.";
            return RedirectToAction(nameof(Trash));
        }

        if (result == null)
        {
            // Restored (or already deleted) by another request in the meantime.
            TempData["Error"] = $"\"{groupName}\" is no longer in Trash, so it was not deleted.";
            return RedirectToAction(nameof(Trash));
        }

        GroupPurge.DeleteProofFiles(_env.ContentRootPath, result.ProofFiles, _log);

        _log.LogInformation(
            "Group {GroupId} was deleted permanently with {Funds} subclass(es), {Contributions} contribution(s) and {Transactions} transaction(s).",
            id, result.Funds, result.Contributions, result.Transactions);

        TempData["Success"] = $"\"{groupName}\" and all of its records were deleted permanently.";
        return RedirectToAction(nameof(Trash));
    }

    // =====================================================================
    // HELPERS
    // =====================================================================

    // The signed-in user's ACTIVE membership of a group (tracked, with the Group loaded).
    // Returns null when the group doesn't exist or the user is not an active member.
    private Task<GroupMember?> GetActiveMembershipAsync(int groupId)
    {
        var userId = CurrentUserId;

        return _db.GroupMembers
            .Include(m => m.Group)
            .FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId && m.IsActive);
    }

    private async Task<GroupListViewModel> BuildListAsync(string mode, string? search)
    {
        var userId = CurrentUserId;
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        // Only groups where THIS user is an active member are ever queried.
        var query = _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive);

        switch (mode)
        {
            case "Archived":
                query = query.Where(m => m.IsArchived && m.Group.DeletedAt == null);
                break;
            case "Trash":
                // Only owners see (and manage) their deleted groups.
                query = query.Where(m => m.Group.DeletedAt != null && m.Role == GroupRoles.Owner);
                break;
            default:
                query = query.Where(m => !m.IsArchived && m.Group.DeletedAt == null);
                break;
        }

        if (term != null)
        {
            query = query.Where(m => m.Group.Name.Contains(term));
        }

        var ordered = mode == "Trash"
            ? query.OrderByDescending(m => m.Group.DeletedAt)
            : query.OrderBy(m => m.Group.Name);

        var cards = await ordered
            .Select(m => new GroupCardViewModel
            {
                GroupId = m.GroupId,
                Name = m.Group.Name,
                OwnerName = m.Group.Owner.FullName,
                OwnerImagePath = m.Group.Owner.ProfileImagePath,
                DeletedAt = m.Group.DeletedAt,
                HasFinancialRecords =
                    _db.Semesters.Any(s => s.GroupId == m.GroupId) ||
                    _db.Funds.Any(f => f.GroupId == m.GroupId) ||
                    _db.FinancialTransactions.Any(t => t.GroupId == m.GroupId),
                Role = m.Role
            })
            .ToListAsync();

        var model = new GroupListViewModel
        {
            Mode = mode,
            Search = term,
            Groups = cards,
            PageTitle = mode switch
            {
                "Archived" => "Archived",
                "Trash" => "Trash",
                _ => "My Group"
            }
        };

        if (term != null)
        {
            model.EmptyTitle = "No Group Found";
            model.EmptyMessage = $"Nothing matches \"{term}\". Try a different name.";
        }
        else if (mode == "Archived")
        {
            model.EmptyTitle = "Archived is Empty";
        }
        else if (mode == "Trash")
        {
            model.EmptyTitle = "Trash is Empty";
        }
        else
        {
            model.EmptyTitle = "No Group Found";
            model.EmptyMessage = "This is where you can find all your groups.\n" +
                                 "Add one by clicking Create Group, or join one by clicking Join Group.";
        }

        return model;
    }

    // When a modal form fails validation we show "My Group" again with the modal open,
    // keeping what the user typed and the validation messages.
    private async Task<IActionResult> ReshowListAsync(string modal, CreateGroupViewModel? create, JoinGroupViewModel? join)
    {
        ViewData["OpenModal"] = modal;
        if (create != null) ViewData["CreateForm"] = create;
        if (join != null) ViewData["JoinForm"] = join;

        return View("Index", await BuildListAsync("Index", null));
    }

    private IActionResult RedirectToList(string? from)
    {
        var page = from != null && ReturnPages.Contains(from) ? from : "Index";
        return RedirectToAction(page);
    }

    // Random (not sequential) code that does not exist yet. Shared with DashboardController.RegenerateJoinCode.
    private Task<string> GenerateUniqueJoinCodeAsync() => JoinCodeGenerator.GenerateUniqueAsync(_db);
}
