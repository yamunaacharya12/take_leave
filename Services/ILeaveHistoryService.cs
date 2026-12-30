using Take_Leave.Models;

namespace Take_Leave.Services
{
    public interface ILeaveHistoryService
    {
        /// <summary>Appends one row to the audit trail of a leave request. Never throws.</summary>
        Task RecordAsync(int leaveRequestId, LeaveStatus? from, LeaveStatus to,
            string? actorUserId, string actorName, string actorRole, string? remarks = null);
    }
}