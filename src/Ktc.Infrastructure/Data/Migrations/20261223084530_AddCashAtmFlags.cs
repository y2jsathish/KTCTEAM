using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ktc.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCashAtmFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AlwaysAdd",
                table: "CashAtmProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DeliverySlot",
                table: "CashAtmProfiles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsTg",
                table: "CashAtmProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "NeverOrder",
                table: "CashAtmProfiles",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlwaysAdd",
                table: "CashAtmProfiles");

            migrationBuilder.DropColumn(
                name: "DeliverySlot",
                table: "CashAtmProfiles");

            migrationBuilder.DropColumn(
                name: "IsTg",
                table: "CashAtmProfiles");

            migrationBuilder.DropColumn(
                name: "NeverOrder",
                table: "CashAtmProfiles");
        }
    }
}
