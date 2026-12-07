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
/// <summary>A student's requested weekly residence delivery day, 0 = Sunday … 6 = Saturday.</summary>
public record CreateDeliveryDayRequest(int PreferredDay);
/// <summary>An administrator's decision on a residence delivery day request.</summary>
public record DeliveryDayRequestDecision(bool Approve, string? Note);
public record ResidenceRequest(
    string? Name, string? Campus, string? Address, string? City, string? Province,
    double? Latitude, double? Longitude, int? DeliveryDay, int? CutoffHour, bool? IsActive,
    bool? ClearDeliveryDay = false);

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
        var deliveryDayRequest = student is null ? null : await db.StudentDeliveryDayRequests.AsNoTracking()
            .Where(r => r.StudentProfileId == student.Id)
            .OrderByDescending(r => r.RequestedAt)
            .FirstOrDefaultAsync(ct);
        var rules = await PlatformSettingsStore.LoadAsync(db, ct);
        var campuses = await db.Residences.AsNoTracking().Where(r => r.IsActive)
            .Select(r => r.Campus).Distinct().OrderBy(c => c).ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(new
        {
            student = student is null ? null : Describe(student, deliveryDayRequest),
            campuses,
            minOrderAmount = rules.StudentMinOrderAmount,
        }));
    }

    /// <summary>Active residences on a campus (or all), with their scheduled delivery day if set.</summary>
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
        var previousResidenceId = student.ResidenceId;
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
        if (student.Status != "approved" || previousResidenceId != req.ResidenceId)
        {
            var pendingRequests = await db.StudentDeliveryDayRequests
                .Where(r => r.StudentProfileId == student.Id && r.Status == "pending")
                .ToListAsync(ct);
            foreach (var request in pendingRequests)
            {
                request.Status = "cancelled";
                request.ReviewNote = "The student profile or residence changed before review.";
                request.ReviewedAt = DateTime.UtcNow;
            }
        }
        await StudentResidences.ApplyAsync(db, student, ct);
        await db.SaveChangesAsync(ct);

        await db.Entry(student).Reference(s => s.Residence).LoadAsync(ct);
        var message = student.Status == "approved"
            ? student.Residence is { IsActive: true, DeliveryDay: not null }
                ? "Saved. Your orders go to your residence."
                : "Saved. Your residence needs a scheduled delivery day before you can order."
            : student.CardUrl is null ? "Saved. Now upload your student card." : "Saved.";
        var deliveryDayRequest = await db.StudentDeliveryDayRequests.AsNoTracking()
            .Where(r => r.StudentProfileId == student.Id)
            .OrderByDescending(r => r.RequestedAt)
            .FirstOrDefaultAsync(ct);
        return Ok(ApiResponse<object>.Ok(Describe(student, deliveryDayRequest), message));
    }

    /// <summary>Submit a preferred delivery day for the student's unscheduled residence.</summary>
    [HttpPost("delivery-day-requests")]
    public async Task<IActionResult> RequestDeliveryDay([FromBody] CreateDeliveryDayRequest req, CancellationToken ct)
    {
        if (req.PreferredDay is < 0 or > 6)
            return BadRequest(ApiResponse.Fail("Choose a valid day of the week."));

        var student = await db.StudentProfiles.FirstOrDefaultAsync(s => s.UserId == UserId, ct);
        if (student is null || student.Status != "approved")
            return Conflict(ApiResponse.Fail("Your student account must be verified before requesting a delivery day."));
        if (student.ResidenceId is not { } residenceId)
            return Conflict(ApiResponse.Fail("Choose your residence before requesting a delivery day."));

        var residence = await db.Residences.FirstOrDefaultAsync(r => r.Id == residenceId, ct);
        if (residence is null || !residence.IsActive)
            return Conflict(ApiResponse.Fail("Your residence is no longer available. Update your student profile first."));
        if (residence.DeliveryDay is not null)
            return Conflict(ApiResponse.Fail("Your residence already has a scheduled delivery day."));
        if (await db.StudentDeliveryDayRequests.AnyAsync(
                r => r.StudentProfileId == student.Id && r.Status == "pending", ct))
            return Conflict(ApiResponse.Fail("You already have a delivery day request awaiting review."));

        var request = new StudentDeliveryDayRequest
        {
            StudentProfileId = student.Id,
            ResidenceId = residence.Id,
            PreferredDay = req.PreferredDay,
        };
        db.StudentDeliveryDayRequests.Add(request);
        await db.SaveChangesAsync(ct);
        return Ok(ApiResponse<object>.Ok(DescribeRequest(request),
            $"Your request for {StudentResidences.DayNames[request.PreferredDay]} has been sent for review."));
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

    internal static object Describe(StudentProfile s, StudentDeliveryDayRequest? deliveryDayRequest = null) => new
    {
        s.Id, s.Status, s.Campus, s.StudentNumber, s.Room, s.ResidenceId,
        Residence = s.Residence is null ? null : DescribeResidence(s.Residence),
        DeliveryDayRequest = deliveryDayRequest is null ? null : DescribeRequest(deliveryDayRequest),
        HasCard = s.CardUrl is not null,
        s.CheckStatus, s.CheckSummary, s.ReviewNote, s.ReviewedAt,
    };

    internal static object DescribeRequest(StudentDeliveryDayRequest request) => new
    {
        request.Id, request.ResidenceId, request.PreferredDay,
        PreferredDayName = StudentResidences.DayNames[request.PreferredDay],
        request.Status, request.RequestedAt, request.ReviewNote,
    };

    internal static object DescribeResidence(Residence r)
    {
        var next = StudentResidences.NextDeliveryDate(r, DateTime.UtcNow);
        var deliveryDayName = r.DeliveryDay is >= 0 and <= 6
            ? StudentResidences.DayNames[r.DeliveryDay.Value]
            : null;
        return new
        {
            r.Id, r.Name, r.Campus, r.Address, r.City, r.Province, r.Latitude, r.Longitude, r.IsActive,
            r.DeliveryDay, DeliveryDayName = deliveryDayName, r.CutoffHour,
            NextDeliveryDate = next,
            OrderBy = next is { } date ? StudentResidences.CutoffText(r, date) : null,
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

        var approvedMessage = "You're verified as a student. Your orders now go to your residence on its delivery day.";
        if (req.Approve && (student.ResidenceId is not { } residenceId ||
            !await db.Residences.AsNoTracking().AnyAsync(
                r => r.Id == residenceId && r.IsActive && r.DeliveryDay != null, ct)))
            approvedMessage = "You're verified. Set up a scheduled delivery day for your residence before ordering.";
        events.PublishNotification(student.UserId.ToString(), "account",
            req.Approve ? "Student account verified" : "Student card not accepted",
            req.Approve ? approvedMessage
                        : $"We couldn't verify your student card: {note} You can upload a clearer or current card.",
            priority: "high", referenceId: student.Id.ToString(),
            routingKey: req.Approve ? "account.verified" : "compliance.rejected");
        return Ok(ApiResponse.Ok(req.Approve ? "Student approved." : "Student told their card wasn't accepted."));
    }
}

/// <summary>The residences students can choose and their optional delivery day.</summary>
[ApiController]
[Route("api/admin/residences")]
[Authorize(Roles = "admin")]
public class AdminResidencesController(SpazaSureDbContext db, EventPublisher events) : ControllerBase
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

    /// <summary>List student requests for a residence delivery day.</summary>
    [HttpGet("delivery-day-requests")]
    public async Task<IActionResult> DeliveryDayRequests([FromQuery] string? status, CancellationToken ct)
    {
        var query = db.StudentDeliveryDayRequests.AsNoTracking()
            .Include(r => r.Residence)
            .Include(r => r.StudentProfile).ThenInclude(s => s.User).ThenInclude(u => u.CustomerProfile)
            .AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && status != "all")
            query = query.Where(r => r.Status == status);

        var requests = await query.OrderBy(r => r.Status == "pending" ? 0 : 1)
            .ThenByDescending(r => r.RequestedAt).Take(500).ToListAsync(ct);
        return Ok(ApiResponse<object>.Ok(requests.Select(r => new
        {
            r.Id, r.ResidenceId, Residence = r.Residence.Name, r.Residence.Campus,
            r.PreferredDay, PreferredDayName = StudentResidences.DayNames[r.PreferredDay],
            r.Status, r.RequestedAt, r.ReviewNote,
            Student = string.Join(" ", new[]
            {
                r.StudentProfile.User.CustomerProfile?.FirstName,
                r.StudentProfile.User.CustomerProfile?.LastName,
            }.Where(n => !string.IsNullOrWhiteSpace(n))),
            Phone = r.StudentProfile.User.Phone,
            Email = r.StudentProfile.User.Email,
            r.StudentProfile.Room,
        }).ToList()));
    }

    /// <summary>Approve and schedule, or decline, a student's delivery day request.</summary>
    [HttpPost("delivery-day-requests/{id:guid}/decision")]
    public async Task<IActionResult> DecideDeliveryDayRequest(
        Guid id, [FromBody] DeliveryDayRequestDecision req, CancellationToken ct)
    {
        var note = req.Note?.Trim() ?? "";
        if (!req.Approve && note.Length < 5)
            return BadRequest(ApiResponse.Fail("Give a short reason for declining the request."));

        var request = await db.StudentDeliveryDayRequests
            .Include(r => r.Residence)
            .Include(r => r.StudentProfile)
            .FirstOrDefaultAsync(r => r.Id == id, ct);
        if (request is null) return NotFound(ApiResponse.Fail("Delivery day request not found."));
        if (request.Status != "pending") return Conflict(ApiResponse.Fail("This request has already been reviewed."));
        if (request.StudentProfile.Status != "approved" || request.StudentProfile.ResidenceId != request.ResidenceId)
        {
            request.Status = "cancelled";
            request.ReviewNote = "The student profile or residence changed before review.";
            request.ReviewedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Conflict(ApiResponse.Fail("The student's residence has changed. This request was cancelled."));
        }
        if (req.Approve && (!request.Residence.IsActive || request.Residence.DeliveryDay is not null))
            return Conflict(ApiResponse.Fail("The residence is inactive or already has a scheduled delivery day."));

        var adminId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var adminName = await db.Users.AsNoTracking().Where(u => u.Id == adminId)
            .Select(u => u.DisplayName ?? u.Email).FirstOrDefaultAsync(ct) ?? "an admin";
        request.Status = req.Approve ? "approved" : "declined";
        request.ReviewNote = $"{(req.Approve ? "Approved" : "Declined")} by {adminName} on {DateTime.UtcNow:d MMM yyyy}"
            + (note.Length > 0 ? $": {note}" : ".");
        request.ReviewedAt = DateTime.UtcNow;
        request.ReviewedByUserId = adminId;
        if (req.Approve)
        {
            request.Residence.DeliveryDay = request.PreferredDay;
            request.Residence.UpdatedAt = DateTime.UtcNow;
            var otherPendingRequests = await db.StudentDeliveryDayRequests
                .Where(r => r.ResidenceId == request.ResidenceId &&
                    r.Id != request.Id && r.Status == "pending")
                .ToListAsync(ct);
            foreach (var other in otherPendingRequests)
            {
                other.Status = "cancelled";
                other.ReviewNote = "A delivery day was scheduled before review.";
                other.ReviewedAt = DateTime.UtcNow;
            }
        }
        await db.SaveChangesAsync(ct);

        events.PublishNotification(request.StudentProfile.UserId.ToString(), "account",
            req.Approve ? "Residence delivery day scheduled" : "Delivery day request update",
            req.Approve
                ? $"{request.Residence.Name} now receives student deliveries on {StudentResidences.DayNames[request.PreferredDay]}."
                : $"Your request for a delivery day at {request.Residence.Name} was declined: {note}",
            priority: "high", referenceId: request.Id.ToString(),
            routingKey: "student.delivery_day_request");
        return Ok(ApiResponse.Ok(req.Approve ? "Delivery day scheduled." : "Request declined."));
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
        if (residence.DeliveryDay is not null)
        {
            var pendingRequests = await db.StudentDeliveryDayRequests
                .Where(r => r.ResidenceId == id && r.Status == "pending")
                .ToListAsync(ct);
            foreach (var request in pendingRequests)
            {
                request.Status = "cancelled";
                request.ReviewNote = "A delivery day was scheduled before review.";
                request.ReviewedAt = DateTime.UtcNow;
            }
        }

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
        if (req.ClearDeliveryDay == true) r.DeliveryDay = null;
        else if (req.DeliveryDay is { } d) r.DeliveryDay = d;
        if (req.CutoffHour is { } h) r.CutoffHour = h;
        if (req.IsActive is { } active) r.IsActive = active;
        return null;
    }
}
