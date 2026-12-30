using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class WorkflowScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ActiveSince",
                schema: "wf",
                table: "WorkflowTask",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DecidedForName",
                schema: "wf",
                table: "WorkflowTask",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EscalateAfterDays",
                schema: "wf",
                table: "WorkflowTask",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EscalateTo",
                schema: "wf",
                table: "WorkflowTask",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAnnounced",
                schema: "wf",
                table: "WorkflowTask",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "RemindAfterDays",
                schema: "wf",
                table: "WorkflowTask",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemindedAt",
                schema: "wf",
                table: "WorkflowTask",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Delegation",
                schema: "wf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromUserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FromName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ToUserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ToName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Start = table.Column<DateOnly>(type: "date", nullable: false),
                    End = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    WithRoles = table.Column<bool>(type: "bit", nullable: false),
                    MadeByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Delegation", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Notification",
                schema: "wf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Link = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notification", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowEvent",
                schema: "wf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    From = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    To = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Comment = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowEvent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkflowEvent_WorkflowRequest_RequestId",
                        column: x => x.RequestId,
                        principalSchema: "wf",
                        principalTable: "WorkflowRequest",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowTask_TenantId_DecidedBy",
                schema: "wf",
                table: "WorkflowTask",
                columns: new[] { "TenantId", "DecidedBy" });

            migrationBuilder.CreateIndex(
                name: "IX_Delegation_TenantId_FromUserId",
                schema: "wf",
                table: "Delegation",
                columns: new[] { "TenantId", "FromUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_Delegation_TenantId_ToUserId",
                schema: "wf",
                table: "Delegation",
                columns: new[] { "TenantId", "ToUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_Notification_TenantId_UserId_ReadAt",
                schema: "wf",
                table: "Notification",
                columns: new[] { "TenantId", "UserId", "ReadAt" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowEvent_RequestId",
                schema: "wf",
                table: "WorkflowEvent",
                column: "RequestId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Delegation",
                schema: "wf");

            migrationBuilder.DropTable(
                name: "Notification",
                schema: "wf");

            migrationBuilder.DropTable(
                name: "WorkflowEvent",
                schema: "wf");

            migrationBuilder.DropIndex(
                name: "IX_WorkflowTask_TenantId_DecidedBy",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "ActiveSince",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "DecidedForName",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "EscalateAfterDays",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "EscalateTo",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "IsAnnounced",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "RemindAfterDays",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "RemindedAt",
                schema: "wf",
                table: "WorkflowTask");
        }
    }
}
