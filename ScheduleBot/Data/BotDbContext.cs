using Microsoft.EntityFrameworkCore;
using ScheduleBot.Models;

namespace ScheduleBot.Data
{
    public class BotDbContext : DbContext
    {
        public DbSet<Employee> Employees { get; set; }
        public DbSet<ShiftPreference> ShiftPreferences { get; set; }

        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseSqlServer(@"Data Source=DESKTOP-CRQEPHK;Initial Catalog=ScheduleBotDB;Integrated Security=True;TrustServerCertificate=True");
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ShiftPreference>()
                .HasOne(sp => sp.Employee)
                .WithMany()
                .HasForeignKey(sp => sp.EmployeeId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<ShiftPreference>()
                .HasIndex(sp => new { sp.EmployeeId, sp.WeekStart, sp.Day })
                .IsUnique();
        }
    }
}