using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hrms.Migrator.Migrations
{
    /// <inheritdoc />
    public partial class Training : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "training");

            migrationBuilder.CreateTable(
                name: "CertificateCheck",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CertificateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CertificateCheck", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Course",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Course", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "File",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentType = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Length = table.Column<long>(type: "bigint", nullable: false),
                    AnswerOf = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_File", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Path",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Path", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "QuestionBank",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    About = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuestionBank", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Settings",
                schema: "training",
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
                name: "CourseVersion",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Sections = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    MustRepeat = table.Column<bool>(type: "bit", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    IsInForce = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CourseVersion", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CourseVersion_Course_CourseId",
                        column: x => x.CourseId,
                        principalSchema: "training",
                        principalTable: "Course",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Exam",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Code = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TitleBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsRequired = table.Column<bool>(type: "bit", nullable: false),
                    IsRetired = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Exam", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Exam_Course_CourseId",
                        column: x => x.CourseId,
                        principalSchema: "training",
                        principalTable: "Course",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FileChunk",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Content = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FileChunk", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FileChunk_File_FileId",
                        column: x => x.FileId,
                        principalSchema: "training",
                        principalTable: "File",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Assignment",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PathId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Audience = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: true),
                    DueDays = table.Column<int>(type: "int", nullable: true),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsEnded = table.Column<bool>(type: "bit", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Assignment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Assignment_Course_CourseId",
                        column: x => x.CourseId,
                        principalSchema: "training",
                        principalTable: "Course",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Assignment_Path_PathId",
                        column: x => x.PathId,
                        principalSchema: "training",
                        principalTable: "Path",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Question",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BankId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Data = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Question", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Question_QuestionBank_BankId",
                        column: x => x.BankId,
                        principalSchema: "training",
                        principalTable: "QuestionBank",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Enrolment",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Cause = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    On = table.Column<DateOnly>(type: "date", nullable: false),
                    Due = table.Column<DateOnly>(type: "date", nullable: true),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LearntAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DoneAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DoneOn = table.Column<DateOnly>(type: "date", nullable: true),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Stars = table.Column<int>(type: "int", nullable: true),
                    Opinion = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Effect = table.Column<int>(type: "int", nullable: true),
                    EffectNote = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    RemindedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Enrolment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Enrolment_CourseVersion_VersionId",
                        column: x => x.VersionId,
                        principalSchema: "training",
                        principalTable: "CourseVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Enrolment_Course_CourseId",
                        column: x => x.CourseId,
                        principalSchema: "training",
                        principalTable: "Course",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExamSchedule",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    From = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    To = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Audience = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: true),
                    ByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsCancelled = table.Column<bool>(type: "bit", nullable: false),
                    ToldAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Extra = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamSchedule", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExamSchedule_Exam_ExamId",
                        column: x => x.ExamId,
                        principalSchema: "training",
                        principalTable: "Exam",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ExamVersion",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    Rules = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Sections = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Questions = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamVersion", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExamVersion_Exam_ExamId",
                        column: x => x.ExamId,
                        principalSchema: "training",
                        principalTable: "Exam",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Certificate",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    EnrolmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Holder = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    TitleBn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Percent = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: true),
                    IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Certificate", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Certificate_Enrolment_EnrolmentId",
                        column: x => x.EnrolmentId,
                        principalSchema: "training",
                        principalTable: "Enrolment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Progress",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrolmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Seconds = table.Column<int>(type: "int", nullable: false),
                    Place = table.Column<int>(type: "int", nullable: false),
                    Furthest = table.Column<int>(type: "int", nullable: false),
                    LastAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DoneAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Progress", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Progress_Enrolment_EnrolmentId",
                        column: x => x.EnrolmentId,
                        principalSchema: "training",
                        principalTable: "Enrolment",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Attempt",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ScheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ExamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VersionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmploymentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrolmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Number = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    HandedInAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Asked = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Marks = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    State = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Score = table.Column<decimal>(type: "decimal(9,2)", precision: 9, scale: 2, nullable: true),
                    Percent = table.Column<decimal>(type: "decimal(5,1)", precision: 5, scale: 1, nullable: true),
                    IsPassed = table.Column<bool>(type: "bit", nullable: true),
                    MarkedByName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    TimesAway = table.Column<int>(type: "int", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Attempt", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Attempt_ExamSchedule_ScheduleId",
                        column: x => x.ScheduleId,
                        principalSchema: "training",
                        principalTable: "ExamSchedule",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Attempt_ExamVersion_VersionId",
                        column: x => x.VersionId,
                        principalSchema: "training",
                        principalTable: "ExamVersion",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AttemptAnswers",
                schema: "training",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Answers = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    SavedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttemptAnswers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AttemptAnswers_Attempt_AttemptId",
                        column: x => x.AttemptId,
                        principalSchema: "training",
                        principalTable: "Attempt",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Assignment_CourseId",
                schema: "training",
                table: "Assignment",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Assignment_PathId",
                schema: "training",
                table: "Assignment",
                column: "PathId");

            migrationBuilder.CreateIndex(
                name: "IX_Assignment_TenantId_IsEnded",
                schema: "training",
                table: "Assignment",
                columns: new[] { "TenantId", "IsEnded" });

            migrationBuilder.CreateIndex(
                name: "IX_Attempt_ScheduleId",
                schema: "training",
                table: "Attempt",
                column: "ScheduleId");

            migrationBuilder.CreateIndex(
                name: "IX_Attempt_TenantId_EmploymentId_ExamId",
                schema: "training",
                table: "Attempt",
                columns: new[] { "TenantId", "EmploymentId", "ExamId" });

            migrationBuilder.CreateIndex(
                name: "IX_Attempt_TenantId_EnrolmentId",
                schema: "training",
                table: "Attempt",
                columns: new[] { "TenantId", "EnrolmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Attempt_TenantId_ExamId_State",
                schema: "training",
                table: "Attempt",
                columns: new[] { "TenantId", "ExamId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_Attempt_TenantId_State_EndsAt",
                schema: "training",
                table: "Attempt",
                columns: new[] { "TenantId", "State", "EndsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Attempt_VersionId",
                schema: "training",
                table: "Attempt",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_AttemptAnswers_AttemptId",
                schema: "training",
                table: "AttemptAnswers",
                column: "AttemptId");

            migrationBuilder.CreateIndex(
                name: "IX_AttemptAnswers_TenantId_AttemptId",
                schema: "training",
                table: "AttemptAnswers",
                columns: new[] { "TenantId", "AttemptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Certificate_EnrolmentId",
                schema: "training",
                table: "Certificate",
                column: "EnrolmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Certificate_TenantId_EmploymentId",
                schema: "training",
                table: "Certificate",
                columns: new[] { "TenantId", "EmploymentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Certificate_TenantId_Number",
                schema: "training",
                table: "Certificate",
                columns: new[] { "TenantId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CertificateCheck_TenantId_CertificateId",
                schema: "training",
                table: "CertificateCheck",
                columns: new[] { "TenantId", "CertificateId" });

            migrationBuilder.CreateIndex(
                name: "IX_Course_TenantId_Code",
                schema: "training",
                table: "Course",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CourseVersion_CourseId",
                schema: "training",
                table: "CourseVersion",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_CourseVersion_TenantId_CourseId_Number",
                schema: "training",
                table: "CourseVersion",
                columns: new[] { "TenantId", "CourseId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Enrolment_CourseId",
                schema: "training",
                table: "Enrolment",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Enrolment_TenantId_AssignmentId",
                schema: "training",
                table: "Enrolment",
                columns: new[] { "TenantId", "AssignmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Enrolment_TenantId_CourseId_State",
                schema: "training",
                table: "Enrolment",
                columns: new[] { "TenantId", "CourseId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_Enrolment_TenantId_EmploymentId_State",
                schema: "training",
                table: "Enrolment",
                columns: new[] { "TenantId", "EmploymentId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_Enrolment_VersionId",
                schema: "training",
                table: "Enrolment",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "UX_Enrolment_OneOpen",
                schema: "training",
                table: "Enrolment",
                columns: new[] { "TenantId", "CourseId", "EmploymentId" },
                unique: true,
                filter: "[State] = 'Open'");

            migrationBuilder.CreateIndex(
                name: "IX_Exam_CourseId",
                schema: "training",
                table: "Exam",
                column: "CourseId");

            migrationBuilder.CreateIndex(
                name: "IX_Exam_TenantId_Code",
                schema: "training",
                table: "Exam",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExamSchedule_ExamId",
                schema: "training",
                table: "ExamSchedule",
                column: "ExamId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamSchedule_TenantId_ExamId",
                schema: "training",
                table: "ExamSchedule",
                columns: new[] { "TenantId", "ExamId" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamVersion_ExamId",
                schema: "training",
                table: "ExamVersion",
                column: "ExamId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamVersion_TenantId_ExamId_Number",
                schema: "training",
                table: "ExamVersion",
                columns: new[] { "TenantId", "ExamId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_File_TenantId_AnswerOf",
                schema: "training",
                table: "File",
                columns: new[] { "TenantId", "AnswerOf" });

            migrationBuilder.CreateIndex(
                name: "IX_FileChunk_FileId",
                schema: "training",
                table: "FileChunk",
                column: "FileId");

            migrationBuilder.CreateIndex(
                name: "IX_FileChunk_TenantId_FileId_Order",
                schema: "training",
                table: "FileChunk",
                columns: new[] { "TenantId", "FileId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Progress_EnrolmentId",
                schema: "training",
                table: "Progress",
                column: "EnrolmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Progress_TenantId_EmploymentId_LastAt",
                schema: "training",
                table: "Progress",
                columns: new[] { "TenantId", "EmploymentId", "LastAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Progress_TenantId_EnrolmentId_ItemId",
                schema: "training",
                table: "Progress",
                columns: new[] { "TenantId", "EnrolmentId", "ItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Question_BankId",
                schema: "training",
                table: "Question",
                column: "BankId");

            migrationBuilder.CreateIndex(
                name: "IX_Question_TenantId_BankId",
                schema: "training",
                table: "Question",
                columns: new[] { "TenantId", "BankId" });

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBank_TenantId_Name",
                schema: "training",
                table: "QuestionBank",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Settings_TenantId",
                schema: "training",
                table: "Settings",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Assignment",
                schema: "training");

            migrationBuilder.DropTable(
                name: "AttemptAnswers",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Certificate",
                schema: "training");

            migrationBuilder.DropTable(
                name: "CertificateCheck",
                schema: "training");

            migrationBuilder.DropTable(
                name: "FileChunk",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Progress",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Question",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Settings",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Path",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Attempt",
                schema: "training");

            migrationBuilder.DropTable(
                name: "File",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Enrolment",
                schema: "training");

            migrationBuilder.DropTable(
                name: "QuestionBank",
                schema: "training");

            migrationBuilder.DropTable(
                name: "ExamSchedule",
                schema: "training");

            migrationBuilder.DropTable(
                name: "ExamVersion",
                schema: "training");

            migrationBuilder.DropTable(
                name: "CourseVersion",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Exam",
                schema: "training");

            migrationBuilder.DropTable(
                name: "Course",
                schema: "training");
        }
    }
}
