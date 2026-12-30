using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;

namespace Take_Leave.Services
{
    public class LeaveDecisionResult
    {
        public bool Success { get; set; }
        public int StatusCode { get; set; } = 200;
        public string? Error { get; set; }
        public LeaveRequest? Leave { get; set; }

        public static LeaveDecisionResult Fail(int code, string error) => new() { Success = false, StatusCode = code, Error = error };
    }

    public interface ILeaveDecisionService
    {
        /// <summary>Approve or reject a request as the Admin or as the head of the department it was sent to.</summary>
        Task<LeaveDecisionResult> DecideAsync(ApplicationUser actor, bool actorIsAdmin, int leaveId, bool approve, string? remarks);
    }

    /// <summary>
    /// Same rules as the web pages (DepartmentHeadController / AdminController):
    ///  - reject needs a written reason; only undecided requests can be decided;
    ///  - a student's request is decided by the head alone (final);
    ///  - a staff request goes head -> Admin; the Admin's approval deducts the balance (once).
    /// </summary>
    public class LeaveDecisionService : ILeaveDecisionService
    {
        private readonly ApplicationDbContext _context;
        private readonly INotificationService _notifications;
        private readonly ILeaveHistoryService _history;
        private readonly ILeaveRulesService _rules;
        private readonly ILeaveAccessService _access;
        private readonly IActivityLogService _activityLog;

        public LeaveDecisionService(
            ApplicationDbContext context,
            INotificationService notifications,
            ILeaveHistoryService history,
            ILeaveRulesService rules,
            ILeaveAccessService access,
            IActivityLogService activityLog)
        {
            _context = context;
            _notifications = notifications;
            _history = history;
            _rules = rules;
            _access = access;
            _activityLog = activityLog;
        }

        public async Task<LeaveDecisionResult> DecideAsync(ApplicationUser actor, bool actorIsAdmin, int leaveId, bool approve, string? remarks)
        {
            remarks = remarks?.Trim() ?? string.Empty;

            if (!approve && remarks.Length == 0)
            {
                return LeaveDecisionResult.Fail(400, "A reason is required when rejecting a request.");
            }
            if (remarks.Length > 900)
            {
                return LeaveDecisionResult.Fail(400, "Remarks can be at most 900 characters.");
            }

            var leave = await _context.LeaveRequests.Include(l => l.User).FirstOrDefaultAsync(l => l.Id == leaveId);
            if (leave == null || leave.User == null)
            {
                return LeaveDecisionResult.Fail(404, "Leave request not found.");
            }

            var previous = leave.Status;
            bool applicantIsStudent = leave.User.UserRole == UserRole.Student;

            if (actorIsAdmin)
            {
                if (leave.Status == LeaveStatus.Approved || leave.Status == LeaveStatus.Rejected)
                {
                    return LeaveDecisionResult.Fail(409, "This request has already been decided.");
                }

                leave.Status = approve ? LeaveStatus.Approved : LeaveStatus.Rejected;
                leave.AdminComments = remarks;
                leave.AdminApprovalDate = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                // Balance is deducted once, only for staff and only for types that have a balance.
                if (approve && !applicantIsStudent && _rules.HasBalance(leave.LeaveType))
                {
                    switch (leave.LeaveType)
                    {
                        case LeaveType.Annual: leave.User.AnnualLeaveBalance -= leave.TotalDays; break;
                        case LeaveType.Sick: leave.User.SickLeaveBalance -= leave.TotalDays; break;
                        case LeaveType.Emergency: leave.User.EmergencyLeaveBalance -= leave.TotalDays; break;
                    }
                    await _context.SaveChangesAsync();
                }

                await _history.RecordAsync(leave.Id, previous, leave.Status, actor.Id, actor.FullName, "Admin", remarks);
                await _notifications.NotifyStatusChangeAsync(leave);
            }
            else
            {
                var department = await _access.GetHeadDepartmentAsync(actor.Id);
                if (department == null || leave.DepartmentId != department.Id.ToString())
                {
                    return LeaveDecisionResult.Fail(403, "This request was not sent to your department.");
                }
                if (leave.Status != LeaveStatus.Pending)
                {
                    return LeaveDecisionResult.Fail(409, "This request has already been processed.");
                }

                leave.Status = approve
                    ? (applicantIsStudent ? LeaveStatus.Approved : LeaveStatus.ApprovedByDepartmentHead)
                    : (applicantIsStudent ? LeaveStatus.Rejected : LeaveStatus.RejectedByDepartmentHead);
                leave.DepartmentHeadComments = remarks;
                leave.DepartmentHeadApprovalDate = DateTime.UtcNow;
                await _context.SaveChangesAsync();

                await _history.RecordAsync(leave.Id, previous, leave.Status, actor.Id, actor.FullName, "Department Head", remarks);
                await _notifications.NotifyStatusChangeAsync(leave);
                if (approve && !applicantIsStudent)
                {
                    await _notifications.NotifyAdminAsync(leave); // staff: final approval is the Admin's
                }
            }

            await _activityLog.LogAsync(
                category: "Leave",
                message: $"Leave request by {leave.User.FullName} ({leave.LeaveType} Leave) was {(approve ? "approved" : "rejected")}.",
                level: approve ? ActivityLevel.Success : ActivityLevel.Warning,
                performedByName: actor.FullName,
                leaveRequestId: leave.Id,
                recipientUserId: leave.UserId);

            return new LeaveDecisionResult { Success = true, Leave = leave };
        }
    }
}