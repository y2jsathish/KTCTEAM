using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ktc.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCashAtmProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CashAtmProfiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AtmId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AtmName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NormalDailyAed = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    PeakDailyAed = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Mix100 = table.Column<double>(type: "float", nullable: true),
                    Mix500 = table.Column<double>(type: "float", nullable: true),
                    Mix1000 = table.Column<double>(type: "float", nullable: true),
                    Max100 = table.Column<int>(type: "int", nullable: true),
                    Max500 = table.Column<int>(type: "int", nullable: true),
                    Max1000 = table.Column<int>(type: "int", nullable: true),
                    SourceFile = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: false),
                    ImportedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ImportedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashAtmProfiles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashAtmProfiles_AtmId",
                table: "CashAtmProfiles",
                column: "AtmId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashAtmProfiles");
        }
    }
}
