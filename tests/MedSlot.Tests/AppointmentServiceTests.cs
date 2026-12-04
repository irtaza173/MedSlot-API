using MedSlot.Application;
using MedSlot.Domain;
using MedSlot.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MedSlot.Tests;

internal sealed class FixedClock(DateTime utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));
}

public sealed class AppointmentServiceTests : IDisposable
{
    // Monday 1 June 2026, 08:00 UTC
    private static readonly DateTime Now = new(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime TenAm = Now.Date.AddHours(10);

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly MedSlotDbContext _db;
    private readonly AppointmentService _sut;
    private readonly Doctor _doctor;
    private readonly User _alice;
    private readonly User _bob;

    public AppointmentServiceTests()
    {
        _connection.Open();
        _db = new MedSlotDbContext(new DbContextOptionsBuilder<MedSlotDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();

        var doctorUser = new User { FullName = "Dr. Test", Email = "dr@test.dev", Role = Role.Doctor };
        _doctor = new Doctor { UserId = doctorUser.Id, FullName = "Dr. Test", Specialty = "Cardiology" };
        _alice = new User { FullName = "Alice", Email = "alice@test.dev" };
        _bob = new User { FullName = "Bob", Email = "bob@test.dev" };
        _db.AddRange(doctorUser, _doctor, _alice, _bob);
        _db.SaveChanges();

        _sut = new AppointmentService(_db, new FixedClock(Now));
    }

    private static Caller Patient(User u) => new(u.Id, Role.Patient);

    [Fact]
    public async Task Books_a_free_slot()
    {
        var appt = await _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm, "Checkup"));

        Assert.Equal(AppointmentStatus.Booked, appt.Status);
        Assert.Equal(TenAm.AddMinutes(30), appt.EndsAtUtc);
        Assert.Equal("Dr. Test", appt.DoctorName);
    }

    [Fact]
    public async Task Rejects_double_booking_of_the_same_slot()
    {
        await _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm, null));

        await Assert.ThrowsAsync<ConflictException>(() =>
            _sut.BookAsync(Patient(_bob), new(_doctor.Id, TenAm, null)));
    }

    [Fact]
    public async Task A_cancelled_slot_can_be_booked_again()
    {
        var first = await _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm, null));
        await _sut.CancelAsync(Patient(_alice), first.Id);

        var second = await _sut.BookAsync(Patient(_bob), new(_doctor.Id, TenAm, null));
        Assert.Equal(_bob.Id, second.PatientId);
    }

    [Theory]
    [InlineData(7, 0)]   // past
    [InlineData(10, 15)] // not on a slot boundary
    [InlineData(17, 0)]  // after working hours
    public async Task Rejects_invalid_times(int hour, int minute)
    {
        var start = Now.Date.AddHours(hour).AddMinutes(minute);
        await Assert.ThrowsAsync<ValidationException>(() =>
            _sut.BookAsync(Patient(_alice), new(_doctor.Id, start, null)));
    }

    [Fact]
    public async Task Rejects_weekends()
    {
        var saturday = new DateTime(2026, 6, 6, 10, 0, 0, DateTimeKind.Utc);
        await Assert.ThrowsAsync<ValidationException>(() =>
            _sut.BookAsync(Patient(_alice), new(_doctor.Id, saturday, null)));
    }

    [Fact]
    public async Task Doctors_cannot_book()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() =>
            _sut.BookAsync(new Caller(_doctor.UserId, Role.Doctor), new(_doctor.Id, TenAm, null)));
    }

    [Fact]
    public async Task Patients_cannot_see_or_cancel_each_others_appointments()
    {
        var appt = await _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm, null));

        await Assert.ThrowsAsync<NotFoundException>(() => _sut.GetAsync(Patient(_bob), appt.Id));
        await Assert.ThrowsAsync<NotFoundException>(() => _sut.CancelAsync(Patient(_bob), appt.Id));
    }

    [Fact]
    public async Task Doctor_sees_own_schedule_and_can_complete()
    {
        var appt = await _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm, null));
        var doctor = new Caller(_doctor.UserId, Role.Doctor);

        var schedule = await _sut.ListMineAsync(doctor, upcomingOnly: true);
        Assert.Single(schedule);

        var done = await _sut.CompleteAsync(doctor, appt.Id);
        Assert.Equal(AppointmentStatus.Completed, done.Status);
        await Assert.ThrowsAsync<ConflictException>(() => _sut.CancelAsync(Patient(_alice), appt.Id));
    }

    [Fact]
    public async Task Limits_upcoming_appointments_per_patient()
    {
        for (var i = 0; i < AppointmentService.MaxActiveAppointmentsPerPatient; i++)
            await _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm.AddMinutes(30 * i), null));

        await Assert.ThrowsAsync<ValidationException>(() =>
            _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm.AddHours(4), null)));
    }

    [Fact]
    public async Task Slots_reflect_bookings()
    {
        await _sut.BookAsync(Patient(_alice), new(_doctor.Id, TenAm, null));
        var doctors = new DoctorService(_db, new FixedClock(Now));

        var slots = await doctors.GetSlotsAsync(_doctor.Id, DateOnly.FromDateTime(Now));

        Assert.Equal(16, slots.Count); // 09:00–17:00 in 30-minute slots
        Assert.False(slots.Single(s => s.StartsAtUtc == TenAm).Available);
        Assert.True(slots.Single(s => s.StartsAtUtc == TenAm.AddMinutes(30)).Available);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
