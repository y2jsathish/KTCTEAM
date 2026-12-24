using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ktc.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCashForecastHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CashForecastHistories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ForecastDay = table.Column<DateTime>(type: "datetime2", nullable: false),
                    TargetDay = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AtmId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Denomination = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<double>(type: "float", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CapturedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashForecastHistories", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashForecastHistories_ForecastDay_AtmId_Denomination_TargetDay",
                table: "CashForecastHistories",
                columns: new[] { "ForecastDay", "AtmId", "Denomination", "TargetDay" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CashForecastHistories_TargetDay",
                table: "CashForecastHistories",
                column: "TargetDay");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashForecastHistories");
        }
    }
}
