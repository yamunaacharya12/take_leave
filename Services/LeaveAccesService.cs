using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;

namespace Take_Leave.Services
{
    public interface ILeaveAccessService
    {
        /// <summary>The department this user is the head of (null if none).</summary>
        Task<Department?> GetHeadDepartmentAsync(string userId);

        /// <summary>Who may see a leave request (and its document): the applicant, the Admin, or the head of the department it was sent to.</summary>
        Task<bool> CanViewAsync(string userId, bool isAdmin, bool isDepartmentHead, LeaveRequest leave);
    }

    public class LeaveAccessService : ILeaveAccessService
    {
        private readonly ApplicationDbContext _context;

        public LeaveAccessService(ApplicationDbContext context)
        {
            _context = context;
        }

        public Task<Department?> GetHeadDepartmentAsync(string userId)
            => _context.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.HeadUserId == userId);

        public async Task<bool> CanViewAsync(string userId, bool isAdmin, bool isDepartmentHead, LeaveRequest leave)
        {
            if (isAdmin || leave.UserId == userId) return true;
            if (!isDepartmentHead) return false;

            var department = await GetHeadDepartmentAsync(userId);
            return department != null && leave.DepartmentId == department.Id.ToString();
        }
    }
}