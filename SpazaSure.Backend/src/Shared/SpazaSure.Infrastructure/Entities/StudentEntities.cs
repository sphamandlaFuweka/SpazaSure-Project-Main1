using SpazaSure.Shared.Models;

namespace SpazaSure.Infrastructure.Entities;

/// <summary>
/// A student residence SpazaSure delivers to. Admins add them; students pick theirs. Orders from
/// students in one residence go out together on its delivery day.
/// </summary>
public class Residence : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    /// <summary>The university or college, e.g. "University of Johannesburg, APK".</summary>
    public string Campus { get; set; } = string.Empty;
    /// <summary>Where the driver goes: usually the residence's main gate or reception.</summary>
    public string Address { get; set; } = string.Empty;
    public string? City { get; set; }
    public string Province { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    /// <summary>Delivery day of the week, 0 = Sunday … 6 = Saturday; null when not scheduled.</summary>
    public int? DeliveryDay { get; set; }
    /// <summary>Orders count for a delivery day when placed before this hour (SA time) the day before.</summary>
    public int CutoffHour { get; set; } = 18;
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A shopper who is a student: their campus, residence and student card. The card is read
/// automatically; a clear match approves them, anything else waits for an admin.
/// </summary>
public class StudentProfile : BaseEntity, ICheckedDocument
{
    public Guid UserId { get; set; }
    public string Campus { get; set; } = string.Empty;
    public string StudentNumber { get; set; } = string.Empty;
    public Guid? ResidenceId { get; set; }
    /// <summary>Room or block, so the driver can hand the order over.</summary>
    public string? Room { get; set; }
    public string? CardUrl { get; set; }
    /// <summary>pending (card not uploaded or being reviewed), approved, rejected</summary>
    public string Status { get; set; } = "pending";
    public string? ReviewNote { get; set; }
    public DateTime? ReviewedAt { get; set; }

    public string CheckStatus { get; set; } = "none";
    public string? CheckSummary { get; set; }
    public string? CheckDetails { get; set; }
    public DateTime? CheckedAt { get; set; }
    public string? DocumentNumber { get; set; }

    public User User { get; set; } = null!;
    public Residence? Residence { get; set; }
}

public class StudentDeliveryDayRequest : BaseEntity
{
    public Guid StudentProfileId { get; set; }
    public Guid ResidenceId { get; set; }
    /// <summary>Requested delivery day, 0 = Sunday … 6 = Saturday.</summary>
    public int PreferredDay { get; set; }
    /// <summary>pending, approved, declined or cancelled</summary>
    public string Status { get; set; } = "pending";
    public string? ReviewNote { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReviewedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }

    public StudentProfile StudentProfile { get; set; } = null!;
    public Residence Residence { get; set; } = null!;
}
