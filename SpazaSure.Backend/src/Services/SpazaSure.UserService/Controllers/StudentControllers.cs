using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Storage;
using SpazaSure.Shared.Helpers;
using SpazaSure.Shared.Models;

namespace SpazaSure.UserService.Controllers;

public record StudentDetailsRequest(string? Campus, string? StudentNumber, Guid? ResidenceId, string? Room);
public record StudentDecisionRequest(bool Approve, string? Note);
public record ResidenceRequest(
    string? Name, string? Campus, string? Address, string? City, string? Province,
    double? Latitude, double? Longitude, int? DeliveryDay, int? CutoffHour, bool? IsActive);

/// <summary>
/// A shopper's student account: campus, residence, room and student card. Approved students'
/// orders go to their residence on its delivery day, with a lower minimum order.
/// </summary>
[ApiController]
[Route("api/customer/student")]
[Authorize(Roles = "customer")]
public class StudentProfileController(SpazaSureDbContext db, IFileStorageService storage) : ControllerBase
{
    private Guid UserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var student = await db.StudentProfiles.AsNoTracking().Include(s => s.Residence)
            .FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        var rules = await PlatformSettingsStore.LoadAsync(db, ct);
        var campuses = await db.Residences.AsNoTracking().Where(r => r.IsActive)
            .Select(r => r.Campus).Distinct().OrderBy(c => c).ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(new
        {
            student = student is null ? null : Describe(student),
            campuses,
            minOrderAmount = rules.StudentMinOrderAmount,
        }));
    }

    /// <summary>Active residences on a campus (or all), with each one's next delivery day.</summary>
    [HttpGet("residences")]
    public async Task<IActionResult> Residences([FromQuery] string? campus, CancellationToken ct)
    {
        var query = db.Residences.AsNoTracking().Where(r => r.IsActive);
        if (!string.IsNullOrWhiteSpace(campus)) query = query.Where(r => r.Campus == campus);
        var list = await query.OrderBy(r => r.Campus).ThenBy(r => r.Name).ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(list.Select(DescribeResidence).ToList()));
    }

    [HttpPut]
    public async Task<IActionResult> Save([FromBody] StudentDetailsRequest req, CancellationToken ct)
    {
        var campus = req.Campus?.Trim() ?? "";
        var number = req.StudentNumber?.Trim() ?? "";
        if (campus.Length is 0 or > 150) return BadRequest(ApiResponse.Fail("Choose your campus."));
        if (number.Length is < 3 or > 40) return BadRequest(ApiResponse.Fail("Enter your student number."));
        if (req.Room?.Trim().Length > 60) return BadRequest(ApiResponse.Fail("Keep the room or block under 60 characters."));
        if (req.ResidenceId is { } residenceId &&
            !await db.Residences.AnyAsync(r => r.Id == residenceId && r.IsActive && r.Campus == campus, ct))
            return BadRequest(ApiResponse.Fail("Choose a residence on your campus from the list."));
        if (await db.SpazaShops.AnyAsync(s => s.UserId == UserId && s.AccountType != ShopAccountTypes.BulkBuyer, ct))
            return Conflict(ApiResponse.Fail("This account has a spaza shop, so it can't be a student account."));

        var student = await db.StudentProfiles.FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        if (student is null)
        {
            student = new StudentProfile { UserId = UserId };
            db.StudentProfiles.Add(student);
        }
        // A different campus or student number needs the card checked again
        if (student.Status != "pending" && (student.Campus != campus || student.StudentNumber != number))
        {
            student.Status = "pending";
            student.ReviewNote = "Campus or student number changed: upload your student card again.";
            student.CardUrl = null;
            student.CheckStatus = "none";
        }
        student.Campus = campus;
        student.StudentNumber = number;
        student.ResidenceId = req.ResidenceId;
        student.Room = string.IsNullOrWhiteSpace(req.Room) ? null : req.Room.Trim();
        student.UpdatedAt = DateTime.UtcNow;
        await StudentResidences.ApplyAsync(db, student, ct);
        await db.SaveChangesAsync(ct);

        await db.Entry(student).Reference(s => s.Residence).LoadAsync(ct);
        return Ok(ApiResponse<object>.Ok(Describe(student), student.Status == "approved"
            ? "Saved. Your orders go to your residence."
            : student.CardUrl is null ? "Saved. Now upload your student card." : "Saved."));
    }

    /// <summary>The student card, read automatically after upload (see DocumentChecks.CheckStudentCardAsync).</summary>
    [HttpPost("card")]
    [RequestSizeLimit(10_000_000)]
    public async Task<IActionResult> UploadCard(IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest(ApiResponse.Fail("No file provided."));
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!new[] { ".pdf", ".jpg", ".jpeg", ".png", ".webp" }.Contains(ext))
            return BadRequest(ApiResponse.Fail("Upload a photo (JPG, PNG, WEBP) or PDF of your student card."));
        if (file.Length > 10 * 1024 * 1024) return BadRequest(ApiResponse.Fail("File must be under 10MB."));

        var student = await db.StudentProfiles.FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        if (student is null) return BadRequest(ApiResponse.Fail("Save your campus and student number first."));

        byte[] bytes;
        await using (var read = file.OpenReadStream())
        using (var buffer = new MemoryStream())
        {
            await read.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }
        var replaced = student.CardUrl;
        await using (var stream = new MemoryStream(bytes))
            student.CardUrl = await storage.SaveAsync(stream, $"student-cards/{student.Id}/card_{DateTime.UtcNow:yyyyMMddHHmmss}{ext}", file.ContentType, ct);
        if (student.Status != "approved") student.Status = "pending";
        student.ReviewNote = null;
        student.CheckStatus = "checking";
        student.CheckSummary = null;
        student.CheckDetails = null;
        student.CheckedAt = null;
        student.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);

        var (id, name) = (student.Id, file.FileName);
        DocumentChecks.Queue(HttpContext?.RequestServices, c => c.CheckStudentCardAsync(id, bytes, name));
        // Don't keep the old card (POPIA s14: no longer than needed)
        if (!string.IsNullOrEmpty(replaced) && replaced != student.CardUrl) await storage.DeleteAsync(replaced, ct);
        return Ok(ApiResponse<object>.Ok(new { status = student.Status, checkStatus = student.CheckStatus },
            "Checking your card. This usually takes under a minute."));
    }

    internal static object Describe(StudentProfile s) => new
    {
        s.Id, s.Status, s.Campus, s.StudentNumber, s.Room, s.ResidenceId,
        Residence = s.Residence is null ? null : DescribeResidence(s.Residence),
        HasCard = s.CardUrl is not null,
        s.CheckStatus, s.CheckSummary, s.ReviewNote, s.ReviewedAt,
    };

    internal static object DescribeResidence(Residence r)
    {
        var next = StudentResidences.NextDeliveryDate(r, DateTime.UtcNow);
        return new
        {
            r.Id, r.Name, r.Campus, r.Address, r.City, r.Province, r.Latitude, r.Longitude, r.IsActive,
            r.DeliveryDay, DeliveryDayName = StudentResidences.DayNames[Math.Clamp(r.DeliveryDay, 0, 6)], r.CutoffHour,
            NextDeliveryDate = next,
            OrderBy = StudentResidences.CutoffText(r, next),
        };
    }
}

