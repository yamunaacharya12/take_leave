namespace Take_Leave.Services
{
    /// <summary>
    /// Creates the notifications shown in the bell menu (with sound) inside the app.
    /// Failures are logged and swallowed on purpose: a problem with the bell must
    /// never break a leave application or an approval.
    /// </summary>
    public interface IInAppNotificationService
    {
        Task NotifyUserAsync(string userId, string title, string message, string type = "System", string? url = null);

        Task NotifyUsersAsync(IEnumerable<string> userIds, string title, string message,
            string type = "System", string? url = null, string? excludeUserId = null);

        Task NotifyAdminsAsync(string title, string message, string type = "System",
            string? url = null, string? excludeUserId = null);
    }
}
