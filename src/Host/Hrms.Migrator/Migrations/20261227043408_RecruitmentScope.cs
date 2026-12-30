using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class RecruitmentScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Interview_TenantId_ApplicationId_InterviewerId",
                schema: "rec",
                table: "Interview");

            migrationBuilder.AddColumn<string>(
                name: "Cause",
                schema: "rec",
                table: "StageMove",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPublished",
                schema: "rec",
                table: "Requisition",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OpenedAt",
                schema: "rec",
                table: "Requisition",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Place",
                schema: "rec",
                table: "Requisition",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PublishedUntil",
                schema: "rec",
                table: "Requisition",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "AnswerBy",
                schema: "rec",
                table: "Offer",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAt",
                schema: "rec",
                table: "Interview",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsReminded",
                schema: "rec",
                table: "Interview",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Minutes",
                schema: "rec",
                table: "Interview",
                type: "int",
                nullable: false,
                defaultValue: 60);

            migrationBuilder.AddColumn<string>(
                name: "Place",
                schema: "rec",
                table: "Interview",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ratings",
                schema: "rec",
                table: "Interview",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "Round",
                schema: "rec",
                table: "Interview",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Channel",
                schema: "rec",
                table: "Application",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Other");

            migrationBuilder.AddColumn<string>(
                name: "CodeHash",
                schema: "rec",
                table: "Application",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Message",
                schema: "rec",
                table: "Application",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReferredById",
                schema: "rec",
                table: "Application",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Assessment",
                schema: "rec",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Instructions = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                    MaxScore = table.Column<int>(type: "int", nullable: false),
                    PassScore = table.Column<int>(type: "int", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    Comment = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ScoredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ScoredByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Assessment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Assessment_Application_ApplicationId",
                        column: x => x.ApplicationId,
                        principalSchema: "rec",
                        principalTable: "Application",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CandidateCheck",
                schema: "rec",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Contact = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ConsentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    DoneAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DoneByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CandidateCheck", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CandidateCheck_Application_ApplicationId",
                        column: x => x.ApplicationId,
                        principalSchema: "rec",
                        principalTable: "Application",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeTask",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TitleBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Owner = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DoneAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DoneByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsReminded = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeTask", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmployeeTask_Employment_EmploymentId",
                        column: x => x.EmploymentId,
                        principalSchema: "emp",
                        principalTable: "Employment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "HiringSettings",
                schema: "rec",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsCareerPageOn = table.Column<bool>(type: "bit", nullable: false),
                    Intro = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: true),
                    IntroBn = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: true),
                    Letter = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: true),
                    LetterBn = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HiringSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TaskTemplate",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TitleBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Owner = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Days = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TaskTemplate", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Interview_TenantId_ApplicationId_InterviewerId_Round",
                schema: "rec",
                table: "Interview",
                columns: new[] { "TenantId", "ApplicationId", "InterviewerId", "Round" },
                unique: true,
                filter: "[CancelledAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Application_TenantId_ReferredById",
                schema: "rec",
                table: "Application",
                columns: new[] { "TenantId", "ReferredById" },
                filter: "[ReferredById] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Assessment_ApplicationId",
                schema: "rec",
                table: "Assessment",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_Assessment_TenantId_ApplicationId",
                schema: "rec",
                table: "Assessment",
                columns: new[] { "TenantId", "ApplicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_CandidateCheck_ApplicationId",
                schema: "rec",
                table: "CandidateCheck",
                column: "ApplicationId");

            migrationBuilder.CreateIndex(
                name: "IX_CandidateCheck_TenantId_ApplicationId",
                schema: "rec",
                table: "CandidateCheck",
                columns: new[] { "TenantId", "ApplicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeTask_EmploymentId",
                schema: "emp",
                table: "EmployeeTask",
                column: "EmploymentId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeTask_TenantId_DueOn",
                schema: "emp",
                table: "EmployeeTask",
                columns: new[] { "TenantId", "DueOn" },
                filter: "[DoneAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeTask_TenantId_EmploymentId",
                schema: "emp",
                table: "EmployeeTask",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_HiringSettings_TenantId",
                schema: "rec",
                table: "HiringSettings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Assessment",
                schema: "rec");

            migrationBuilder.DropTable(
                name: "CandidateCheck",
                schema: "rec");

            migrationBuilder.DropTable(
                name: "EmployeeTask",
                schema: "emp");

            migrationBuilder.DropTable(
                name: "HiringSettings",
                schema: "rec");

            migrationBuilder.DropTable(
                name: "TaskTemplate",
                schema: "emp");

            migrationBuilder.DropIndex(
                name: "IX_Interview_TenantId_ApplicationId_InterviewerId_Round",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropIndex(
                name: "IX_Application_TenantId_ReferredById",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropColumn(
                name: "Cause",
                schema: "rec",
                table: "StageMove");

            migrationBuilder.DropColumn(
                name: "IsPublished",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropColumn(
                name: "OpenedAt",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropColumn(
                name: "Place",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropColumn(
                name: "PublishedUntil",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropColumn(
                name: "AnswerBy",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "CancelledAt",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropColumn(
                name: "IsReminded",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropColumn(
                name: "Minutes",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropColumn(
                name: "Place",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropColumn(
                name: "Ratings",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropColumn(
                name: "Round",
                schema: "rec",
                table: "Interview");

            migrationBuilder.DropColumn(
                name: "Channel",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropColumn(
                name: "CodeHash",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropColumn(
                name: "Message",
                schema: "rec",
                table: "Application");

            migrationBuilder.DropColumn(
                name: "ReferredById",
                schema: "rec",
                table: "Application");

            migrationBuilder.CreateIndex(
                name: "IX_Interview_TenantId_ApplicationId_InterviewerId",
                schema: "rec",
                table: "Interview",
                columns: new[] { "TenantId", "ApplicationId", "InterviewerId" },
                unique: true);
        }
    }
}
