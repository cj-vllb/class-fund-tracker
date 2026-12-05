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
    [HttpGet]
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
}
