using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Take_Leave.Api.Auth;
using Take_Leave.Data;
using Take_Leave.Models;
using Take_Leave.Models.Options;
using Take_Leave.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container
builder.Services.AddControllersWithViews();

// Database Context
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// Identity with Role support
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequireDigit = true;
    options.Password.RequiredLength = 6;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = true;
    options.Password.RequireLowercase = true;
    options.User.RequireUniqueEmail = true;
    options.SignIn.RequireConfirmedAccount = false;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders();

// Register Services
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddScoped<IWhatsAppService, TwilioWhatsAppService>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddScoped<IActivityLogService, ActivityLogService>();
builder.Services.AddScoped<IInAppNotificationService, InAppNotificationService>();
builder.Services.AddScoped<IFileStorageService, FileStorageService>();
builder.Services.AddScoped<ILeaveHistoryService, LeaveHistoryService>();
builder.Services.AddScoped<ILeaveRulesService, LeaveRulesService>();
builder.Services.AddScoped<ILeaveAccessService, LeaveAccessService>();
builder.Services.AddScoped<ILeaveApplicationService, LeaveApplicationService>();
builder.Services.AddScoped<ILeaveDecisionService, LeaveDecisionService>();
builder.Services.Configure<LeaveSettings>(builder.Configuration.GetSection("LeaveSettings"));
builder.Services.AddMemoryCache();

// ---- API (see the Api folder): token login for the portal / mobile app ----
var jwtSettings = JwtSettings.From(builder.Configuration);
builder.Services.AddSingleton(jwtSettings);
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IPortalSignatureVerifier, PortalSignatureVerifier>();
builder.Services.AddScoped<IPortalProvisioningService, PortalProvisioningService>();

// Configure cookie settings
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.LogoutPath = "/Account/Logout";
    options.AccessDeniedPath = "/Account/AccessDenied";
    options.ExpireTimeSpan = TimeSpan.FromDays(7);
    options.SlidingExpiration = true;
    options.Cookie.HttpOnly = true;
    // SameAsRequest works both on https and on a plain-http college intranet server.
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
});

// Bearer tokens are used ONLY by the /api endpoints. The web pages keep using the cookie above.
builder.Services.AddAuthentication()
    .AddJwtBearer(ApiAuth.Scheme, options =>
    {
        options.MapInboundClaims = false; // keep the short claim names: sub, name, role...
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtSettings.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(jwtSettings.KeyBytes),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
    });

// Browsers on another website may call the API only if their address is listed in
// appsettings:  "Cors": { "AllowedOrigins": [ "https://portal.example.com" ] }
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options => options.AddPolicy("ApiPolicy", policy =>
{
    if (corsOrigins.Length > 0)
    {
        policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod();
    }
}));

// Slows down password guessing on the API sign-in endpoints.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", httpContext => RateLimitPartition.GetFixedWindowLimiter(
        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var app = builder.Build();

// Configure pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

// Basic hardening headers
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "SAMEORIGIN";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

// SECURITY: leave documents used to be saved in wwwroot/uploads, which anyone could open
// without logging in. That folder is no longer served. Documents are now downloaded only
// through LeaveDocumentController (and the API), which check who is asking.
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/uploads"))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});

app.UseStaticFiles();
app.UseRouting();
app.UseCors("ApiPolicy");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

if (jwtSettings.IsEphemeralKey)
{
    app.Logger.LogWarning("API: Jwt:Key is not set (needs 32+ characters). A temporary key is used, so API tokens stop working whenever the app restarts.");
}

// ---------------------------------------------------------------------------
// Startup: optional auto-migrate + make sure the admin account exists.
// The admin is NEVER deleted or reset to a known password any more.
//   Seed:AdminEmail      (optional)  default admin@texascollege.edu.np
//   Seed:AdminPassword   (optional)  if missing, a random password is generated and
//                                    written once to the log when the admin is first created.
//   Database:AutoMigrate (optional)  true = apply pending migrations at startup
// ---------------------------------------------------------------------------
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();
    var configuration = services.GetRequiredService<IConfiguration>();
    var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
    var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
    var context = services.GetRequiredService<ApplicationDbContext>();

    try
    {
        if (configuration.GetValue<bool>("Database:AutoMigrate"))
        {
            await context.Database.MigrateAsync();
        }

        // All roles the application uses
        foreach (var roleName in new[] { "Admin", "DepartmentHead", "Staff", "Student" })
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole(roleName));
            }
        }

        var adminEmail = configuration["Seed:AdminEmail"] ?? "admin@texascollege.edu.np";
        var admin = await userManager.FindByEmailAsync(adminEmail);

        if (admin == null)
        {
            var adminDept = await context.Departments.FirstOrDefaultAsync(d => d.Name == "Administration");
            if (adminDept == null)
            {
                adminDept = new Department
                {
                    Name = "Administration",
                    Description = "Administration Department",
                    IsActive = true,
                    CreatedDate = DateTime.UtcNow
                };
                context.Departments.Add(adminDept);
                await context.SaveChangesAsync();
            }

            var configuredPassword = configuration["Seed:AdminPassword"];
            var password = string.IsNullOrWhiteSpace(configuredPassword)
                ? "Tl" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(12)).Replace('+', 'x').Replace('/', 'y').TrimEnd('=') + "9a"
                : configuredPassword;

            admin = new ApplicationUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                FullName = "System Administrator",
                EmployeeId = "ADMIN001",
                Designation = "System Administrator",
                DepartmentId = adminDept.Id,
                JoiningDate = DateTime.UtcNow.AddYears(-5),
                UserRole = UserRole.Admin,
                IsApproved = true,
                EmailConfirmed = true,
                IsActive = true,
                RegistrationDate = DateTime.UtcNow,
                AnnualLeaveBalance = 30,
                SickLeaveBalance = 15,
                EmergencyLeaveBalance = 10
            };

            var created = await userManager.CreateAsync(admin, password);
            if (created.Succeeded)
            {
                await userManager.AddToRoleAsync(admin, "Admin");
                if (string.IsNullOrWhiteSpace(configuredPassword))
                {
                    logger.LogWarning("Admin account created: {Email} / generated password: {Password}  (shown once - log in and change it)", adminEmail, password);
                }
                else
                {
                    logger.LogInformation("Admin account created for {Email} using Seed:AdminPassword.", adminEmail);
                }
            }
            else
            {
                logger.LogError("Could not create the admin account: {Errors}", string.Join(", ", created.Errors.Select(e => e.Description)));
            }
        }
        else
        {
            // Repair without touching the password
            bool changed = false;
            if (admin.UserRole != UserRole.Admin) { admin.UserRole = UserRole.Admin; changed = true; }
            if (!admin.IsApproved) { admin.IsApproved = true; changed = true; }
            if (!admin.IsActive) { admin.IsActive = true; changed = true; }
            if (changed) await userManager.UpdateAsync(admin);
            if (!await userManager.IsInRoleAsync(admin, "Admin")) await userManager.AddToRoleAsync(admin, "Admin");

            if (await userManager.CheckPasswordAsync(admin, "Admin@1991"))
            {
                logger.LogWarning("SECURITY: the admin account still uses the old default password. Change it now (Admin > My Profile > Change Password).");
            }
        }
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Startup seeding failed");
    }
}

app.Run();