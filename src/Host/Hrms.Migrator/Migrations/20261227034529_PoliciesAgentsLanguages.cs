using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class PoliciesAgentsLanguages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "knowledge");

            migrationBuilder.AddColumn<string>(
                name: "AgentVersion",
                schema: "ai",
                table: "Turn",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Agents",
                schema: "ai",
                table: "Turn",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<int>(
                name: "Milliseconds",
                schema: "ai",
                table: "Turn",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Rating",
                schema: "ai",
                table: "Turn",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RatingComment",
                schema: "ai",
                table: "Turn",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Sources",
                schema: "ai",
                table: "Turn",
                type: "nvarchar(max)",
                maxLength: -1,
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "TitleBn",
                schema: "org",
                table: "Position",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                schema: "org",
                table: "Grade",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                schema: "emp",
                table: "EventReason",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameBn",
                schema: "org",
                table: "Department",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AgentSetting",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgentKey = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                    ExtraInstructions = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentSetting", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Check",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Model = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Results = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Check", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Policy",
                schema: "knowledge",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TitleBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Audience = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    NeedsConfirmation = table.Column<bool>(type: "bit", nullable: false),
                    IsRetired = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Policy", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PolicyVersion",
                schema: "knowledge",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PolicyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PublishedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyVersion", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PolicyVersion_Policy_PolicyId",
                        column: x => x.PolicyId,
                        principalSchema: "knowledge",
                        principalTable: "Policy",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Confirmation",
                schema: "knowledge",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Confirmation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Confirmation_PolicyVersion_VersionId",
                        column: x => x.VersionId,
                        principalSchema: "knowledge",
                        principalTable: "PolicyVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Passage",
                schema: "knowledge",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Page = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Vector = table.Column<byte[]>(type: "varbinary(max)", nullable: true),
                    VectorModel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Passage", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Passage_PolicyVersion_VersionId",
                        column: x => x.VersionId,
                        principalSchema: "knowledge",
                        principalTable: "PolicyVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PolicyFile",
                schema: "knowledge",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyFile", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PolicyFile_PolicyVersion_VersionId",
                        column: x => x.VersionId,
                        principalSchema: "knowledge",
                        principalTable: "PolicyVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentSetting_TenantId_AgentKey",
                schema: "ai",
                table: "AgentSetting",
                columns: new[] { "TenantId", "AgentKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Confirmation_TenantId_VersionId_EmploymentId",
                schema: "knowledge",
                table: "Confirmation",
                columns: new[] { "TenantId", "VersionId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Confirmation_VersionId",
                schema: "knowledge",
                table: "Confirmation",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_Passage_TenantId_VersionId_Order",
                schema: "knowledge",
                table: "Passage",
                columns: new[] { "TenantId", "VersionId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Passage_VersionId",
                schema: "knowledge",
                table: "Passage",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_Policy_TenantId_Code",
                schema: "knowledge",
                table: "Policy",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PolicyFile_VersionId",
                schema: "knowledge",
                table: "PolicyFile",
                column: "VersionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PolicyVersion_PolicyId",
                schema: "knowledge",
                table: "PolicyVersion",
                column: "PolicyId");

            migrationBuilder.CreateIndex(
                name: "IX_PolicyVersion_TenantId_PolicyId_Number",
                schema: "knowledge",
                table: "PolicyVersion",
                columns: new[] { "TenantId", "PolicyId", "Number" },
                unique: true);

            // The names that earlier versions delivered only in Bangla. A name that a customer wrote is left as it is.
            migrationBuilder.Sql("""
                UPDATE t SET t.NameBn = t.Name, t.Name = n.En FROM emp.EventReason t JOIN (VALUES (N'নতুন পদ', N'New position'), (N'শূন্য পদ', N'Vacancy'), (N'ব্যবসার প্রয়োজন', N'Business need'), (N'কর্মীর আবেদন', N'Employee’s request'), (N'কর্মদক্ষতা', N'Performance')) n(Bn, En) ON t.Name = n.Bn;
                """);
            migrationBuilder.Sql("""
                UPDATE t SET t.NameBn = t.Name, t.Name = n.En FROM org.Department t JOIN (VALUES (N'বিক্রয়', N'Sales'), (N'ক্রয়', N'Purchasing')) n(Bn, En) ON t.Name = n.Bn;
                """);
            migrationBuilder.Sql("""
                UPDATE t SET t.NameBn = t.Name, t.Name = n.En FROM org.Grade t JOIN (VALUES (N'অফিসার', N'Officer'), (N'সিনিয়র অফিসার', N'Senior officer'), (N'ম্যানেজার', N'Manager')) n(Bn, En) ON t.Name = n.Bn;
                """);
            migrationBuilder.Sql("""
                UPDATE t SET t.TitleBn = t.Title, t.Title = n.En FROM org.Position t JOIN (VALUES (N'বিক্রয় ম্যানেজার', N'Sales manager'), (N'ক্রয় ম্যানেজার', N'Purchasing manager'), (N'সেলস অফিসার', N'Sales officer'), (N'ক্রয় কর্মকর্তা', N'Purchasing officer'), (N'সিনিয়র সেলস অফিসার', N'Senior sales officer')) n(Bn, En) ON t.Title = n.Bn;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentSetting",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "Check",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "Confirmation",
                schema: "knowledge");

            migrationBuilder.DropTable(
                name: "Passage",
                schema: "knowledge");

            migrationBuilder.DropTable(
                name: "PolicyFile",
                schema: "knowledge");

            migrationBuilder.DropTable(
                name: "PolicyVersion",
                schema: "knowledge");

            migrationBuilder.DropTable(
                name: "Policy",
                schema: "knowledge");

            migrationBuilder.DropColumn(
                name: "AgentVersion",
                schema: "ai",
                table: "Turn");

            migrationBuilder.DropColumn(
                name: "Agents",
                schema: "ai",
                table: "Turn");

            migrationBuilder.DropColumn(
                name: "Milliseconds",
                schema: "ai",
                table: "Turn");

            migrationBuilder.DropColumn(
                name: "Rating",
                schema: "ai",
                table: "Turn");

            migrationBuilder.DropColumn(
                name: "RatingComment",
                schema: "ai",
                table: "Turn");

            migrationBuilder.DropColumn(
                name: "Sources",
                schema: "ai",
                table: "Turn");

            migrationBuilder.DropColumn(
                name: "TitleBn",
                schema: "org",
                table: "Position");

            migrationBuilder.DropColumn(
                name: "NameBn",
                schema: "org",
                table: "Grade");

            migrationBuilder.DropColumn(
                name: "NameBn",
                schema: "emp",
                table: "EventReason");

            migrationBuilder.DropColumn(
                name: "NameBn",
                schema: "org",
                table: "Department");
        }
    }
}
