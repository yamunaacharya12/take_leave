using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Take_Leave.Api.Dtos;
using Take_Leave.Data;
using Take_Leave.Models;

namespace Take_Leave.Api.Auth
{
    public class PortalProvisioningResult
    {
        public bool Success { get; set; }
        public int StatusCode { get; set; } = 200;
        public string? Error { get; set; }
        public ApplicationUser? User { get; set; }
        public bool Created { get; set; }

        public static PortalProvisioningResult Fail(int code, string error) => new() { Success = false, StatusCode = code, Error = error };
    }

    public interface IPortalProvisioningService
    {
        /// <summary>Finds the person (by e-mail or LCID/Employee ID) or creates them on first visit.</summary>
        Task<PortalProvisioningResult> FindOrCreateAsync(PortalSsoRequestDto request);
    }

    /// <summary>
    /// The portal has already registered and approved the person, so nobody registers twice and
    /// no password is stored here. Rules:
    ///  - the portal can only create/refresh Students and Staff - never Admins or Department Heads;
    ///  - Admin accounts can never sign in through the portal (they use their password);
    ///  - a deactivated account stays blocked.
    /// </summary>
    public class PortalProvisioningService : IPortalProvisioningService
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ApplicationDbContext _context;
        private readonly ILogger<PortalProvisioningService> _logger;

        public PortalProvisioningService(
            UserManager<ApplicationUser> userManager,
            RoleManager<IdentityRole> roleManager,
            ApplicationDbContext context,
            ILogger<PortalProvisioningService> logger)
        {
            _userManager = userManager;
            _roleManager = roleManager;
            _context = context;
            _logger = logger;
        }

        public async Task<PortalProvisioningResult> FindOrCreateAsync(PortalSsoRequestDto r)
        {
            bool isStudent = r.Role.Trim().Equals("Student", StringComparison.OrdinalIgnoreCase);
            bool isStaff = r.Role.Trim().Equals("Staff", StringComparison.OrdinalIgnoreCase);
            if (!isStudent && !isStaff)
            {
                return PortalProvisioningResult.Fail(400, "role must be \"Student\" or \"Staff\".");
            }

            var email = r.Email.Trim().ToLowerInvariant();
            var externalId = r.ExternalId.Trim();
            var departmentName = r.Department.Trim();

            var department = await _context.Departments
                .FirstOrDefaultAsync(d => d.IsActive && d.Name.ToLower() == departmentName.ToLower());

            var user = await _userManager.FindByEmailAsync(email)
                       ?? await _userManager.Users.FirstOrDefaultAsync(u => u.EmployeeId == externalId);

            if (user != null)
            {
                if (await _userManager.IsInRoleAsync(user, "Admin") || user.UserRole == UserRole.Admin)
                {
                    return PortalProvisioningResult.Fail(403, "Admin accounts cannot sign in through the portal.");
                }
                if (!user.IsActive)
                {
                    return PortalProvisioningResult.Fail(403, "This account has been deactivated.");
                }

                // Keep the profile in step with the portal (never touches roles or passwords).
                bool plain = user.UserRole == UserRole.Student || user.UserRole == UserRole.Staff;
                if (plain)
                {
                    user.FullName = r.FullName.Trim();
                    if (!string.IsNullOrWhiteSpace(r.Phone)) user.PhoneNumber = r.Phone.Trim();
                    if (!string.IsNullOrWhiteSpace(r.Semester)) user.Designation = r.Semester.Trim();
                    if (string.IsNullOrWhiteSpace(user.EmployeeId)) user.EmployeeId = externalId;
                    if (department != null) user.DepartmentId = department.Id;
                }
                if (!user.IsApproved)
                {
                    user.IsApproved = true;          // the portal already approved this person
                    user.ApprovalDate = DateTime.UtcNow;
                }

                var updated = await _userManager.UpdateAsync(user);
                if (!updated.Succeeded)
                {
                    _logger.LogError("Portal sync failed for {Email}: {Errors}", email, string.Join(", ", updated.Errors.Select(e => e.Description)));
                    return PortalProvisioningResult.Fail(500, "The account could not be updated.");
                }

                return new PortalProvisioningResult { Success = true, User = user, Created = false };
            }

            if (department == null)
            {
                return PortalProvisioningResult.Fail(422,
                    $"Department \"{departmentName}\" does not exist in the leave system. Ask the administrator to create it (or fix the name).");
            }

            var roleName = isStudent ? "Student" : "Staff";
            var created = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = r.FullName.Trim(),
                EmployeeId = externalId,
                DepartmentId = department.Id,
                Designation = (r.Semester ?? string.Empty).Trim(),
                PhoneNumber = string.IsNullOrWhiteSpace(r.Phone) ? null : r.Phone.Trim(),
                JoiningDate = DateTime.UtcNow,
                RegistrationDate = DateTime.UtcNow,
                UserRole = isStudent ? UserRole.Student : UserRole.Staff,
                IsApproved = true,
                ApprovalDate = DateTime.UtcNow,
                IsActive = true,
                // Students have no yearly entitlement
                AnnualLeaveBalance = isStudent ? 0 : 20,
                SickLeaveBalance = isStudent ? 0 : 12,
                EmergencyLeaveBalance = isStudent ? 0 : 5
            };

            // No password on purpose: this person signs in through the portal only.
            var result = await _userManager.CreateAsync(created);
            if (!result.Succeeded)
            {
                return PortalProvisioningResult.Fail(400, string.Join(" ", result.Errors.Select(e => e.Description)));
            }

            if (!await _roleManager.RoleExistsAsync(roleName))
            {
                await _roleManager.CreateAsync(new IdentityRole(roleName));
            }
            await _userManager.AddToRoleAsync(created, roleName);

            return new PortalProvisioningResult { Success = true, User = created, Created = true };
        }
    }
}