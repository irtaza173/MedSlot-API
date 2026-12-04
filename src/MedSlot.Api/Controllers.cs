using MedSlot.Application;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MedSlot.Api;

[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(AuthService auth) : ControllerBase
{
    /// <summary>Register a new patient account.</summary>
    [HttpPost("register")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken ct) =>
        StatusCode(StatusCodes.Status201Created, await auth.RegisterAsync(request, ct));

    /// <summary>Exchange credentials for a JWT access token.</summary>
    [HttpPost("login")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct) =>
        Ok(await auth.LoginAsync(request, ct));
}

[ApiController]
[Route("api/doctors")]
[Produces("application/json")]
public sealed class DoctorsController(DoctorService doctors) : ControllerBase
{
    /// <summary>List doctors, optionally filtered by specialty.</summary>
    [HttpGet]
    public async Task<IReadOnlyList<DoctorDto>> List([FromQuery] string? specialty, CancellationToken ct) =>
        await doctors.ListAsync(specialty, ct);

    /// <summary>All slots for a doctor on a date (UTC), with availability.</summary>
    [HttpGet("{id:guid}/slots")]
    public async Task<IReadOnlyList<SlotDto>> Slots(Guid id, [FromQuery] DateOnly date, CancellationToken ct) =>
        await doctors.GetSlotsAsync(id, date, ct);
}

[ApiController]
[Authorize]
[Route("api/appointments")]
[Produces("application/json")]
public sealed class AppointmentsController(AppointmentService appointments) : ControllerBase
{
    /// <summary>Appointments visible to the caller: own (patient), own schedule (doctor) or all (admin).</summary>
    [HttpGet]
    public async Task<IReadOnlyList<AppointmentDto>> Mine([FromQuery] bool upcomingOnly = false, CancellationToken ct = default) =>
        await appointments.ListMineAsync(User.ToCaller(), upcomingOnly, ct);

    [HttpGet("{id:guid}")]
    public async Task<AppointmentDto> Get(Guid id, CancellationToken ct) =>
        await appointments.GetAsync(User.ToCaller(), id, ct);

    /// <summary>Book a free slot (patients only).</summary>
    [HttpPost]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AppointmentDto>> Book(BookAppointmentRequest request, CancellationToken ct)
    {
        var created = await appointments.BookAsync(User.ToCaller(), request, ct);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    [HttpPost("{id:guid}/cancel")]
    public async Task<AppointmentDto> Cancel(Guid id, CancellationToken ct) =>
        await appointments.CancelAsync(User.ToCaller(), id, ct);

    [HttpPost("{id:guid}/complete")]
    [Authorize(Roles = "Doctor,Admin")]
    public async Task<AppointmentDto> Complete(Guid id, CancellationToken ct) =>
        await appointments.CompleteAsync(User.ToCaller(), id, ct);
}
