using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Take_Leave.Models;

namespace Take_Leave.Data
{
    public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<Department> Departments { get; set; }
        public DbSet<Notice> Notices { get; set; }
        public DbSet<Notification> Notifications { get; set; }
        public DbSet<LeaveStatusHistory> LeaveStatusHistories { get; set; }


        public DbSet<LeaveRequest> LeaveRequests { get; set; }
        public DbSet<LeaveBalance> LeaveBalances { get; set; }
        public DbSet<NotificationLog> NotificationLogs { get; set; }
        public DbSet<ActivityLog> ActivityLogs { get; set; }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);

            // Configure Department - HeadUser relationship with NO CASCADE
            builder.Entity<Department>()
                .HasOne(d => d.HeadUser)
                .WithMany()
                .HasForeignKey(d => d.HeadUserId)
                .OnDelete(DeleteBehavior.Restrict); // Changed to Restrict

            // Other relationships
            builder.Entity<LeaveRequest>()
                .HasOne(l => l.User)
                .WithMany()
                .HasForeignKey(l => l.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<LeaveBalance>()
                .HasOne(l => l.User)
                .WithMany()
                .HasForeignKey(l => l.UserId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<NotificationLog>()
                .HasOne(n => n.LeaveRequest)
                .WithMany()
                .HasForeignKey(n => n.LeaveRequestId)
                .OnDelete(DeleteBehavior.NoAction);

            builder.Entity<NotificationLog>()
                .HasOne(n => n.RecipientUser)
                .WithMany()
                .HasForeignKey(n => n.RecipientUserId)
                .OnDelete(DeleteBehavior.Restrict);

            // ActivityLog relationships — all optional, since a general activity
            // event (e.g. "Staff registered", "Department added") may not be
            // tied to a specific leave request, recipient, or performing user.
            builder.Entity<ActivityLog>()
                .HasOne(a => a.LeaveRequest)
                .WithMany()
                .HasForeignKey(a => a.LeaveRequestId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.NoAction);

            builder.Entity<ActivityLog>()
                .HasOne(a => a.RecipientUser)
                .WithMany()
                .HasForeignKey(a => a.RecipientUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            builder.Entity<ActivityLog>()
                .HasOne(a => a.PerformedByUser)
                .WithMany()
                .HasForeignKey(a => a.PerformedByUserId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);

            // Notice <-> Department many-to-many (restored; the tables already exist
            // in your database and in the EF model snapshot, so this needs no migration).
            // An empty Departments collection means "All Departments".
            builder.Entity<Notice>()
                .HasMany(n => n.Departments)
                .WithMany();

            // In-app notifications (bell menu). Deleting a user removes their notifications.
            builder.Entity<Notification>()
                .HasOne(n => n.User)
                .WithMany()
                .HasForeignKey(n => n.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<Notification>()
                .HasIndex(n => new { n.UserId, n.IsRead });

            // Audit trail of every status change of a leave request
            builder.Entity<LeaveStatusHistory>()
                .HasOne(h => h.LeaveRequest)
                .WithMany()
                .HasForeignKey(h => h.LeaveRequestId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.Entity<LeaveStatusHistory>()
                .HasIndex(h => h.LeaveRequestId);
        }
    }
}