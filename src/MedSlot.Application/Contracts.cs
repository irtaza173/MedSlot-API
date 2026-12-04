using System.ComponentModel.DataAnnotations;
using MedSlot.Domain;

namespace MedSlot.Application;

public sealed record RegisterRequest(
    [Required, StringLength(100, MinimumLength = 2)] string FullName,
    [Required, EmailAddress] string Email,
    [Required, StringLength(100, MinimumLength = 8)] string Password);

public sealed record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password);

public sealed record AuthResponse(string AccessToken, DateTime ExpiresAtUtc, Guid UserId, string FullName, Role Role);

public sealed record DoctorDto(Guid Id, string FullName, string Specialty, int SlotMinutes);

public sealed record SlotDto(DateTime StartsAtUtc, DateTime EndsAtUtc, bool Available);

public sealed record BookAppointmentRequest(
    [Required] Guid DoctorId,
    [Required] DateTime StartsAtUtc,
    [StringLength(500)] string? Reason);

public sealed record AppointmentDto(
    Guid Id,
    Guid DoctorId,
    string DoctorName,
    string Specialty,
    Guid PatientId,
    string PatientName,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    string? Reason,
    AppointmentStatus Status);
