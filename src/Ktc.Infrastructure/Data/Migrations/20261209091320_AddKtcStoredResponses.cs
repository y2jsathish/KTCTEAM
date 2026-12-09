using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ktc.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddKtcStoredResponses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KtcStoredResponses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Key = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Partition = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Op = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    ArgsJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Payload = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    Bytes = table.Column<int>(type: "int", nullable: false),
                    FreshSeconds = table.Column<int>(type: "int", nullable: false),
                    FetchedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastAttemptUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastAccessUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KtcStoredResponses", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KtcStoredResponses_Key",
                table: "KtcStoredResponses",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KtcStoredResponses_Partition_LastAccessUtc",
                table: "KtcStoredResponses",
                columns: new[] { "Partition", "LastAccessUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KtcStoredResponses");
        }
    }
}
