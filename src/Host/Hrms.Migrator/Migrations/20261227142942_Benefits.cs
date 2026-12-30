using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class Benefits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BenefitPlan",
                schema: "pay",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Rules = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BenefitPlan", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BenefitMember",
                schema: "pay",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    Until = table.Column<DateOnly>(type: "date", nullable: true),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Relatives = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    MemberNo = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BenefitMember", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BenefitMember_BenefitPlan_PlanId",
                        column: x => x.PlanId,
                        principalSchema: "pay",
                        principalTable: "BenefitPlan",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BenefitMember_PlanId",
                schema: "pay",
                table: "BenefitMember",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_BenefitMember_TenantId_EmploymentId",
                schema: "pay",
                table: "BenefitMember",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_BenefitPlan_TenantId_Code",
                schema: "pay",
                table: "BenefitPlan",
                columns: new[] { "TenantId", "Code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BenefitMember",
                schema: "pay");

            migrationBuilder.DropTable(
                name: "BenefitPlan",
                schema: "pay");
        }
    }
}
