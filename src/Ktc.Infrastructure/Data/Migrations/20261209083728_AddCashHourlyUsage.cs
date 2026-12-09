using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ktc.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCashHourlyUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CashHourlyUsages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Day = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Hour = table.Column<int>(type: "int", nullable: false),
                    AtmId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Withdrawals = table.Column<int>(type: "int", nullable: false),
                    AmountWithdrawn = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashHourlyUsages", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashHourlyUsages_AtmId_Day_Hour",
                table: "CashHourlyUsages",
                columns: new[] { "AtmId", "Day", "Hour" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashHourlyUsages_Day",
                table: "CashHourlyUsages",
                column: "Day");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashHourlyUsages");
        }
    }
}
