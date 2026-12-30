using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class Performance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "skill");

            migrationBuilder.EnsureSchema(
                name: "perf");

            migrationBuilder.CreateTable(
                name: "CareerStep",
                schema: "skill",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ToId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CareerStep", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Competency",
                schema: "skill",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Rules = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Competency", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Cycle",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false),
                    SelfDue = table.Column<DateOnly>(type: "date", nullable: false),
                    ManagerDue = table.Column<DateOnly>(type: "date", nullable: false),
                    GoalWeight = table.Column<int>(type: "int", nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RemindedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Cycle", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ImprovementPlan",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Support = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false),
                    Steps = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Talks = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImprovementPlan", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Kpi",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Rules = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Kpi", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SuccessionPlan",
                schema: "skill",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PositionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Risk = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Successors = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SuccessionPlan", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "DevelopmentStep",
                schema: "skill",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompetencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    What = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Way = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Due = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    DoneOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DevelopmentStep", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DevelopmentStep_Competency_CompetencyId",
                        column: x => x.CompetencyId,
                        principalSchema: "skill",
                        principalTable: "Competency",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SkillLevel",
                schema: "skill",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompetencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Level = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SkillLevel", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SkillLevel_Competency_CompetencyId",
                        column: x => x.CompetencyId,
                        principalSchema: "skill",
                        principalTable: "Competency",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SkillNeed",
                schema: "skill",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CompetencyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DepartmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GradeId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Level = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SkillNeed", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SkillNeed_Competency_CompetencyId",
                        column: x => x.CompetencyId,
                        principalSchema: "skill",
                        principalTable: "Competency",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Goal",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CycleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Key = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    Actual = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    UpdatedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    IsDropped = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Goal", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Goal_Cycle_CycleId",
                        column: x => x.CycleId,
                        principalSchema: "perf",
                        principalTable: "Cycle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GoalPlan",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CycleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Goals = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalPlan", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GoalPlan_Cycle_CycleId",
                        column: x => x.CycleId,
                        principalSchema: "perf",
                        principalTable: "Cycle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Review",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CycleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Self = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    SelfAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Manager = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    ManagerAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Score = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    Final = table.Column<int>(type: "int", nullable: true),
                    FinalNote = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Answer = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ReadAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Review", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Review_Cycle_CycleId",
                        column: x => x.CycleId,
                        principalSchema: "perf",
                        principalTable: "Cycle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GoalUpdate",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GoalId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Value = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GoalUpdate", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GoalUpdate_Goal_GoalId",
                        column: x => x.GoalId,
                        principalSchema: "perf",
                        principalTable: "Goal",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Feedback",
                schema: "perf",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReviewId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GiverId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Relation = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Feedback", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Feedback_Review_ReviewId",
                        column: x => x.ReviewId,
                        principalSchema: "perf",
                        principalTable: "Review",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CareerStep_TenantId_FromId_ToId",
                schema: "skill",
                table: "CareerStep",
                columns: new[] { "TenantId", "FromId", "ToId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Competency_TenantId_Code",
                schema: "skill",
                table: "Competency",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Cycle_TenantId_State",
                schema: "perf",
                table: "Cycle",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentStep_CompetencyId",
                schema: "skill",
                table: "DevelopmentStep",
                column: "CompetencyId");

            migrationBuilder.CreateIndex(
                name: "IX_DevelopmentStep_TenantId_EmploymentId",
                schema: "skill",
                table: "DevelopmentStep",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Feedback_ReviewId",
                schema: "perf",
                table: "Feedback",
                column: "ReviewId");

            migrationBuilder.CreateIndex(
                name: "IX_Feedback_TenantId_GiverId",
                schema: "perf",
                table: "Feedback",
                columns: new[] { "TenantId", "GiverId" });

            migrationBuilder.CreateIndex(
                name: "IX_Feedback_TenantId_ReviewId_GiverId",
                schema: "perf",
                table: "Feedback",
                columns: new[] { "TenantId", "ReviewId", "GiverId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Goal_CycleId",
                schema: "perf",
                table: "Goal",
                column: "CycleId");

            migrationBuilder.CreateIndex(
                name: "IX_Goal_TenantId_CycleId_EmploymentId",
                schema: "perf",
                table: "Goal",
                columns: new[] { "TenantId", "CycleId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_GoalPlan_CycleId",
                schema: "perf",
                table: "GoalPlan",
                column: "CycleId");

            migrationBuilder.CreateIndex(
                name: "IX_GoalPlan_TenantId_CycleId_EmploymentId",
                schema: "perf",
                table: "GoalPlan",
                columns: new[] { "TenantId", "CycleId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GoalUpdate_GoalId",
                schema: "perf",
                table: "GoalUpdate",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_GoalUpdate_TenantId_GoalId",
                schema: "perf",
                table: "GoalUpdate",
                columns: new[] { "TenantId", "GoalId" });

            migrationBuilder.CreateIndex(
                name: "IX_ImprovementPlan_TenantId_EmploymentId",
                schema: "perf",
                table: "ImprovementPlan",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Kpi_TenantId_Code",
                schema: "perf",
                table: "Kpi",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Review_CycleId",
                schema: "perf",
                table: "Review",
                column: "CycleId");

            migrationBuilder.CreateIndex(
                name: "IX_Review_TenantId_CycleId_EmploymentId",
                schema: "perf",
                table: "Review",
                columns: new[] { "TenantId", "CycleId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Review_TenantId_ReviewerId",
                schema: "perf",
                table: "Review",
                columns: new[] { "TenantId", "ReviewerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Settings_TenantId",
                schema: "perf",
                table: "Settings",
                column: "TenantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SkillLevel_CompetencyId",
                schema: "skill",
                table: "SkillLevel",
                column: "CompetencyId");

            migrationBuilder.CreateIndex(
                name: "IX_SkillLevel_TenantId_EmploymentId_CompetencyId",
                schema: "skill",
                table: "SkillLevel",
                columns: new[] { "TenantId", "EmploymentId", "CompetencyId" });

            migrationBuilder.CreateIndex(
                name: "IX_SkillNeed_CompetencyId",
                schema: "skill",
                table: "SkillNeed",
                column: "CompetencyId");

            migrationBuilder.CreateIndex(
                name: "IX_SkillNeed_TenantId_CompetencyId",
                schema: "skill",
                table: "SkillNeed",
                columns: new[] { "TenantId", "CompetencyId" });

            migrationBuilder.CreateIndex(
                name: "IX_SuccessionPlan_TenantId_PositionId",
                schema: "skill",
                table: "SuccessionPlan",
                columns: new[] { "TenantId", "PositionId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CareerStep",
                schema: "skill");

            migrationBuilder.DropTable(
                name: "DevelopmentStep",
                schema: "skill");

            migrationBuilder.DropTable(
                name: "Feedback",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "GoalPlan",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "GoalUpdate",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "ImprovementPlan",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "Kpi",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "Settings",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "SkillLevel",
                schema: "skill");

            migrationBuilder.DropTable(
                name: "SkillNeed",
                schema: "skill");

            migrationBuilder.DropTable(
                name: "SuccessionPlan",
                schema: "skill");

            migrationBuilder.DropTable(
                name: "Review",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "Goal",
                schema: "perf");

            migrationBuilder.DropTable(
                name: "Competency",
                schema: "skill");

            migrationBuilder.DropTable(
                name: "Cycle",
                schema: "perf");
        }
    }
}
