namespace MedSlot.Domain;

public enum Role
{
    Patient = 0,
    Doctor = 1,
    Admin = 2
}

public enum AppointmentStatus
{
    Booked = 0,
    Cancelled = 1,
    Completed = 2
}

public sealed class User
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string FullName { get; set; }
    public required string Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public Role Role { get; set; } = Role.Patient;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed class Doctor
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid UserId { get; init; }
    public User? User { get; init; }
    public required string FullName { get; set; }
    public required string Specialty { get; set; }

    /// <summary>Working day start (UTC hour, inclusive).</summary>
    public int DayStartHour { get; set; } = 9;

    /// <summary>Working day end (UTC hour, exclusive).</summary>
    public int DayEndHour { get; set; } = 17;

    public int SlotMinutes { get; set; } = 30;

    public bool WorksOn(DateTime utc) =>
        utc.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    /// <summary>All slot start times on the given date, ignoring existing bookings.</summary>
    public IEnumerable<DateTime> SlotsOn(DateOnly date)
    {
        var day = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        if (!WorksOn(day)) yield break;

        for (var t = day.AddHours(DayStartHour); t < day.AddHours(DayEndHour); t = t.AddMinutes(SlotMinutes))
            yield return t;
    }

    public bool IsValidSlot(DateTime startUtc) =>
        SlotsOn(DateOnly.FromDateTime(startUtc)).Contains(startUtc);
}

public sealed class Appointment
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid DoctorId { get; init; }
    public Doctor? Doctor { get; init; }
    public Guid PatientId { get; init; }
    public User? Patient { get; init; }
    public DateTime StartsAtUtc { get; init; }
    public DateTime EndsAtUtc { get; init; }
    public string? Reason { get; init; }
    public AppointmentStatus Status { get; private set; } = AppointmentStatus.Booked;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;

    public void Cancel()
    {
        if (Status != AppointmentStatus.Booked)
            throw new InvalidOperationException($"Cannot cancel an appointment that is {Status}.");
        Status = AppointmentStatus.Cancelled;
    }

    public void Complete()
    {
        if (Status != AppointmentStatus.Booked)
            throw new InvalidOperationException($"Cannot complete an appointment that is {Status}.");
        Status = AppointmentStatus.Completed;
    }
}
