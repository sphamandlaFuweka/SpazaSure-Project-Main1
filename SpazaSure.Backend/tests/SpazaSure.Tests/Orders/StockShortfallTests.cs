using FluentAssertions;
using SpazaSure.Infrastructure.Data;
using SpazaSure.Infrastructure.Entities;
using Xunit;

namespace SpazaSure.Tests.Orders;

public class StockShortfallTests
{
    [Fact]
    public void Taking_MoreThanIsLeft_ReportsTheShortfall_AndStopsAtZero()
    {
        var product = new Product { Name = "Maize meal", StockQty = 2 };
        BranchStock.Take(product, null, 5).Should().Be(3);
        product.StockQty.Should().Be(0);
        BranchStock.Take(new Product { Name = "Rice", StockQty = 10 }, null, 4).Should().Be(0);
    }

    [Fact]
    public void Taking_FromABranch_CountsThatBranchesStock()
    {
        var branch = Guid.NewGuid();
        var product = new Product { Name = "Oil", StockQty = 20 };
        product.BranchStock.Add(new ProductBranchStock { SupplierBranchId = branch, StockQty = 1 });
        BranchStock.Take(product, branch, 3).Should().Be(2);
    }
}
