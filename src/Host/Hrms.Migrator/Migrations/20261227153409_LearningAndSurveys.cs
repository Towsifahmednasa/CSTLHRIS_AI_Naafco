using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class LearningAndSurveys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "AskedOn",
                schema: "eng",
                table: "SurveyInvitation",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Package",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Is2004 = table.Column<bool>(type: "bit", nullable: false),
                    Units = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Package", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Package_File_FileId",
                        column: x => x.FileId,
                        principalSchema: "training",
                        principalTable: "File",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PackageState",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrolmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    IsDone = table.Column<bool>(type: "bit", nullable: false),
                    Score = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackageState", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PackageState_Enrolment_EnrolmentId",
                        column: x => x.EnrolmentId,
                        principalSchema: "training",
                        principalTable: "Enrolment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PackagePart",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PackageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Path = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    FileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PackagePart", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PackagePart_File_FileId",
                        column: x => x.FileId,
                        principalSchema: "training",
                        principalTable: "File",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PackagePart_Package_PackageId",
                        column: x => x.PackageId,
                        principalSchema: "training",
                        principalTable: "Package",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Package_FileId",
                schema: "training",
                table: "Package",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_Package_TenantId_FileId",
                schema: "training",
                table: "Package",
                columns: new[] { "TenantId", "FileId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PackagePart_FileId",
                schema: "training",
                table: "PackagePart",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_PackagePart_PackageId",
                schema: "training",
                table: "PackagePart",
                column: "PackageId");

            migrationBuilder.CreateIndex(
                name: "IX_PackagePart_TenantId_PackageId_Path",
                schema: "training",
                table: "PackagePart",
                columns: new[] { "TenantId", "PackageId", "Path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PackageState_EnrolmentId",
                schema: "training",
                table: "PackageState",
                column: "EnrolmentId");

            migrationBuilder.CreateIndex(
                name: "IX_PackageState_TenantId_EnrolmentId_ItemId_UnitId",
                schema: "training",
                table: "PackageState",
                columns: new[] { "TenantId", "EnrolmentId", "ItemId", "UnitId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PackagePart",
                schema: "training");

            migrationBuilder.DropTable(
                name: "PackageState",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Package",
                schema: "training");

            migrationBuilder.DropColumn(
                name: "AskedOn",
                schema: "eng",
                table: "SurveyInvitation");
        }
    }
}
