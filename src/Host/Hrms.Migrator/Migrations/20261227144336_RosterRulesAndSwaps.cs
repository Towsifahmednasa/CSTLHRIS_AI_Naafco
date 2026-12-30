using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class RosterRulesAndSwaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Roster",
                schema: "tm",
                table: "Settings",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.CreateTable(
                name: "CompClaim",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovedDays = table.Column<decimal>(type: "decimal(3,1)", precision: 3, scale: 1, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CompClaim", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ShiftSwap",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AskerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PartnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    OtherDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsAgreed = table.Column<bool>(type: "bit", nullable: true),
                    IsTakenBack = table.Column<bool>(type: "bit", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftSwap", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CompClaim_TenantId_EmploymentId_Date",
                schema: "tm",
                table: "CompClaim",
                columns: new[] { "TenantId", "EmploymentId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CompClaim_TenantId_RequestId",
                schema: "tm",
                table: "CompClaim",
                columns: new[] { "TenantId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftSwap_TenantId_AskerId",
                schema: "tm",
                table: "ShiftSwap",
                columns: new[] { "TenantId", "AskerId" });

            migrationBuilder.CreateIndex(
                name: "IX_ShiftSwap_TenantId_PartnerId",
                schema: "tm",
                table: "ShiftSwap",
                columns: new[] { "TenantId", "PartnerId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CompClaim",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "ShiftSwap",
                schema: "tm");

            migrationBuilder.DropColumn(
                name: "Roster",
                schema: "tm",
                table: "Settings");
        }
    }
}
