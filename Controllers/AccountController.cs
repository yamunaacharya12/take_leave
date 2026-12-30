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
    public class AccountController : Controller
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ApplicationDbContext _context;
        private readonly IEmailService _emailService;
        private readonly IInAppNotificationService _inApp;

        public AccountController(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            RoleManager<IdentityRole> roleManager,
            ApplicationDbContext context,
            IEmailService emailService,
            IInAppNotificationService inApp)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _roleManager = roleManager;
            _context = context;
            _emailService = emailService;
            _inApp = inApp;
        }

        [HttpGet]
        public IActionResult Login(string returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(LoginViewModel model, string returnUrl = null)
        {
            ViewData["ReturnUrl"] = returnUrl;

            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email);

                if (user == null)
                {
                    ModelState.AddModelError(string.Empty, "Invalid login attempt. Email not found.");
                    return View(model);
                }

                if (!user.IsApproved)
                {
                    ModelState.AddModelError(string.Empty, "Your account is pending admin approval. Please check back later.");
                    return View(model);
                }

                if (!user.IsActive)
                {
                    ModelState.AddModelError(string.Empty, "Your account has been deactivated. Please contact administrator.");
                    return View(model);
                }

                var result = await _signInManager.PasswordSignInAsync(user.UserName, model.Password, model.RememberMe, lockoutOnFailure: true);

                if (result.Succeeded)
                {
                    user.LastLoginDate = DateTime.UtcNow;
                    await _userManager.UpdateAsync(user);

                    if (await _userManager.IsInRoleAsync(user, "Admin"))
                    {
                        return RedirectToLocal(returnUrl) ?? RedirectToAction("Dashboard", "Admin");
                    }
                    else if (await _userManager.IsInRoleAsync(user, "DepartmentHead"))
                    {
                        return RedirectToLocal(returnUrl) ?? RedirectToAction("Dashboard", "DepartmentHead");
                    }
                    else if (await _userManager.IsInRoleAsync(user, "Staff"))
                    {
                        return RedirectToLocal(returnUrl) ?? RedirectToAction("Dashboard", "Staff");
                    }
                    else if (await _userManager.IsInRoleAsync(user, "Student"))
                    {
                        return RedirectToLocal(returnUrl) ?? RedirectToAction("Dashboard", "Student");
                    }
                }

                if (result.IsLockedOut)
                {
                    ModelState.AddModelError(string.Empty, "Account locked out. Please try again later.");
                }
                else if (result.IsNotAllowed)
                {
                    ModelState.AddModelError(string.Empty, "Login not allowed. Please confirm your email.");
                }
                else
                {
                    ModelState.AddModelError(string.Empty, "Invalid password. Please try again.");
                }
            }

            return View(model);
        }

        [HttpGet]
        public IActionResult Register()
        {
            ViewBag.Departments = _context.Departments.Where(d => d.IsActive).ToList();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(RegisterViewModel model)
        {
            if (ModelState.IsValid)
            {
                bool applicantIsStudent = model.ApplicantRole == "Student";

                if (applicantIsStudent && string.IsNullOrWhiteSpace(model.EmployeeId))
                {
                    ModelState.AddModelError("EmployeeId", "LCID is required for students");
                    ViewBag.Departments = _context.Departments.Where(d => d.IsActive).ToList();
                    return View(model);
                }

                if (!string.IsNullOrWhiteSpace(model.EmployeeId))
                {
                    var existingUser = await _userManager.Users
                        .FirstOrDefaultAsync(u => u.EmployeeId == model.EmployeeId);

                    if (existingUser != null)
                    {
                        ModelState.AddModelError("EmployeeId", applicantIsStudent ? "This LCID is already registered" : "Employee ID already exists");
                        ViewBag.Departments = _context.Departments.Where(d => d.IsActive).ToList();
                        return View(model);
                    }
                }

                var existingEmail = await _userManager.FindByEmailAsync(model.Email);
                if (existingEmail != null)
                {
                    ModelState.AddModelError("Email", "Email already registered");
                    ViewBag.Departments = _context.Departments.Where(d => d.IsActive).ToList();
                    return View(model);
                }

                var department = await _context.Departments.FindAsync(model.DepartmentId);

                bool isStudent = model.ApplicantRole == "Student";

                var user = new ApplicationUser
                {
                    UserName = model.Email,
                    Email = model.Email,
                    FullName = model.FullName,
                    EmployeeId = model.EmployeeId,
                    DepartmentId = model.DepartmentId,
                    Designation = model.Designation,
                    JoiningDate = model.JoiningDate,
                    UserRole = isStudent ? UserRole.Student : UserRole.Staff,
                    IsApproved = false,
                    IsActive = true,
                    EmailConfirmed = true,
                    RegistrationDate = DateTime.UtcNow,
                    // Students have no yearly entitlement
                    AnnualLeaveBalance = isStudent ? 0 : 20,
                    SickLeaveBalance = isStudent ? 0 : 12,
                    EmergencyLeaveBalance = isStudent ? 0 : 5
                };

                var result = await _userManager.CreateAsync(user, model.Password);

                if (result.Succeeded)
                {
                    var roleName = isStudent ? "Student" : "Staff";
                    if (!await _roleManager.RoleExistsAsync(roleName))
                    {
                        await _roleManager.CreateAsync(new IdentityRole(roleName));
                    }

                    await _userManager.AddToRoleAsync(user, roleName);

                    var admins = await _userManager.GetUsersInRoleAsync("Admin");
                    foreach (var admin in admins)
                    {
                        await _emailService.SendEmailAsync(admin.Email,
                            $"New {roleName} Registration Pending Approval",
                            $@"<h3>New {roleName} Registration</h3>
                            <p><strong>Name:</strong> {user.FullName}</p>
                            <p><strong>{(isStudent ? "LCID" : "Employee ID")}:</strong> {user.EmployeeId}</p>
                            <p><strong>{(isStudent ? "Program" : "Department")}:</strong> {department?.Name}</p>
                            <p><strong>Email:</strong> {user.Email}</p>
                            <p>Please login to the admin dashboard to approve or reject this registration.</p>");
                    }

                    // In-app alert (bell + sound) for the Admin and for the head of the department
                    // the person registered into - they are the ones who approve registrations.
                    string who = isStudent ? $"Student {user.FullName} (LCID {user.EmployeeId})" : $"Staff member {user.FullName}";
                    string where = department?.Name ?? "a department";

                    await _inApp.NotifyAdminsAsync(
                        $"New {roleName.ToLower()} registration",
                        $"{who} registered for {where} and is waiting for approval.",
                        "Registration",
                        "/Admin/Dashboard");

                    if (!string.IsNullOrEmpty(department?.HeadUserId))
                    {
                        await _inApp.NotifyUserAsync(
                            department.HeadUserId,
                            $"New {roleName.ToLower()} registration",
                            $"{who} registered for {where} and is waiting for approval.",
                            "Registration",
                            "/DepartmentHead/Dashboard");
                    }

                    TempData["Success"] = "Registration successful! Please wait for approval.";
                    return RedirectToAction("RegistrationPending");
                }

                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(string.Empty, error.Description);
                }
            }

            ViewBag.Departments = _context.Departments.Where(d => d.IsActive).ToList();
            return View(model);
        }

        [HttpGet]
        public IActionResult RegistrationPending()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            await _signInManager.SignOutAsync();
            TempData["Success"] = "You have been logged out successfully.";
            return RedirectToAction("Index", "Home");
        }

        [HttpGet]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email);
                if (user != null)
                {
                    var token = await _userManager.GeneratePasswordResetTokenAsync(user);
                    var resetLink = Url.Action("ResetPassword", "Account", new { token, email = user.Email }, Request.Scheme);

                    await _emailService.SendEmailAsync(user.Email,
                        "Password Reset Request",
                        $"<h3>Password Reset</h3><p>Click <a href='{resetLink}'>here</a> to reset your password. This link expires in 24 hours.</p>");

                    TempData["Success"] = "Password reset link has been sent to your email.";
                }
                else
                {
                    TempData["Success"] = "If the email exists, a password reset link has been sent.";
                }
                return RedirectToAction("Login");
            }
            return View(model);
        }

        [HttpGet]
        public IActionResult ResetPassword(string token, string email)
        {
            var model = new ResetPasswordViewModel { Token = token, Email = email };
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
        {
            if (ModelState.IsValid)
            {
                var user = await _userManager.FindByEmailAsync(model.Email);
                if (user != null)
                {
                    var result = await _userManager.ResetPasswordAsync(user, model.Token, model.Password);
                    if (result.Succeeded)
                    {
                        TempData["Success"] = "Password has been reset successfully.";
                        return RedirectToAction("Login");
                    }

                    foreach (var error in result.Errors)
                    {
                        ModelState.AddModelError(string.Empty, error.Description);
                    }
                }
                else
                {
                    ModelState.AddModelError(string.Empty, "Invalid reset attempt.");
                }
            }
            return View(model);
        }

        [HttpGet]
        public IActionResult AccessDenied()
        {
            return View();
        }

        [Authorize]
        [HttpGet]
        public async Task<IActionResult> Profile()
        {
            // Include(Department): GetUserAsync does not load it, so the profile showed "—".
            var userId = _userManager.GetUserId(User);
            var user = await _context.Users
                .Include(u => u.Department)
                .FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null)
            {
                return NotFound();
            }
            return View(user);
        }

        // SECURITY FIX: this action used to copy model.UserRole onto the signed-in user, so ANY
        // logged-in person (even a student) could post UserRole=Admin and make themselves an admin.
        // Roles are now changed only by an administrator (e.g. "Assign Head"), never from a profile form.
        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateProfile(ApplicationUser model)
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            // Only copy the fields a user may edit about themselves.
            user.FullName = model.FullName;
            user.Designation = model.Designation;

            var result = await _userManager.UpdateAsync(user);
            if (result.Succeeded)
            {
                TempData["Success"] = "Profile updated successfully!";
            }
            else
            {
                TempData["Error"] = "Failed to update profile.";
            }

            return ProfileRedirect(user);
        }

        [Authorize]
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(ChangePasswordViewModel model)
        {
            if (!ModelState.IsValid)
            {
                TempData["Error"] = "Please correct the errors and try again.";
                return ProfileRedirect(await _userManager.GetUserAsync(User));
            }

            var user = await _userManager.GetUserAsync(User);
            if (user == null)
            {
                return NotFound();
            }

            var result = await _userManager.ChangePasswordAsync(user, model.CurrentPassword, model.NewPassword);
            if (result.Succeeded)
            {
                await _signInManager.RefreshSignInAsync(user);
                TempData["Success"] = "Password changed successfully!";
            }
            else
            {
                TempData["Error"] = string.Join(" ", result.Errors.Select(e => e.Description));
            }

            return ProfileRedirect(user);
        }

        // Students and staff have their own profile pages; everyone else uses Account/Profile.
        private IActionResult ProfileRedirect(ApplicationUser? user)
        {
            return user?.UserRole switch
            {
                UserRole.Student => RedirectToAction("Profile", "Student"),
                UserRole.Staff => RedirectToAction("Profile", "Staff"),
                _ => RedirectToAction("Profile", "Account")
            };
        }

        private IActionResult RedirectToLocal(string returnUrl)
        {
            if (Url.IsLocalUrl(returnUrl))
            {
                return Redirect(returnUrl);
            }
            return null;
        }
    }
}