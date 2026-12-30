using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class Engagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "eng");

            migrationBuilder.CreateTable(
                name: "Action",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Source = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SourceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    Theme = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    OwnerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Due = table.Column<DateOnly>(type: "date", nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Percent = table.Column<int>(type: "int", nullable: false),
                    IsPublic = table.Column<bool>(type: "bit", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    RemindedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Action", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Case",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RaisedById = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    KeyHash = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: true),
                    KindCode = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Severity = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Excluded = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    IsForManagement = table.Column<bool>(type: "bit", nullable: false),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    HandlerUserId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    HandlerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Finding = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    ResolvedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Reopened = table.Column<int>(type: "int", nullable: false),
                    RemindedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Case", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Event",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Starts = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsCancelled = table.Column<bool>(type: "bit", nullable: false),
                    CancelledWhy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsReminded = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Event", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Recognition",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FromId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ValueCode = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    IsPublic = table.Column<bool>(type: "bit", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsRemoved = table.Column<bool>(type: "bit", nullable: false),
                    RemovedWhy = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recognition", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Settings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Suggestion",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SubjectCode = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    IsPublished = table.Column<bool>(type: "bit", nullable: false),
                    Answer = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    AnsweredBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    AnsweredOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Suggestion", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Survey",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SeriesId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    MinimumGroup = table.Column<int>(type: "int", nullable: false),
                    OpenedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ClosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    IsShared = table.Column<bool>(type: "bit", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Survey", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CaseEntry",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    IsFromRaiser = table.Column<bool>(type: "bit", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    FileId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseEntry_Case_CaseId",
                        column: x => x.CaseId,
                        principalSchema: "eng",
                        principalTable: "Case",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CaseFile",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaseFile", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CaseFile_Case_CaseId",
                        column: x => x.CaseId,
                        principalSchema: "eng",
                        principalTable: "Case",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EventAnswer",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Coming = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    HasCome = table.Column<bool>(type: "bit", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EventAnswer", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EventAnswer_Event_EventId",
                        column: x => x.EventId,
                        principalSchema: "eng",
                        principalTable: "Event",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Applause",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecognitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Applause", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Applause_Recognition_RecognitionId",
                        column: x => x.RecognitionId,
                        principalSchema: "eng",
                        principalTable: "Recognition",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "RecognitionPerson",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RecognitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecognitionPerson", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecognitionPerson_Recognition_RecognitionId",
                        column: x => x.RecognitionId,
                        principalSchema: "eng",
                        principalTable: "Recognition",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SuggestionVote",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SuggestionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SuggestionVote", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SuggestionVote_Suggestion_SuggestionId",
                        column: x => x.SuggestionId,
                        principalSchema: "eng",
                        principalTable: "Suggestion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SurveyInvitation",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SurveyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsAnswered = table.Column<bool>(type: "bit", nullable: false),
                    RemindedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SurveyInvitation", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SurveyInvitation_Survey_SurveyId",
                        column: x => x.SurveyId,
                        principalSchema: "eng",
                        principalTable: "Survey",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SurveyReply",
                schema: "eng",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SurveyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Tenure = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Answers = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SurveyReply", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SurveyReply_Survey_SurveyId",
                        column: x => x.SurveyId,
                        principalSchema: "eng",
                        principalTable: "Survey",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Action_TenantId_OwnerId",
                schema: "eng",
                table: "Action",
                columns: new[] { "TenantId", "OwnerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Action_TenantId_State_Due",
                schema: "eng",
                table: "Action",
                columns: new[] { "TenantId", "State", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_Applause_RecognitionId",
                schema: "eng",
                table: "Applause",
                column: "RecognitionId");

            migrationBuilder.CreateIndex(
                name: "IX_Applause_TenantId_RecognitionId_EmploymentId",
                schema: "eng",
                table: "Applause",
                columns: new[] { "TenantId", "RecognitionId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Case_TenantId_KeyHash",
                schema: "eng",
                table: "Case",
                columns: new[] { "TenantId", "KeyHash" },
                unique: true,
                filter: "[KeyHash] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Case_TenantId_Number",
                schema: "eng",
                table: "Case",
                columns: new[] { "TenantId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Case_TenantId_RaisedById",
                schema: "eng",
                table: "Case",
                columns: new[] { "TenantId", "RaisedById" });

            migrationBuilder.CreateIndex(
                name: "IX_CaseEntry_CaseId",
                schema: "eng",
                table: "CaseEntry",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseEntry_TenantId_CaseId_Order",
                schema: "eng",
                table: "CaseEntry",
                columns: new[] { "TenantId", "CaseId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaseFile_CaseId",
                schema: "eng",
                table: "CaseFile",
                column: "CaseId");

            migrationBuilder.CreateIndex(
                name: "IX_CaseFile_TenantId_CaseId",
                schema: "eng",
                table: "CaseFile",
                columns: new[] { "TenantId", "CaseId" });

            migrationBuilder.CreateIndex(
                name: "IX_Event_TenantId_Starts",
                schema: "eng",
                table: "Event",
                columns: new[] { "TenantId", "Starts" });

            migrationBuilder.CreateIndex(
                name: "IX_EventAnswer_EventId",
                schema: "eng",
                table: "EventAnswer",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_EventAnswer_TenantId_EventId_EmploymentId",
                schema: "eng",
                table: "EventAnswer",
                columns: new[] { "TenantId", "EventId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recognition_TenantId_At",
                schema: "eng",
                table: "Recognition",
                columns: new[] { "TenantId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Recognition_TenantId_FromId_At",
                schema: "eng",
                table: "Recognition",
                columns: new[] { "TenantId", "FromId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_RecognitionPerson_RecognitionId",
                schema: "eng",
                table: "RecognitionPerson",
                column: "RecognitionId");

            migrationBuilder.CreateIndex(
                name: "IX_RecognitionPerson_TenantId_EmploymentId",
                schema: "eng",
                table: "RecognitionPerson",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_RecognitionPerson_TenantId_RecognitionId_EmploymentId",
                schema: "eng",
                table: "RecognitionPerson",
                columns: new[] { "TenantId", "RecognitionId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Settings_TenantId",
                schema: "eng",
                table: "Settings",
                column: "TenantId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Suggestion_TenantId_State",
                schema: "eng",
                table: "Suggestion",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_SuggestionVote_SuggestionId",
                schema: "eng",
                table: "SuggestionVote",
                column: "SuggestionId");

            migrationBuilder.CreateIndex(
                name: "IX_SuggestionVote_TenantId_SuggestionId_EmploymentId",
                schema: "eng",
                table: "SuggestionVote",
                columns: new[] { "TenantId", "SuggestionId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Survey_TenantId_State",
                schema: "eng",
                table: "Survey",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_SurveyInvitation_SurveyId",
                schema: "eng",
                table: "SurveyInvitation",
                column: "SurveyId");

            migrationBuilder.CreateIndex(
                name: "IX_SurveyInvitation_TenantId_EmploymentId",
                schema: "eng",
                table: "SurveyInvitation",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_SurveyInvitation_TenantId_SurveyId_EmploymentId",
                schema: "eng",
                table: "SurveyInvitation",
                columns: new[] { "TenantId", "SurveyId", "EmploymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SurveyReply_SurveyId",
                schema: "eng",
                table: "SurveyReply",
                column: "SurveyId");

            migrationBuilder.CreateIndex(
                name: "IX_SurveyReply_TenantId_SurveyId",
                schema: "eng",
                table: "SurveyReply",
                columns: new[] { "TenantId", "SurveyId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Action",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "Applause",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "CaseEntry",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "CaseFile",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "EventAnswer",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "RecognitionPerson",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "Settings",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "SuggestionVote",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "SurveyInvitation",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "SurveyReply",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "Case",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "Event",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "Recognition",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "Suggestion",
                schema: "eng");

            migrationBuilder.DropTable(
                name: "Survey",
                schema: "eng");
        }
    }
}
