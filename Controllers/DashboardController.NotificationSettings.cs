using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// Part of DashboardController (partial class): the signed-in user's OWN Notification Settings for one
// group, shown on the Details page.
//
// Security: the membership always comes from GetMembershipAsync (the signed-in user, active, group not in
// Trash), never from the form, so a person can only ever read or change their own choices for a group
// they belong to. Changing them never touches anybody else's settings or any existing notification.
// The choices are applied by NotificationService when a notification is about to be created.
public partial class DashboardController
{
    // What the Details page shows: the categories this person can receive (real role, not the view
    // switch), each on unless they turned it off.
    private async Task<NotificationSettingsViewModel> BuildNotificationSettingsAsync(GroupMember membership)
    {
        var categories = NotificationSettings.For(membership.Role);
        var types = categories.SelectMany(c => c.Types).ToList();

        var off = await _db.NotificationPreferences
            .AsNoTracking()
            .Where(p => p.GroupMemberId == membership.GroupMemberId && types.Contains(p.Type) && !p.IsEnabled)
            .Select(p => p.Type)
            .ToListAsync();

        return new NotificationSettingsViewModel
        {
            GroupId = membership.GroupId,
            IsCustomized = off.Count > 0,
            Items = categories.Select(c => new NotificationSettingItemViewModel
            {
                Key = c.Key,
                Label = c.Label,
                Description = NotificationSettings.DescriptionFor(c, membership.Role),
                Enabled = !c.Types.Any(off.Contains)
            }).ToList()
        };
    }

    // POST /Dashboard/SaveNotificationSettings  (fetch + JSON; a plain form post redirects back)
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveNotificationSettings(SaveNotificationSettingsViewModel model)
    {
        var membership = await GetMembershipAsync(model.GroupId);
        if (membership == null)
        {
            return NotFound();
        }

        var allowed = NotificationSettings.For(membership.Role);
        var allowedKeys = allowed.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var shown = (model.Categories ?? new List<string>()).ToHashSet(StringComparer.Ordinal);
        var enabled = (model.Enabled ?? new List<string>()).ToHashSet(StringComparer.Ordinal);
        var known = NotificationSettings.Categories.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);

        // Never trust the form: only known categories, only ticked ones that were on the form.
        if (!shown.All(known.Contains) || !enabled.All(known.Contains) || !enabled.IsSubsetOf(shown))
        {
            return SettingsError("Those notification settings aren't valid. Reload the page and try again.");
        }

        // The form must list exactly the categories this person can receive now. If not, their role
        // changed since the page was opened (e.g. made an Admin); saving would guess at the missing ones.
        if (!shown.SetEquals(allowedKeys))
        {
            return SettingsError("Your role in this group has changed. Reload the page to see your current notification settings.");
        }

        var types = allowed.SelectMany(c => c.Types).ToList();
        var now = DateTime.UtcNow;

        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // Replace this person's choices for the categories on the form. Choices for categories they
            // can't receive in their current role are left as they are (they apply again if the role returns).
            await _db.NotificationPreferences
                .Where(p => p.GroupMemberId == membership.GroupMemberId && types.Contains(p.Type))
                .ExecuteDeleteAsync();

            // Everything is on by default, so only the switched-off types are stored.
            foreach (var category in allowed.Where(c => !enabled.Contains(c.Key)))
            {
                foreach (var type in category.Types)
                {
                    _db.NotificationPreferences.Add(new NotificationPreference
                    {
                        GroupMemberId = membership.GroupMemberId,
                        Type = type,
                        IsEnabled = false,
                        UpdatedAt = now
                    });
                }
            }

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            _log.LogError(ex, "Saving notification settings for group {GroupId} failed.", model.GroupId);
            await SafeRollbackAsync(transaction);
            _db.ChangeTracker.Clear();
            return SettingsError("We couldn't save your notification settings. Please try again.", StatusCodes.Status500InternalServerError);
        }

        return await SettingsSaved(membership, "Notification settings saved.");
    }

    // POST /Dashboard/RestoreNotificationDefaults  (fetch + JSON; a plain form post redirects back)
    // Every category back on, in this group, for this person only.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RestoreNotificationDefaults(int groupId)
    {
        var membership = await GetMembershipAsync(groupId);
        if (membership == null)
        {
            return NotFound();
        }

        try
        {
            await _db.NotificationPreferences
                .Where(p => p.GroupMemberId == membership.GroupMemberId)
                .ExecuteDeleteAsync();
        }
        catch (Exception ex) when (IsDatabaseFailure(ex))
        {
            _log.LogError(ex, "Restoring default notification settings for group {GroupId} failed.", groupId);
            return SettingsError("We couldn't restore the default settings. Please try again.", StatusCodes.Status500InternalServerError);
        }

        return await SettingsSaved(membership, "Default notification settings restored.");
    }

    private bool WantsJson() =>
        Request.Headers.XRequestedWith == "XMLHttpRequest"
        || Request.Headers.Accept.Any(a => a != null && a.Contains("application/json"));

    private async Task<IActionResult> SettingsSaved(GroupMember membership, string message)
    {
        if (!WantsJson())
        {
            TempData["Success"] = message;
            return RedirectToAction(nameof(Details), new { id = membership.GroupId });
        }

        var settings = await BuildNotificationSettingsAsync(membership);
        return Json(new
        {
            success = true,
            message,
            customized = settings.IsCustomized,
            settings = settings.Items.Select(i => new { key = i.Key, enabled = i.Enabled })
        });
    }

    private IActionResult SettingsError(string error, int status = StatusCodes.Status400BadRequest)
    {
        if (!WantsJson())
        {
            TempData["Error"] = error;
            var groupId = HttpContext.Request.HasFormContentType && int.TryParse(Request.Form["GroupId"], out var g) ? g : 0;
            return groupId > 0 ? RedirectToAction(nameof(Details), new { id = groupId }) : RedirectToAction("Index", "Group");
        }

        return StatusCode(status, new { success = false, error });
    }
}
