using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// The signed-in user's own notifications. Every query is filtered by the user id that comes from
// Identity (never from the browser), so nobody can read or open someone else's notification.
[Authorize]
public class NotificationsController : Controller
{
    private const int PageSize = 20;

    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly NotificationService _notifications;

    public NotificationsController(
        ApplicationDbContext db, UserManager<ApplicationUser> userManager, NotificationService notifications)
    {
        _db = db;
        _userManager = userManager;
        _notifications = notifications;
    }

    private string CurrentUserId => _userManager.GetUserId(User)!;

    // GET /Notifications  -> the "View all" page
    // no-store: rows are deleted in place with fetch, so Back/Forward must ask the server again instead of
    // showing a cached copy in which deleted notifications are still listed.
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Index(int page = 1)
    {
        var visible = _notifications.VisibleTo(CurrentUserId).AsNoTracking();

        var total = await visible.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);

        var items = await visible
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.NotificationId)
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .Select(n => new NotificationItemViewModel
            {
                NotificationId = n.NotificationId,
                Title = n.Title,
                Message = n.Message,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedAt
            })
            .ToListAsync();

        return View(new NotificationsPageViewModel
        {
            Items = items,
            UnreadCount = await visible.CountAsync(n => !n.IsRead),
            Page = page,
            TotalPages = totalPages
        });
    }

    // POST /Notifications/Open/5  -> marks it as read, then goes to the page it is about.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Open(int id)
    {
        var notification = await _notifications.VisibleTo(CurrentUserId)
            .FirstOrDefaultAsync(n => n.NotificationId == id);

        if (notification == null)
        {
            return NotFound();
        }

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
        }

        if (!string.IsNullOrEmpty(notification.LinkUrl) && Url.IsLocalUrl(notification.LinkUrl))
        {
            return LocalRedirect(notification.LinkUrl);
        }

        return RedirectToAction(nameof(Index));
    }

    // POST /Notifications/MarkAllRead  -> back to the page the user was on.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead(string? returnUrl)
    {
        var unread = await _notifications.VisibleTo(CurrentUserId)
            .Where(n => !n.IsRead)
            .ToListAsync();

        var now = DateTime.UtcNow;
        foreach (var notification in unread)
        {
            notification.IsRead = true;
            notification.ReadAt = now;
        }

        if (unread.Count > 0)
        {
            await _db.SaveChangesAsync();
        }

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToAction(nameof(Index));
    }

    // POST /Notifications/Delete/5  -> removes ONE of the signed-in user's notifications.
    // The id from the browser is only matched together with the user id from Identity, so another user's
    // notification is never found ("not found", same as an id that does not exist). Only the Notification row
    // is deleted: nothing references it, so groups, payments and transactions are never touched.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? returnUrl)
    {
        var userId = CurrentUserId;

        var deleted = await _db.Notifications
            .Where(n => n.NotificationId == id && n.UserId == userId)
            .ExecuteDeleteAsync();

        if (WantsJson)
        {
            return deleted == 0
                ? NotFound(new { success = false, error = "That notification no longer exists." })
                : Json(await StateAsync(userId));
        }

        if (deleted == 0)
        {
            return NotFound();
        }

        TempData["Success"] = "Notification deleted.";
        return BackTo(returnUrl);
    }

    // POST /Notifications/DeleteAll  -> removes every notification of the signed-in user (and nobody else's).
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteAll(string? returnUrl)
    {
        var userId = CurrentUserId;

        var deleted = await _db.Notifications
            .Where(n => n.UserId == userId)
            .ExecuteDeleteAsync();

        if (WantsJson)
        {
            return Json(await StateAsync(userId));
        }

        TempData["Success"] = deleted == 1 ? "1 notification deleted." : $"{deleted} notifications deleted.";
        return BackTo(returnUrl);
    }

    // The bell and the page call Delete/DeleteAll with fetch and ask for JSON; a plain form post (no JavaScript)
    // gets a redirect instead.
    private bool WantsJson =>
        Request.Headers.Accept.Any(h => h != null && h.Contains("application/json", StringComparison.OrdinalIgnoreCase));

    private IActionResult BackTo(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Index));

    // What the bell needs to redraw itself after a deletion: the counts and the newest rows (same as the dropdown).
    private async Task<object> StateAsync(string userId)
    {
        var visible = _notifications.VisibleTo(userId).AsNoTracking();

        var recent = await visible
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.NotificationId)
            .Take(NotificationFormat.DropdownCount)
            .Select(n => new { n.NotificationId, n.Title, n.Message, n.IsRead, n.CreatedAt })
            .ToListAsync();

        var unread = await visible.CountAsync(n => !n.IsRead);

        return new
        {
            success = true,
            unreadCount = unread,
            totalCount = await visible.CountAsync(),
            badge = NotificationFormat.Badge(unread),
            recent = recent.Select(n => new
            {
                id = n.NotificationId,
                title = n.Title,
                message = n.Message,
                isRead = n.IsRead,
                timeAgo = NotificationFormat.TimeAgo(n.CreatedAt)
            })
        };
    }
}
