using MedSlot.Application;
using MedSlot.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MedSlot.Infrastructure;

public sealed class MedSlotDbContext(DbContextOptions<MedSlotDbContext> options) : DbContext(options), IMedSlotDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Doctor> Doctors => Set<Doctor>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.FullName).HasMaxLength(100);
            e.Property(u => u.Email).HasMaxLength(256);
            e.Property(u => u.Role).HasConversion<string>().HasMaxLength(16);
        });

        b.Entity<Doctor>(e =>
        {
            e.HasOne(d => d.User).WithOne().HasForeignKey<Doctor>(d => d.UserId);
            e.Property(d => d.Specialty).HasMaxLength(80);
        });

        b.Entity<Appointment>(e =>
        {
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(a => a.Reason).HasMaxLength(500);
            e.HasOne(a => a.Doctor).WithMany().HasForeignKey(a => a.DoctorId);
            e.HasOne(a => a.Patient).WithMany().HasForeignKey(a => a.PatientId);

            // One active booking per doctor per slot, enforced by the database.
            e.HasIndex(a => new { a.DoctorId, a.StartsAtUtc })
             .IsUnique()
             .HasFilter("\"Status\" <> 'Cancelled'");
        });
    }
}

public sealed class PasswordService : IPasswordService
{
    private readonly PasswordHasher<User> _hasher = new();

    public string Hash(User user, string password) => _hasher.HashPassword(user, password);

    public bool Verify(User user, string password) =>
        _hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
}

public static class DependencyInjection
{
    public static IServiceCollection AddMedSlotInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<MedSlotDbContext>(o =>
            o.UseSqlite(config.GetConnectionString("MedSlot") ?? "Data Source=medslot.db"));
        services.AddScoped<IMedSlotDbContext>(sp => sp.GetRequiredService<MedSlotDbContext>());
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddSingleton(TimeProvider.System);

        services.AddScoped<AuthService>();
        services.AddScoped<DoctorService>();
        services.AddScoped<AppointmentService>();
        return services;
    }
}

public static class DbSeeder
{
    public const string DemoPassword = "Demo@12345";

    /// <summary>Creates the schema and demo doctors and admin on first run.</summary>
    public static async Task SeedAsync(MedSlotDbContext db, IPasswordService passwords)
    {
        await db.Database.EnsureCreatedAsync();
        if (await db.Doctors.AnyAsync()) return;

        (string Name, string Email, string Specialty)[] doctors =
        [
            ("Dr. Ayesha Khan", "ayesha.khan@medslot.dev", "Cardiology"),
            ("Dr. Bilal Ahmed", "bilal.ahmed@medslot.dev", "Dermatology"),
            ("Dr. Sara Malik", "sara.malik@medslot.dev", "General Practice"),
            ("Dr. Usman Tariq", "usman.tariq@medslot.dev", "Pediatrics")
        ];

        foreach (var (name, email, specialty) in doctors)
        {
            var user = new User { FullName = name, Email = email, Role = Role.Doctor };
            user.PasswordHash = passwords.Hash(user, DemoPassword);
            db.Users.Add(user);
            db.Doctors.Add(new Doctor { UserId = user.Id, FullName = name, Specialty = specialty });
        }

        var admin = new User { FullName = "Clinic Admin", Email = "admin@medslot.dev", Role = Role.Admin };
        admin.PasswordHash = passwords.Hash(admin, DemoPassword);
        db.Users.Add(admin);

        await db.SaveChangesAsync();
    }
}
