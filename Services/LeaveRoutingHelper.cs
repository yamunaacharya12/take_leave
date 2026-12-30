using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;
using Take_Leave.Models.ViewModels;

namespace Take_Leave.Services
{
    public static class LeaveRoutingHelper
    {
        /// <summary>Builds the data for the "Send application to" section.</summary>
        public static async Task<LeaveRouteInfo> BuildAsync(
            ApplicationDbContext context, ApplicationUser user, int? selectedDepartmentId = null)
        {
            var departments = await context.Departments
                .Where(d => d.IsActive)
                .Include(d => d.HeadUser)
                .OrderBy(d => d.Name)
                .ToListAsync();

            var adminNames = await context.Users
                .Where(u => u.UserRole == UserRole.Admin && u.IsActive)
                .Select(u => u.FullName)
                .ToListAsync();

            return new LeaveRouteInfo
            {
                OwnDepartmentId = user.DepartmentId,
                SelectedDepartmentId = selectedDepartmentId ?? user.DepartmentId,
                Departments = departments.Select(d => new LeaveRouteDepartment
                {
                    Id = d.Id,
                    Name = d.Name,
                    HeadName = d.HeadUser?.FullName
                }).ToList(),
                AdminNames = adminNames.Where(n => !string.IsNullOrWhiteSpace(n)).ToList()
            };
        }

        /// <summary>
        /// Resolves the department the request goes to. Returns null when the chosen
        /// department does not exist or is inactive.
        /// </summary>
        public static async Task<Department?> ResolveTargetAsync(
            ApplicationDbContext context, ApplicationUser user, int? targetDepartmentId)
        {
            int? id = targetDepartmentId ?? user.DepartmentId;
            if (id == null) return null;
            return await context.Departments.FirstOrDefaultAsync(d => d.Id == id.Value && d.IsActive);
        }

        /// <summary>LeaveRequest.DepartmentId (a string) -> department name, for the "Sent to" column.</summary>
        public static async Task<Dictionary<string, string>> DepartmentNamesAsync(ApplicationDbContext context)
        {
            return await context.Departments
                .ToDictionaryAsync(d => d.Id.ToString(), d => d.Name);
        }
    }
}
