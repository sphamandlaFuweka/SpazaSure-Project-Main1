using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.Infrastructure.Data;

/// <summary>
/// Students order through a Bulk Buyer account like other shoppers, but it delivers to their
/// residence, on the residence's delivery day, with a lower minimum order. These rules live here
/// so registration, checkout and the admin delivery runs agree.
/// </summary>
public static class StudentResidences
{
    public static readonly string[] DayNames = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    private static DateTime SaNow(DateTime utcNow) => utcNow.AddHours(2);

    /// <summary>
    /// The delivery day an order placed now is on: the residence's next delivery day whose cut-off
    /// (CutoffHour, SA time, the day before) hasn't passed.
    /// </summary>
    public static DateOnly? NextDeliveryDate(Residence residence, DateTime utcNow)
    {
        if (residence.DeliveryDay is not { } deliveryDay || deliveryDay is < 0 or > 6)
            return null;

        var now = SaNow(utcNow);
        var date = DateOnly.FromDateTime(now);
        for (var i = 0; i < 15; i++)
        {
            var candidate = date.AddDays(i);
            if ((int)candidate.DayOfWeek != deliveryDay) continue;
            var cutoff = candidate.AddDays(-1).ToDateTime(new TimeOnly(Math.Clamp(residence.CutoffHour, 0, 23), 0));
            if (now < cutoff) return candidate;
        }
        return null;
    }

    /// <summary>The cut-off for a delivery date, e.g. "Thursday 18:00".</summary>
    public static string CutoffText(Residence residence, DateOnly deliveryDate) =>
        $"{DayNames[(int)deliveryDate.AddDays(-1).DayOfWeek]} {Math.Clamp(residence.CutoffHour, 0, 23):00}:00";

    /// <summary>Where the driver hands it over: "Room 12B, Res A, 1 University Rd".</summary>
    public static string DeliveryAddress(Residence residence, string? room) =>
        string.Join(", ", new[] { room?.Trim(), residence.Name, residence.Address }.Where(p => !string.IsNullOrWhiteSpace(p)));

    /// <summary>
    /// Points an approved student's buyer account at their residence (creating the account if they
    /// don't have one yet), or takes the residence off it when they're no longer an approved student
    /// with one. Does not save.
    /// </summary>
    public static async Task ApplyAsync(SpazaSureDbContext db, StudentProfile student, CancellationToken ct = default)
    {
        var account = await BulkBuying.BuyerAccountAsync(db, student.UserId, tracked: true, ct);
        var residence = student.ResidenceId is { } id ? await db.Residences.FirstOrDefaultAsync(r => r.Id == id, ct) : null;

        if (student.Status != "approved" || residence is null)
        {
            if (account is not null) account.ResidenceId = null;
            return;
        }

        if (account is null)
        {
            // Never turn a real shop into a buyer account
            if (await db.SpazaShops.AnyAsync(s => s.UserId == student.UserId && s.AccountType != ShopAccountTypes.BulkBuyer, ct)) return;
            var user = await db.Users.FirstAsync(u => u.Id == student.UserId, ct);
            var profile = await db.CustomerProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == student.UserId, ct);
            var name = string.Join(" ", new[] { profile?.FirstName, profile?.LastName }.Where(n => !string.IsNullOrWhiteSpace(n)));
            account = new SpazaShop
            {
                UserId = student.UserId, AccountType = ShopAccountTypes.BulkBuyer, Status = "active",
                ShopName = name.Length > 0 ? name : user.DisplayName ?? "Student",
                Phone = user.Phone ?? "", Email = user.Email,
            };
            account.OwnerName = account.ShopName;
            db.SpazaShops.Add(account);
        }

        account.ResidenceId = residence.Id;
        account.Address = DeliveryAddress(residence, student.Room);
        account.City = residence.City;
        account.Province = residence.Province;
        account.Latitude = residence.Latitude;
        account.Longitude = residence.Longitude;
    }
}
