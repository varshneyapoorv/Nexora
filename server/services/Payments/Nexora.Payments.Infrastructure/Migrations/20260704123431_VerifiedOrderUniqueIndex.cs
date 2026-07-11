using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Payments.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VerifiedOrderUniqueIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_UserId_CourseId",
                table: "Orders");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_UserId_CourseId_Verified",
                table: "Orders",
                columns: new[] { "UserId", "CourseId" },
                unique: true,
                filter: "\"Status\" = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_UserId_CourseId_Verified",
                table: "Orders");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_UserId_CourseId",
                table: "Orders",
                columns: new[] { "UserId", "CourseId" });
        }
    }
}
