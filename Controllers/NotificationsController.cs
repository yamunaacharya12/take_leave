using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;

namespace Take_Leave.Controllers
{
    /// <summary>
    /// Backs the bell menu in the top bar. Every user can only ever see and
    /// change THEIR OWN notifications (every query filters on the signed-in user's id).
    /// </summary>
    [Authorize]
    public class NotificationsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly UserManager<ApplicationUser> _userManager;

        public NotificationsController(ApplicationDbContext context, UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _userManager = userManager;
        }

        // GET: /Notifications  (full list)
        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var userId = _userManager.GetUserId(User);
            var items = await _context.Notifications
                .AsNoTracking()
                .Where(n => n.UserId == userId)
                .OrderByDescending(n => n.Id)
                .Take(200)
                .ToListAsync();

            return View(items);
        }

        // GET: /Notifications/Poll  (called every few seconds by notifications.js)
        [HttpGet]
        public async Task<IActionResult> Poll()
        {
            var userId = _userManager.GetUserId(User);
            var mine = _context.Notifications.AsNoTracking().Where(n => n.UserId == userId);

            int unread = await mine.CountAsync(n => !n.IsRead);
            int latestUnreadId = await mine.Where(n => !n.IsRead).Select(n => (int?)n.Id).MaxAsync() ?? 0;

            var latest = await mine.OrderByDescending(n => n.Id).Take(8).ToListAsync();

            Response.Headers["Cache-Control"] = "no-store";

            return Json(new
            {
                unread,
                latestUnreadId,
                items = latest.Select(n => new
                {
                    id = n.Id,
                    title = n.Title,
                    message = n.Message,
                    type = n.Type,
                    isRead = n.IsRead,
                    url = Url.Action(nameof(Open), "Notifications", new { id = n.Id }),
                    created = DateTime.SpecifyKind(n.CreatedDate, DateTimeKind.Utc).ToString("o")
                })
            });
        }

        // GET: /Notifications/Open/5  -> marks it read, then goes to the page it points at
        [HttpGet]
        public async Task<IActionResult> Open(int id)
        {
            var userId = _userManager.GetUserId(User);
            var notification = await _context.Notifications
                .FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId);

            if (notification == null)
            {
                return RedirectToAction(nameof(Index));
            }

            if (!notification.IsRead)
            {
                notification.IsRead = true;
                await _context.SaveChangesAsync();
            }

            if (!string.IsNullOrEmpty(notification.Url) && Url.IsLocalUrl(notification.Url))
            {
                return LocalRedirect(notification.Url);
            }

            return RedirectToAction(nameof(Index));
        }

        // POST: /Notifications/MarkAllRead
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAllRead()
        {
            var userId = _userManager.GetUserId(User);
            await _context.Notifications
                .Where(n => n.UserId == userId && !n.IsRead)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));

            if (Request.Headers["X-Requested-With"] == "XMLHttpRequest")
            {
                return Json(new { ok = true });
            }
            return RedirectToAction(nameof(Index));
        }
    }
}
