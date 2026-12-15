using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SpazaSure.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSupplierAccessApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "access_approved_at",
                table: "suppliers",
                type: "timestamp with time zone",
                nullable: true);

            // Suppliers who joined before sign-up became "request access" keep their access
            migrationBuilder.Sql("UPDATE suppliers SET access_approved_at = created_at WHERE access_approved_at IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "access_approved_at",
                table: "suppliers");
        }
    }
}
