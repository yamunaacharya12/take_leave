using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;
using Take_Leave.Services;

namespace Take_Leave.Controllers
{
    // Notices are visible only to signed-in users. Only an Admin can post, edit or delete.
    [Authorize]
    public class NoticeController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IActivityLogService _activityLog;
        private readonly IInAppNotificationService _inApp;
        private readonly UserManager<ApplicationUser> _userManager;

        public NoticeController(
            ApplicationDbContext context,
            IActivityLogService activityLog,
            IInAppNotificationService inApp,
            UserManager<ApplicationUser> userManager)
        {
            _context = context;
            _activityLog = activityLog;
            _inApp = inApp;
            _userManager = userManager;
        }

        // GET: Notice
        public async Task<IActionResult> Index()
        {
            ViewBag.Departments = await _context.Departments.OrderBy(d => d.Name).ToListAsync();

            var allNotices = await _context.Notices
                .Include(n => n.Departments)
                .OrderByDescending(n => n.SentDate)
                .ToListAsync();

            // Admins see everything. Everyone else (department heads, staff AND students)
            // sees notices for "All Departments" plus notices that include their own department.
            if (User.IsInRole("Admin"))
            {
                return View(allNotices);
            }

            var currentUser = await _userManager.GetUserAsync(User);
            int? myDepartmentId = currentUser?.DepartmentId;

            var visible = allNotices.Where(n =>
                !n.Departments.Any() ||
                (myDepartmentId.HasValue && n.Departments.Any(d => d.Id == myDepartmentId.Value))
            ).ToList();

            return View(visible);
        }

        // GET: Notice/Create
        public async Task<IActionResult> Create()
        {
            if (!User.IsInRole("Admin"))
            {
                return RedirectToAction(nameof(Index));
            }

            ViewBag.Departments = await _context.Departments.OrderBy(d => d.Name).ToListAsync();
            return View();
        }

        // POST: Notice/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(string Subject, string Content, List<int>? DepartmentIds)
        {
            if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }

            Subject = (Subject ?? string.Empty).Trim();
            Content = (Content ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(Subject) || string.IsNullOrWhiteSpace(Content))
            {
                TempData["Error"] = "Subject and content are required.";
                return RedirectToAction(nameof(Index));
            }

            if (Subject.Length > 200)
            {
                TempData["Error"] = "The subject can be at most 200 characters.";
                return RedirectToAction(nameof(Index));
            }

            // Show the author's real name ("System Administrator"), not the login e-mail.
            var author = await _userManager.GetUserAsync(User);
            string authorName = !string.IsNullOrWhiteSpace(author?.FullName)
                ? author!.FullName
                : (User.Identity?.Name ?? "Administrator");

            var notice = new Notice
            {
                Subject = Subject,
                Content = Content,
                SentBy = authorName,
                SentDate = DateTime.Now
            };

            if (DepartmentIds != null && DepartmentIds.Any())
            {
                notice.Departments = await _context.Departments
                    .Where(d => DepartmentIds.Contains(d.Id))
                    .ToListAsync();
            }

            _context.Notices.Add(notice);
            await _context.SaveChangesAsync();

            string audienceLabel = notice.Departments.Any()
                ? string.Join(", ", notice.Departments.Select(d => d.Name))
                : "All Departments";

            await _activityLog.LogAsync(
                category: "Notice",
                message: $"New notice \"{notice.Subject}\" posted to {audienceLabel} by {notice.SentBy}.",
                level: ActivityLevel.Info,
                performedByName: notice.SentBy);

            // Alert exactly the people who can see this notice (bell + sound).
            var departmentIds = notice.Departments.Select(d => d.Id).ToList();
            bool forEveryone = departmentIds.Count == 0;

            var audienceIds = await _context.Users
                .Where(u => u.IsApproved && u.IsActive && u.UserRole != UserRole.Admin
                         && (forEveryone || (u.DepartmentId != null && departmentIds.Contains(u.DepartmentId.Value))))
                .Select(u => u.Id)
                .ToListAsync();

            string preview = notice.Content.Length > 140 ? notice.Content[..139] + "…" : notice.Content;

            await _inApp.NotifyUsersAsync(
                audienceIds,
                $"New notice: {notice.Subject}",
                preview,
                "Notice",
                "/Notice",
                excludeUserId: author?.Id);

            TempData["Success"] = $"Notice published to {audienceLabel}. {audienceIds.Count} people were alerted.";
            return RedirectToAction(nameof(Index));
        }

        // GET: Notice/Edit/5
        public async Task<IActionResult> Edit(int? id)
        {
            if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }

            if (id == null)
            {
                return NotFound();
            }

            var notice = await _context.Notices
                .Include(n => n.Departments)
                .FirstOrDefaultAsync(n => n.Id == id);

            if (notice == null)
            {
                return NotFound();
            }

            ViewBag.Departments = await _context.Departments.OrderBy(d => d.Name).ToListAsync();
            ViewBag.SelectedDepartmentIds = notice.Departments.Select(d => d.Id).ToList();
            return View(notice);
        }

        // POST: Notice/Edit/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, string Subject, string Content, List<int>? DepartmentIds)
        {
            if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }

            var existing = await _context.Notices
                .Include(n => n.Departments)
                .FirstOrDefaultAsync(n => n.Id == id);

            if (existing == null)
            {
                return NotFound();
            }

            Subject = (Subject ?? string.Empty).Trim();
            Content = (Content ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(Subject) || string.IsNullOrWhiteSpace(Content) || Subject.Length > 200)
            {
                TempData["Error"] = "Subject and content are required (subject: max 200 characters).";
                ViewBag.Departments = await _context.Departments.OrderBy(d => d.Name).ToListAsync();
                ViewBag.SelectedDepartmentIds = DepartmentIds ?? new List<int>();
                return View(existing);
            }

            existing.Subject = Subject;
            existing.Content = Content;

            existing.Departments.Clear();
            if (DepartmentIds != null && DepartmentIds.Any())
            {
                var selectedDepartments = await _context.Departments
                    .Where(d => DepartmentIds.Contains(d.Id))
                    .ToListAsync();

                foreach (var dept in selectedDepartments)
                {
                    existing.Departments.Add(dept);
                }
            }

            await _context.SaveChangesAsync();

            await _activityLog.LogAsync(
                category: "Notice",
                message: $"Notice \"{existing.Subject}\" was edited by {User.Identity?.Name ?? "Administrator"}.",
                level: ActivityLevel.Info,
                performedByName: User.Identity?.Name ?? "Administrator");

            TempData["Success"] = "Notice updated successfully.";
            return RedirectToAction(nameof(Index));
        }

        // POST: Notice/Delete/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }

            var notice = await _context.Notices.FindAsync(id);
            if (notice == null)
            {
                TempData["Error"] = "Notice not found.";
                return RedirectToAction(nameof(Index));
            }

            string subject = notice.Subject;
            _context.Notices.Remove(notice);
            await _context.SaveChangesAsync();

            await _activityLog.LogAsync(
                category: "Notice",
                message: $"Notice \"{subject}\" was deleted by {User.Identity?.Name ?? "Administrator"}.",
                level: ActivityLevel.Warning,
                performedByName: User.Identity?.Name ?? "Administrator");

            TempData["Success"] = "Notice deleted successfully.";
            return RedirectToAction(nameof(Index));
        }
    }
}
