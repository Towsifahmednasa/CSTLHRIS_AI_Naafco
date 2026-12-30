using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class PhotosAndExits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExitInterview",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Answers = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    HeldOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsByEmployee = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExitInterview", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExitInterview_Employment_EmploymentId",
                        column: x => x.EmploymentId,
                        principalSchema: "emp",
                        principalTable: "Employment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PersonPhoto",
                schema: "emp",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PersonId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PersonPhoto", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PersonPhoto_Person_PersonId",
                        column: x => x.PersonId,
                        principalSchema: "emp",
                        principalTable: "Person",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExitInterview_EmploymentId",
                schema: "emp",
                table: "ExitInterview",
                column: "EmploymentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExitInterview_TenantId_EmploymentId",
                schema: "emp",
                table: "ExitInterview",
                columns: new[] { "TenantId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PersonPhoto_PersonId",
                schema: "emp",
                table: "PersonPhoto",
                column: "PersonId");

            migrationBuilder.CreateIndex(
                name: "IX_PersonPhoto_TenantId_PersonId",
                schema: "emp",
                table: "PersonPhoto",
                columns: new[] { "TenantId", "PersonId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExitInterview",
                schema: "emp");

            migrationBuilder.DropTable(
                name: "PersonPhoto",
                schema: "emp");
        }
    }
}
