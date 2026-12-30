using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class MoreFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "exp",
                table: "Trip",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "rec",
                table: "Requisition",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "org",
                table: "Position",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "emp",
                table: "Person",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<DateOnly>(
                name: "PaperEndsOn",
                schema: "emp",
                table: "Person",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "rec",
                table: "Offer",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<Guid>(
                name: "GuarantorId",
                schema: "pay",
                table: "Loan",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "org",
                table: "ListItem",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<DateOnly>(
                name: "NoticeOn",
                schema: "emp",
                table: "LifecycleEvent",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "tm",
                table: "LeaveRequest",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "comp",
                table: "Incident",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<bool>(
                name: "MayReturn",
                schema: "emp",
                table: "Employment",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MayReturnNote",
                schema: "emp",
                table: "Employment",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RetiresOn",
                schema: "emp",
                table: "Employment",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Work",
                schema: "emp",
                table: "Employment",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "Terms",
                schema: "emp",
                table: "Contract",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AddColumn<string>(
                name: "Bring",
                schema: "training",
                table: "Class",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Contact",
                schema: "training",
                table: "Class",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "More",
                schema: "asset",
                table: "Asset",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.CreateTable(
                name: "PersonForm",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Uses = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonForm", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Person_TenantId_PaperEndsOn",
                schema: "emp",
                table: "Person",
                columns: new[] { "TenantId", "PaperEndsOn" },
                filter: "[PaperEndsOn] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PersonForm_TenantId",
                schema: "emp",
                table: "PersonForm",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PersonForm",
                schema: "emp");

            migrationBuilder.DropIndex(
                name: "IX_Person_TenantId_PaperEndsOn",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "exp",
                table: "Trip");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "rec",
                table: "Requisition");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "org",
                table: "Position");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "PaperEndsOn",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "rec",
                table: "Offer");

            migrationBuilder.DropColumn(
                name: "GuarantorId",
                schema: "pay",
                table: "Loan");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "org",
                table: "ListItem");

            migrationBuilder.DropColumn(
                name: "NoticeOn",
                schema: "emp",
                table: "LifecycleEvent");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "tm",
                table: "LeaveRequest");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "comp",
                table: "Incident");

            migrationBuilder.DropColumn(
                name: "MayReturn",
                schema: "emp",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "MayReturnNote",
                schema: "emp",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "RetiresOn",
                schema: "emp",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "Work",
                schema: "emp",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "Terms",
                schema: "emp",
                table: "Contract");

            migrationBuilder.DropColumn(
                name: "Bring",
                schema: "training",
                table: "Class");

            migrationBuilder.DropColumn(
                name: "Contact",
                schema: "training",
                table: "Class");

            migrationBuilder.DropColumn(
                name: "More",
                schema: "asset",
                table: "Asset");
        }
    }
}
