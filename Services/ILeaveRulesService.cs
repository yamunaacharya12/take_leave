using Take_Leave.Models;

namespace Take_Leave.Services
{
    public interface ILeaveRulesService
    {
        /// <summary>Leave types that have a yearly balance stored on the user (Annual, Sick, Emergency).</summary>
        bool HasBalance(LeaveType type);

        /// <summary>Returns an error message when the request breaks a rule, otherwise null.</summary>
        Task<string?> ValidateAsync(ApplicationUser user, LeaveType type, DateTime start, DateTime end, int days);
    }
}