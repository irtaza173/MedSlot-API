using MedSlot.Domain;
using Microsoft.EntityFrameworkCore;

namespace MedSlot.Application;

public sealed class AuthService(IMedSlotDbContext db, IPasswordService passwords, ITokenService tokens)
{
    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email, ct))
            throw new ConflictException("An account with this email already exists.");

        var user = new User { FullName = request.FullName.Trim(), Email = email, Role = Role.Patient };
        user.PasswordHash = passwords.Hash(user, request.Password);

        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        return Issue(user);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);

        // Same message for unknown email and wrong password: don't leak which accounts exist.
        if (user is null || !passwords.Verify(user, request.Password))
            throw new UnauthorizedException("Invalid email or password.");

        return Issue(user);
    }

    private AuthResponse Issue(User user)
    {
        var (token, expires) = tokens.Create(user);
        return new AuthResponse(token, expires, user.Id, user.FullName, user.Role);
    }
}

public sealed class DoctorService(IMedSlotDbContext db, TimeProvider clock)
{
    public async Task<IReadOnlyList<DoctorDto>> ListAsync(string? specialty, CancellationToken ct = default)
    {
        var query = db.Doctors.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(specialty))
            query = query.Where(d => d.Specialty.ToLower() == specialty.Trim().ToLower());

        return await query
            .OrderBy(d => d.FullName)
            .Select(d => new DoctorDto(d.Id, d.FullName, d.Specialty, d.SlotMinutes))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SlotDto>> GetSlotsAsync(Guid doctorId, DateOnly date, CancellationToken ct = default)
    {
        var doctor = await db.Doctors.AsNoTracking().SingleOrDefaultAsync(d => d.Id == doctorId, ct)
                     ?? throw new NotFoundException("Doctor not found.");

        var dayStart = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var dayEnd = dayStart.AddDays(1);
        var booked = await db.Appointments.AsNoTracking()
            .Where(a => a.DoctorId == doctorId
                        && a.Status != AppointmentStatus.Cancelled
                        && a.StartsAtUtc >= dayStart && a.StartsAtUtc < dayEnd)
            .Select(a => a.StartsAtUtc)
            .ToListAsync(ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var taken = booked.ToHashSet();

        return doctor.SlotsOn(date)
            .Select(s => new SlotDto(s, s.AddMinutes(doctor.SlotMinutes), s > now && !taken.Contains(s)))
            .ToList();
    }
}

public sealed class AppointmentService(IMedSlotDbContext db, TimeProvider clock)
{
    public const int MaxActiveAppointmentsPerPatient = 5;

    public async Task<AppointmentDto> BookAsync(Caller caller, BookAppointmentRequest request, CancellationToken ct = default)
    {
        if (caller.Role != Role.Patient)
            throw new ForbiddenException("Only patients can book appointments.");

        var start = DateTime.SpecifyKind(request.StartsAtUtc, DateTimeKind.Utc);
        if (start <= clock.GetUtcNow().UtcDateTime)
            throw new ValidationException("Appointments must be booked in the future.");

        var doctor = await db.Doctors.SingleOrDefaultAsync(d => d.Id == request.DoctorId, ct)
                     ?? throw new NotFoundException("Doctor not found.");

        if (!doctor.IsValidSlot(start))
            throw new ValidationException(
                $"{start:u} is not a bookable slot. Use GET /api/doctors/{doctor.Id}/slots to see valid times.");

        var slotTaken = await db.Appointments.AnyAsync(a =>
            a.DoctorId == doctor.Id && a.StartsAtUtc == start && a.Status != AppointmentStatus.Cancelled, ct);
        if (slotTaken)
            throw new ConflictException("This slot has just been booked by someone else.");

        var now = clock.GetUtcNow().UtcDateTime;
        var active = await db.Appointments.CountAsync(a =>
            a.PatientId == caller.UserId && a.Status == AppointmentStatus.Booked && a.StartsAtUtc > now, ct);
        if (active >= MaxActiveAppointmentsPerPatient)
            throw new ValidationException($"You can hold at most {MaxActiveAppointmentsPerPatient} upcoming appointments.");

        var appointment = new Appointment
        {
            DoctorId = doctor.Id,
            PatientId = caller.UserId,
            StartsAtUtc = start,
            EndsAtUtc = start.AddMinutes(doctor.SlotMinutes),
            Reason = request.Reason?.Trim()
        };
        db.Appointments.Add(appointment);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The unique index on active (DoctorId, StartsAtUtc) closes the race between check and insert.
            throw new ConflictException("This slot has just been booked by someone else.");
        }

