using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class ContractorsAndGoals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DoneSteps",
                schema: "perf",
                table: "Goal",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "Health",
                schema: "perf",
                table: "Goal",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Contractor",
                schema: "comp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contractor", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ContractorWorker",
                schema: "comp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContractorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContractorWorker", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContractorWorker_Contractor_ContractorId",
                        column: x => x.ContractorId,
                        principalSchema: "comp",
                        principalTable: "Contractor",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContractorWorker_ContractorId",
                schema: "comp",
                table: "ContractorWorker",
                column: "ContractorId");

            migrationBuilder.CreateIndex(
                name: "IX_ContractorWorker_TenantId_ContractorId",
                schema: "comp",
                table: "ContractorWorker",
                columns: new[] { "TenantId", "ContractorId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContractorWorker",
                schema: "comp");

            migrationBuilder.DropTable(
                name: "Contractor",
                schema: "comp");

            migrationBuilder.DropColumn(
                name: "DoneSteps",
                schema: "perf",
                table: "Goal");

            migrationBuilder.DropColumn(
                name: "Health",
                schema: "perf",
                table: "Goal");
        }
    }
}
