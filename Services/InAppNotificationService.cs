using Microsoft.EntityFrameworkCore;
using Take_Leave.Data;
using Take_Leave.Models;

namespace Take_Leave.Services
{
    public class InAppNotificationService : IInAppNotificationService
    {
        private readonly ApplicationDbContext _context;
        private readonly ILogger<InAppNotificationService> _logger;

        public InAppNotificationService(ApplicationDbContext context, ILogger<InAppNotificationService> logger)
        {
            _context = context;
            _logger = logger;
        }

        public Task NotifyUserAsync(string userId, string title, string message, string type = "System", string? url = null)
            => NotifyUsersAsync(new[] { userId }, title, message, type, url);

        public async Task NotifyUsersAsync(IEnumerable<string> userIds, string title, string message,
            string type = "System", string? url = null, string? excludeUserId = null)
        {
            try
            {
                var ids = userIds
                    .Where(id => !string.IsNullOrEmpty(id) && id != excludeUserId)
                    .Distinct()
                    .ToList();

                if (ids.Count == 0) return;

                var now = DateTime.UtcNow;
                foreach (var id in ids)
                {
                    _context.Notifications.Add(new Notification
                    {
                        UserId = id,
                        Title = Limit(title, 150),
                        Message = Limit(message, 1000),
                        Type = type,
                        Url = url,
                        CreatedDate = now
                    });
                }

                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not create in-app notification '{Title}'", title);

                // The shared DbContext must not keep the failed rows, otherwise the
                // caller's next SaveChanges would try (and fail) to insert them again.
                foreach (var entry in _context.ChangeTracker.Entries<Notification>()
                             .Where(e => e.State == EntityState.Added).ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }
        }

        public async Task NotifyAdminsAsync(string title, string message, string type = "System",
            string? url = null, string? excludeUserId = null)
        {
            var adminIds = await _context.Users
                .Where(u => u.UserRole == UserRole.Admin && u.IsActive)
                .Select(u => u.Id)
                .ToListAsync();

            await NotifyUsersAsync(adminIds, title, message, type, url, excludeUserId);
        }

        private static string Limit(string value, int max)
            => string.IsNullOrEmpty(value) || value.Length <= max ? value : value[..(max - 1)] + "…";
    }
}
