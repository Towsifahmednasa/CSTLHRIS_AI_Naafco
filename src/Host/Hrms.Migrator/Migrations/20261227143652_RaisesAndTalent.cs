using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class RaisesAndTalent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Potential",
                schema: "skill",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Level = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Potential", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RaiseRound",
                schema: "pay",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    Due = table.Column<DateOnly>(type: "date", nullable: false),
                    BudgetPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    RoundTo = table.Column<int>(type: "int", nullable: false),
                    MinServiceMonths = table.Column<int>(type: "int", nullable: false),
                    Guide = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RaiseRound", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Talk",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaderId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Own = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Steps = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    NextOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Answer = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Talk", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RaiseWish",
                schema: "pay",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoundId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Percent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RaiseWish", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RaiseWish_RaiseRound_RoundId",
                        column: x => x.RoundId,
                        principalSchema: "pay",
                        principalTable: "RaiseRound",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Potential_TenantId_EmploymentId",
                schema: "skill",
                table: "Potential",
                columns: new[] { "TenantId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RaiseWish_RoundId",
                schema: "pay",
                table: "RaiseWish",
                column: "RoundId");

            migrationBuilder.CreateIndex(
                name: "IX_RaiseWish_TenantId_RoundId_EmploymentId",
                schema: "pay",
                table: "RaiseWish",
                columns: new[] { "TenantId", "RoundId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Talk_TenantId_EmploymentId_On",
                schema: "perf",
                table: "Talk",
                columns: new[] { "TenantId", "EmploymentId", "On" });

            migrationBuilder.CreateIndex(
                name: "IX_Talk_TenantId_LeaderId",
                schema: "perf",
                table: "Talk",
                columns: new[] { "TenantId", "LeaderId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Potential",
                schema: "skill");

            migrationBuilder.DropTable(
                name: "RaiseWish",
                schema: "pay");

            migrationBuilder.DropTable(
                name: "Talk",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "RaiseRound",
                schema: "pay");
        }
    }
}