        return await GetAsync(caller, appointment.Id, ct);
    }

    public async Task<AppointmentDto> GetAsync(Caller caller, Guid id, CancellationToken ct = default)
    {
        var appt = await Query().SingleOrDefaultAsync(a => a.Id == id, ct)
                   ?? throw new NotFoundException("Appointment not found.");
        EnsureCanSee(caller, appt);
        return ToDto(appt);
    }

    public async Task<IReadOnlyList<AppointmentDto>> ListMineAsync(Caller caller, bool upcomingOnly, CancellationToken ct = default)
    {
        var query = Query();
        query = caller.Role switch
        {
            Role.Patient => query.Where(a => a.PatientId == caller.UserId),
            Role.Doctor => query.Where(a => a.Doctor!.UserId == caller.UserId),
            _ => query
        };

        if (upcomingOnly)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            query = query.Where(a => a.StartsAtUtc > now && a.Status == AppointmentStatus.Booked);
        }

        var list = await query.OrderBy(a => a.StartsAtUtc).ToListAsync(ct);
        return list.Select(ToDto).ToList();
    }

    public async Task<AppointmentDto> CancelAsync(Caller caller, Guid id, CancellationToken ct = default)
    {
        var appt = await Query().SingleOrDefaultAsync(a => a.Id == id, ct)
                   ?? throw new NotFoundException("Appointment not found.");
        EnsureCanSee(caller, appt);

        if (appt.StartsAtUtc <= clock.GetUtcNow().UtcDateTime)
            throw new ValidationException("Past appointments cannot be cancelled.");

        Apply(appt.Cancel);
        await db.SaveChangesAsync(ct);
        return ToDto(appt);
    }

    public async Task<AppointmentDto> CompleteAsync(Caller caller, Guid id, CancellationToken ct = default)
    {
        if (caller.Role == Role.Patient)
            throw new ForbiddenException("Only the doctor or an admin can complete an appointment.");

        var appt = await Query().SingleOrDefaultAsync(a => a.Id == id, ct)
                   ?? throw new NotFoundException("Appointment not found.");
        EnsureCanSee(caller, appt);

        Apply(appt.Complete);
        await db.SaveChangesAsync(ct);
        return ToDto(appt);
    }

    private IQueryable<Appointment> Query() =>
        db.Appointments.Include(a => a.Doctor).Include(a => a.Patient);

    private static void EnsureCanSee(Caller caller, Appointment appt)
    {
        var allowed = caller.Role switch
        {
            Role.Admin => true,
            Role.Doctor => appt.Doctor!.UserId == caller.UserId,
            _ => appt.PatientId == caller.UserId
        };
        // 404 rather than 403 so callers can't probe for other people's appointment ids.
        if (!allowed) throw new NotFoundException("Appointment not found.");
    }

    private static void Apply(Action transition)
    {
        try { transition(); }
        catch (InvalidOperationException ex) { throw new ConflictException(ex.Message); }
    }

    private static AppointmentDto ToDto(Appointment a) => new(
        a.Id, a.DoctorId, a.Doctor!.FullName, a.Doctor.Specialty,
        a.PatientId, a.Patient!.FullName, a.StartsAtUtc, a.EndsAtUtc, a.Reason, a.Status);
}
