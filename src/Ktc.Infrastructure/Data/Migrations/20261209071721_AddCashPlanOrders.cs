using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ktc.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddCashPlanOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CashPlanOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderDay = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Slot = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ApprovedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ApprovedUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DispatchReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashPlanOrders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CashPlanOverrides",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AtmId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ValidUntilUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Active = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashPlanOverrides", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CashPlanSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashPlanSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CashPlanOrderLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    AtmId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    AtmName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Region = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CurrentPct = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    ForecastPct = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    Priority = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: false),
                    Risk = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ExpectedCashoutUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    VisitFromUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    VisitToUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LoadsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    TotalNotes = table.Column<int>(type: "int", nullable: false),
                    TotalAmount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Confidence = table.Column<double>(type: "float", nullable: false),
                    SameSiteAddOn = table.Column<bool>(type: "bit", nullable: false),
                    ManualOverride = table.Column<bool>(type: "bit", nullable: false),
                    TripNo = table.Column<int>(type: "int", nullable: false),
                    Comments = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashPlanOrderLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CashPlanOrderLines_CashPlanOrders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "CashPlanOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CashPlanOrderLines_AtmId",
                table: "CashPlanOrderLines",
                column: "AtmId");

            migrationBuilder.CreateIndex(
                name: "IX_CashPlanOrderLines_OrderId",
                table: "CashPlanOrderLines",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CashPlanOrders_OrderDay_Slot",
                table: "CashPlanOrders",
                columns: new[] { "OrderDay", "Slot" });

            migrationBuilder.CreateIndex(
                name: "IX_CashPlanOrders_Status",
                table: "CashPlanOrders",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CashPlanOverrides_AtmId_Active",
                table: "CashPlanOverrides",
                columns: new[] { "AtmId", "Active" });

            migrationBuilder.CreateIndex(
                name: "IX_CashPlanSettings_Key",
                table: "CashPlanSettings",
                column: "Key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CashPlanOrderLines");

            migrationBuilder.DropTable(
                name: "CashPlanOverrides");

            migrationBuilder.DropTable(
                name: "CashPlanSettings");

            migrationBuilder.DropTable(
                name: "CashPlanOrders");
        }
    }
}