/// <summary>Admins review student cards the automatic check couldn't settle.</summary>
[ApiController]
[Route("api/admin/students")]
[Authorize(Roles = "admin")]
public class AdminStudentsController(SpazaSureDbContext db, EventPublisher events) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, CancellationToken ct)
    {
        var query = db.StudentProfiles.AsNoTracking().Include(s => s.Residence)
            .Include(s => s.User).ThenInclude(u => u.CustomerProfile).AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && status != "all") query = query.Where(s => s.Status == status);
        var students = await query.OrderBy(s => s.Status == "pending" ? 0 : 1).ThenByDescending(s => s.UpdatedAt).Take(500).ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(students.Select(s => new
        {
            s.Id, s.UserId, s.Status, s.Campus, s.StudentNumber, s.Room,
            Name = string.Join(" ", new[] { s.User.CustomerProfile?.FirstName, s.User.CustomerProfile?.LastName }.Where(n => !string.IsNullOrWhiteSpace(n))),
            s.User.Phone, s.User.Email,
            Residence = s.Residence?.Name,
            CardUrl = s.CardUrl is null ? null : PrivateFiles.Link(s.CardUrl),
            s.CheckStatus, s.CheckSummary,
            CheckDetails = string.IsNullOrWhiteSpace(s.CheckDetails) ? null : System.Text.Json.Nodes.JsonNode.Parse(s.CheckDetails),
            s.ReviewNote, s.ReviewedAt, s.UpdatedAt,
        }).ToList()));
    }

    [HttpPost("{id:guid}/decision")]
    public async Task<IActionResult> Decide(Guid id, [FromBody] StudentDecisionRequest req, CancellationToken ct)
    {
        var note = req.Note?.Trim() ?? "";
        if (!req.Approve && note.Length < 5) return BadRequest(ApiResponse.Fail("Say why, in a few words; the student is told."));
        var student = await db.StudentProfiles.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (student is null) return NotFound(ApiResponse.Fail("Student not found."));
        if (req.Approve && student.CardUrl is null) return BadRequest(ApiResponse.Fail("The student hasn't uploaded a card yet."));

        var admin = await db.Users.AsNoTracking().Where(u => u.Id == Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!))
            .Select(u => u.DisplayName ?? u.Email).FirstOrDefaultAsync(ct) ?? "an admin";
        student.Status = req.Approve ? "approved" : "rejected";
        student.ReviewNote = $"{(req.Approve ? "Approved" : "Not approved")} by {admin} on {DateTime.UtcNow:d MMM yyyy}{(note.Length > 0 ? ": " + note : ".")}";
        student.ReviewedAt = DateTime.UtcNow;
        await StudentResidences.ApplyAsync(db, student, ct);
        await db.SaveChangesAsync(ct);

        events.PublishNotification(student.UserId.ToString(), "account",
            req.Approve ? "Student account verified" : "Student card not accepted",
            req.Approve ? "You're verified as a student. Your orders now go to your residence on its delivery day."
                        : $"We couldn't verify your student card: {note} You can upload a clearer or current card.",
            priority: "high", referenceId: student.Id.ToString(),
            routingKey: req.Approve ? "account.verified" : "compliance.rejected");
        return Ok(ApiResponse.Ok(req.Approve ? "Student approved." : "Student told their card wasn't accepted."));
    }
}

