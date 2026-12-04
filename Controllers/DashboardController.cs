using System.Globalization;
using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// Subclass dashboards. A "Subclass" is the existing Fund entity; only the label changes.
// Group membership and roles come from the existing GroupMember table (Group Management).
[Authorize]
public class DashboardController : Controller
{
    // Values stored in Contribution.Status (see Models/Contribution.cs).
    private const string ApprovedStatus = "Approved";
    private const string WaitingStatus = "Waiting for Approval";

    // Proof images: at most 5 MB each. The request limit leaves room for the other form fields.
    private const long MaxProofBytes = 5L * 1024 * 1024;
    private const long MaxRequestBytes = 6L * 1024 * 1024;

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IWebHostEnvironment _env;

    public DashboardController(ApplicationDbContext db, UserManager<ApplicationUser> userManager, IWebHostEnvironment env)
    {
        _db = db;
        _userManager = userManager;
        _env = env;
    }

    private string CurrentUserId => _userManager.GetUserId(User)!;

    // =====================================================================
    // DASHBOARD  (GET /Dashboard/Index/{groupId})
    // Owners and Admins get the Admin Dashboard, Members get the Member Dashboard.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> Index(int id, string? q, string? sort)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var model = await BuildDashboardAsync(membership, q, sort);
        return View(model.IsAdmin ? "Admin" : "Member", model);
    }

    // =====================================================================
    // SUBCLASS DETAILS  (GET /Dashboard/Subclass/{fundId})
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> Subclass(int id)
    {
        // Find which group the Subclass belongs to, then check THIS user is in that group.
        var groupId = await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == id)
            .Select(f => (int?)f.GroupId)
            .FirstOrDefaultAsync();

        if (groupId == null)
        {
            return NotFound();
        }

        var membership = await GetMembershipAsync(groupId.Value);
        if (membership == null)
        {
            // Same 404 as "does not exist", so other groups' Subclasses are never confirmed.
            return NotFound();
        }

        return View(await BuildSubclassAsync(membership, id));
    }

    // =====================================================================
    // PEOPLE  (GET /Dashboard/People/{groupId})
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> People(int id)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var admin = IsAdmin(membership);
        var people = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == id && m.IsActive)
            .Select(m => new PersonRowViewModel
            {
                Name = m.User.FullName,
                Email = m.User.Email,
                Role = m.Role,
                JoinedAt = m.JoinedAt
            })
            .ToListAsync();

        var model = new PeopleViewModel
        {
            GroupId = id,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            IsAdmin = admin,
            JoinCode = admin ? membership.Group.JoinCode : null,
            TotalFunds = await GetGroupTotalAsync(id),
            People = people
                .OrderBy(p => p.Role == GroupRoles.Owner ? 0 : p.Role == GroupRoles.Admin ? 1 : 2)
                .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList()
        };

        // Contact details are for admins only.
        if (!admin)
        {
            foreach (var person in model.People)
            {
                person.Email = null;
            }
        }

        return View(model);
    }

    // =====================================================================
    // HISTORY  (GET /Dashboard/History/{groupId})
    // Admins see all activity in the class; members see only their own.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> History(int id)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var admin = IsAdmin(membership);
        var userId = CurrentUserId;

        var logs = _db.ActivityLogs.AsNoTracking().Where(l => l.GroupId == id);
        if (!admin)
        {
            logs = logs.Where(l => l.UserId == userId);
        }

        var items = await logs
            .OrderByDescending(l => l.CreatedAt)
            .Take(200)
            .Select(l => new GroupHistoryItemViewModel
            {
                GroupName = l.Group.Name,
                UserName = l.User.FullName,
                Action = l.Action,
                Details = l.Details,
                CreatedAt = l.CreatedAt
            })
            .ToListAsync();

        return View(new ClassHistoryViewModel
        {
            GroupId = id,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            IsAdmin = admin,
            TotalFunds = await GetGroupTotalAsync(id),
            Items = items
        });
    }

    // =====================================================================
    // SUMMARY  (GET /Dashboard/Summary/{groupId})
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> Summary(int id)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var admin = IsAdmin(membership);
        var transactions = _db.FinancialTransactions.AsNoTracking().Where(t => t.GroupId == id);

        var model = new ClassSummaryViewModel
        {
            GroupId = id,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            IsAdmin = admin,
            TotalIncome = await transactions.Where(t => t.Type == "Income").SumAsync(t => t.Amount),
            TotalExpenses = await transactions.Where(t => t.Type == "Expense").SumAsync(t => t.Amount)
        };
        model.TotalFunds = model.TotalIncome - model.TotalExpenses;

        model.Subclasses = await _db.Funds
            .AsNoTracking()
            .Where(f => f.GroupId == id)
            .OrderBy(f => f.Name)
            .Select(f => new SubclassCardViewModel
            {
                FundId = f.FundId,
                Name = f.Name,
                Description = f.Description,
                TargetAmount = f.TargetAmount,
                Status = f.Status
            })
            .ToListAsync();

        // Money per Subclass (income minus expenses), same rule as the dashboard cards.
        var perFund = await transactions
            .Where(t => t.FundId != null)
            .GroupBy(t => t.FundId)
            .Select(g => new { FundId = g.Key, Total = g.Sum(t => t.Type == "Income" ? t.Amount : -t.Amount) })
            .ToListAsync();
        var totals = perFund
            .Where(x => x.FundId.HasValue)
            .ToDictionary(x => x.FundId!.Value, x => x.Total);
        foreach (var card in model.Subclasses)
        {
            card.TotalFunds = totals.TryGetValue(card.FundId, out var total) ? total : 0m;
        }

        model.Recent = await transactions
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.TransactionId)
            .Take(15)
            .Select(t => new SummaryTransactionViewModel
            {
                Date = t.TransactionDate,
                Description = t.Description,
                SubclassName = t.Fund != null ? t.Fund.Name : null,
                Type = t.Type,
                Amount = t.Amount
            })
            .ToListAsync();

        if (admin)
        {
            model.PendingContributions = await _db.Contributions
                .AsNoTracking()
                .CountAsync(c => c.Status == WaitingStatus && c.Obligation.Fund.GroupId == id);
        }

        return View(model);
    }

    // =====================================================================
    // ADD CONTRIBUTION  (POST, any active member, for their OWN payment)
    // The payment is saved as "Waiting for Approval" (the model's default); it only
    // counts as collected money once it is approved.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    public async Task<IActionResult> AddContribution(AddContributionViewModel model)
    {
        // The FundId comes from the browser, so it is only a "which Subclass" hint.
        var fund = await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == model.FundId)
            .Select(f => new { f.FundId, f.GroupId, f.Name, f.Status, f.ContributionType, f.AmountPerPeriod })
            .FirstOrDefaultAsync();

        if (fund == null)
        {
            return NotFound();
        }

        var membership = await GetMembershipAsync(fund.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        // The member's own obligation for this Subclass (null until their first payment).
        var obligation = await _db.Obligations
            .Include(o => o.Contributions)
            .FirstOrDefaultAsync(o => o.FundId == fund.FundId && o.GroupMemberId == membership.GroupMemberId);

        decimal? expected = obligation != null
            ? obligation.ExpectedAmount
            : FallbackExpected(fund.ContributionType, fund.AmountPerPeriod);

        var approved = obligation?.Contributions.Where(c => c.Status == ApprovedStatus).Sum(c => c.Amount) ?? 0m;
        var waiting = obligation?.Contributions.Where(c => c.Status == WaitingStatus).Sum(c => c.Amount) ?? 0m;

        if (fund.Status != "Active")
        {
            ModelState.AddModelError(string.Empty, "This subclass is closed, so it can't take new contributions.");
        }
        else if (expected == null || expected <= 0m)
        {
            ModelState.AddModelError(string.Empty, "No amount per member has been set for this subclass yet.");
        }

        // ----- Amount -----
        decimal amount = 0m;
        var amountText = (model.Amount ?? string.Empty).Trim();
        if (amountText.Length > 0)
        {
            if (!decimal.TryParse(amountText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out amount) || amount <= 0m)
            {
                ModelState.AddModelError(nameof(model.Amount), "Enter an amount greater than zero.");
            }
            else if (decimal.Round(amount, 2) != amount)
            {
                ModelState.AddModelError(nameof(model.Amount), "Use at most two decimal places.");
            }
            else if (expected.HasValue && expected.Value > 0m)
            {
                var maxNow = expected.Value - approved - waiting;
                if (maxNow <= 0m)
                {
                    ModelState.AddModelError(string.Empty, "Your payment for this subclass is already fully covered.");
                }
                else if (amount > maxNow)
                {
                    ModelState.AddModelError(nameof(model.Amount), $"You can pay at most {DashboardFormat.Money(maxNow)} more.");
                }
            }
        }

        // ----- Date (a day of slack so a different time zone never rejects "today") -----
        var paymentDate = default(DateOnly);
        var dateText = (model.PaymentDate ?? string.Empty).Trim();
        if (dateText.Length > 0)
        {
            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out paymentDate))
            {
                ModelState.AddModelError(nameof(model.PaymentDate), "Choose a valid date.");
            }
            else if (paymentDate > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)))
            {
                ModelState.AddModelError(nameof(model.PaymentDate), "The date can't be in the future.");
            }
        }

        // ----- Optional proof image -----
        string? proofExtension = null;
        var hasProof = model.Proof != null && model.Proof.Length > 0;
        if (hasProof)
        {
            if (model.Proof!.Length > MaxProofBytes)
            {
                ModelState.AddModelError(nameof(model.Proof), "The proof must be 5 MB or smaller.");
            }
            else
            {
                // Judge the file by its first bytes, not by its name or the browser's claim.
                proofExtension = await DetectImageExtensionAsync(model.Proof);
                if (proofExtension == null)
                {
                    ModelState.AddModelError(nameof(model.Proof), "Upload a JPG, PNG, GIF or WEBP image.");
                }
            }
        }

        var reference = (model.Reference ?? string.Empty).Trim();

        if (!ModelState.IsValid)
        {
            return await ReshowSubclassAsync(membership, fund.FundId, model);
        }

        // Proofs live outside wwwroot so they are never served as public files.
        string? proofPath = null;
        string? proofFullPath = null;
        if (hasProof)
        {
            var folder = Path.Combine(_env.ContentRootPath, "App_Data", "proofs");
            Directory.CreateDirectory(folder);

            var fileName = Guid.NewGuid().ToString("N") + proofExtension;
            proofFullPath = Path.Combine(folder, fileName);
            await using (var target = System.IO.File.Create(proofFullPath))
            {
                await model.Proof!.CopyToAsync(target);
            }

            proofPath = "proofs/" + fileName;
        }

        var userId = CurrentUserId;
        var now = DateTime.UtcNow;

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            if (obligation == null)
            {
                obligation = new Obligation
                {
                    FundId = fund.FundId,
                    GroupMemberId = membership.GroupMemberId,
                    ExpectedAmount = expected!.Value,
                    CreatedAt = now
                };
                _db.Obligations.Add(obligation);
            }

            var contribution = new Contribution
            {
                Obligation = obligation,
                Amount = amount,
                PaymentDate = paymentDate,
                ProofImagePath = proofPath,
                Remarks = reference.Length > 0 ? reference : null,
                Status = WaitingStatus,
                SubmittedById = userId,
                CreatedAt = now
            };
            _db.Contributions.Add(contribution);
            await _db.SaveChangesAsync();   // gives the Contribution its id

            // Shows up on the existing Group "History" page.
            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = membership.GroupId,
                UserId = userId,
                Action = "Submitted",
                EntityType = "Contribution",
                EntityId = contribution.ContributionId,
                Details = $"Submitted a contribution of {DashboardFormat.Money(amount)} to \"{fund.Name}\".",
                CreatedAt = now
            });
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync();
            _db.ChangeTracker.Clear();

            if (proofFullPath != null && System.IO.File.Exists(proofFullPath))
            {
                System.IO.File.Delete(proofFullPath);
            }

            ModelState.AddModelError(string.Empty, "We couldn't save the contribution. Please try again.");
            return await ReshowSubclassAsync(membership, fund.FundId, model);
        }

        TempData["Success"] = $"Your contribution of {DashboardFormat.Money(amount)} was submitted and is waiting for approval.";
        return RedirectToAction(nameof(Subclass), new { id = fund.FundId });
    }

    // =====================================================================
    // CREATE SUBCLASS  (POST, Owner/Admin only)
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateSubclass(CreateSubclassViewModel model)
    {
        // The GroupId comes from the browser, so it is only a "which group" hint.
        // Membership and role are always checked against the database.
        var membership = await GetMembershipAsync(model.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var name = (model.Name ?? string.Empty).Trim();
        var description = (model.Description ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            ModelState.AddModelError(nameof(model.Name), "Enter a title for the subclass.");
        }
        else if (await _db.Funds.AnyAsync(f => f.GroupId == model.GroupId && f.Name == name))
        {
            ModelState.AddModelError(nameof(model.Name), "This group already has a subclass with that title.");
        }

        if (!ModelState.IsValid)
        {
            return await ReshowDashboardAsync(membership, model);
        }

        var userId = CurrentUserId;
        var now = DateTime.UtcNow;

        // Only Title and Description are collected. SemesterId, StartDate and EndDate
        // stay empty (they are optional now); the other fields use the model's defaults.
        var fund = new Fund
        {
            GroupId = membership.GroupId,
            Name = name,
            Description = description,
            ContributionType = "OneTime",
            Status = "Active",
            CreatedById = userId,
            CreatedAt = now
        };

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            _db.Funds.Add(fund);
            await _db.SaveChangesAsync();   // gives the Fund its id

            // Shows up on the existing Group "History" page.
            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = membership.GroupId,
                UserId = userId,
                Action = "Created",
                EntityType = "Fund",
                EntityId = fund.FundId,
                Details = $"Created the subclass \"{name}\".",
                CreatedAt = now
            });
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();
        }
        catch (DbUpdateException ex)
        {
            Console.WriteLine("========== ORIGINAL DATABASE ERROR ==========");
            Console.WriteLine(ex.ToString());
            Console.WriteLine("==============================================");

            try
            {
                await transaction.RollbackAsync();
            }
            catch (Exception rollbackEx)
            {
                Console.WriteLine("========== ROLLBACK ERROR ==========");
                Console.WriteLine(rollbackEx.ToString());
                Console.WriteLine("====================================");
            }

            _db.ChangeTracker.Clear();

            ModelState.AddModelError(
                string.Empty,
                "We couldn't create the subclass. Please try again."
            );

            return await ReshowDashboardAsync(membership, model);
        }

        TempData["Success"] = $"\"{name}\" was created.";
        return RedirectToAction(nameof(Index), new { id = membership.GroupId });
    }

    // =====================================================================
    // HELPERS
    // =====================================================================

    // Income minus expenses for the whole group (the banner's "Total Funds").
    private async Task<decimal> GetGroupTotalAsync(int groupId) =>
        await _db.FinancialTransactions
            .AsNoTracking()
            .Where(t => t.GroupId == groupId)
            .SumAsync(t => t.Type == "Income" ? t.Amount : -t.Amount);

    private static bool IsAdmin(GroupMember membership) =>
        membership.Role == GroupRoles.Owner || membership.Role == GroupRoles.Admin;

    // The signed-in user's ACTIVE membership of a group that is not in Trash.
    // null means "not allowed", whether the group exists or not.
    private Task<GroupMember?> GetMembershipAsync(int groupId)
    {
        var userId = CurrentUserId;

        return _db.GroupMembers
            .AsNoTracking()
            .Include(m => m.Group).ThenInclude(g => g.Owner)
            .FirstOrDefaultAsync(m => m.GroupId == groupId
                                      && m.UserId == userId
                                      && m.IsActive
                                      && m.Group.DeletedAt == null);
    }

    // After a failed create, show the Admin dashboard again with the modal open.
    private async Task<IActionResult> ReshowDashboardAsync(GroupMember membership, CreateSubclassViewModel form)
    {
        ViewData["OpenModal"] = "create";
        ViewData["CreateForm"] = form;
        return View("Admin", await BuildDashboardAsync(membership, null, null));
    }

    // After a failed contribution, show the Subclass page again with the popup open.
    private async Task<IActionResult> ReshowSubclassAsync(GroupMember membership, int fundId, AddContributionViewModel form)
    {
        ViewData["OpenModal"] = "contribution";
        ViewData["ContributionForm"] = form;
        return View("Subclass", await BuildSubclassAsync(membership, fundId));
    }

    // A member who has not paid yet has no Obligation row. For a one-time Subclass with an
    // amount set, that amount is what they owe; otherwise nothing is known yet.
    private static decimal? FallbackExpected(string contributionType, decimal? amountPerPeriod) =>
        contributionType == "OneTime" && amountPerPeriod > 0m ? amountPerPeriod : null;

    // Only APPROVED payments count toward "paid".
    private static (string Key, string Label) PaymentStatus(decimal? expected, decimal approved)
    {
        if (expected == null || expected <= 0m)
        {
            return ("none", "\u2014");
        }

        if (approved >= expected.Value)
        {
            return ("paid", "Paid");
        }

        return approved > 0m ? ("partial", "Partially paid") : ("unpaid", "Unpaid");
    }

    // Recognises the image type from the file's first bytes. null means "not a supported image".
    private static async Task<string?> DetectImageExtensionAsync(IFormFile file)
    {
        var header = new byte[12];
        int read;
        await using (var stream = file.OpenReadStream())
        {
            read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);
        }

        if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            return ".jpg";
        }

        if (read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
            && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
        {
            return ".png";
        }

        if (read >= 4 && header[0] == 'G' && header[1] == 'I' && header[2] == 'F' && header[3] == '8')
        {
            return ".gif";
        }

        if (read >= 12 && header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F'
            && header[8] == 'W' && header[9] == 'E' && header[10] == 'B' && header[11] == 'P')
        {
            return ".webp";
        }

        return null;
    }

    // Everything the Subclass page shows, for THIS group member.
    private async Task<SubclassDetailsViewModel> BuildSubclassAsync(GroupMember membership, int fundId)
    {
        var model = await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == fundId && f.GroupId == membership.GroupId)
            .Select(f => new SubclassDetailsViewModel
            {
                FundId = f.FundId,
                GroupId = f.GroupId,
                Name = f.Name,
                Description = f.Description,
                ContributionType = f.ContributionType,
                Frequency = f.Frequency,
                TargetAmount = f.TargetAmount,
                AmountPerPeriod = f.AmountPerPeriod,
                EndDate = f.EndDate,
                Status = f.Status,
                SemesterName = f.Semester != null ? f.Semester.Name : null
            })
            .FirstAsync();

        model.GroupName = membership.Group.Name;
        model.IsAdmin = IsAdmin(membership);

        model.Collected = await _db.Contributions
            .AsNoTracking()
            .Where(c => c.Status == ApprovedStatus && c.Obligation.FundId == fundId)
            .SumAsync(c => c.Amount);

        model.TotalFunds = await _db.FinancialTransactions
            .AsNoTracking()
            .Where(t => t.FundId == fundId)
            .SumAsync(t => t.Type == "Income" ? t.Amount : -t.Amount);

        // ----- Who owes what: active members of THIS group, plus their obligations for this Subclass -----
        var members = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == membership.GroupId && m.IsActive)
            .Select(m => new { m.GroupMemberId, Name = m.User.FullName })
            .ToListAsync();

        var obligations = await _db.Obligations
            .AsNoTracking()
            .Where(o => o.FundId == fundId)
            .Select(o => new
            {
                o.GroupMemberId,
                o.ExpectedAmount,
                Approved = o.Contributions
                    .Where(c => c.Status == ApprovedStatus)
                    .Sum(c => (decimal?)c.Amount) ?? 0m,
                Waiting = o.Contributions
                    .Where(c => c.Status == WaitingStatus)
                    .Sum(c => (decimal?)c.Amount) ?? 0m
            })
            .ToListAsync();

        // The (FundId, GroupMemberId) pair is unique in the database, so this cannot throw.
        var byMember = obligations.ToDictionary(o => o.GroupMemberId);
        var fallback = FallbackExpected(model.ContributionType, model.AmountPerPeriod);

        if (model.AmountPerPeriod > 0m)
        {
            model.AmountPerMember = model.AmountPerPeriod;
        }
        else
        {
            var distinct = obligations.Select(o => o.ExpectedAmount).Distinct().ToList();
            if (distinct.Count == 1)
            {
                model.AmountPerMember = distinct[0];
            }
        }

        foreach (var member in members.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            byMember.TryGetValue(member.GroupMemberId, out var obligation);

            decimal? expected = obligation != null ? obligation.ExpectedAmount : fallback;
            var approved = obligation?.Approved ?? 0m;
            var (key, label) = PaymentStatus(expected, approved);

            model.Members.Add(new SubclassMemberRowViewModel
            {
                Name = member.Name,
                AmountToPay = expected,
                AmountLeft = expected.HasValue ? Math.Max(0m, expected.Value - approved) : null,
                StatusKey = key,
                StatusLabel = label
            });
        }

        // ----- The signed-in member's own payment -----
        byMember.TryGetValue(membership.GroupMemberId, out var mine);
        decimal? myExpected = mine != null ? mine.ExpectedAmount : fallback;

        model.MyAmountToPay = myExpected;
        model.MyPaid = mine?.Approved ?? 0m;
        model.MyWaiting = mine?.Waiting ?? 0m;
        (model.MyStatusKey, model.MyStatusLabel) = PaymentStatus(myExpected, model.MyPaid);

        if (model.Status != "Active")
        {
            model.AddContributionNote = "This subclass is closed, so it can't take new contributions.";
        }
        else if (myExpected == null || myExpected <= 0m)
        {
            model.AddContributionNote = "No amount per member has been set for this subclass yet.";
        }
        else if (model.MyPaid >= myExpected.Value)
        {
            model.AddContributionNote = null;   // fully paid: the button is simply disabled
        }
        else if (model.MyMaxSubmittable <= 0m)
        {
            model.AddContributionNote = "Your submitted payment is waiting for approval.";
        }
        else
        {
            model.CanAddContribution = true;
        }

        return model;
    }

    private async Task<DashboardViewModel> BuildDashboardAsync(GroupMember membership, string? search, string? sort)
    {
        var groupId = membership.GroupId;
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var sortKey = sort == "name_desc" ? "name_desc" : "name_asc";

        var model = new DashboardViewModel
        {
            GroupId = groupId,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            Role = membership.Role,
            IsAdmin = IsAdmin(membership),
            Search = term,
            Sort = sortKey
        };

        // ----- Subclasses of THIS group only -----
        var allFunds = _db.Funds.AsNoTracking().Where(f => f.GroupId == groupId);
        model.SubclassCount = await allFunds.CountAsync();

        var shown = allFunds;
        if (term != null)
        {
            shown = shown.Where(f => f.Name.Contains(term));
        }

        shown = sortKey == "name_desc"
            ? shown.OrderByDescending(f => f.Name)
            : shown.OrderBy(f => f.Name);

        model.Subclasses = await shown
            .Select(f => new SubclassCardViewModel
            {
                FundId = f.FundId,
                Name = f.Name,
                Description = f.Description,
                TargetAmount = f.TargetAmount,
                SemesterName = f.Semester != null ? f.Semester.Name : null,
                Status = f.Status
            })
            .ToListAsync();

        // ----- Money recorded per Subclass (income minus expenses) -----
        var perFund = await _db.FinancialTransactions
            .AsNoTracking()
            .Where(t => t.GroupId == groupId && t.FundId != null)
            .GroupBy(t => t.FundId)
            .Select(g => new { FundId = g.Key, Total = g.Sum(t => t.Type == "Income" ? t.Amount : -t.Amount) })
            .ToListAsync();

        var totals = perFund
            .Where(x => x.FundId.HasValue)
            .ToDictionary(x => x.FundId!.Value, x => x.Total);

        foreach (var card in model.Subclasses)
        {
            card.TotalFunds = totals.TryGetValue(card.FundId, out var total) ? total : 0m;
        }

        // ----- Group-wide overview (also the banner's "Total Funds") -----
        var transactions = _db.FinancialTransactions.AsNoTracking().Where(t => t.GroupId == groupId);
        model.TotalIncome = await transactions.Where(t => t.Type == "Income").SumAsync(t => t.Amount);
        model.TotalExpenses = await transactions.Where(t => t.Type == "Expense").SumAsync(t => t.Amount);
        model.TotalFunds = model.TotalIncome - model.TotalExpenses;

        // ----- Member overview: ONLY this member's own obligations and contributions -----
        if (!model.IsAdmin)
        {
            var mine = await _db.Obligations
                .AsNoTracking()
                .Where(o => o.GroupMemberId == membership.GroupMemberId && o.Fund.GroupId == groupId)
                .Select(o => new
                {
                    o.ExpectedAmount,
                    Approved = o.Contributions
                        .Where(c => c.Status == ApprovedStatus)
                        .Sum(c => (decimal?)c.Amount) ?? 0m,
                    Waiting = o.Contributions
                        .Where(c => c.Status == WaitingStatus)
                        .Sum(c => (decimal?)c.Amount) ?? 0m
                })
                .ToListAsync();

            model.MyTotalContribution = mine.Sum(x => x.Approved);
            model.WaitingForApproval = mine.Sum(x => x.Waiting);
            // Per obligation, so an overpayment on one Subclass never hides what is owed on another.
            model.AmountLeftToPay = mine.Sum(x => Math.Max(0m, x.ExpectedAmount - x.Approved));
        }

        return model;
    }
}
