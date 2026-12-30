using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationAndEmployeeScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "JobFamilyId",
                schema: "org",
                table: "Position",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ReportsToId",
                schema: "org",
                table: "Position",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BloodGroup",
                schema: "emp",
                table: "Person",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "DateOfBirth",
                schema: "emp",
                table: "Person",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EmergencyContacts",
                schema: "emp",
                table: "Person",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "FatherName",
                schema: "emp",
                table: "Person",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FullNameBn",
                schema: "emp",
                table: "Person",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Gender",
                schema: "emp",
                table: "Person",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MaritalStatus",
                schema: "emp",
                table: "Person",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MotherName",
                schema: "emp",
                table: "Person",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NationalId",
                schema: "emp",
                table: "Person",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Nationality",
                schema: "emp",
                table: "Person",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PermanentAddress",
                schema: "emp",
                table: "Person",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PresentAddress",
                schema: "emp",
                table: "Person",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ConfirmedOn",
                schema: "emp",
                table: "Employment",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "LastDay",
                schema: "emp",
                table: "Employment",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ProbationUntil",
                schema: "emp",
                table: "Employment",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CostCentreId",
                schema: "org",
                table: "Department",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "HeadPositionId",
                schema: "org",
                table: "Department",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsActive",
                schema: "org",
                table: "Department",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                schema: "org",
                table: "Department",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "Department");

            migrationBuilder.AddColumn<Guid>(
                name: "LocationId",
                schema: "org",
                table: "Department",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Contract",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    Until = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Contract", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Contract_Employment_EmploymentId",
                        column: x => x.EmploymentId,
                        principalSchema: "emp",
                        principalTable: "Employment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Document",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
                    IsShared = table.Column<bool>(type: "bit", nullable: false),
                    AddedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Document", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Document_Employment_EmploymentId",
                        column: x => x.EmploymentId,
                        principalSchema: "emp",
                        principalTable: "Employment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LifecycleEvent",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Event = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Until = table.Column<DateOnly>(type: "date", nullable: true),
                    ReasonCode = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LifecycleEvent", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LifecycleEvent_Employment_EmploymentId",
                        column: x => x.EmploymentId,
                        principalSchema: "emp",
                        principalTable: "Employment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ListItem",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListItem", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PlanLine",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    PositionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Headcount = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanLine_Position_PositionId",
                        column: x => x.PositionId,
                        principalSchema: "org",
                        principalTable: "Position",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Version",
                schema: "org",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SubjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    MadeByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    MadeAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AppliedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Problem = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Version", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DocumentFile",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentFile", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DocumentFile_Document_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "emp",
                        principalTable: "Document",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Position_JobFamilyId",
                schema: "org",
                table: "Position",
                column: "JobFamilyId");

            migrationBuilder.CreateIndex(
                name: "IX_Position_ReportsToId",
                schema: "org",
                table: "Position",
                column: "ReportsToId");

            migrationBuilder.CreateIndex(
                name: "IX_Department_CostCentreId",
                schema: "org",
                table: "Department",
                column: "CostCentreId");

            migrationBuilder.CreateIndex(
                name: "IX_Department_HeadPositionId",
                schema: "org",
                table: "Department",
                column: "HeadPositionId");

            migrationBuilder.CreateIndex(
                name: "IX_Department_LocationId",
                schema: "org",
                table: "Department",
                column: "LocationId");

            migrationBuilder.CreateIndex(
                name: "IX_Contract_EmploymentId",
                schema: "emp",
                table: "Contract",
                column: "EmploymentId");

            migrationBuilder.CreateIndex(
                name: "IX_Document_EmploymentId",
                schema: "emp",
                table: "Document",
                column: "EmploymentId");

            migrationBuilder.CreateIndex(
                name: "IX_Document_TenantId_EmploymentId",
                schema: "emp",
                table: "Document",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Document_TenantId_ExpiresOn",
                schema: "emp",
                table: "Document",
                columns: new[] { "TenantId", "ExpiresOn" },
                filter: "[ExpiresOn] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentFile_DocumentId",
                schema: "emp",
                table: "DocumentFile",
                column: "DocumentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LifecycleEvent_EmploymentId",
                schema: "emp",
                table: "LifecycleEvent",
                column: "EmploymentId");

            migrationBuilder.CreateIndex(
                name: "IX_ListItem_TenantId_Kind_Code",
                schema: "org",
                table: "ListItem",
                columns: new[] { "TenantId", "Kind", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PlanLine_PositionId",
                schema: "org",
                table: "PlanLine",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLine_TenantId_Year_PositionId",
                schema: "org",
                table: "PlanLine",
                columns: new[] { "TenantId", "Year", "PositionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Version_TenantId_EffectiveFrom",
                schema: "org",
                table: "Version",
                columns: new[] { "TenantId", "EffectiveFrom" },
                filter: "[AppliedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Version_TenantId_SubjectId_EffectiveFrom",
                schema: "org",
                table: "Version",
                columns: new[] { "TenantId", "SubjectId", "EffectiveFrom" });

            migrationBuilder.AddForeignKey(
                name: "FK_Department_ListItem_CostCentreId",
                schema: "org",
                table: "Department",
                column: "CostCentreId",
                principalSchema: "org",
                principalTable: "ListItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Department_ListItem_LocationId",
                schema: "org",
                table: "Department",
                column: "LocationId",
                principalSchema: "org",
                principalTable: "ListItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Department_Position_HeadPositionId",
                schema: "org",
                table: "Department",
                column: "HeadPositionId",
                principalSchema: "org",
                principalTable: "Position",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Position_ListItem_JobFamilyId",
                schema: "org",
                table: "Position",
                column: "JobFamilyId",
                principalSchema: "org",
                principalTable: "ListItem",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Position_Position_ReportsToId",
                schema: "org",
                table: "Position",
                column: "ReportsToId",
                principalSchema: "org",
                principalTable: "Position",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Everybody hired before contracts were kept gets one without an end, from the day of the hire.
            migrationBuilder.Sql("""
                INSERT INTO emp.Contract (Id, TenantId, EmploymentId, Type, [From])
                SELECT NEWID(), TenantId, Id, 'Permanent', HireDate FROM emp.Employment;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Department_ListItem_CostCentreId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropForeignKey(
                name: "FK_Department_ListItem_LocationId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropForeignKey(
                name: "FK_Department_Position_HeadPositionId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropForeignKey(
                name: "FK_Position_ListItem_JobFamilyId",
                schema: "org",
                table: "Position");

            migrationBuilder.DropForeignKey(
                name: "FK_Position_Position_ReportsToId",
                schema: "org",
                table: "Position");

            migrationBuilder.DropTable(
                name: "Contract",
                schema: "emp");

            migrationBuilder.DropTable(
                name: "DocumentFile",
                schema: "emp");

            migrationBuilder.DropTable(
                name: "LifecycleEvent",
                schema: "emp");

            migrationBuilder.DropTable(
                name: "ListItem",
                schema: "org");

            migrationBuilder.DropTable(
                name: "PlanLine",
                schema: "org");

            migrationBuilder.DropTable(
                name: "Version",
                schema: "org");

            migrationBuilder.DropTable(
                name: "Document",
                schema: "emp");

            migrationBuilder.DropIndex(
                name: "IX_Position_JobFamilyId",
                schema: "org",
                table: "Position");

            migrationBuilder.DropIndex(
                name: "IX_Position_ReportsToId",
                schema: "org",
                table: "Position");

            migrationBuilder.DropIndex(
                name: "IX_Department_CostCentreId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropIndex(
                name: "IX_Department_HeadPositionId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropIndex(
                name: "IX_Department_LocationId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropColumn(
                name: "JobFamilyId",
                schema: "org",
                table: "Position");

            migrationBuilder.DropColumn(
                name: "ReportsToId",
                schema: "org",
                table: "Position");

            migrationBuilder.DropColumn(
                name: "BloodGroup",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "DateOfBirth",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "EmergencyContacts",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "FatherName",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "FullNameBn",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "Gender",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "MaritalStatus",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "MotherName",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "NationalId",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "Nationality",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "PermanentAddress",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "PresentAddress",
                schema: "emp",
                table: "Person");

            migrationBuilder.DropColumn(
                name: "ConfirmedOn",
                schema: "emp",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "LastDay",
                schema: "emp",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "ProbationUntil",
                schema: "emp",
                table: "Employment");

            migrationBuilder.DropColumn(
                name: "CostCentreId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropColumn(
                name: "HeadPositionId",
                schema: "org",
                table: "Department");

            migrationBuilder.DropColumn(
                name: "IsActive",
                schema: "org",
                table: "Department");

            migrationBuilder.DropColumn(
                name: "Kind",
                schema: "org",
                table: "Department");

            migrationBuilder.DropColumn(
                name: "LocationId",
                schema: "org",
                table: "Department");
        }
    }
}
