using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Take_Leave.Data;
using Take_Leave.Models;
using Take_Leave.Models.Options;

namespace Take_Leave.Services
{
    /// <summary>
    /// Enforces the numbers from the "LeaveSettings" section of appsettings.json.
    ///   MaxConsecutiveDays  -> one request of Annual / Personal / Unpaid leave
    ///   AdvanceNoticeDays   -> Annual leave of STAFF must start at least this many days ahead
    ///   MaxUnpaidLeave      -> total unpaid days per calendar year
    /// Sick, Emergency, Study, Maternity, Paternity and Marriage leave are never blocked by notice
    /// or length rules, because they cannot be planned that way.
    /// </summary>
    public class LeaveRulesService : ILeaveRulesService
    {
        private readonly LeaveSettings _settings;
        private readonly ApplicationDbContext _context;

        public LeaveRulesService(IOptions<LeaveSettings> settings, ApplicationDbContext context)
        {
            _settings = settings.Value;
            _context = context;
        }

        public bool HasBalance(LeaveType type)
            => type == LeaveType.Annual || type == LeaveType.Sick || type == LeaveType.Emergency;

        public async Task<string?> ValidateAsync(ApplicationUser user, LeaveType type, DateTime start, DateTime end, int days)
        {
            bool planned = type == LeaveType.Annual || type == LeaveType.Personal || type == LeaveType.Unpaid;

            if (planned && days > _settings.MaxConsecutiveDays)
            {
                return $"{type} leave can be at most {_settings.MaxConsecutiveDays} days in one request. Please split it into smaller requests.";
            }

            if (type == LeaveType.Annual && user.UserRole != UserRole.Student
                && start.Date < DateTime.Today.AddDays(_settings.AdvanceNoticeDays))
            {
                return $"Annual leave must be requested at least {_settings.AdvanceNoticeDays} days before it starts. " +
                       "For something urgent, choose Emergency or Sick leave.";
            }

            if (type == LeaveType.Unpaid)
            {
                int alreadyTaken = await _context.LeaveRequests
                    .Where(l => l.UserId == user.Id
                             && l.LeaveType == LeaveType.Unpaid
                             && l.StartDate.Year == start.Year
                             && l.Status != LeaveStatus.Rejected
                             && l.Status != LeaveStatus.RejectedByDepartmentHead)
                    .SumAsync(l => (int?)l.TotalDays) ?? 0;

                if (alreadyTaken + days > _settings.MaxUnpaidLeave)
                {
                    return $"Unpaid leave is limited to {_settings.MaxUnpaidLeave} days per year. You already have {alreadyTaken} day(s) in {start.Year}.";
                }
            }

            return null;
        }
    }
}