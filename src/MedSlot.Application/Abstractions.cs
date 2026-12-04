using MedSlot.Domain;
using Microsoft.EntityFrameworkCore;

namespace MedSlot.Application;

public interface IMedSlotDbContext
{
    DbSet<User> Users { get; }
    DbSet<Doctor> Doctors { get; }
    DbSet<Appointment> Appointments { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public interface IPasswordService
{
    string Hash(User user, string password);
    bool Verify(User user, string password);
}

public interface ITokenService
{
    (string Token, DateTime ExpiresAtUtc) Create(User user);
}

/// <summary>The authenticated caller, resolved from the JWT.</summary>
public sealed record Caller(Guid UserId, Role Role);

// ---- Errors mapped to HTTP problem details by the API layer ----
public abstract class AppException(string message) : Exception(message);
public sealed class NotFoundException(string message) : AppException(message);
public sealed class ConflictException(string message) : AppException(message);
public sealed class ValidationException(string message) : AppException(message);
public sealed class ForbiddenException(string message) : AppException(message);
public sealed class UnauthorizedException(string message) : AppException(message);
