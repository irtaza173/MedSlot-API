using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MedSlot.Application;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MedSlot.Tests;

public sealed class ApiFlowTests : IClassFixture<ApiFlowTests.Factory>
{
    public sealed class Factory : WebApplicationFactory<Program>
    {
        private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"medslot-test-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) =>
            builder.UseSetting("ConnectionStrings:MedSlot", $"Data Source={_dbPath};Pooling=False");

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            try { File.Delete(_dbPath); } catch (IOException) { }
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _client;

    public ApiFlowTests(Factory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Register_book_list_and_cancel()
    {
        var email = $"patient-{Guid.NewGuid():N}@test.dev";
        var register = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("Test Patient", email, "Sup3rSecret!"));
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        var auth = (await register.Content.ReadFromJsonAsync<AuthResponse>(Json))!;

        // Protected endpoints need the token.
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync("/api/appointments")).StatusCode);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var doctors = (await _client.GetFromJsonAsync<List<DoctorDto>>("/api/doctors", Json))!;
        Assert.NotEmpty(doctors);

        // Next weekday, at least two days out so the slot is always in the future.
        var date = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(2));
        while (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) date = date.AddDays(1);

        var slots = (await _client.GetFromJsonAsync<List<SlotDto>>(
            $"/api/doctors/{doctors[0].Id}/slots?date={date:yyyy-MM-dd}", Json))!;
        var slot = slots.First(s => s.Available);

        var book = await _client.PostAsJsonAsync("/api/appointments",
            new BookAppointmentRequest(doctors[0].Id, slot.StartsAtUtc, "Annual checkup"));
        Assert.Equal(HttpStatusCode.Created, book.StatusCode);
        var appt = (await book.Content.ReadFromJsonAsync<AppointmentDto>(Json))!;

        var again = await _client.PostAsJsonAsync("/api/appointments",
            new BookAppointmentRequest(doctors[0].Id, slot.StartsAtUtc, null));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);

        var mine = (await _client.GetFromJsonAsync<List<AppointmentDto>>("/api/appointments", Json))!;
        Assert.Contains(mine, a => a.Id == appt.Id);

        var cancel = await _client.PostAsync($"/api/appointments/{appt.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_is_401_problem_details()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest("admin@medslot.dev", "wrong-password"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
