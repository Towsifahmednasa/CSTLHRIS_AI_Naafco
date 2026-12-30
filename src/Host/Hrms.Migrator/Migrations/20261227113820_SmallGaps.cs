using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class SmallGaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "admin");

            migrationBuilder.AddColumn<int>(
                name: "PhotoDays",
                schema: "tm",
                table: "Settings",
                type: "int",
                nullable: false,
                defaultValue: 90);

            migrationBuilder.AddColumn<bool>(
                name: "WantsPhoto",
                schema: "tm",
                table: "Settings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PublishedOn",
                schema: "rec",
                table: "Requisition",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Class",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Starts = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Ends = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Place = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Link = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Trainer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Seats = table.Column<int>(type: "int", nullable: true),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsCancelled = table.Column<bool>(type: "bit", nullable: false),
                    CancelledWhy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsReminded = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Class", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Class_Course_CourseId",
                        column: x => x.CourseId,
                        principalSchema: "training",
                        principalTable: "Course",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "NoticeEmailChoice",
                schema: "wf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsOn = table.Column<bool>(type: "bit", nullable: false),
                    ToldUntil = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NoticeEmailChoice", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutgoingEmail",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    To = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    About = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    NextAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Tries = table.Column<int>(type: "int", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Problem = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutgoingEmail", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PunchPhoto",
                schema: "tm",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PunchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PunchPhoto", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ClassSeat",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    HasCome = table.Column<bool>(type: "bit", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClassSeat", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClassSeat_Class_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "training",
                        principalTable: "Class",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Class_CourseId",
                schema: "training",
                table: "Class",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Class_TenantId_CourseId_Starts",
                schema: "training",
                table: "Class",
                columns: new[] { "TenantId", "CourseId", "Starts" });

            migrationBuilder.CreateIndex(
                name: "IX_Class_TenantId_Starts",
                schema: "training",
                table: "Class",
                columns: new[] { "TenantId", "Starts" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSeat_SessionId",
                schema: "training",
                table: "ClassSeat",
                column: "SessionId");

            migrationBuilder.CreateIndex(
                name: "IX_ClassSeat_TenantId_EmploymentId",
                schema: "training",
                table: "ClassSeat",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSeat_TenantId_SessionId_EmploymentId",
                schema: "training",
                table: "ClassSeat",
                columns: new[] { "TenantId", "SessionId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NoticeEmailChoice_TenantId_UserId",
                schema: "wf",
                table: "NoticeEmailChoice",
                columns: new[] { "TenantId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OutgoingEmail_TenantId_About",
                schema: "admin",
                table: "OutgoingEmail",
                columns: new[] { "TenantId", "About" });

            migrationBuilder.CreateIndex(
                name: "IX_OutgoingEmail_TenantId_At",
                schema: "admin",
                table: "OutgoingEmail",
                columns: new[] { "TenantId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_OutgoingEmail_TenantId_NextAt",
                schema: "admin",
                table: "OutgoingEmail",
                columns: new[] { "TenantId", "NextAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PunchPhoto_TenantId_At",
                schema: "tm",
                table: "PunchPhoto",
                columns: new[] { "TenantId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_PunchPhoto_TenantId_EmploymentId_At",
                schema: "tm",
                table: "PunchPhoto",
                columns: new[] { "TenantId", "EmploymentId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClassSeat",
                schema: "training");

            migrationBuilder.DropTable(
                name: "NoticeEmailChoice",
                schema: "wf");

            migrationBuilder.DropTable(
                name: "OutgoingEmail",
                schema: "admin");

            migrationBuilder.DropTable(
                name: "PunchPhoto",
                schema: "tm");

            migrationBuilder.DropTable(
                name: "Class",
                schema: "training");

            migrationBuilder.DropColumn(
                name: "PhotoDays",
                schema: "tm",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "WantsPhoto",
                schema: "tm",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "PublishedOn",
                schema: "rec",
                table: "Requisition");
        }
    }
}
