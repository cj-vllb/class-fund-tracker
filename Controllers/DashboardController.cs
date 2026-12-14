using System.Globalization;
using System.Text.RegularExpressions;
using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// Subclass dashboards. A "Subclass" is the existing Fund entity; only the label changes.
// Group membership and roles come from the existing GroupMember table (Group Management).
[Authorize]
public partial class DashboardController : Controller
{
    // Values stored in Contribution.Status (see Models/Contribution.cs).
    private const string ApprovedStatus = "Approved";
    private const string WaitingStatus = "Waiting for Approval";
    private const string RejectedStatus = "Rejected";

    // Fund.Status for a Subclass removed with "keep financial history" (see DeleteSubclass). It is hidden from the
    // Subclass list and takes no payments, but its contributions, obligations and ledger rows stay, so totals,
    // the ledger and summaries still include the money it collected. (Fund.Status is nvarchar(10): no schema change.)
    private const string ArchivedStatus = "Archived";

    // Proof files are saved as "<32 hex characters>.<jpg|png|gif|webp>" (see AddContribution).
    // Anything else is refused, so a stored path can never point outside App_Data/proofs.
    private static readonly Regex ProofFileName =
        new Regex("^[0-9a-f]{32}\\.(jpg|png|gif|webp)$", RegexOptions.Compiled);

    // Proof images: at most 5 MB each. The request limit leaves room for the other form fields.
    private const long MaxProofBytes = 5L * 1024 * 1024;
    private const long MaxRequestBytes = 6L * 1024 * 1024;

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IWebHostEnvironment _env;
    private readonly NotificationService _notifications;
    private readonly ILogger<DashboardController> _log;

    public DashboardController(
        ApplicationDbContext db, UserManager<ApplicationUser> userManager, IWebHostEnvironment env,
        NotificationService notifications, ILogger<DashboardController> log)
    {
        _db = db;
        _userManager = userManager;
        _env = env;
        _notifications = notifications;
        _log = log;
    }

    private string CurrentUserId => _userManager.GetUserId(User)!;

    // The signed-in user's name, used in notification texts.
    private async Task<string> CurrentUserNameAsync() =>
        (await _userManager.GetUserAsync(User))?.FullName ?? "Someone";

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
    // PEOPLE  (GET /Dashboard/People/{groupId}?q=...&sort=...)
    // Owner, Admins and Members of THIS group only. Any active member may open it.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> People(int id, string? q, string? sort)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var admin = IsAdminView(membership);
        var term = string.IsNullOrWhiteSpace(q) ? null : Truncate(q.Trim(), 100);
        string sortKey = sort == "name_desc" || sort == "joined_new" || sort == "joined_old" ? sort : "name_asc";
        var currentUserId = CurrentUserId;

