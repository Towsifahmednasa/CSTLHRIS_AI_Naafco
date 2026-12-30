using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class TimeAndLeave : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "tm");

            migrationBuilder.AddColumn<string>(
                name: "Forms",
                schema: "ai",
                table: "Turn",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "ClockDevice",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    KeyHash = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    LastSeenAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClockDevice", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ClosedMonth",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClosedMonth", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DayCorrection",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    In = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Out = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DayCorrection", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Holiday",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Holiday", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LeaveDocument",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AddedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    AddedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveDocument", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LeaveType",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Rules = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveType", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OvertimeClaim",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ApprovedMinutes = table.Column<int>(type: "int", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OvertimeClaim", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Punch",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    PlaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Punch", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Shift",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    NameBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Start = table.Column<TimeOnly>(type: "time", nullable: false),
                    End = table.Column<TimeOnly>(type: "time", nullable: false),
                    BreakMinutes = table.Column<int>(type: "int", nullable: false),
                    GraceMinutes = table.Column<int>(type: "int", nullable: false),
                    OvertimeAfterMinutes = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Shift", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Timesheet",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    Totals = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Timesheet", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "WorkSite",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Latitude = table.Column<double>(type: "float", nullable: false),
                    Longitude = table.Column<double>(type: "float", nullable: false),
                    RadiusMetres = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSite", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LeaveEntry",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaveTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Days = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LeaveRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LeaveEntry_LeaveType_LeaveTypeId",
                        column: x => x.LeaveTypeId,
                        principalSchema: "tm",
                        principalTable: "LeaveType",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LeaveRequest",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LeaveTypeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false),
                    IsHalfDay = table.Column<bool>(type: "bit", nullable: false),
                    Days = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReturnedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveRequest", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LeaveRequest_LeaveDocument_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "tm",
                        principalTable: "LeaveDocument",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LeaveRequest_LeaveType_LeaveTypeId",
                        column: x => x.LeaveTypeId,
                        principalSchema: "tm",
                        principalTable: "LeaveType",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RosterDay",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    ShiftId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RosterDay", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RosterDay_Shift_ShiftId",
                        column: x => x.ShiftId,
                        principalSchema: "tm",
                        principalTable: "Shift",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WeeklyOff = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DefaultShiftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WebPunch = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    StartsOn = table.Column<DateOnly>(type: "date", nullable: true),
                    OvertimeNeedsApproval = table.Column<bool>(type: "bit", nullable: false),
                    RemindedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Settings_Shift_DefaultShiftId",
                        column: x => x.DefaultShiftId,
                        principalSchema: "tm",
                        principalTable: "Shift",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ShiftAssignment",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ShiftId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ShiftAssignment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ShiftAssignment_Shift_ShiftId",
                        column: x => x.ShiftId,
                        principalSchema: "tm",
                        principalTable: "Shift",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClockDevice_TenantId_Code",
                schema: "tm",
                table: "ClockDevice",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClosedMonth_TenantId_Month",
                schema: "tm",
                table: "ClosedMonth",
                columns: new[] { "TenantId", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DayCorrection_TenantId_EmploymentId_Date",
                schema: "tm",
                table: "DayCorrection",
                columns: new[] { "TenantId", "EmploymentId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Holiday_TenantId_Date",
                schema: "tm",
                table: "Holiday",
                columns: new[] { "TenantId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LeaveEntry_LeaveTypeId",
                schema: "tm",
                table: "LeaveEntry",
                column: "LeaveTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveEntry_TenantId_EmploymentId_Year",
                schema: "tm",
                table: "LeaveEntry",
                columns: new[] { "TenantId", "EmploymentId", "Year" });

            migrationBuilder.CreateIndex(
                name: "UX_LeaveEntry_CarriedOnce",
                schema: "tm",
                table: "LeaveEntry",
                columns: new[] { "TenantId", "EmploymentId", "LeaveTypeId", "Year" },
                unique: true,
                filter: "[Kind] = 'CarryForward'");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_DocumentId",
                schema: "tm",
                table: "LeaveRequest",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_LeaveTypeId",
                schema: "tm",
                table: "LeaveRequest",
                column: "LeaveTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequest_TenantId_EmploymentId_From",
                schema: "tm",
                table: "LeaveRequest",
                columns: new[] { "TenantId", "EmploymentId", "From" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaveType_TenantId_Code",
                schema: "tm",
                table: "LeaveType",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeClaim_TenantId_EmploymentId_Date",
                schema: "tm",
                table: "OvertimeClaim",
                columns: new[] { "TenantId", "EmploymentId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OvertimeClaim_TenantId_RequestId",
                schema: "tm",
                table: "OvertimeClaim",
                columns: new[] { "TenantId", "RequestId" });

            migrationBuilder.CreateIndex(
                name: "IX_Punch_TenantId_EmploymentId_At",
                schema: "tm",
                table: "Punch",
                columns: new[] { "TenantId", "EmploymentId", "At" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RosterDay_ShiftId",
                schema: "tm",
                table: "RosterDay",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_RosterDay_TenantId_EmploymentId_Date",
                schema: "tm",
                table: "RosterDay",
                columns: new[] { "TenantId", "EmploymentId", "Date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Settings_DefaultShiftId",
                schema: "tm",
                table: "Settings",
                column: "DefaultShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_Settings_TenantId",
                schema: "tm",
                table: "Settings",
                column: "TenantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Shift_TenantId_Code",
                schema: "tm",
                table: "Shift",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ShiftAssignment_ShiftId",
                schema: "tm",
                table: "ShiftAssignment",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_ShiftAssignment_TenantId_EmploymentId_From",
                schema: "tm",
                table: "ShiftAssignment",
                columns: new[] { "TenantId", "EmploymentId", "From" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Timesheet_TenantId_Month_EmploymentId",
                schema: "tm",
                table: "Timesheet",
                columns: new[] { "TenantId", "Month", "EmploymentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClockDevice",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "ClosedMonth",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "DayCorrection",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "Holiday",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "LeaveEntry",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "LeaveRequest",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "OvertimeClaim",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "Punch",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "RosterDay",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "Settings",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "ShiftAssignment",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "Timesheet",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "WorkSite",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "LeaveDocument",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "LeaveType",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "Shift",
                schema: "tm");

            migrationBuilder.DropColumn(
                name: "Forms",
                schema: "ai",
                table: "Turn");
        }
    }
}