/// <summary>The residences students can choose, and each one's delivery day.</summary>
[ApiController]
[Route("api/admin/residences")]
[Authorize(Roles = "admin")]
public class AdminResidencesController(SpazaSureDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var residences = await db.Residences.AsNoTracking().OrderBy(r => r.Campus).ThenBy(r => r.Name).ToListAsync(ct);
        var counts = await db.StudentProfiles.AsNoTracking().Where(s => s.ResidenceId != null && s.Status == "approved")
            .GroupBy(s => s.ResidenceId).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Id!.Value, g => g.Count, ct);
        return Ok(ApiResponse<object>.Ok(residences.Select(r => new
        {
            Residence = StudentProfileController.DescribeResidence(r),
            Students = counts.GetValueOrDefault(r.Id),
        }).ToList()));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ResidenceRequest req, CancellationToken ct)
    {
        var residence = new Residence();
        if (Validate(req, residence, creating: true) is { } problem) return BadRequest(ApiResponse.Fail(problem));
        if (await db.Residences.AnyAsync(r => r.Campus == residence.Campus && r.Name == residence.Name, ct))
            return Conflict(ApiResponse.Fail("That campus already has a residence with this name."));
        db.Residences.Add(residence);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(StudentProfileController.DescribeResidence(residence), "Residence added."));
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] ResidenceRequest req, CancellationToken ct)
    {
        var residence = await db.Residences.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (residence is null) return NotFound(ApiResponse.Fail("Residence not found."));
        if (Validate(req, residence, creating: false) is { } problem) return BadRequest(ApiResponse.Fail(problem));
        if (await db.Residences.AnyAsync(r => r.Id != id && r.Campus == residence.Campus && r.Name == residence.Name, ct))
            return Conflict(ApiResponse.Fail("That campus already has a residence with this name."));
        residence.UpdatedAt = DateTime.UtcNow;

        // Students living there get the new address on their buyer accounts
        var students = await db.StudentProfiles.Where(s => s.ResidenceId == id && s.Status == "approved").ToListAsync(ct);
        foreach (var student in students) await StudentResidences.ApplyAsync(db, student, ct);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(StudentProfileController.DescribeResidence(residence), "Residence saved."));
    }

    private static string? Validate(ResidenceRequest req, Residence r, bool creating)
    {
        string? Text(string? value, int max, string label, bool required)
        {
            if (value is null) return creating && required ? $"Enter the {label}." : null;
            var trimmed = value.Trim();
            if (required && trimmed.Length == 0) return $"Enter the {label}.";
            return trimmed.Length > max ? $"Keep the {label} under {max} characters." : null;
        }
        var problem = Text(req.Name, 150, "residence name", true) ?? Text(req.Campus, 150, "campus", true)
            ?? Text(req.Address, 300, "address", true) ?? Text(req.Province, 80, "province", true) ?? Text(req.City, 100, "city", false);
        if (problem is not null) return problem;
        if (creating && (req.Latitude is null || req.Longitude is null)) return "Pick the address from the suggestions so drivers can find it.";
        if (req.Latitude is { } lat && lat is < -35.5 or > -21.5) return "That location isn't in South Africa.";
        if (req.Longitude is { } lng && lng is < 16 or > 33.5) return "That location isn't in South Africa.";
        if (req.DeliveryDay is { } day && day is < 0 or > 6) return "Choose the delivery day.";
        if (req.CutoffHour is { } hour && hour is < 0 or > 23) return "The cut-off hour must be between 0 and 23.";

        if (req.Name is not null) r.Name = req.Name.Trim();
        if (req.Campus is not null) r.Campus = req.Campus.Trim();
        if (req.Address is not null) r.Address = req.Address.Trim();
        if (req.Province is not null) r.Province = req.Province.Trim();
        if (req.City is not null) r.City = string.IsNullOrWhiteSpace(req.City) ? null : req.City.Trim();
        if (req.Latitude is { } la) r.Latitude = la;
        if (req.Longitude is { } lo) r.Longitude = lo;
        if (req.DeliveryDay is { } d) r.DeliveryDay = d;
        if (req.CutoffHour is { } h) r.CutoffHour = h;
        if (req.IsActive is { } active) r.IsActive = active;
        return null;
    }
}
