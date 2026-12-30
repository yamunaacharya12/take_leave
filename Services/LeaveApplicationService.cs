using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;
using Take_Leave.Models.ViewModels;

namespace Take_Leave.Services
{
    public class LeaveApplyResult
    {
        public bool Success { get; set; }
        public string? Error { get; set; }
        public string? Warning { get; set; }
        public LeaveRequest? Leave { get; set; }
        public Department? Target { get; set; }

        public static LeaveApplyResult Fail(string error) => new() { Success = false, Error = error };
    }

    public interface ILeaveApplicationService
    {
        /// <summary>Leave types this person may apply for (students: Sick, Emergency, Study, Personal).</summary>
        IReadOnlyList<LeaveType> AllowedTypes(ApplicationUser user);

        /// <summary>
        /// The ONE place where a leave application is checked and saved. The web pages and the API
        /// both call it, so the rules can never differ between them.
        /// </summary>
        Task<LeaveApplyResult> ApplyAsync(ApplicationUser user, LeaveRequestViewModel model, IFormFile? document);
    }

    public class LeaveApplicationService : ILeaveApplicationService
    {
        private static readonly LeaveType[] StudentTypes =
            { LeaveType.Sick, LeaveType.Emergency, LeaveType.Study, LeaveType.Personal };

        private readonly ApplicationDbContext _context;
        private readonly INotificationService _notifications;
        private readonly IFileStorageService _storage;
        private readonly ILeaveHistoryService _history;
        private readonly ILeaveRulesService _rules;
        private readonly ILogger<LeaveApplicationService> _logger;

        public LeaveApplicationService(
            ApplicationDbContext context,
            INotificationService notifications,
            IFileStorageService storage,
            ILeaveHistoryService history,
            ILeaveRulesService rules,
            ILogger<LeaveApplicationService> logger)
        {
            _context = context;
            _notifications = notifications;
            _storage = storage;
            _history = history;
            _rules = rules;
            _logger = logger;
        }

        public IReadOnlyList<LeaveType> AllowedTypes(ApplicationUser user)
            => user.UserRole == UserRole.Student
                ? StudentTypes
                : Enum.GetValues<LeaveType>();

        public async Task<LeaveApplyResult> ApplyAsync(ApplicationUser user, LeaveRequestViewModel model, IFormFile? document)
        {
            bool isStudent = user.UserRole == UserRole.Student;

            if (!isStudent && user.UserRole != UserRole.Staff)
            {
                return LeaveApplyResult.Fail("Only students and staff can apply for leave.");
            }

            if (!AllowedTypes(user).Contains(model.LeaveType))
            {
                return LeaveApplyResult.Fail("Students can apply for Sick, Emergency, Study or Personal leave only.");
            }

            // Where does the application go? The chosen department's head (+ the Admin).
            var target = await LeaveRoutingHelper.ResolveTargetAsync(_context, user, model.TargetDepartmentId);
            if (target == null)
            {
                return LeaveApplyResult.Fail("Please choose the department you are applying to.");
            }

            // Staff: Annual / Sick / Emergency have a yearly balance. Students and other types have none.
            if (!isStudent && _rules.HasBalance(model.LeaveType) && BalanceOf(user, model.LeaveType) < model.TotalDays)
            {
                return LeaveApplyResult.Fail($"Insufficient {model.LeaveType} leave balance!");
            }

            // The same person cannot have two overlapping requests.
            bool overlaps = await _context.LeaveRequests.AnyAsync(l =>
                l.UserId == user.Id &&
                (l.Status == LeaveStatus.Pending || l.Status == LeaveStatus.Approved || l.Status == LeaveStatus.ApprovedByDepartmentHead) &&
                l.StartDate <= model.EndDate && l.EndDate >= model.StartDate);

            if (overlaps)
            {
                return LeaveApplyResult.Fail("You already have a leave request that overlaps these dates.");
            }

            // Rules from appsettings.json (notice period, longest request, unpaid limit)
            var ruleError = await _rules.ValidateAsync(user, model.LeaveType, model.StartDate, model.EndDate, model.TotalDays);
            if (ruleError != null)
            {
                return LeaveApplyResult.Fail(ruleError);
            }

            var leave = new LeaveRequest
            {
                UserId = user.Id,
                LeaveType = model.LeaveType,
                StartDate = model.StartDate,
                EndDate = model.EndDate,
                TotalDays = model.TotalDays,
                Reason = model.Reason,
                Status = LeaveStatus.Pending,
                RequestDate = DateTime.UtcNow,
                // This is what routes the request to the right Department Head
                DepartmentId = target.Id.ToString()
            };

            if (document != null && document.Length > 0)
            {
                // type + size + real-content check; stored outside wwwroot
                var saved = await _storage.SaveLeaveDocumentAsync(document);
                if (!saved.Success)
                {
                    return LeaveApplyResult.Fail(saved.Error ?? "The document could not be saved.");
                }
                leave.DocumentUrl = saved.StoredPath;
            }

            _context.LeaveRequests.Add(leave);
            await _context.SaveChangesAsync();

            await _history.RecordAsync(leave.Id, null, LeaveStatus.Pending, user.Id, user.FullName, "Applicant");

            // Applicant confirmation + the head of the chosen department + the Admin.
            // A notification problem must never make a saved request look like it failed.
            string? warning = null;
            try
            {
                await _notifications.NotifyLeaveApplicationAsync(leave);
                await _notifications.NotifyDepartmentHeadAsync(leave);
                await _notifications.NotifyAdminAsync(leave);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Notification failed for leave request {Id}", leave.Id);
                warning = "Your request was saved, but a notification could not be delivered.";
            }

            if (string.IsNullOrEmpty(target.HeadUserId))
            {
                warning = $"{target.Name} has no department head assigned yet, so only the Admin was notified.";
            }

            return new LeaveApplyResult { Success = true, Leave = leave, Target = target, Warning = warning };
        }

        private static int BalanceOf(ApplicationUser user, LeaveType type) => type switch
        {
            LeaveType.Annual => user.AnnualLeaveBalance,
            LeaveType.Sick => user.SickLeaveBalance,
            LeaveType.Emergency => user.EmergencyLeaveBalance,
            _ => int.MaxValue
        };
    }
}