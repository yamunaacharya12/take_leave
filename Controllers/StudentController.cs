using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;
using Take_Leave.Models.ViewModels;
using Take_Leave.Services;

namespace Take_Leave.Controllers
{
    [Authorize(Roles = "Student")]
    public class StudentController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ApplicationDbContext _context;
        private readonly ILeaveApplicationService _applications;

        public StudentController(
            UserManager<ApplicationUser> userManager,
            ApplicationDbContext context,
            ILeaveApplicationService applications)
        {
            _userManager = userManager;
            _context = context;
            _applications = applications;
        }

        public async Task<IActionResult> Dashboard()
        {
            var user = await _userManager.GetUserAsync(User);
            var requests = await _context.LeaveRequests
                .Where(l => l.UserId == user!.Id)
                .OrderByDescending(l => l.RequestDate)
                .ToListAsync();

            ViewBag.PendingRequests = requests.Count(l => l.Status == LeaveStatus.Pending);
            ViewBag.ApprovedRequests = requests.Count(l => l.Status == LeaveStatus.Approved);
            ViewBag.RejectedRequests = requests.Count(l => l.Status == LeaveStatus.Rejected);
            ViewBag.DepartmentNames = await LeaveRoutingHelper.DepartmentNamesAsync(_context);

            return View(requests);
        }

        // ───────────────────────── Apply for leave ─────────────────────────

        [HttpGet]
        public async Task<IActionResult> ApplyLeave()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToAction("Login", "Account");

            ViewBag.RouteInfo = await LeaveRoutingHelper.BuildAsync(_context, user);
            return View(new LeaveRequestViewModel { TargetDepartmentId = user.DepartmentId });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ApplyLeave(LeaveRequestViewModel model, IFormFile? document)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return RedirectToAction("Login", "Account");

            if (!ModelState.IsValid)
            {
                return await Redisplay(model, user, "Please fill all required fields correctly.");
            }

            // All checks and saving happen in one shared service (the API uses the same one).
            var result = await _applications.ApplyAsync(user, model, document);
            if (!result.Success)
            {
                return await Redisplay(model, user, result.Error ?? "Your request could not be submitted.");
            }

            if (!string.IsNullOrEmpty(result.Warning))
            {
                TempData["Warning"] = result.Warning;
            }
            TempData["Success"] = $"Leave application sent to the Head of {result.Target!.Name} and the Admin.";
            return RedirectToAction("Dashboard");
        }

        private async Task<IActionResult> Redisplay(LeaveRequestViewModel model, ApplicationUser user, string error)
        {
            TempData["Error"] = error;
            ViewBag.RouteInfo = await LeaveRoutingHelper.BuildAsync(_context, user, model.TargetDepartmentId);
            return View(model);
        }

        // ───────────────────────── History ─────────────────────────

        public async Task<IActionResult> LeaveHistory()
        {
            var user = await _userManager.GetUserAsync(User);
            var requests = await _context.LeaveRequests
                .Where(l => l.UserId == user!.Id)
                .OrderByDescending(l => l.RequestDate)
                .ToListAsync();

            ViewBag.DepartmentNames = await LeaveRoutingHelper.DepartmentNamesAsync(_context);
            return View(requests);
        }

        // ───────────────────────── Student profile ─────────────────────────

        [HttpGet]
        public async Task<IActionResult> Profile()
        {
            var user = await _context.Users
                .Include(u => u.Department)
                .FirstOrDefaultAsync(u => u.Id == _userManager.GetUserId(User));

            if (user == null) return NotFound();

            // Name of the person who approves this student's leave
            if (user.Department?.HeadUserId != null)
            {
                var head = await _userManager.FindByIdAsync(user.Department.HeadUserId);
                ViewBag.HeadName = head?.FullName;
            }

            ViewBag.TotalRequests = await _context.LeaveRequests.CountAsync(l => l.UserId == user.Id);
            return View(user);
        }

        // Students may edit their name, semester/year, phone and address.
        // The LCID, program (department) and role are controlled by the college.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateProfile(ApplicationUser model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return NotFound();

            if (string.IsNullOrWhiteSpace(model.FullName))
            {
                TempData["Error"] = "Name cannot be empty.";
                return RedirectToAction("Profile");
            }

            user.FullName = model.FullName.Trim();
            user.Designation = model.Designation?.Trim() ?? string.Empty;
            user.Address = model.Address?.Trim();
            user.PhoneNumber = model.PhoneNumber?.Trim();

            var result = await _userManager.UpdateAsync(user);
            TempData[result.Succeeded ? "Success" : "Error"] =
                result.Succeeded ? "Profile updated successfully!" : "Failed to update profile.";

            return RedirectToAction("Profile");
        }
    }
}