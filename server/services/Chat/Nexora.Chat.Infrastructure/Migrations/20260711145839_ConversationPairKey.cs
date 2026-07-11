using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexora.Chat.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConversationPairKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Conversations_Type",
                table: "Conversations");

            migrationBuilder.AddColumn<string>(
                name: "PairKey",
                table: "Conversations",
                type: "character varying(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_Type_PairKey",
                table: "Conversations",
                columns: new[] { "Type", "PairKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Conversations_Type_PairKey",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "PairKey",
                table: "Conversations");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_Type",
                table: "Conversations",
                column: "Type");
        }
    }
}
