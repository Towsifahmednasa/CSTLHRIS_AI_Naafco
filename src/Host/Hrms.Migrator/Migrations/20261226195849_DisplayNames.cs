using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class DisplayNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Title",
                schema: "wf",
                table: "WorkflowRequest",
                newName: "SubjectName");

            migrationBuilder.AddColumn<string>(
                name: "DecidedByName",
                schema: "wf",
                table: "WorkflowTask",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestedByName",
                schema: "wf",
                table: "WorkflowRequest",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DecidedByName",
                schema: "wf",
                table: "WorkflowTask");

            migrationBuilder.DropColumn(
                name: "RequestedByName",
                schema: "wf",
                table: "WorkflowRequest");

            migrationBuilder.RenameColumn(
                name: "SubjectName",
                schema: "wf",
                table: "WorkflowRequest",
                newName: "Title");
        }
    }
}
