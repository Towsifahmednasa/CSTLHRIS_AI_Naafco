using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class InterviewTimesAndPool : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Calendar",
                schema: "admin",
                table: "OutgoingEmail",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "InPoolSince",
                schema: "rec",
                table: "Candidate",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PoolNote",
                schema: "rec",
                table: "Candidate",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InterviewChoice",
                schema: "rec",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Interviewers = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Times = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Round = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Minutes = table.Column<int>(type: "int", nullable: false),
                    Place = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    IsOpen = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InterviewChoice", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InterviewChoice_Application_ApplicationId",
                        column: x => x.ApplicationId,
                        principalSchema: "rec",
                        principalTable: "Application",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InterviewChoice_ApplicationId",
                schema: "rec",
                table: "InterviewChoice",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_InterviewChoice_TenantId_ApplicationId",
                schema: "rec",
                table: "InterviewChoice",
                columns: new[] { "TenantId", "ApplicationId" },
                unique: true,
                filter: "[IsOpen] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InterviewChoice",
                schema: "rec");

            migrationBuilder.DropColumn(
                name: "Calendar",
                schema: "admin",
                table: "OutgoingEmail");

            migrationBuilder.DropColumn(
                name: "InPoolSince",
                schema: "rec",
                table: "Candidate");

            migrationBuilder.DropColumn(
                name: "PoolNote",
                schema: "rec",
                table: "Candidate");
        }
    }
}
