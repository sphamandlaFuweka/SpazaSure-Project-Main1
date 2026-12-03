using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SpazaSure.Infrastructure.Entities;
using SpazaSure.Shared.Helpers;
using SpazaSure.Tests.Helpers;
using SpazaSure.UserService.Controllers;
using Xunit;

namespace SpazaSure.Tests.Features;

/// <summary>Shoppers say what they do (student, working, ...), at registration and in their profile.</summary>
public class ShopperOccupationTests
{
    [Theory]
    [InlineData("student", "student")]
    [InlineData(" Self_Employed ", "self_employed")]
    [InlineData("astronaut", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyKnownOccupations_AreStored(string? input, string? stored) =>
        Occupations.Normalize(input).Should().Be(stored);

    /// <summary>A profile update that only changes the occupation.</summary>
    private static CustomerProfileController.UpdateCustomerProfileRequest Only(string occupation) =>
        new(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, occupation);

    [Fact]
    public async Task AShopper_CanSetAndClearWhatTheyDo()
    {
        var db = DbContextHelper.CreateInMemoryDb();
        var user = new User { Phone = "0821230000", PasswordHash = "h", RoleId = db.Roles.First().Id };
        db.AddRange(user, new CustomerProfile { UserId = user.Id, FirstName = "Lerato", LastName = "M" });
        db.SaveChanges();
        var controller = new CustomerProfileController(db, null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], "Test")),
                },
            },
        };

        (await controller.Update(Only("student")))
            .Should().BeOfType<OkObjectResult>();
        (await db.CustomerProfiles.SingleAsync()).Occupation.Should().Be("student");

        await controller.Update(Only(""));
        (await db.CustomerProfiles.SingleAsync()).Occupation.Should().BeNull();
    }
}
