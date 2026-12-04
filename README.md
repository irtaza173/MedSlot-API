<div align="center">

# 🏥 MedSlot API

**Clinic appointment-booking REST API built with .NET 10 and Clean Architecture**

[![CI](https://github.com/irtaza173/MedSlot-API/actions/workflows/ci.yml/badge.svg)](https://github.com/irtaza173/MedSlot-API/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![EF Core](https://img.shields.io/badge/EF%20Core-10-512BD4)
![JWT](https://img.shields.io/badge/Auth-JWT-000000?logo=jsonwebtokens)
![Docker](https://img.shields.io/badge/Docker-ready-2496ED?logo=docker&logoColor=white)
![License](https://img.shields.io/badge/license-MIT-green)

</div>

Patients sign up, browse doctors, see free slots and book or cancel. Doctors see their schedule and mark visits complete, and admins see everything. The domain comes from real-world patient-portal work: secure access, ownership checks, and no double-booked doctors.

## ✨ Features

- **JWT authentication** with `Patient`, `Doctor` and `Admin` roles; passwords hashed with ASP.NET Core Identity's PBKDF2 hasher
- **Slot engine:** each doctor has working hours and a slot length, and `GET /slots` shows what's free
- **Double-booking protection** at two levels: an application check plus a **filtered unique index** in the database that closes the race window
- **Ownership-aware authorization:** patients only ever see their own appointments (other ids return `404`, so they can't be probed)
- **Business rules:** no past bookings, weekdays only, on slot boundaries only, max 5 upcoming bookings per patient
- **RFC 7807 problem details** for every error
- **OpenAPI and Scalar** interactive docs with a Bearer auth box
- **Tests:** xUnit unit tests over a real SQLite engine plus end-to-end tests with `WebApplicationFactory`
- **Docker image and GitHub Actions CI**

## 🧱 Architecture

```
src/
├── MedSlot.Domain          → Entities and rules (Doctor.SlotsOn, Appointment.Cancel/Complete)
├── MedSlot.Application     → Use cases (AuthService, DoctorService, AppointmentService), DTOs, ports
├── MedSlot.Infrastructure  → EF Core + SQLite, password hashing, seeding, DI wiring
└── MedSlot.Api             → Controllers, JWT, exception → ProblemDetails, OpenAPI
tests/
└── MedSlot.Tests           → Unit + integration tests
```

```mermaid
flowchart LR
    Client -->|JWT| API[MedSlot.Api]
    API --> App[Application services]
    App --> Domain[Domain model]
    App -->|IMedSlotDbContext| Infra[Infrastructure / EF Core]
    Infra --> DB[(SQLite)]
```

Dependencies point inward: Domain knows nothing, Application depends only on Domain, and Infrastructure and Api plug in at the edges. `TimeProvider` is injected everywhere, so tests control the clock.

## 🚀 Run it

```bash
# .NET 10 SDK
dotnet run --project src/MedSlot.Api
# open http://localhost:5134 → interactive API docs

# or Docker
docker build -t medslot-api .
docker run -p 8080:8080 -v medslot-data:/data medslot-api
```

The database is created and seeded on first run:

| Account | Password | Role |
|---|---|---|
| `admin@medslot.dev` | `Demo@12345` | Admin |
| `ayesha.khan@medslot.dev` (and 3 other doctors) | `Demo@12345` | Doctor |

## 📡 Endpoints

| Method | Route | Who |
|---|---|---|
| `POST` | `/api/auth/register` | anyone → creates a patient |
| `POST` | `/api/auth/login` | anyone |
| `GET` | `/api/doctors?specialty=Cardiology` | anyone |
| `GET` | `/api/doctors/{id}/slots?date=2026-06-01` | anyone |
| `GET` | `/api/appointments?upcomingOnly=true` | signed in |
| `GET` | `/api/appointments/{id}` | owner, their doctor, admin |
| `POST` | `/api/appointments` | patient |
| `POST` | `/api/appointments/{id}/cancel` | owner, their doctor, admin |
| `POST` | `/api/appointments/{id}/complete` | doctor, admin |

### Example

```bash
TOKEN=$(curl -s localhost:5134/api/auth/register -H 'content-type: application/json' \
  -d '{"fullName":"Jane Doe","email":"jane@example.com","password":"Sup3rSecret!"}' | jq -r .accessToken)

curl -s localhost:5134/api/appointments -H "authorization: Bearer $TOKEN" -H 'content-type: application/json' \
  -d '{"doctorId":"<id>","startsAtUtc":"2026-06-01T10:00:00Z","reason":"Checkup"}'
```

## 🧪 Tests

```bash
dotnet test
```

## ⚙️ Configuration

| Key | Default |
|---|---|
| `ConnectionStrings:MedSlot` | `Data Source=medslot.db` |
| `Jwt:SigningKey` | dev key; **set a real 32+ byte secret in production** (`Jwt__SigningKey` env var) |
| `Jwt:LifetimeMinutes` | `60` |

## 📄 License

MIT © Irtaza Nadeem
