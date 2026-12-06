using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;

namespace SpazaSure.UserService.Services;

/// <summary>
/// Signed, short-lived links to a shop's account statement, so the phone's browser can open the
/// PDF without the app's sign-in token.
/// </summary>
public class StatementLinks(IConfiguration config)
{
    public static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(30);

    private byte[] Key => SHA256.HashData(Encoding.UTF8.GetBytes("spazasure-statement:" + config["Jwt:Secret"]));

    /// <summary>The query string for the PDF link: from, to, exp and sig.</summary>
    public string Query(Guid shopId, DateOnly from, DateOnly to)
    {
        var exp = DateTimeOffset.UtcNow.Add(LinkLifetime).ToUnixTimeSeconds();
        return $"from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}&exp={exp}&sig={Sign(shopId, from, to, exp)}";
    }

    public bool IsValid(Guid shopId, DateOnly from, DateOnly to, long exp, string? sig)
    {
        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > exp || string.IsNullOrEmpty(sig)) return false;
        try
        {
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(Sign(shopId, from, to, exp)), Convert.FromHexString(sig));
        }
        catch (FormatException) { return false; }
    }

    private string Sign(Guid shopId, DateOnly from, DateOnly to, long exp) =>
        Convert.ToHexString(HMACSHA256.HashData(Key,
            Encoding.UTF8.GetBytes($"{shopId:N}\n{from:yyyy-MM-dd}\n{to:yyyy-MM-dd}\n{exp}"))).ToLowerInvariant();
}

/// <summary>
/// A shop's (or bulk buyer's) account statement for a period: every order placed with SpazaSure and,
/// when the account has a wallet, every wallet movement with the running balance. Dates are South
/// African time.
/// </summary>
public static class AccountStatementPdf
{
    private static readonly CultureInfo Za = CultureInfo.GetCultureInfo("en-ZA");
    private static string R(decimal amount) => "R " + amount.ToString("N2", Za);
    private static readonly Color Blue = Color.FromHex("#25449A");
    private static readonly Color Muted = Colors.Grey.Darken1;

    /// <summary>The longest period one statement covers.</summary>
    public const int MaxDays = 731;

    public sealed record OrderLine(DateTime CreatedAt, string OrderNumber, string Supplier, string Status, string PaymentMethod, decimal Total);
    public sealed record WalletLine(DateTime CreatedAt, string Description, string? Reference, decimal Amount, decimal Balance);
    public sealed record Statement(
        DateOnly From, DateOnly To, List<OrderLine> Orders, List<WalletLine> Wallet,
        decimal OpeningBalance, decimal ClosingBalance, bool HasWallet);

