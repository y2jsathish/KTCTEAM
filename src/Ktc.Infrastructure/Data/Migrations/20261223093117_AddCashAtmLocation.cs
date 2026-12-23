using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ktc.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCashAtmLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Emirate",
                table: "CashAtmProfiles",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Location",
                table: "CashAtmProfiles",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CashLoadings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AtmId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AtmName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LoadedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: true),
                    Notes100 = table.Column<int>(type: "int", nullable: false),
                    Notes500 = table.Column<int>(type: "int", nullable: false),
                    Notes1000 = table.Column<int>(type: "int", nullable: false),
                    Remarks = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DecidedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DecidedUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashLoadings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashLoadings_AtmId_Status_LoadedUtc",
                table: "CashLoadings",
                columns: new[] { "AtmId", "Status", "LoadedUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashLoadings");

            migrationBuilder.DropColumn(
                name: "Emirate",
                table: "CashAtmProfiles");

            migrationBuilder.DropColumn(
                name: "Location",
                table: "CashAtmProfiles");
        }
    }
}