        // Every active member of THIS group (GroupId = id), so the list, the search and the
        // suggestions can never show anybody from another group.
        var rows = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == id && m.IsActive)
            .Select(m => new
            {
                m.GroupMemberId,
                m.UserId,
                m.User.FullName,
                m.User.ProfileImagePath,
                m.Role,
                m.JoinedAt
            })
            .ToListAsync();

        var everyone = rows
            .Select(r => new PersonRowViewModel
            {
                GroupMemberId = r.GroupMemberId,
                Name = r.FullName,
                Role = r.Role,
                JoinedAt = r.JoinedAt,
                // Same path rule as the profile menu: the stored path is relative to wwwroot.
                ImageUrl = string.IsNullOrEmpty(r.ProfileImagePath) ? null : Url.Content("~/" + r.ProfileImagePath),
                IsCurrentUser = r.UserId == currentUserId,
                // Buttons only appear in Admin view, but the server decides again on every request.
                CanRemove = admin && GroupMembershipRules.CanRemove(membership.Role, r.Role, r.UserId == currentUserId)
            })
            .ToList();

        var matches = term == null
            ? everyone
            : everyone.Where(p => p.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToList();

        // Sorting is applied inside each section; the name is the tie-breaker.
        List<PersonRowViewModel> Section(string role)
        {
            var section = matches.Where(p => role == GroupRoles.Admin || role == GroupRoles.Owner
                ? p.Role == role
                : p.Role != GroupRoles.Owner && p.Role != GroupRoles.Admin);

            var byName = StringComparer.CurrentCultureIgnoreCase;
            return (sortKey switch
            {
                "name_desc" => section.OrderByDescending(p => p.Name, byName),
                "joined_new" => section.OrderByDescending(p => p.JoinedAt).ThenBy(p => p.Name, byName),
                "joined_old" => section.OrderBy(p => p.JoinedAt).ThenBy(p => p.Name, byName),
                _ => section.OrderBy(p => p.Name, byName)
            }).ToList();
        }

        var model = new PeopleViewModel
        {
            GroupId = id,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            IsAdmin = admin,
            CurrentRole = membership.Role,
            JoinCode = admin ? membership.Group.JoinCode : null,
            TotalFunds = await GetGroupTotalAsync(id),
            Search = term,
            Sort = sortKey,
            Owners = Section(GroupRoles.Owner),
            Admins = Section(GroupRoles.Admin),
            Members = Section(GroupRoles.Member),
            CanAddAdmin = IsAdmin(membership),
            AdminCandidates = IsAdmin(membership)
                ? everyone.Where(p => p.Role == GroupRoles.Member || p.Role == GroupRoles.Admin)
                    .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList()
                : new List<PersonRowViewModel>(),
            AllNames = everyone
                .Select(p => p.Name)
                .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                .ToList()
        };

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

        var admin = IsAdminView(membership);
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

        if (!await IsInvolvedAsync(fund.FundId, membership.GroupMemberId))
        {
            ModelState.AddModelError(string.Empty, "You are not included in this subclass.");
        }
        else if (fund.Status != "Active")
        {
            ModelState.AddModelError(string.Empty, ClosedForPaymentsMessage(fund.Status));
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
            if (!MoneyInput.TryParse(amountText, out amount) || amount <= 0m)
            {
                ModelState.AddModelError(nameof(model.Amount), "Enter a valid amount greater than zero, e.g. 1,000 or 1,000.50.");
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
        var submitterName = await CurrentUserNameAsync();

        // The proof file was written before the transaction. Until the commit succeeds it belongs to nothing,
        // so every way out that does not commit (refusal, database error, anything unexpected) removes it.
        var committed = false;
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // Everything checked above ran BEFORE the transaction, against data that other requests may have
            // changed since (an archive, an edit, another payment). So: take the Subclass row lock first (see
            // LockFundAsync), then check status, membership and the remaining balance again on the latest committed
            // data. Nothing that could change the answer can run for this Subclass until we commit or roll back.
            var locked = await LockFundAsync(fund.FundId, membership.GroupId);

            string? refusal = null;
            var refusalField = string.Empty;
            ObligationState? state = null;
            decimal? expectedNow = null;

            if (locked == null)
            {
                refusal = "This subclass no longer exists.";
            }
            else if (locked.Status != "Active")
            {
                refusal = ClosedForPaymentsMessage(locked.Status);
            }
            else if (!await IsInvolvedAsync(fund.FundId, membership.GroupMemberId))
            {
                refusal = "You are not included in this subclass.";
            }
            else
            {
                // Same rule as the check above: approved AND waiting payments may not exceed what is owed.
                state = await ReadObligationStateAsync(fund.FundId, membership.GroupMemberId);
                expectedNow = state != null
                    ? state.ExpectedAmount
                    : FallbackExpected(locked.ContributionType, locked.AmountPerPeriod);

                if (expectedNow == null || expectedNow <= 0m)
                {
                    refusal = "No amount per member has been set for this subclass yet.";
                }
                else
                {
                    var maxNow = expectedNow.Value - (state?.Approved ?? 0m) - (state?.Waiting ?? 0m);
                    if (maxNow <= 0m)
                    {
                        refusal = "Your payment for this subclass is already fully covered.";
                    }
                    else if (amount > maxNow)
                    {
                        refusal = $"You can pay at most {DashboardFormat.Money(maxNow)} more.";
                        refusalField = nameof(model.Amount);
                    }
                }
            }

            if (refusal != null)
            {
                // Nothing was written: no obligation, contribution, log or notification. The proof file goes too.
                await SafeRollbackAsync(transaction);
                _db.ChangeTracker.Clear();
                DeleteFileQuietly(proofFullPath);

                ModelState.AddModelError(refusalField, refusal);
                return await ReshowSubclassAsync(membership, fund.FundId, model);
            }

            // The member's obligation, re-read under the lock: if another request created it a moment ago
            // (two first payments at the same time), it is reused instead of creating a second one. The unique
            // index on (FundId, GroupMemberId) stays as the last safeguard.
            Obligation obligationNow;
            if (state != null)
            {
                obligationNow = await _db.Obligations.FirstAsync(o => o.ObligationId == state.ObligationId);
            }
            else
            {
                obligationNow = new Obligation
                {
                    FundId = fund.FundId,
                    GroupMemberId = membership.GroupMemberId,
                    ExpectedAmount = expectedNow!.Value,
                    CreatedAt = now
                };
                _db.Obligations.Add(obligationNow);
            }

            var contribution = new Contribution
            {
                Obligation = obligationNow,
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

            // The group's Owner and Admins (not the person who submitted) see it needs review.
            await _notifications.AddForGroupManagersAsync(
                membership.GroupId, userId, NotificationTypes.ContributionSubmitted,
                "New contribution submitted",
                $"{submitterName} submitted a contribution of {DashboardFormat.Money(amount)} to \"{fund.Name}\" in {membership.Group.Name}.",
                Url.Action(nameof(MemberContribution), "Dashboard", new { id = fund.FundId, memberId = membership.GroupMemberId }));
            await _db.SaveChangesAsync();

            await transaction.CommitAsync();
            committed = true;
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            // DbException too: the row lock above is a raw UPDATE, whose errors are not DbUpdateException.
            // The original error is logged; a failed rollback (transaction already ended by the server) can't hide it.
            _log.LogError(ex, "Submitting a contribution to subclass {FundId} failed and was rolled back.", fund.FundId);
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();

            DeleteFileQuietly(proofFullPath);

            ModelState.AddModelError(string.Empty, "We couldn't save the contribution. Please try again.");
            return await ReshowSubclassAsync(membership, fund.FundId, model);
        }
        finally
        {
            if (!committed)
            {
                DeleteFileQuietly(proofFullPath);
            }
        }

        TempData["Success"] = $"Your contribution of {DashboardFormat.Money(amount)} was submitted and is waiting for approval.";
        return RedirectToAction(nameof(Subclass), new { id = fund.FundId });
    }

    // =====================================================================
    // SWITCH VIEW  (POST, Owner/Admin only)
    // Admin View <-> Member View. This only stores a display preference in a cookie.
    // It never touches GroupMember.Role, and every other action re-checks the real role.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SwitchView(int id, string? mode, string? returnUrl)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        // An ordinary member has no second view to switch to.
        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var cookieName = DashboardViewMode.CookieName(id);
        if (string.Equals(mode, DashboardViewMode.Member, StringComparison.OrdinalIgnoreCase))
        {
            // A session cookie: a new browser session starts in Admin View again.
            Response.Cookies.Append(cookieName, DashboardViewMode.Member, new CookieOptions
            {
                Path = "/",
                HttpOnly = true,
                Secure = Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                IsEssential = true
            });
        }
        else
        {
            Response.Cookies.Delete(cookieName, new CookieOptions { Path = "/" });
        }

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction(nameof(Index), new { id });
    }

    // =====================================================================
    // MEMBER CONTRIBUTION  (GET /Dashboard/MemberContribution/{fundId}?memberId=)
    // Owner/Admin only: one member's payments for one Subclass, with approve / reject / record.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> MemberContribution(int id, int memberId)
    {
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
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // An admin who switched to Member View has no management page: back to the read-only Subclass page.
        if (!IsAdminView(membership))
        {
            return RedirectToAction(nameof(Subclass), new { id });
        }

        var model = await BuildMemberContributionAsync(membership, id, memberId);
        if (model == null)
        {
            return NotFound();
        }

        return View(model);
    }

    // =====================================================================
    // PROOF IMAGE  (GET /Dashboard/ProofImage/{contributionId})
    // Proofs are stored outside wwwroot, so they are only served here: to the Owner/Admins of
    // the group, and to the member who submitted that payment.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> ProofImage(int id)
    {
        var info = await _db.Contributions
            .AsNoTracking()
            .Where(c => c.ContributionId == id)
            .Select(c => new
            {
                c.ProofImagePath,
                c.SubmittedById,
                GroupId = c.Obligation.Fund.GroupId
            })
            .FirstOrDefaultAsync();

        if (info == null || string.IsNullOrEmpty(info.ProofImagePath))
        {
            return NotFound();
        }

        var membership = await GetMembershipAsync(info.GroupId);
        if (membership == null || (!IsAdmin(membership) && info.SubmittedById != CurrentUserId))
        {
            // Same 404 as "no such proof", so nobody can probe for other people's files.
            return NotFound();
        }

        var fileName = Path.GetFileName(info.ProofImagePath);
        if (!ProofFileName.IsMatch(fileName))
        {
            return NotFound();
        }

        var fullPath = Path.Combine(_env.ContentRootPath, "App_Data", "proofs", fileName);
        if (!System.IO.File.Exists(fullPath))
        {
            return NotFound();
        }

        var contentType = Path.GetExtension(fileName) switch
        {
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        };

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, max-age=3600";
        return PhysicalFile(fullPath, contentType);
    }

    // =====================================================================
    // APPROVE / REJECT A SUBMITTED CONTRIBUTION  (POST, Owner/Admin only)
    // Approving is what turns a submission into collected money: the contribution becomes
    // "Approved", an Income FinancialTransaction is created, and an ActivityLog row is written,
    // all in one database transaction.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveContribution(int id)
    {
        var contribution = await _db.Contributions
            .Include(c => c.Obligation).ThenInclude(o => o.Fund)
            .Include(c => c.Obligation).ThenInclude(o => o.GroupMember).ThenInclude(m => m.User)
            .FirstOrDefaultAsync(c => c.ContributionId == id);

        if (contribution == null)
        {
            return NotFound();
        }

        var fund = contribution.Obligation.Fund;
        var membership = await GetMembershipAsync(fund.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var back = RedirectToAction(nameof(MemberContribution), new { id = fund.FundId, memberId = contribution.Obligation.GroupMemberId });

        if (contribution.Status != WaitingStatus)
        {
            TempData["Error"] = "This contribution was already reviewed.";
            return back;
        }

        // Never let approved payments add up to more than the member has to pay.
        var expected = contribution.Obligation.ExpectedAmount;
        var approvedSoFar = await _db.Contributions
            .Where(c => c.ObligationId == contribution.ObligationId && c.Status == ApprovedStatus)
            .SumAsync(c => (decimal?)c.Amount) ?? 0m;

        if (approvedSoFar + contribution.Amount > expected)
        {
            TempData["Error"] = $"Approving {DashboardFormat.Money(contribution.Amount)} would go over the amount to pay "
                                + $"({DashboardFormat.Money(expected)}, already approved {DashboardFormat.Money(approvedSoFar)}). Reject it instead.";
            return back;
        }

        var userId = CurrentUserId;
        var now = DateTime.UtcNow;
        var memberName = contribution.Obligation.GroupMember.User.FullName;
        var amount = contribution.Amount;
        var reviewerName = await CurrentUserNameAsync();

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // An archived Subclass takes no new money. Checked under the Subclass row lock (the same lock
            // archiving takes first), so it can't be archived between this check and the approval below.
            // A Closed Subclass may still have its already-submitted payments approved, as before.
            var fundStatus = await LockFundAndGetStatusAsync(fund.FundId, fund.GroupId);
            if (fundStatus == null || fundStatus == ArchivedStatus)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = fundStatus == null
                    ? "This subclass no longer exists."
                    : $"\"{fund.Name}\" is archived, so this payment can't be approved. Restore the subclass first, or reject the payment.";
                return back;
            }

            // The over-payment check above ran before the lock. Repeat it on the latest committed data: another
            // approval, a recorded payment or an edited amount may have landed since. Same rule as above: approved
            // payments plus this one may not exceed what is owed (other WAITING payments are not money yet).
            var stateNow = await ReadObligationStateAsync(fund.FundId, contribution.Obligation.GroupMemberId);
            if (stateNow == null || stateNow.Approved + amount > stateNow.ExpectedAmount)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = stateNow == null
                    ? "This contribution no longer exists."
                    : $"Approving {DashboardFormat.Money(amount)} would go over the amount to pay "
                      + $"({DashboardFormat.Money(stateNow.ExpectedAmount)}, already approved {DashboardFormat.Money(stateNow.Approved)}). Reject it instead.";
                return back;
            }

            // One conditional UPDATE: if two admins click at the same moment only one of them wins.
            var changed = await _db.Contributions
                .Where(c => c.ContributionId == id && c.Status == WaitingStatus)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Status, ApprovedStatus)
                    .SetProperty(c => c.ReviewedById, (string?)userId)
                    .SetProperty(c => c.ReviewedAt, (DateTime?)now));

            if (changed == 0)
            {
                await SafeRollbackAsync(transaction);
                TempData["Error"] = "This contribution was already reviewed.";
                return back;
            }

            // The income that makes it count toward the group's Total Funds.
            _db.FinancialTransactions.Add(new FinancialTransaction
            {
                GroupId = fund.GroupId,
                FundId = fund.FundId,
                ContributionId = id,
                Type = "Income",
                Amount = amount,
                Description = Truncate($"Contribution from {memberName} to \"{fund.Name}\"", 200),
                TransactionDate = contribution.PaymentDate,
                RecordedById = userId,
                CreatedAt = now
            });

            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = fund.GroupId,
                UserId = userId,
                Action = "Approved",
                EntityType = "Contribution",
                EntityId = id,
                Details = Truncate($"Approved a contribution of {DashboardFormat.Money(amount)} from {memberName} to \"{fund.Name}\".", 500),
                CreatedAt = now
            });

            await AddReviewNotificationsAsync(contribution, fund, membership.Group.Name, reviewerName, approved: true);

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            // DbException too: the Subclass row lock is a raw UPDATE, whose errors are not DbUpdateException.
            _log.LogError(ex, "Approving contribution {ContributionId} failed and was rolled back.", id);
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();
            TempData["Error"] = "We couldn't approve the contribution. Please try again.";
            return back;
        }

        TempData["Success"] = $"Approved {DashboardFormat.Money(amount)} from {memberName}.";
        return back;
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectContribution(int id)
    {
        var contribution = await _db.Contributions
            .Include(c => c.Obligation).ThenInclude(o => o.Fund)
            .Include(c => c.Obligation).ThenInclude(o => o.GroupMember).ThenInclude(m => m.User)
            .FirstOrDefaultAsync(c => c.ContributionId == id);

        if (contribution == null)
        {
            return NotFound();
        }

        var fund = contribution.Obligation.Fund;
        var membership = await GetMembershipAsync(fund.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var back = RedirectToAction(nameof(MemberContribution), new { id = fund.FundId, memberId = contribution.Obligation.GroupMemberId });

        if (contribution.Status != WaitingStatus)
        {
            TempData["Error"] = "This contribution was already reviewed.";
            return back;
        }

        var userId = CurrentUserId;
        var now = DateTime.UtcNow;
        var memberName = contribution.Obligation.GroupMember.User.FullName;
        var amount = contribution.Amount;
        var reviewerName = await CurrentUserNameAsync();

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var changed = await _db.Contributions
                .Where(c => c.ContributionId == id && c.Status == WaitingStatus)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.Status, RejectedStatus)
                    .SetProperty(c => c.ReviewedById, (string?)userId)
                    .SetProperty(c => c.ReviewedAt, (DateTime?)now));

            if (changed == 0)
            {
                await transaction.RollbackAsync();
                TempData["Error"] = "This contribution was already reviewed.";
                return back;
            }

            // A rejected payment never becomes income, so no FinancialTransaction is created.
            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = fund.GroupId,
                UserId = userId,
                Action = "Rejected",
                EntityType = "Contribution",
                EntityId = id,
                Details = Truncate($"Rejected a contribution of {DashboardFormat.Money(amount)} from {memberName} to \"{fund.Name}\".", 500),
                CreatedAt = now
            });

            await AddReviewNotificationsAsync(contribution, fund, membership.Group.Name, reviewerName, approved: false);

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync();
            _db.ChangeTracker.Clear();
            TempData["Error"] = "We couldn't reject the contribution. Please try again.";
            return back;
        }

        TempData["Success"] = $"Rejected {DashboardFormat.Money(amount)} from {memberName}.";
        return back;
    }

    // =====================================================================
    // RECORD A PAYMENT FOR A MEMBER  (POST, Owner/Admin only)
    // For money handed over in person. It can be a full or a partial payment. The admin's entry
    // is saved already "Approved" (the admin is the reviewer) together with its Income
    // FinancialTransaction and ActivityLog row, in one database transaction.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecordPayment(RecordPaymentViewModel model)
    {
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

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // The member must be an active member of THIS group (the id comes from the browser).
        var target = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupMemberId == model.GroupMemberId && m.GroupId == fund.GroupId && m.IsActive)
            .Select(m => new { m.GroupMemberId, m.UserId, Name = m.User.FullName })
            .FirstOrDefaultAsync();

        if (target == null)
        {
            return NotFound();
        }

        var obligation = await _db.Obligations
            .Include(o => o.Contributions)
            .FirstOrDefaultAsync(o => o.FundId == fund.FundId && o.GroupMemberId == target.GroupMemberId);

        decimal? expected = obligation != null
            ? obligation.ExpectedAmount
            : FallbackExpected(fund.ContributionType, fund.AmountPerPeriod);

        var approved = obligation?.Contributions.Where(c => c.Status == ApprovedStatus).Sum(c => c.Amount) ?? 0m;
        var waiting = obligation?.Contributions.Where(c => c.Status == WaitingStatus).Sum(c => c.Amount) ?? 0m;

        if (!await IsInvolvedAsync(fund.FundId, target.GroupMemberId))
        {
            ModelState.AddModelError(string.Empty, $"{target.Name} is not included in this subclass.");
        }
        else if (fund.Status != "Active")
        {
            ModelState.AddModelError(string.Empty, ClosedForPaymentsMessage(fund.Status, "payments"));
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
            if (!MoneyInput.TryParse(amountText, out amount) || amount <= 0m)
            {
                ModelState.AddModelError(nameof(model.Amount), "Enter a valid amount greater than zero, e.g. 1,000 or 1,000.50.");
            }
            else if (decimal.Round(amount, 2) != amount)
            {
                ModelState.AddModelError(nameof(model.Amount), "Use at most two decimal places.");
            }
            else if (expected.HasValue && expected.Value > 0m)
            {
                // Approved AND pending payments both count, so one payment is never entered twice.
                var maxNow = expected.Value - approved - waiting;
                if (maxNow <= 0m)
                {
                    ModelState.AddModelError(string.Empty, waiting > 0m
                        ? "The rest of this balance is already covered by a submission waiting for approval. Approve or reject it first."
                        : "This member has already paid in full.");
                }
                else if (amount > maxNow)
                {
                    ModelState.AddModelError(nameof(model.Amount), $"You can record at most {DashboardFormat.Money(maxNow)} more.");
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

        var reference = (model.Reference ?? string.Empty).Trim();

        if (!ModelState.IsValid)
        {
            return await ReshowMemberContributionAsync(membership, fund.FundId, target.GroupMemberId, model);
        }

        var now = DateTime.UtcNow;

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // The checks above ran BEFORE the transaction. Take the Subclass row lock first (see LockFundAsync),
            // then check status, membership and the remaining balance again on the latest committed data, so two
            // admins recording at once (or a member submitting meanwhile) can never push it over what is owed.
            var locked = await LockFundAsync(fund.FundId, fund.GroupId);

            string? refusal = null;
            var refusalField = string.Empty;
            ObligationState? state = null;
            decimal? expectedNow = null;

            if (locked == null)
            {
                refusal = "This subclass no longer exists.";
            }
            else if (locked.Status != "Active")
            {
                refusal = ClosedForPaymentsMessage(locked.Status, "payments");
            }
            else if (!await IsInvolvedAsync(fund.FundId, target.GroupMemberId))
            {
                refusal = $"{target.Name} is not included in this subclass.";
            }
            else
            {
                // Same rule as the check above: approved AND waiting payments may not exceed what is owed.
                state = await ReadObligationStateAsync(fund.FundId, target.GroupMemberId);
                expectedNow = state != null
                    ? state.ExpectedAmount
                    : FallbackExpected(locked.ContributionType, locked.AmountPerPeriod);

                if (expectedNow == null || expectedNow <= 0m)
                {
                    refusal = "No amount per member has been set for this subclass yet.";
                }
                else
                {
                    var waitingNow = state?.Waiting ?? 0m;
                    var maxNow = expectedNow.Value - (state?.Approved ?? 0m) - waitingNow;
                    if (maxNow <= 0m)
                    {
                        refusal = waitingNow > 0m
                            ? "The rest of this balance is already covered by a submission waiting for approval. Approve or reject it first."
                            : "This member has already paid in full.";
                    }
                    else if (amount > maxNow)
                    {
                        refusal = $"You can record at most {DashboardFormat.Money(maxNow)} more.";
                        refusalField = nameof(model.Amount);
                    }
                }
            }

            if (refusal != null)
            {
                // Nothing was written: no obligation, payment, ledger row, log or notification.
                await SafeRollbackAsync(transaction);
                _db.ChangeTracker.Clear();
                ModelState.AddModelError(refusalField, refusal);
                return await ReshowMemberContributionAsync(membership, fund.FundId, target.GroupMemberId, model);
            }

            // Re-read under the lock: reuse the obligation if it exists now, create it only if it really doesn't.
            Obligation obligationNow;
            if (state != null)
            {
                obligationNow = await _db.Obligations.FirstAsync(o => o.ObligationId == state.ObligationId);
            }
            else
            {
                obligationNow = new Obligation
                {
                    FundId = fund.FundId,
                    GroupMemberId = target.GroupMemberId,
                    ExpectedAmount = expectedNow!.Value,
                    CreatedAt = now
                };
                _db.Obligations.Add(obligationNow);
            }

            await AddApprovedPaymentAsync(
                obligationNow, fund.GroupId, fund.FundId, fund.Name, target.Name, amount, paymentDate,
                reference.Length > 0 ? reference : null,
                $"Recorded a payment of {DashboardFormat.Money(amount)} from {target.Name} for \"{fund.Name}\".",
                target.UserId, membership.Group.Name);

            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            // DbException too: the Subclass row lock is a raw UPDATE, whose errors are not DbUpdateException.
            _log.LogError(ex, "Recording a payment in subclass {FundId} failed and was rolled back.", fund.FundId);
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();

            ModelState.AddModelError(string.Empty, "We couldn't record the payment. Please try again.");
            return await ReshowMemberContributionAsync(membership, fund.FundId, target.GroupMemberId, model);
        }

        TempData["Success"] = $"Recorded {DashboardFormat.Money(amount)} from {target.Name}.";
        return RedirectToAction(nameof(MemberContribution), new { id = fund.FundId, memberId = target.GroupMemberId });
    }

    // =====================================================================
    // MARK A MEMBER AS PAID  (POST, Owner/Admin only)
    // The checkbox in the Member Contribution List. It records the member's remaining balance as
    // ONE payment through the same steps "Record Payment" uses (an Approved Contribution, its
    // Income FinancialTransaction and an ActivityLog row, saved together).
    // Safe against duplicates: everything is re-read inside a serializable transaction, nothing is
    // recorded when the balance already changed, the member is fully paid, or a submission is
    // waiting for approval (the admin has to approve or reject that first).
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkMemberPaid(MarkPaidViewModel model)
    {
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

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // The member must be an active member of THIS group (the id comes from the browser).
        var target = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupMemberId == model.GroupMemberId && m.GroupId == fund.GroupId && m.IsActive)
            .Select(m => new { m.GroupMemberId, m.UserId, Name = m.User.FullName })
            .FirstOrDefaultAsync();

        if (target == null)
        {
            return NotFound();
        }

        // Back to the Subclass page with the member list open again.
        IActionResult Back(string? error = null, string? success = null)
        {
            if (error != null)
            {
                TempData["Error"] = error;
            }

            if (success != null)
            {
                TempData["Success"] = success;
            }

            TempData["OpenMemberList"] = true;
            return RedirectToAction(nameof(Subclass), new { id = fund.FundId });
        }

        if (!await IsInvolvedAsync(fund.FundId, target.GroupMemberId))
        {
            return Back(error: $"{target.Name} is not included in this subclass. Nothing was recorded.");
        }

        if (fund.Status != "Active")
        {
            return Back(error: ClosedForPaymentsMessage(fund.Status, "payments"));
        }

        // The date: the admin's own "today" (sent by the page), never in the future.
        var paymentDate = DateOnly.FromDateTime(DateTime.UtcNow);
        if (DateOnly.TryParseExact((model.PaymentDate ?? string.Empty).Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var sentDate)
            && sentDate <= DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)))
        {
            paymentDate = sentDate;
        }

        var now = DateTime.UtcNow;
        decimal amount;

        await using var transaction = await _db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        try
        {
            // FIRST statement: lock the Subclass row, like archiving and every other payment action, and check
            // again that it is still Active (it may have been archived after the check above). Taking this
            // lock first keeps the lock order the same everywhere, so these actions can't deadlock each other.
            var locked = await LockFundAsync(fund.FundId, fund.GroupId);
            if (locked == null || locked.Status != "Active")
            {
                await SafeRollbackAsync(transaction);
                return Back(error: locked == null
                    ? "This subclass no longer exists. Nothing was recorded."
                    : ClosedForPaymentsMessage(locked.Status, "payments") + " Nothing was recorded.");
            }

            // The member selection may have been edited since the check above (editing takes the same lock).
            if (!await IsInvolvedAsync(fund.FundId, target.GroupMemberId))
            {
                await SafeRollbackAsync(transaction);
                return Back(error: $"{target.Name} is not included in this subclass. Nothing was recorded.");
            }

            // Read again INSIDE the transaction, after the lock, so two quick clicks (or any other payment
            // action) can never both pay the same balance.
            var obligation = await _db.Obligations
                .Include(o => o.Contributions)
                .FirstOrDefaultAsync(o => o.FundId == fund.FundId && o.GroupMemberId == target.GroupMemberId);

            // The Subclass's amount as it is now (read under the lock), not the copy read before the transaction.
            decimal? expected = obligation != null
                ? obligation.ExpectedAmount
                : FallbackExpected(locked.ContributionType, locked.AmountPerPeriod);

            var approved = obligation?.Contributions.Where(c => c.Status == ApprovedStatus).Sum(c => c.Amount) ?? 0m;
            var waiting = obligation?.Contributions.Where(c => c.Status == WaitingStatus).Sum(c => c.Amount) ?? 0m;

            if (expected == null || expected <= 0m)
            {
                return Back(error: "No amount per member has been set for this subclass yet.");
            }

            var remaining = expected.Value - approved;
            if (remaining <= 0m)
            {
                return Back(error: $"{target.Name} has already paid in full. Nothing was recorded.");
            }

            if (waiting > 0m)
            {
                return Back(error: $"{target.Name} has a submission waiting for approval. Approve or reject it first (View / Manage). Nothing was recorded.");
            }

            // The balance the admin saw must still be the balance now.
            if (!decimal.TryParse((model.AmountLeft ?? string.Empty).Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seen)
                || seen != remaining)
            {
                return Back(error: $"{target.Name}'s balance changed. Check the list and try again. Nothing was recorded.");
            }

            amount = remaining;

            if (obligation == null)
            {
                obligation = new Obligation
                {
                    FundId = fund.FundId,
                    GroupMemberId = target.GroupMemberId,
                    ExpectedAmount = expected.Value,
                    CreatedAt = now
                };
                _db.Obligations.Add(obligation);
            }

            await AddApprovedPaymentAsync(
                obligation, fund.GroupId, fund.FundId, fund.Name, target.Name, amount, paymentDate,
                "Marked as paid from the member list",
                $"Marked {target.Name} as paid: recorded the remaining {DashboardFormat.Money(amount)} for \"{fund.Name}\".",
                target.UserId, membership.Group.Name);

            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            // The original error is logged; the rollback can't hide it (the server may already have ended it).
            _log.LogError(ex, "Marking member {GroupMemberId} as paid in subclass {FundId} failed and was rolled back.", target.GroupMemberId, fund.FundId);
            await SafeRollbackAsync(transaction);

            _db.ChangeTracker.Clear();
            return Back(error: "We couldn't record the payment. Nothing was saved. Please try again.");
        }

        return Back(success: $"Recorded {DashboardFormat.Money(amount)} from {target.Name}. Marked as paid.");
    }

    // The steps shared by "Record Payment" and the member-list checkbox: one Approved Contribution
    // (the admin is the reviewer), its Income FinancialTransaction and an ActivityLog row.
    // The caller owns the database transaction and has already added a new Obligation to the context.
    private async Task AddApprovedPaymentAsync(
        Obligation obligation, int groupId, int fundId, string fundName, string memberName,
        decimal amount, DateOnly paymentDate, string? reference, string logDetails,
        string memberUserId, string groupName)
    {
        var userId = CurrentUserId;
        var now = DateTime.UtcNow;

        var contribution = new Contribution
        {
            Obligation = obligation,
            Amount = amount,
            PaymentDate = paymentDate,
            Remarks = reference,
            Status = ApprovedStatus,
            SubmittedById = userId,
            ReviewedById = userId,
            ReviewedAt = now,
            CreatedAt = now
        };
        _db.Contributions.Add(contribution);
        await _db.SaveChangesAsync();   // gives the Contribution its id

        _db.FinancialTransactions.Add(new FinancialTransaction
        {
            GroupId = groupId,
            FundId = fundId,
            ContributionId = contribution.ContributionId,
            Type = "Income",
            Amount = amount,
            Description = Truncate($"Contribution from {memberName} to \"{fundName}\"", 200),
            TransactionDate = paymentDate,
            RecordedById = userId,
            CreatedAt = now
        });

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = groupId,
            UserId = userId,
            Action = "Recorded",
            EntityType = "Contribution",
            EntityId = contribution.ContributionId,
            Details = Truncate(logDetails, 500),
            CreatedAt = now
        });

        // The member whose payment the admin recorded hears about it (not if they recorded their own).
        if (memberUserId != userId)
        {
            var adminName = await CurrentUserNameAsync();
            await _notifications.AddForUserAsync(
                memberUserId, groupId, NotificationTypes.PaymentRecorded,
                "Payment recorded",
                $"{adminName} recorded a payment of {DashboardFormat.Money(amount)} for you in \"{fundName}\" ({groupName}).",
                Url.Action(nameof(Subclass), "Dashboard", new { id = fundId }));
        }

        await _db.SaveChangesAsync();
    }

    // Notifications for an approved/rejected submission. They are only added to the context here;
    // the caller's SaveChanges saves them together with the review itself.
    //  - the member who made the contribution (their own contribution only), unless they reviewed it
    //  - the group's Owner, unless the Owner reviewed it or is the member (no duplicates)
    private async Task AddReviewNotificationsAsync(
        Contribution contribution, Fund fund, string groupName, string reviewerName, bool approved)
    {
        var actorId = CurrentUserId;
        var member = contribution.Obligation.GroupMember;
        var verb = approved ? "approved" : "rejected";
        var type = approved ? NotificationTypes.ContributionApproved : NotificationTypes.ContributionRejected;
        var title = approved ? "Contribution approved" : "Contribution rejected";
        var amount = DashboardFormat.Money(contribution.Amount);

        if (member.IsActive && member.UserId != actorId)
        {
            await _notifications.AddForUserAsync(
                member.UserId, fund.GroupId, type, title,
                $"Your contribution of {amount} to \"{fund.Name}\" in {groupName} was {verb}.",
                Url.Action(nameof(Subclass), "Dashboard", new { id = fund.FundId }));
        }

        await _notifications.AddForGroupOwnerAsync(
            fund.GroupId, new[] { actorId, member.UserId }, type, title,
            $"{reviewerName} {verb} {member.User.FullName}'s contribution of {amount} to \"{fund.Name}\" in {groupName}.",
            Url.Action(nameof(MemberContribution), "Dashboard", new { id = fund.FundId, memberId = member.GroupMemberId }));
    }

    // =====================================================================
    // EDIT SUBCLASS  (POST, Owner/Admin only)
    // Title, description, amount per member, target amount, due date and status.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditSubclass(EditSubclassViewModel model)
    {
        // The FundId comes from the browser: only a hint until the membership and role are checked.
        var fundRef = await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == model.FundId)
            .Select(f => new { f.FundId, f.GroupId })
            .FirstOrDefaultAsync();

        if (fundRef == null)
        {
            return NotFound();
        }

        var membership = await GetMembershipAsync(fundRef.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // Lock the Subclass row FIRST (see LockFundAsync) and only then load and validate it. Everything below
        // (its status, the payments that limit the new amount, who has payment records) is therefore read as it
        // is now, and no archive, payment or other edit for this Subclass can land before this edit is saved.
        // Without it, a form opened while the Subclass was Active could, once saved, overwrite an Archive that
        // happened in the meantime (Status back to Active/Closed), or lower the amount below a new payment.
        await using var transaction = await _db.Database.BeginTransactionAsync();

        var locked = await LockFundAsync(fundRef.FundId, fundRef.GroupId);
        if (locked == null)
        {
            await SafeRollbackAsync(transaction);
            TempData["Error"] = "That subclass no longer exists. Nothing was saved.";
            return RedirectToAction(nameof(Index), new { id = fundRef.GroupId });
        }

        // An archived Subclass is history only: editing it could reopen it (Status back to Active).
        // Restoring is a separate, explicit action.
        if (locked.Status == ArchivedStatus)
        {
            await SafeRollbackAsync(transaction);
            TempData["Error"] = "This subclass is archived, so it can't be edited. Nothing was saved.";
            return RedirectToAction(nameof(Subclass), new { id = fundRef.FundId });
        }

        var fund = await _db.Funds
            .Include(f => f.Obligations).ThenInclude(o => o.Contributions)
            .Include(f => f.FundMembers)
            .FirstAsync(f => f.FundId == fundRef.FundId);

        var name = (model.Name ?? string.Empty).Trim();
        var description = (model.Description ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            ModelState.AddModelError(nameof(model.Name), "Enter a title for the subclass.");
        }
        else if (await _db.Funds.AnyAsync(f => f.GroupId == fund.GroupId && f.FundId != fund.FundId && f.Name == name))
        {
            ModelState.AddModelError(nameof(model.Name), await DuplicateNameMessageAsync(fund.GroupId, name, fund.FundId));
        }

        // Status
        var status = string.IsNullOrWhiteSpace(model.Status) ? fund.Status : model.Status.Trim();
        if (status != "Active" && status != "Closed")
        {
            ModelState.AddModelError(nameof(model.Status), "Choose Active or Closed.");
        }

        // Contribution frequency. Left empty by an older form, it keeps what the Subclass already has.
        var frequency = string.IsNullOrWhiteSpace(model.Frequency)
            ? SubclassFrequency.FromFund(fund.Frequency)
            : SubclassFrequency.Normalize(model.Frequency);
        if (frequency == null)
        {
            ModelState.AddModelError(nameof(model.Frequency), "Choose a contribution frequency.");
        }

        // The most any one member has already paid or submitted. The new amount may not go below it.
        var committed = fund.Obligations
            .Select(o => o.Contributions.Where(c => c.Status == ApprovedStatus || c.Status == WaitingStatus).Sum(c => c.Amount))
            .DefaultIfEmpty(0m)
            .Max();

        // Amount per member: what each member owes for this Subclass, whatever its frequency.
        decimal? amountPerMember = fund.AmountPerPeriod;
        var editsAmount = true;
        if (editsAmount)
        {
            var amountText = (model.AmountPerMember ?? string.Empty).Trim();
            if (amountText.Length == 0)
            {
                if (fund.Obligations.Count > 0)
                {
                    ModelState.AddModelError(nameof(model.AmountPerMember), "The amount can't be removed once members have payment records.");
                }
                amountPerMember = null;
            }
            else if (!TryParseMoney(amountText, out var parsed))
            {
                ModelState.AddModelError(nameof(model.AmountPerMember), "Enter a valid amount greater than zero (e.g. 1,000 or 1,000.50), with at most two decimal places.");
            }
            else if (parsed < committed)
            {
                ModelState.AddModelError(nameof(model.AmountPerMember), $"A member has already paid or submitted {DashboardFormat.Money(committed)}, so the amount can't be lower than that.");
            }
            else
            {
                amountPerMember = parsed;
            }
        }

        // Target amount (optional)
        decimal? targetAmount = null;
        var targetText = (model.TargetAmount ?? string.Empty).Trim();
        if (targetText.Length > 0)
        {
            if (!TryParseMoney(targetText, out var parsedTarget))
            {
                ModelState.AddModelError(nameof(model.TargetAmount), "Enter a valid amount greater than zero (e.g. 1,000 or 1,000.50), with at most two decimal places.");
            }
            else
            {
                targetAmount = parsedTarget;
            }
        }

        // Due date (optional)
        DateOnly? dueDate = null;
        var dueText = (model.DueDate ?? string.Empty).Trim();
        if (dueText.Length > 0)
        {
            if (!DateOnly.TryParseExact(dueText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDue))
            {
                ModelState.AddModelError(nameof(model.DueDate), "Choose a valid date.");
            }
            else
            {
                dueDate = parsedDue;
            }
        }

        // Select Members: members who already have payments stay in the Subclass whatever was ticked.
        var memberIds = await ValidGroupMemberIdsAsync(fund.GroupId, model.MemberIds);
        var keepMemberIds = fund.Obligations
            .Where(o => o.Contributions.Count > 0)
            .Select(o => o.GroupMemberId);
        memberIds = memberIds.Union(keepMemberIds).ToList();
        if (memberIds.Count == 0)
        {
            ModelState.AddModelError(nameof(model.MemberIds), "Select at least one member for this subclass.");
        }

        if (!ModelState.IsValid)
        {
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();
            return await ReshowEditSubclassAsync(membership, fund.FundId, model);
        }

        var userId = CurrentUserId;
        var now = DateTime.UtcNow;
        var actorName = await CurrentUserNameAsync();

        try
        {
            fund.Name = name;
            fund.Description = description;
            fund.TargetAmount = targetAmount;
            fund.EndDate = dueDate;
            fund.Status = status;

            // A frequency only labels the Subclass; it does not create any payments.
            var oneTime = frequency == SubclassFrequency.OneTime;
            fund.ContributionType = oneTime ? "OneTime" : "Recurring";
            fund.Frequency = oneTime ? null : frequency;

            // Save the selected members (add the new ones, remove the ones that were unticked).
            foreach (var old in fund.FundMembers.Where(fm => !memberIds.Contains(fm.GroupMemberId)).ToList())
            {
                _db.FundMembers.Remove(old);
            }
            var already = fund.FundMembers.Select(fm => fm.GroupMemberId).ToHashSet();
            foreach (var memberId in memberIds.Where(id => !already.Contains(id)))
            {
                fund.FundMembers.Add(new FundMember { GroupMemberId = memberId });
            }

            if (editsAmount)
            {
                fund.AmountPerPeriod = amountPerMember;

                // Obligations store the total each member owes. Keep them in step with the new
                // amount (it was checked above that nobody has paid more than it).
                if (amountPerMember.HasValue)
                {
                    foreach (var obligation in fund.Obligations)
                    {
                        obligation.ExpectedAmount = amountPerMember.Value;
                    }
                }
            }

            // Everyone else in the group is told, but only when something really changed
            // (saving the form without changes is not news).
            if (_db.ChangeTracker.HasChanges())
            {
                await _notifications.AddForGroupMembersAsync(
                    fund.GroupId, userId, NotificationTypes.SubclassUpdated,
                    "Subclass updated",
                    $"{actorName} updated the subclass \"{name}\" in {membership.Group.Name}.",
                    Url.Action(nameof(Subclass), "Dashboard", new { id = fund.FundId }));
            }

            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = fund.GroupId,
                UserId = userId,
                Action = "Updated",
                EntityType = "Fund",
                EntityId = fund.FundId,
                Details = $"Updated the subclass \"{name}\".",
                CreatedAt = now
            });

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            _log.LogError(ex, "Editing subclass {FundId} failed and was rolled back.", fund.FundId);
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();

            ModelState.AddModelError(string.Empty, "We couldn't save the changes. Please try again.");
            return await ReshowEditSubclassAsync(membership, fund.FundId, model);
        }

        TempData["Success"] = $"\"{name}\" was updated.";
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
            ModelState.AddModelError(nameof(model.Name), await DuplicateNameMessageAsync(model.GroupId, name, null));
        }

        // Contribution frequency (saved in Fund.Frequency; a one-time Subclass keeps it empty).
        // It only labels the Subclass: no recurring payments are generated.
        var frequency = SubclassFrequency.Normalize(model.Frequency);
        if (frequency == null)
        {
            ModelState.AddModelError(nameof(model.Frequency), "Choose a contribution frequency.");
        }
        var oneTime = frequency == SubclassFrequency.OneTime;

        // Status
        var status = string.IsNullOrWhiteSpace(model.Status) ? "Active" : model.Status.Trim();
        if (status != "Active" && status != "Closed")
        {
            ModelState.AddModelError(nameof(model.Status), "Choose Active or Closed.");
        }

        // Amount per member (optional here, but members can't pay until it is set)
        decimal? amountPerMember = null;
        var amountText = (model.AmountPerMember ?? string.Empty).Trim();
        if (amountText.Length > 0)
        {
            if (!TryParseMoney(amountText, out var parsedAmount))
            {
                ModelState.AddModelError(nameof(model.AmountPerMember), "Enter a valid amount greater than zero (e.g. 1,000 or 1,000.50), with at most two decimal places.");
            }
            else
            {
                amountPerMember = parsedAmount;
            }
        }

        // Target amount (optional)
        decimal? targetAmount = null;
        var targetText = (model.TargetAmount ?? string.Empty).Trim();
        if (targetText.Length > 0)
        {
            if (!TryParseMoney(targetText, out var parsedTarget))
            {
                ModelState.AddModelError(nameof(model.TargetAmount), "Enter a valid amount greater than zero (e.g. 1,000 or 1,000.50), with at most two decimal places.");
            }
            else
            {
                targetAmount = parsedTarget;
            }
        }

        // Due date (optional)
        DateOnly? dueDate = null;
        var dueText = (model.DueDate ?? string.Empty).Trim();
        if (dueText.Length > 0)
        {
            if (!DateOnly.TryParseExact(dueText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDue))
            {
                ModelState.AddModelError(nameof(model.DueDate), "Choose a valid date.");
            }
            else
            {
                dueDate = parsedDue;
            }
        }

        // Select Members: only active members of THIS group count; at least one is needed.
        var memberIds = await ValidGroupMemberIdsAsync(membership.GroupId, model.MemberIds);
        if (memberIds.Count == 0)
        {
            ModelState.AddModelError(nameof(model.MemberIds), "Select at least one member for this subclass.");
        }

        if (!ModelState.IsValid)
        {
            return await ReshowDashboardAsync(membership, model);
        }

        var userId = CurrentUserId;
        var now = DateTime.UtcNow;
        var actorName = await CurrentUserNameAsync();

        // SemesterId and StartDate stay empty (they are optional); everything the form collects is saved.
        var fund = new Fund
        {
            GroupId = membership.GroupId,
            Name = name,
            Description = description,
            ContributionType = oneTime ? "OneTime" : "Recurring",
            Frequency = oneTime ? null : frequency,
            AmountPerPeriod = amountPerMember,
            TargetAmount = targetAmount,
            EndDate = dueDate,
            Status = status,
            CreatedById = userId,
            CreatedAt = now
        };

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            foreach (var memberId in memberIds)
            {
                fund.FundMembers.Add(new FundMember { GroupMemberId = memberId });
            }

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

            // The members selected for this subclass (not the person who created it) are told about it.
            var toNotify = await _db.GroupMembers
                .AsNoTracking()
                .Where(m => memberIds.Contains(m.GroupMemberId) && m.UserId != userId)
                .Select(m => m.UserId)
                .ToListAsync();
            foreach (var recipient in toNotify)
            {
                await _notifications.AddForUserAsync(
                    recipient, membership.GroupId, NotificationTypes.SubclassCreated,
                    "New subclass created",
                    $"{actorName} created the subclass \"{name}\" in {membership.Group.Name}.",
                    Url.Action(nameof(Subclass), "Dashboard", new { id = fund.FundId }));
            }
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

    // The REAL permission: the role stored in the database. Use this to authorize actions.
    private static bool IsAdmin(GroupMember membership) =>
        membership.Role == GroupRoles.Owner || membership.Role == GroupRoles.Admin;

    // What the page SHOWS: an Owner/Admin sees Admin View unless they switched to Member View.
    // This is a display choice only. It is never used to grant anything.
    private bool IsAdminView(GroupMember membership) =>
        IsAdmin(membership) && !DashboardViewMode.IsMemberView(Request, membership.GroupId);

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text.Substring(0, maxLength);

    // A money amount typed in a form: greater than zero, at most two decimals, and small enough
    // for the decimal(18,2) database columns.
    // Commas are accepted only as thousands separators ("1,000.50"); see MoneyInput.
    private static bool TryParseMoney(string text, out decimal value) =>
        MoneyInput.TryParse(text, out value)
        && value > 0m
        && decimal.Round(value, 2) == value
        && value <= 1_000_000_000m;

    // The signed-in user's ACTIVE membership of a group that is not in Trash.
    // null means "not allowed", whether the group exists or not.
    private async Task<GroupMember?> GetMembershipAsync(int groupId)
    {
        var userId = CurrentUserId;

        var membership = await _db.GroupMembers
            .AsNoTracking()
            .Include(m => m.Group).ThenInclude(g => g.Owner)
            .FirstOrDefaultAsync(m => m.GroupId == groupId
                                      && m.UserId == userId
                                      && m.IsActive
                                      && m.Group.DeletedAt == null);

        // The summary box on every group page shows the owner's picture; this is where it comes from.
        ViewData["OwnerImagePath"] = membership?.Group.Owner.ProfileImagePath;

        // ...and the same figure cards as the Dashboard. _Banner calls this loader only when the page did not
        // bring its own cards (every page except the Dashboard), so nothing is calculated twice.
        // It is built from THIS membership, so it can only ever return the figures of the page's own group.
        ViewData["BannerStatsLoader"] = membership == null
            ? null
            : (Func<Task<DashboardBannerViewModel>>)(() => BuildBannerStatsAsync(membership));
        return membership;
    }

    // The summary-box figure cards for a group page. Reuses BuildDashboardAsync, the code the Dashboard itself
    // uses, so the numbers are identical: Admin view = 4 group cards, Member view = 3 personal cards.
    private async Task<DashboardBannerViewModel> BuildBannerStatsAsync(GroupMember membership)
    {
        var d = await BuildDashboardAsync(membership, null, null);

        return d.IsAdmin
            ? new DashboardBannerViewModel
            {
                StatsLabel = "Group overview",
                Stats = new List<KeyValuePair<string, string>>
                {
                    new("Total Collected", DashboardFormat.Money(d.TotalIncome)),
                    new("Total Expenses", DashboardFormat.Money(d.TotalExpenses)),
                    new("Subclasses", d.SubclassCount.ToString()),
                    new("Members", d.MemberCount.ToString())
                }
            }
            : new DashboardBannerViewModel
            {
                StatsLabel = "My contributions",
                Stats = new List<KeyValuePair<string, string>>
                {
                    new("My Total Contribution", DashboardFormat.Money(d.MyTotalContribution)),
                    new("Amount Left to Pay", DashboardFormat.Money(d.AmountLeftToPay)),
                    new("Waiting for Approval", DashboardFormat.Money(d.WaitingForApproval))
                }
            };
    }

    // After a failed create, show the Admin dashboard again with the modal open.
    private async Task<IActionResult> ReshowDashboardAsync(GroupMember membership, CreateSubclassViewModel form)
    {
        ViewData["OpenModal"] = "create";
        ViewData["CreateForm"] = form;
        // The create form only exists in Admin View, so the page comes back in Admin View.
        var page = await BuildDashboardAsync(membership, null, null, forceAdminView: true);
        // Keep exactly the members the admin had ticked.
        page.PickerMembers = await BuildMemberPickerAsync(membership.GroupId, null, form.MemberIds ?? new List<int>());
        return View("Admin", page);
    }

    // After a failed edit, show the Subclass page again (Admin View) with the Edit popup open.
    private async Task<IActionResult> ReshowEditSubclassAsync(GroupMember membership, int fundId, EditSubclassViewModel form)
    {
        ViewData["OpenModal"] = "edit";
        ViewData["EditForm"] = form;
        var page = await BuildSubclassAsync(membership, fundId, forceAdminView: true);
        page.PickerMembers = await BuildMemberPickerAsync(membership.GroupId, fundId, form.MemberIds ?? new List<int>());
        return View("Subclass", page);
    }

    // After a failed "Record Payment", show the member's page again with the popup open.
    private async Task<IActionResult> ReshowMemberContributionAsync(GroupMember membership, int fundId, int groupMemberId, RecordPaymentViewModel form)
    {
        ViewData["OpenModal"] = "record";
        ViewData["RecordForm"] = form;

        var model = await BuildMemberContributionAsync(membership, fundId, groupMemberId);
        if (model == null)
        {
            return NotFound();
        }

        return View("MemberContribution", model);
    }

    // After a failed contribution, show the Subclass page again with the popup open.
    private async Task<IActionResult> ReshowSubclassAsync(GroupMember membership, int fundId, AddContributionViewModel form)
    {
        ViewData["OpenModal"] = "contribution";
        ViewData["ContributionForm"] = form;
        return View("Subclass", await BuildSubclassAsync(membership, fundId));
    }

    // A member who has not paid yet has no Obligation row. When the Subclass has an amount per
    // member set, that amount is what they owe (whatever the contribution frequency, because no
    // recurring payments are generated); otherwise nothing is known yet.
    private static decimal? FallbackExpected(string contributionType, decimal? amountPerPeriod) =>
        amountPerPeriod > 0m ? amountPerPeriod : null;

    // Only APPROVED payments count toward "paid".
    //   Paid                 approved payments reach (or pass) the amount to pay
    //   Partially Paid       some approved payment, but not enough yet
    //   Waiting for Approval nothing approved yet, and a submission is waiting
    //   Unpaid               nothing approved and nothing waiting
    // A pending submission never hides a partial payment: a member with an approved partial
    // payment stays "Partially Paid", and the pending amount is shown next to it (see the views).
    private static (string Key, string Label) PaymentStatus(decimal? expected, decimal approved, decimal waiting)
    {
        if (expected == null || expected <= 0m)
        {
            return ("none", "\u2014");
        }

        if (approved >= expected.Value)
        {
            return ("paid", "Paid");
        }

        if (approved > 0m)
        {
            return ("partial", "Partially Paid");
        }

        return waiting > 0m ? ("waiting", "Waiting for Approval") : ("unpaid", "Unpaid");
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
    private async Task<SubclassDetailsViewModel> BuildSubclassAsync(GroupMember membership, int fundId, bool forceAdminView = false)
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
        model.IsAdmin = forceAdminView || IsAdminView(membership);

        model.Collected = await _db.Contributions
            .AsNoTracking()
            .Where(c => c.Status == ApprovedStatus && c.Obligation.FundId == fundId)
            .SumAsync(c => c.Amount);

        model.TotalFunds = await _db.FinancialTransactions
            .AsNoTracking()
            .Where(t => t.FundId == fundId)
            .SumAsync(t => t.Type == "Income" ? t.Amount : -t.Amount);

        if (model.IsAdmin)
        {
            model.PendingCount = await _db.Contributions
                .AsNoTracking()
                .CountAsync(c => c.Status == WaitingStatus && c.Obligation.FundId == fundId);

            // For the Delete Subclass popup: what "permanently delete" would remove.
            model.RecordContributionCount = await _db.Contributions
                .AsNoTracking()
                .CountAsync(c => c.Obligation.FundId == fundId);
            model.RecordTransactionCount = await SubclassTransactions(membership.GroupId, fundId)
                .AsNoTracking()
                .CountAsync();
        }

        // ----- Who owes what: active members of THIS group, plus their obligations for this Subclass -----
        var involved = await InvolvedMemberIdsAsync(fundId);   // null = everybody (see Select Members)

        var members = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == membership.GroupId && m.IsActive)
            .Select(m => new { m.GroupMemberId, Name = m.User.FullName })
            .ToListAsync();

        if (involved != null)
        {
            // Only the members selected for this Subclass are involved (members who already paid stay in it).
            members = members.Where(m => involved.Contains(m.GroupMemberId)).ToList();
        }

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
            var waiting = obligation?.Waiting ?? 0m;
            var (key, label) = PaymentStatus(expected, approved, waiting);

            var row = new SubclassMemberRowViewModel
            {
                MemberId = member.GroupMemberId,
                Name = member.Name,
                AmountToPay = expected,
                AmountPaid = approved,
                PendingAmount = waiting,
                AmountLeft = expected.HasValue ? Math.Max(0m, expected.Value - approved) : null,
                StatusKey = key,
                StatusLabel = label
            };

            // The Admin View checkbox: only an unpaid or partially paid member of an open Subclass,
            // with nothing waiting for approval, can be ticked.
            if (model.IsAdmin)
            {
                if (key == "paid")
                {
                    row.MarkPaidNote = "Paid in full";
                }
                else if (model.Status != "Active")
                {
                    row.MarkPaidNote = model.Status == ArchivedStatus ? "This subclass is archived" : "This subclass is closed";
                }
                else if (expected == null || expected <= 0m)
                {
                    row.MarkPaidNote = "No amount per member has been set";
                }
                else if (waiting > 0m)
                {
                    row.MarkPaidNote = "A submission is waiting for approval. Review it with View / Manage first";
                }
                else
                {
                    row.CanMarkPaid = true;
                }
            }

            model.Members.Add(row);
        }

        // ----- The signed-in member's own payment -----
        byMember.TryGetValue(membership.GroupMemberId, out var mine);
        var iAmInvolved = involved == null || involved.Contains(membership.GroupMemberId);
        decimal? myExpected = mine != null ? mine.ExpectedAmount : (iAmInvolved ? fallback : null);

        model.MyAmountToPay = myExpected;
        model.MyPaid = mine?.Approved ?? 0m;
        model.MyWaiting = mine?.Waiting ?? 0m;
        (model.MyStatusKey, model.MyStatusLabel) = PaymentStatus(myExpected, model.MyPaid, model.MyWaiting);

        if (!iAmInvolved)
        {
            model.AddContributionNote = "You are not included in this subclass.";
        }
        else if (model.Status != "Active")
        {
            model.AddContributionNote = model.Status == ArchivedStatus
                ? "This subclass is archived, so it can't take new contributions."
                : "This subclass is closed, so it can't take new contributions.";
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

        if (model.IsAdmin)
        {
            model.PickerMembers = await BuildMemberPickerAsync(membership.GroupId, fundId);
        }

        return model;
    }

    private async Task<DashboardViewModel> BuildDashboardAsync(GroupMember membership, string? search, string? sort, bool forceAdminView = false)
    {
        var groupId = membership.GroupId;
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var sortKey = sort == "name_desc" ? "name_desc" : "name_asc";

        var model = new DashboardViewModel
        {
            GroupId = groupId,
            GroupName = membership.Group.Name,
            OwnerName = membership.Group.Owner.FullName,
            OwnerImagePath = membership.Group.Owner.ProfileImagePath,
            Role = membership.Role,
            IsAdmin = forceAdminView || IsAdminView(membership),
            Search = term,
            Sort = sortKey
        };

        // ----- Subclasses of THIS group only (archived ones are history, not part of the list) -----
        var allFunds = _db.Funds.AsNoTracking().Where(f => f.GroupId == groupId && f.Status != ArchivedStatus);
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

        if (model.IsAdmin)
        {
            // Create Subclass > Select Members: everybody is ticked at first.
            model.PickerMembers = await BuildMemberPickerAsync(groupId, null);

            // Member count for the Admin summary card (Total Collected / Expenses reuse the figures above).
            model.MemberCount = await _db.GroupMembers.CountAsync(m => m.GroupId == groupId && m.IsActive);

            // "Archived Subclasses" section (read-only figures; restoring / deleting re-checks everything on the server).
            model.ArchivedSubclasses = await BuildArchivedSubclassesAsync(groupId);
        }

        // ----- Personal overview: ONLY the signed-in user's own obligations and contributions -----
        // Shown in both views (the Admin dashboard has the same three cards). Never group-wide data.
        {
            var mine = await _db.Obligations
                .AsNoTracking()
                .Where(o => o.GroupMemberId == membership.GroupMemberId && o.Fund.GroupId == groupId)
                .Select(o => new
                {
                    o.ExpectedAmount,
                    Archived = o.Fund.Status == ArchivedStatus,
                    Approved = o.Contributions
                        .Where(c => c.Status == ApprovedStatus)
                        .Sum(c => (decimal?)c.Amount) ?? 0m,
                    Waiting = o.Contributions
                        .Where(c => c.Status == WaitingStatus)
                        .Sum(c => (decimal?)c.Amount) ?? 0m
                })
                .ToListAsync();

            // Money already paid into an archived Subclass still counts as the member's contribution.
            model.MyTotalContribution = mine.Sum(x => x.Approved);
            model.WaitingForApproval = mine.Sum(x => x.Waiting);
            // Per obligation, so an overpayment on one Subclass never hides what is owed on another.
            // An archived Subclass no longer collects, so nothing is still owed on it.
            model.AmountLeftToPay = mine.Where(x => !x.Archived).Sum(x => Math.Max(0m, x.ExpectedAmount - x.Approved));
        }

        return model;
    }

    // Everything the admin "member contribution" page shows. null means the Subclass or the member
    // does not belong to this group.
    private async Task<MemberContributionViewModel?> BuildMemberContributionAsync(GroupMember membership, int fundId, int groupMemberId)
    {
        var fund = await _db.Funds
            .AsNoTracking()
            .Where(f => f.FundId == fundId && f.GroupId == membership.GroupId)
            .Select(f => new { f.FundId, f.Name, f.Description, f.Status, f.ContributionType, f.AmountPerPeriod, f.TargetAmount, f.EndDate })
            .FirstOrDefaultAsync();

        if (fund == null)
        {
            return null;
        }

        var target = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupMemberId == groupMemberId && m.GroupId == membership.GroupId && m.IsActive)
            .Select(m => new { m.GroupMemberId, m.UserId, Name = m.User.FullName })
            .FirstOrDefaultAsync();

        if (target == null)
        {
            return null;
        }

        var obligation = await _db.Obligations
            .AsNoTracking()
            .Where(o => o.FundId == fundId && o.GroupMemberId == groupMemberId)
            .Select(o => new { o.ObligationId, o.ExpectedAmount })
            .FirstOrDefaultAsync();

        // A member who was not selected for this Subclass (and never paid) is not part of it.
        if (obligation == null && !await IsInvolvedAsync(fundId, groupMemberId))
        {
            return null;
        }

        var payments = new List<PaymentHistoryRowViewModel>();
        if (obligation != null)
        {
            var memberUserId = target.UserId;
            var obligationId = obligation.ObligationId;

            payments = await _db.Contributions
                .AsNoTracking()
                .Where(c => c.ObligationId == obligationId)
                .OrderByDescending(c => c.PaymentDate)
                .ThenByDescending(c => c.ContributionId)
                .Select(c => new PaymentHistoryRowViewModel
                {
                    ContributionId = c.ContributionId,
                    PaymentDate = c.PaymentDate,
                    Amount = c.Amount,
                    Status = c.Status,
                    Reference = c.Remarks,
                    HasProof = c.ProofImagePath != null && c.ProofImagePath != "",
                    SubmittedByName = c.SubmittedBy.FullName,
                    SubmittedByMember = c.SubmittedById == memberUserId,
                    ReviewedByName = c.ReviewedBy != null ? c.ReviewedBy.FullName : null,
                    ReviewedAt = c.ReviewedAt,
                    CreatedAt = c.CreatedAt
                })
                .ToListAsync();
        }

        decimal? expected = obligation != null
            ? obligation.ExpectedAmount
            : FallbackExpected(fund.ContributionType, fund.AmountPerPeriod);

        var approved = payments.Where(p => p.Status == ApprovedStatus).Sum(p => p.Amount);
        var waiting = payments.Where(p => p.Status == WaitingStatus).Sum(p => p.Amount);
        var (key, label) = PaymentStatus(expected, approved, waiting);

        var model = new MemberContributionViewModel
        {
            FundId = fund.FundId,
            GroupId = membership.GroupId,
            GroupMemberId = target.GroupMemberId,
            GroupName = membership.Group.Name,
            SubclassName = fund.Name,
            SubclassStatus = fund.Status,
            SubclassDescription = fund.Description,
            ContributionType = fund.ContributionType,
            DueDate = fund.EndDate,
            TargetAmount = fund.TargetAmount,
            AmountPerMember = fund.AmountPerPeriod,
            Collected = await _db.Contributions
                .AsNoTracking()
                .Where(c => c.Status == ApprovedStatus && c.Obligation.FundId == fundId)
                .SumAsync(c => (decimal?)c.Amount) ?? 0m,
            MemberName = target.Name,
            AmountToPay = expected,
            AmountPaid = approved,
            PendingAmount = waiting,
            StatusKey = key,
            StatusLabel = label,
            Payments = payments,
            TotalFunds = await _db.FinancialTransactions
                .AsNoTracking()
                .Where(t => t.FundId == fundId)
                .SumAsync(t => t.Type == "Income" ? t.Amount : -t.Amount)
        };

        if (fund.Status != "Active")
        {
            model.RecordPaymentNote = "This subclass is closed, so it can't take new payments.";
        }
        else if (expected == null || expected <= 0m)
        {
            model.RecordPaymentNote = "No amount per member has been set for this subclass yet. Edit the subclass to set one.";
        }
        else if (approved >= expected.Value)
        {
            model.RecordPaymentNote = "This member has paid in full.";
        }
        else if (model.MaxRecordable <= 0m)
        {
            model.RecordPaymentNote = "The rest of the balance is covered by a submission waiting for approval. Approve or reject it first.";
        }
        else
        {
            model.CanRecordPayment = true;
        }

        return model;
    }
}