    /// <summary>UTC start of a South African date.</summary>
    public static DateTime StartUtc(DateOnly day) => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-2);

    public static async Task<Statement> LoadAsync(SpazaSureDbContext db, Guid shopId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var start = StartUtc(from);
        var end = StartUtc(to.AddDays(1));

        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.ShopId == shopId && o.Status != "draft" && o.CreatedAt >= start && o.CreatedAt < end)
            .OrderBy(o => o.CreatedAt)
            .Select(o => new OrderLine(o.CreatedAt, o.OrderNumber, o.Supplier.CompanyName, o.Status, o.PaymentMethod, o.TotalAmount))
            .ToListAsync(ct);

        var hasWallet = await db.ShopWalletLedgerEntries.AnyAsync(e => e.ShopId == shopId, ct);
        var opening = await db.ShopWalletLedgerEntries
            .Where(e => e.ShopId == shopId && e.CreatedAt < start)
            .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;
        var entries = await db.ShopWalletLedgerEntries.AsNoTracking()
            .Where(e => e.ShopId == shopId && e.CreatedAt >= start && e.CreatedAt < end)
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.Id)
            .Select(e => new { e.CreatedAt, e.Description, e.Reference, e.Amount })
            .ToListAsync(ct);

        var running = opening;
        var wallet = new List<WalletLine>();
        foreach (var e in entries)
        {
            running += e.Amount;
            wallet.Add(new WalletLine(e.CreatedAt, e.Description, e.Reference, e.Amount, running));
        }
        return new Statement(from, to, orders, wallet, opening, running, hasWallet);
    }

    private static readonly Dictionary<string, string> Payments = new()
    {
        ["paystack"] = "Card (Paystack)", ["wallet"] = "Wallet", ["cash_on_delivery"] = "Cash on delivery",
        ["invoice"] = "Invoice",
    };

    public static byte[] Build(SpazaShop shop, Statement s)
    {
        var generated = DateTime.UtcNow.AddHours(2);
        var counted = s.Orders.Where(o => o.Status != "cancelled").ToList();
        var moneyIn = s.Wallet.Where(w => w.Amount > 0).Sum(w => w.Amount);
        var moneyOut = -s.Wallet.Where(w => w.Amount < 0).Sum(w => w.Amount);

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(t => t.FontSize(9).FontColor(Color.FromHex("#17244F")));

            page.Header().Row(row =>
            {
                row.RelativeItem().Column(col =>
                {
                    col.Item().Text("ACCOUNT STATEMENT").FontSize(20).Bold().FontColor(Blue);
                    col.Item().Text(shop.ShopName).FontSize(13).SemiBold();
                    col.Item().Text(string.Join(", ", new[] { shop.Address, shop.City, shop.Province }
                        .Where(v => !string.IsNullOrWhiteSpace(v)))).FontColor(Muted);
                });
                row.ConstantItem(190).AlignRight().Column(col =>
                {
                    col.Item().AlignRight().Text("SpazaSure").FontSize(13).Bold().FontColor(Blue);
                    col.Item().AlignRight().Text($"Account {shop.ShopCode ?? "-"}").FontColor(Muted);
                    col.Item().AlignRight().Text($"{s.From.ToString("d MMM yyyy", Za)} to {s.To.ToString("d MMM yyyy", Za)}").SemiBold();
                    col.Item().AlignRight().Text($"Generated {generated.ToString("d MMM yyyy, HH:mm", Za)}").FontColor(Muted);
                });
            });

            page.Content().PaddingVertical(14).Column(col =>
            {
                col.Spacing(14);

                // At a glance
                col.Item().Row(row =>
                {
                    row.Spacing(8);
                    Tile(row, "Orders placed", counted.Count.ToString("N0", Za));
                    Tile(row, "Order value", R(counted.Sum(o => o.Total)));
                    Tile(row, "Delivered", R(counted.Where(o => o.Status == "delivered").Sum(o => o.Total)));
                    if (s.HasWallet) Tile(row, "Wallet balance at end", R(s.ClosingBalance));
                });

                col.Item().Column(c =>
                {
                    Heading(c, "Orders");
                    if (s.Orders.Count == 0)
                    {
                        c.Item().Text("No orders in this period.").Italic().FontColor(Muted);
                        return;
                    }
                    c.Item().Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(1.1f); cols.RelativeColumn(1.3f); cols.RelativeColumn(2f);
                            cols.RelativeColumn(1f); cols.RelativeColumn(1.2f); cols.RelativeColumn(1.1f);
                        });
                        table.Header(h =>
                        {
                            foreach (var t in new[] { "Date", "Order", "Supplier", "Status", "Paid by" })
                                HeaderCell(h.Cell(), t);
                            HeaderCell(h.Cell(), "Amount", right: true);
                        });
                        foreach (var o in s.Orders)
                        {
                            var cancelled = o.Status == "cancelled";
                            Cell(table.Cell(), o.CreatedAt.AddHours(2).ToString("d MMM yyyy", Za));
                            Cell(table.Cell(), o.OrderNumber);
                            Cell(table.Cell(), o.Supplier);
                            Cell(table.Cell(), Words(o.Status));
                            Cell(table.Cell(), Payments.GetValueOrDefault(o.PaymentMethod, Words(o.PaymentMethod)));
                            var amount = table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).PaddingVertical(3).AlignRight().Text(R(o.Total));
                            if (cancelled) amount.Strikethrough().FontColor(Muted);
                        }
                        table.Cell().ColumnSpan(5).PaddingVertical(4).Text("Total (cancelled orders not counted)").Bold();
                        table.Cell().PaddingVertical(4).AlignRight().Text(R(counted.Sum(o => o.Total))).Bold();
                    });
                });

                if (!s.HasWallet) return;
                col.Item().Column(c =>
                {
                    Heading(c, "Wallet");
                    c.Item().Row(row =>
                    {
                        row.Spacing(8);
                        Tile(row, "Opening balance", R(s.OpeningBalance));
                        Tile(row, "Money in", R(moneyIn));
                        Tile(row, "Money out", R(moneyOut));
                        Tile(row, "Closing balance", R(s.ClosingBalance));
                    });
                    if (s.Wallet.Count == 0)
                    {
                        c.Item().PaddingTop(6).Text("No wallet activity in this period.").Italic().FontColor(Muted);
                        return;
                    }
                    c.Item().PaddingTop(6).Table(table =>
                    {
                        table.ColumnsDefinition(cols =>
                        {
                            cols.RelativeColumn(1.1f); cols.RelativeColumn(2.6f); cols.RelativeColumn(1.2f);
                            cols.RelativeColumn(1f); cols.RelativeColumn(1f); cols.RelativeColumn(1.1f);
                        });
                        table.Header(h =>
                        {
                            foreach (var t in new[] { "Date", "Description", "Reference" }) HeaderCell(h.Cell(), t);
                            foreach (var t in new[] { "In", "Out", "Balance" }) HeaderCell(h.Cell(), t, right: true);
                        });
                        foreach (var w in s.Wallet)
                        {
                            Cell(table.Cell(), w.CreatedAt.AddHours(2).ToString("d MMM yyyy", Za));
                            Cell(table.Cell(), w.Description);
                            Cell(table.Cell(), w.Reference ?? "");
                            Cell(table.Cell(), w.Amount > 0 ? R(w.Amount) : "", right: true);
                            Cell(table.Cell(), w.Amount < 0 ? R(-w.Amount) : "", right: true);
                            Cell(table.Cell(), R(w.Balance), right: true);
                        }
                    });
                });
            });

            page.Footer().Column(col =>
            {
                col.Item().Text("This statement lists orders placed and wallet movements recorded by SpazaSure for this account. " +
                                "Amounts include delivery fees. Times are South African time.").FontSize(7.5f).FontColor(Muted);
                col.Item().AlignRight().Text(t =>
                {
                    t.DefaultTextStyle(x => x.FontSize(7.5f).FontColor(Muted));
                    t.Span("Page ");
                    t.CurrentPageNumber();
                    t.Span(" of ");
                    t.TotalPages();
                });
            });
        })).GeneratePdf();
    }

    private static void Heading(ColumnDescriptor c, string title) =>
        c.Item().PaddingBottom(4).BorderBottom(1).BorderColor(Blue).Text(title).FontSize(11).Bold().FontColor(Blue);

    private static void Tile(RowDescriptor row, string label, string value) =>
        row.RelativeItem().Background(Color.FromHex("#F1F4FB")).Padding(8).Column(c =>
        {
            c.Item().Text(label).FontSize(7.5f).FontColor(Muted);
            c.Item().Text(value).FontSize(11).Bold();
        });

    private static void HeaderCell(IContainer cell, string text, bool right = false)
    {
        var c = cell.BorderBottom(1).BorderColor(Colors.Grey.Lighten1).PaddingVertical(3);
        (right ? c.AlignRight() : c).Text(text).SemiBold();
    }

    private static void Cell(IContainer cell, string text, bool right = false)
    {
        var c = cell.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).PaddingVertical(3);
        (right ? c.AlignRight() : c).Text(text);
    }

    /// <summary>"cash_on_delivery" becomes "Cash on delivery".</summary>
    private static string Words(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "-" : char.ToUpperInvariant(value[0]) + value[1..].Replace('_', ' ');
}
